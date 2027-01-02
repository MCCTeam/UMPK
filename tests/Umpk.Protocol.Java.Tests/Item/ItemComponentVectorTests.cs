using System.Buffers;
using System.Globalization;
using Umpk.Data.Java;
using Umpk.Game.Items;
using Umpk.Game.Items.Components;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Umpk.Protocol.Java.Tests.Support;
using Xunit;

namespace Umpk.Protocol.Java.Tests.Item;

/// <summary>Every item component of 26.3, 26.4 and 26.4.1 against the bytes and hashes of the official classes.</summary>
public sealed class ItemComponentVectorTests
{
    /// <summary>Every supported protocol from 777 on, so that a later one cannot be added without vectors and with a component that has no codec.</summary>
    public static TheoryData<int> Protocols
    {
        get
        {
            var data = new TheoryData<int>();
            foreach (JavaVersion version in JavaVersions.All.Where(version => version.Version.Protocol >= JavaProtocols.V26_3))
                data.Add(version.Version.Protocol);

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Protocols))]
    public void EveryComponentIdHasACodecAndAVector(int protocol)
    {
        ItemComponentVectors vectors = ItemComponentVectors.At(protocol);
        IReadOnlyList<string> names = vectors.Registry("data_component_type");
        ItemComponentTable table = ItemComponentVectors.Table(protocol);
        var covered = vectors.Components.Select(vector => vector.Component.ToString()).ToHashSet();

        Assert.All(names, name => Assert.Contains(name, covered));
        for (int id = 0; id < names.Count; id++)
        {
            Assert.Equal(names[id], table.KeyByWireId(id).ToString());
            Assert.True(table.TryGetCodec(id, out ItemComponentCodec? codec), $"{names[id]} has no codec.");
            Assert.Equal(names[id], codec.Type.Id.ToString());
            Assert.Contains(codec.Type, DataComponents.All);
        }

        Assert.Throws<ProtocolViolationException>(() => table.KeyByWireId(names.Count));
    }

    [Theory]
    [MemberData(nameof(Protocols))]
    public void EveryNativePayloadRoundTripsInsideAPacket(int protocol)
    {
        ItemComponentVectors vectors = ItemComponentVectors.At(protocol);
        PacketCodecContext context = vectors.Context(protocol);
        BoundPacketCodec bound = BoundCodec.At(protocol, PacketFlow.Clientbound, "minecraft:container_set_slot");
        var failures = new List<string>();
        foreach (ComponentVector vector in vectors.Components)
            Collect(failures, vector.ToString(), () =>
            {
                int wireId = ItemComponentVectors.Table(protocol).WireId(DataComponents.Unmodeled(vector.Component));
                byte[] expected = SlotPacket(wireId, vector.Payload);
                object packet = bound.Decode(vector.Input is { } input ? SlotPacket(wireId, input) : expected, context);
                DataComponentEntry entry = Assert.Single(Assert.IsType<ClientboundContainerSetSlotPacket>(packet).Item.Components.Patch);
                Assert.Equal(vector.Component, entry.Type.Id);
                Assert.IsNotType<UnmodeledComponent>(entry.Value);
                Assert.Equal(Convert.ToHexString(expected), Convert.ToHexString(Encode(bound, packet, context)));
            });

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Theory]
    [MemberData(nameof(Protocols))]
    public void EveryHashMatchesVanilla(int protocol)
    {
        ItemComponentVectors vectors = ItemComponentVectors.At(protocol);
        PacketCodecContext context = vectors.Context(protocol);
        var failures = new List<string>();
        foreach (ComponentVector vector in vectors.Components)
            Collect(failures, vector.ToString(), () =>
            {
                ItemComponentCodec codec = ItemComponentVectors.Codec(protocol, vector.Component.ToString());
                object value = ItemComponentVectors.Decode(codec, vector.Payload, context);
                if (vector.Hash is { } hash)
                    Assert.Equal(hash, codec.Hash(new HashOps(), value, context));
                else
                    Assert.Throws<ComponentHashUnavailableException>(() => codec.Hash(new HashOps(), value, context));
            });

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Theory]
    [MemberData(nameof(Protocols))]
    public void EveryItemWithItsDefaultComponentsRoundTripsAndHashes(int protocol)
    {
        ItemComponentVectors vectors = ItemComponentVectors.At(protocol);
        PacketCodecContext context = vectors.Context(protocol);
        ItemComponentTable table = ItemComponentVectors.Table(protocol);
        var failures = new List<string>();
        foreach (ItemVector vector in vectors.Items)
            Collect(failures, vector.Item.ToString(), () =>
            {
                var reader = new PacketReader(vector.Stack);
                ItemStack stack = ItemStackCodecs.ReadModernStack(ref reader, context, table);
                Assert.Equal(0, reader.Remaining);
                Assert.Equal(vector.Item, stack.Item.Id);

                var buffer = new ArrayBufferWriter<byte>();
                var writer = new PacketWriter(buffer);
                ItemStackCodecs.WriteModernStack(ref writer, stack, context, table);
                Assert.Equal(Convert.ToHexString(vector.Stack), Convert.ToHexString(buffer.WrittenSpan));

                HashedStackValue hashed = ItemStackCodecs.ToHashedStack(stack, table, context);
                Assert.Equal(
                    vector.Hashes.Where(pair => pair.Value is not null).Select(pair => (pair.Key, pair.Value!.Value)).Order(),
                    hashed.AddedComponentHashes.Order());
            });

        Assert.Equal(vectors.Registry("item").Count, vectors.Items.Count);
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private static void Collect(List<string> failures, string name, Action check)
    {
        try
        {
            check();
        }
        catch (Exception exception)
        {
            failures.Add(string.Create(CultureInfo.InvariantCulture, $"{name}: {exception.GetType().Name} {exception.Message}"));
        }
    }

    private static byte[] Encode(BoundPacketCodec bound, object packet, PacketCodecContext context)
    {
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(buffer);
        bound.Encode(ref writer, packet, context);
        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>Container 0, state 0, slot 0, then one item of network id 1 whose patch sets one component.</summary>
    private static byte[] SlotPacket(int wireId, byte[] payload)
    {
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(buffer);
        writer.WriteBytes([0, 0, 0, 0, 1, 1, 1, 0]);
        writer.WriteVarInt(wireId);
        writer.WriteBytes(payload);
        return buffer.WrittenSpan.ToArray();
    }
}
