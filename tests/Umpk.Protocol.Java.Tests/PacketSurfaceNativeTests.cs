using System.Buffers;
using System.Text.Json;
using Umpk.Data.Java;
using Umpk.Game.Entities;
using Umpk.Game.Items;
using Umpk.Game.Items.Components;
using Umpk.Game.Registries;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Umpk.Protocol.Java.Tests.Support;
using Umpk.TestKit;
using Umpk.Text;
using Xunit;
using ResolvableProfile = Umpk.Game.Entities.ResolvableProfile;

namespace Umpk.Protocol.Java.Tests;

/// <summary>Decodes and re-encodes packets that each release's own vanilla codecs wrote: painting variants from 1.21, resolvable profiles from 1.21.9, the world clocks of 26.1 and 26.2, the game rule request from 26.1, and the worn items from 1.16 to 26.2.</summary>
public sealed class PacketSurfaceNativeTests
{
    private static readonly Lazy<IReadOnlyList<NativeCase>> Cases = new(ReadCases);

    public static TheoryData<string, int> Rows() => Select(static _ => true);

    public static TheoryData<string, int> Paintings() => Select(static row => row.Name == "painting-inline");

    public static TheoryData<string, int> Profiles() => Select(static row => row.Name == "profile-resolved");

    public static TheoryData<string, int> Times() => Select(static row => row.Name == "set-time");

    public static TheoryData<string, int> Equipment() => Select(static row => row.Name == "equipment");

    public static TheoryData<string, int> GameRules() => Select(static row => row.Name == "game-rule-set");

