using System.Buffers;
using System.Text.Json;
using Umpk.Data.Java;
using Umpk.Game.Entities;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Umpk.Protocol.Java.Tests.Support;
using Umpk.TestKit;
using Xunit;
using WolfVariantDetails = Umpk.Game.Items.Components.WolfVariantDetails;

namespace Umpk.Protocol.Java.Tests;

/// <summary>From 1.21 to 1.21.4 a wolf variant is a holder: 0 and an inline variant, or the registry id plus one. The bytes come from each release's own vanilla codec.</summary>
public sealed class WolfVariantMetadataTests
{
    private const string Packet = "minecraft:set_entity_data";

    public static TheoryData<string, int> Rows()
    {
        var rows = new TheoryData<string, int>();
        foreach (JsonElement row in Cases())
            rows.Add(row.GetProperty("name").GetString()!, row.GetProperty("protocol").GetInt32());
        return rows;
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void NativeBodyDecodesAndRoundTrips(string name, int protocol)
    {
        byte[] body = Body(name, protocol);
        ClientboundSetEntityDataPacket packet = Read(protocol, body);

        Assert.Empty(packet.Metadata.RawTail);
        Assert.Equal([8, 20], packet.Metadata.Entries.Select(entry => entry.Index));
        Assert.Equal(MetadataValue.Byte(0x5a), packet.Metadata.Entries[1].Value);
        MetadataValue value = packet.Metadata.Entries[0].Value;
        if (name == "wolf-registered")
            Assert.Equal(MetadataValue.VarInt(1), value);
        else
        {
            WolfVariantDetails inline = value.AsWolfVariant();
            Assert.Equal(("vector:textures/wild.png", "vector:textures/tame.png", "vector:textures/angry.png"), (inline.WildTexture.ToString(), inline.TameTexture.ToString(), inline.AngryTexture.ToString()));
            Assert.Equal(name == "wolf-inline-tag" ? Identifier.Parse("vector:woods") : null, inline.Biomes.Tag);
            Assert.Equal(name == "wolf-inline-tag" ? [] : [1], inline.Biomes.Ids);
        }
        Assert.Equal(body, Write(protocol, packet));
        Assert.Equal(body, Write(protocol, packet with { Metadata = packet.Metadata with { Entries = [new EntityDataEntry(8, value, name == "wolf-registered" ? 23 : -1), packet.Metadata.Entries[1]] } }));
        Assert.ThrowsAny<Exception>(() => Read(protocol, body[..^1]));
    }

    /// <summary>1.20.5 writes the registry id itself, and from 1.21.5 a wolf variant has no inline form again.</summary>
    [Theory]
    [InlineData(766, 23)]
    [InlineData(770, 24)]
    public void NeighboringReleasesKeepTheRegistryId(int protocol, byte serializer)
    {
        ClientboundSetEntityDataPacket packet = Read(protocol, [0xC1, 0x02, 0x08, serializer, 0x00, 0x14, 0x00, 0x5A, 0xFF]);

        Assert.Equal(MetadataValue.VarInt(0), packet.Metadata.Entries[0].Value);
        Assert.Equal(2, packet.Metadata.Entries.Count);
    }

    private static ClientboundSetEntityDataPacket Read(int protocol, byte[] body) =>
        Assert.IsType<ClientboundSetEntityDataPacket>(BoundCodec.At(protocol, PacketFlow.Clientbound, Packet).Decode(body, Context(protocol)));

    private static byte[] Write(int protocol, ClientboundSetEntityDataPacket packet)
    {
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(buffer);
        BoundCodec.At(protocol, PacketFlow.Clientbound, Packet).Encode(ref writer, packet, Context(protocol));
        return buffer.WrittenSpan.ToArray();
    }

    private static PacketCodecContext Context(int protocol) => new(JavaGameData.Registries(protocol), IConnectionCodecState.Empty);

    private static byte[] Body(string name, int protocol) => Convert.FromHexString(
        Cases().Single(row => row.GetProperty("name").GetString() == name && row.GetProperty("protocol").GetInt32() == protocol).GetProperty("body_hex").GetString()!);

    private static IReadOnlyList<JsonElement> Cases()
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(FixturePaths.RepoRoot(), "tests", "Umpk.Protocol.Java.Tests", "Fixtures", "WolfVariant.native.json")));
        return [.. document.RootElement.GetProperty("cases").EnumerateArray().Select(static row => row.Clone())];
    }
}