    [Theory]
    [MemberData(nameof(Rows))]
    public void NativeBodyRoundTripsByteForByte(string name, int protocol)
    {
        NativeCase row = Case(name, protocol);

        Assert.Equal(row.Body, Write(protocol, row, Read(protocol, row)));
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void TruncatedNativeBodyIsRejected(string name, int protocol)
    {
        NativeCase row = Case(name, protocol);

        Assert.ThrowsAny<Exception>(() => Read(protocol, row with { Body = row.Body[..^1] }));
    }

    [Theory]
    [MemberData(nameof(Paintings))]
    public void InlinePaintingVariantDecodes(string name, int protocol)
    {
        PaintingVariantDetails inline = FirstValue(name, protocol).AsPaintingVariant();

        Assert.Equal((2, 3, Identifier.Parse("vector:art")), (inline.Width, inline.Height, inline.AssetId));
        Assert.Equal(protocol == 767 ? null : "Title", inline.Title?.ToPlainText());
        Assert.Null(inline.Author);
        Assert.Equal(MetadataValue.VarInt(1), FirstValue("painting-registered", protocol));
    }

    /// <summary>A 1.21 and 1.21.1 painting variant ends after its asset id, so the two forms cannot read each other.</summary>
    [Fact]
    public void PaintingVariantTitleStartsAt768()
    {
        NativeCase untitled = Case("painting-inline", 767);
        NativeCase titled = Case("painting-inline", 768);

        Assert.ThrowsAny<Exception>(() => Read(768, untitled));
        Assert.NotEqual(20, Assert.IsType<ClientboundSetEntityDataPacket>(Read(767, titled)).Metadata.Entries[1].Index);
        Assert.Throws<ProtocolViolationException>(() => Write(767, untitled, Read(768, titled)));
    }

    /// <summary>1.20.5 and 1.20.6 write the registry id itself, so 0 is a registered variant and not an inline one.</summary>
    [Fact]
    public void Protocol766KeepsTheRegistryId()
    {
        NativeCase row = Case("painting-registered", 767) with { Body = [0xC1, 0x02, 0x08, 0x1A, 0x00, 0x14, 0x00, 0x5A, 0xFF] };

        Assert.Equal(MetadataValue.VarInt(0), FirstValue(Read(766, row)));
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public void ResolvableProfileDecodes(string name, int protocol)
    {
        ResolvableProfile resolved = FirstValue(name, protocol).AsResolvableProfile();
        Assert.Equal((true, "Vector", (Guid?)new Guid("01234567-89ab-cdef-8edc-c69a76543210")), (resolved.IsResolved, resolved.Name, resolved.Id));
        Assert.Equal(new (string, string, string?)[] { ("textures", "dmFsdWU=", "c2ln"), ("plain", "v", null) }, resolved.Properties.Select(static property => (property.Name, property.Value, property.Signature)));

        ResolvableProfile named = FirstValue("profile-name", protocol).AsResolvableProfile();
        Assert.Equal((false, "Vector", (Guid?)null), (named.IsResolved, named.Name, named.Id));
        Assert.Equal(new Guid("00000000-0000-0001-0000-000000000002"), FirstValue("profile-uuid", protocol).AsResolvableProfile().Id);

        ResolvableSkinPatch skin = FirstValue("profile-skin", protocol).AsResolvableProfile().Skin;
        Assert.Equal((Identifier.Parse("vector:skin"), Identifier.Parse("vector:cape"), Identifier.Parse("vector:wings"), true), (skin.Body, skin.Cape, skin.Elytra, skin.SlimModel));
    }

    [Theory]
    [MemberData(nameof(Times))]
    public void WorldClocksDecode(string name, int protocol)
    {
        var time = Assert.IsType<ClientboundSetTimePacket>(Read(protocol, Case(name, protocol)));

        Assert.Equal(123456, time.GameTime);
        Assert.Equal([new WorldClockUpdate(0, 6000, 0.5f, 1), new WorldClockUpdate(1, 100, 0, 0)], time.Clocks);
        Assert.Empty(Assert.IsType<ClientboundSetTimePacket>(Read(protocol, Case("set-time-only", protocol))).Clocks!);
    }

    [Theory]
    [MemberData(nameof(GameRules))]
    public void GameRuleRequestDecodes(string name, int protocol)
    {
        var request = Assert.IsType<ServerboundSetGameRulePacket>(Read(protocol, Case(name, protocol)));

        Assert.Equal([new(Identifier.Minecraft("keep_inventory"), "true"), new(Identifier.Minecraft("random_tick_speed"), "12")], request.Values);
    }

    [Theory]
    [MemberData(nameof(Equipment))]
    public void EquipmentDecodes(string name, int protocol)
    {
        NativeCase row = Case(name, protocol);
        var packet = Assert.IsType<ClientboundSetEquipmentPacket>(Read(protocol, row));
        List<(EquipmentSlot, string, int)> expected = [(EquipmentSlot.MainHand, "diamond_sword", 1), (EquipmentSlot.Head, "air", 0), (EquipmentSlot.OffHand, "stone", 3)];
        if (protocol >= 766)
            expected.Add((EquipmentSlot.Body, "stone", 2));
        if (protocol >= 770)
            expected.Add((EquipmentSlot.Saddle, "saddle", 1));

        Assert.Equal(321, packet.EntityId);
        Assert.Equal(expected, packet.Slots!.Select(static slot => (slot.Slot, slot.Item.IsEmpty ? "air" : slot.Item.Item.Id.Path, slot.Item.Count)));
        Assert.Equal(7, Damage(packet.Slots![0].Item));

        // A caller that fills only the raw list writes the same body.
        Assert.Equal(row.Body, Write(protocol, row, packet with { Slots = null }));
    }

    /// <summary>The slot byte indexes the slots of the release: the body slot exists from 1.20.5 and the saddle slot from 1.21.5.</summary>
    [Theory]
    [InlineData(754, 5)]
    [InlineData(765, 5)]
    [InlineData(766, 6)]
    [InlineData(769, 6)]
    [InlineData(770, 7)]
    [InlineData(778, 7)]
    public void EquipmentRejectsASlotThatTheReleaseDoesNotHave(int protocol, byte last)
    {
        NativeCase row = Case("equipment", 776);
        var packet = Assert.IsType<ClientboundSetEquipmentPacket>(Read(protocol, row with { Body = [7, last, 0] }));
        Assert.Equal((EquipmentSlot)last, Assert.Single(packet.Slots!).Slot);

        Assert.Throws<ProtocolViolationException>(() => Read(protocol, row with { Body = [7, (byte)(last + 1), 0] }));
        Assert.Throws<ProtocolViolationException>(() => Write(protocol, row, packet with { Slots = [packet.Slots![0] with { Slot = (EquipmentSlot)(last + 1) }] }));
    }

    /// <summary>Each item form of the equipment packet fails on the frame of its neighbour or reads other items.</summary>
    [Theory]
    [InlineData(765, 758)]
    [InlineData(758, 765)]
    [InlineData(766, 765)]
    [InlineData(765, 766)]
    public void EquipmentFormsDoNotReadEachOther(int reader, int writer)
    {
        NativeCase row = Case("equipment", writer);
        ClientboundSetEquipmentPacket? packet = null;

        Exception? error = Record.Exception(() => packet = (ClientboundSetEquipmentPacket)Read(reader, row));

        Assert.True(error is not null || packet!.Slots!.Count != 3 + (writer >= 766 ? 1 : 0) || Damage(packet.Slots[0].Item) != 7, "the neighbour reads the same items");
    }

    [Fact]
    public void GameRuleRequestStartsAt775AndChangesItsFormAt779()
    {
        Assert.False(BoundCodec.IsImplementedAt(774, ProtocolPhase.Play, PacketFlow.Serverbound, "minecraft:set_game_rule"));
        NativeCase named = Case("game-rule-set", 778);
        NativeCase numbered = Case("game-rule-set", 779);

        Assert.ThrowsAny<Exception>(() => Read(779, named));
        Assert.ThrowsAny<Exception>(() => Read(778, numbered));
    }

    /// <summary>26.4.1 limits the request to 256 rules of 64 characters each and names only registered rules. The versions before it have no such limits.</summary>
    [Fact]
    public void GameRuleRequestLimitsStartAt779()
    {
        KeyValuePair<Identifier, string> rule = new(Identifier.Minecraft("keep_inventory"), "true");
        ServerboundSetGameRulePacket[] refused =
        [
            new([.. Enumerable.Repeat(rule, 257)]),
            new([new(rule.Key, new string('1', 65))]),
            new([new(Identifier.Parse("vector:unknown"), "true")]),
        ];
        NativeCase older = Case("game-rule-set", 778);
        NativeCase newer = Case("game-rule-set", 779);
        foreach (ServerboundSetGameRulePacket request in refused)
        {
            var again = Assert.IsType<ServerboundSetGameRulePacket>(Read(778, older with { Body = Write(778, older, request) }));
            Assert.Equal(request.Values, again.Values);
            Assert.Throws<ProtocolViolationException>(() => Write(779, newer, request));
        }

        ServerboundSetGameRulePacket most = new([.. Enumerable.Repeat(rule, 256)]);
        byte[] body = Write(779, newer, most);
        Assert.Equal(256, Assert.IsType<ServerboundSetGameRulePacket>(Read(779, newer with { Body = body })).Values.Count);

        // A count of 257 and the unregistered rule id 59.
        Assert.Throws<ProtocolViolationException>(() => Read(779, newer with { Body = [0x81, 0x02, .. body[2..], .. body[2..8]] }));
        Assert.Throws<ProtocolViolationException>(() => Read(779, newer with { Body = [0x01, 0x3B, 0x01, 0x31] }));
    }

    /// <summary>The damage of a stack, which is a member of the item data before 1.20.5.</summary>
    private static int Damage(ItemStack stack) =>
        stack.Components.TryGet(DataComponents.LegacyNbt, out LegacyNbtComponent? data) ? data.Nbt.GetInt("Damage") : stack.Damage;

    private static TheoryData<string, int> Select(Func<NativeCase, bool> wanted)
    {
        var rows = new TheoryData<string, int>();
        foreach (NativeCase row in Cases.Value.Where(wanted))
            rows.Add(row.Name, row.Protocol);

        return rows;
    }

    private static MetadataValue FirstValue(string name, int protocol) => FirstValue(Read(protocol, Case(name, protocol)));

    /// <summary>The first value of a two-value list, after a check that the value behind it was read too.</summary>
    private static MetadataValue FirstValue(object packet)
    {
        EntityMetadataList metadata = Assert.IsType<ClientboundSetEntityDataPacket>(packet).Metadata;
        Assert.Empty(metadata.RawTail);
        Assert.Equal(2, metadata.Entries.Count);
        Assert.Equal(20, metadata.Entries[1].Index);
        Assert.Equal(MetadataValue.Byte(0x5a), metadata.Entries[1].Value);
        return metadata.Entries[0].Value;
    }

    private static object Read(int protocol, NativeCase row) =>
        BoundCodec.At(protocol, row.Flow, row.Packet).Decode(row.Body, Context(protocol));

    private static byte[] Write(int protocol, NativeCase row, object packet)
    {
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(buffer);
        BoundCodec.At(protocol, row.Flow, row.Packet).Encode(ref writer, packet, Context(protocol));
        return buffer.WrittenSpan.ToArray();
    }

    private static PacketCodecContext Context(int protocol) => new(JavaGameData.Registries(protocol), IConnectionCodecState.Empty);

    private static NativeCase Case(string name, int protocol) => Cases.Value.Single(row => row.Name == name && row.Protocol == protocol);

    private static IReadOnlyList<NativeCase> ReadCases()
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(FixturePaths.RepoRoot(), "tests", "Umpk.Protocol.Java.Tests", "Fixtures", "PacketSurface.native.json")));
        return [.. document.RootElement.GetProperty("cases").EnumerateArray().Select(static row => new NativeCase(
            row.GetProperty("name").GetString()!,
            row.GetProperty("protocol").GetInt32(),
            Enum.Parse<PacketFlow>(row.GetProperty("flow").GetString()!, ignoreCase: true),
            row.GetProperty("packet").GetString()!,
            Convert.FromHexString(row.GetProperty("body_hex").GetString()!)))];
    }

    private sealed record NativeCase(string Name, int Protocol, PacketFlow Flow, string Packet, byte[] Body);
}
