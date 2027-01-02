using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Umpk.Protocol.Java.Tests.Item;
using Umpk.Protocol.Java.Tests.Support;
using Xunit;
using static Umpk.Protocol.Java.Tests.Support.LiteralFrame;

namespace Umpk.Protocol.Java.Tests.Robustness;

/// <summary>An element count comes from the peer, so it is checked before it sizes anything: a count that no payload can have is a protocol violation and costs no memory.</summary>
public sealed class MalformedCountTests
{
    // Enough for the exception and its stack trace, and far below the smallest oversized count.
    private const long AllocationLimit = 1 << 20;

    private const int TagDisplay26_3 = 6;

    private static readonly int[] OversizedCounts = [1_000, 10_000_000, 1_000_000_000, int.MaxValue - 1, int.MaxValue];

    private static readonly int[] NegativeCounts = [-1, -2, int.MinValue];

    private static readonly byte[] SlotHead = [.. VarInt(1), .. VarInt(ItemTestRegistries.Stone), .. VarInt(1), .. VarInt(0)];

    private static readonly Dictionary<string, CountSite> Sites = BuildSites();

    public static TheoryData<string> SiteNames => [.. Sites.Keys];

    public static TheoryData<string> StrictSiteNames => [.. Sites.Where(static site => !site.Value.NegativeIsEmpty).Select(static site => site.Key)];

    [Theory]
    [MemberData(nameof(SiteNames))]
    public void AnOversizedCountIsRefusedWithoutAllocating(string name)
    {
        foreach (int count in OversizedCounts)
            Refuses(Sites[name], count);
    }

    [Theory]
    [MemberData(nameof(StrictSiteNames))]
    public void ANegativeCountIsRefused(string name)
    {
        foreach (int count in NegativeCounts)
            Refuses(Sites[name], count);
    }

    // Vanilla reads these lists in a plain loop, which a negative count ends at once.
    [Fact]
    public void ANegativeCountOfAPlainLoopReadsNoElements()
    {
        var attributes = Assert.IsType<ClientboundUpdateAttributesPacket>(Clientbound(754, "update_attributes").DecodeFrame([.. VarInt(3), .. I32(-1)]));
        Assert.Empty(attributes.Attributes);

    }

    [Theory]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    [InlineData(int.MaxValue)]
    public void AByteLengthPastTheEndIsRefused(int length)
    {
        byte[] payload = [1, 2, 3, .. VarInt(length)];

        Assert.Throws<ProtocolViolationException>(() =>
        {
            var reader = new PacketReader(payload);
            _ = reader.ReadBytes(3);
            return reader.ReadByteArray().Length;
        });
    }

    [Fact]
    public void ACountThatFitsIsAccepted()
    {
        byte[] payload = [.. VarInt(2), 1, 2, 3, 4];

        Assert.Equal(2, new PacketReader(payload).ReadCount(2, 2));
        Assert.Throws<ProtocolViolationException>(() => new PacketReader(payload).ReadCount(3));
        Assert.Throws<ProtocolViolationException>(() => new PacketReader(payload).ReadCount(1, 1));
        Assert.Equal(0, new PacketReader(VarInt(-5)).ReadLoopCount());
        Assert.Equal(0, new PacketReader(VarInt(0)).ReadCount(100));
    }

    private static void Refuses(CountSite site, int count)
    {
        byte[] frame = [.. site.Prefix, .. site.Write(count), .. new byte[24]];
        BoundPacketCodec codec = BoundCodec.At(site.Protocol, site.Flow, "minecraft:" + site.Packet);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Exception? thrown = Record.Exception(() => codec.DecodeFrame(frame));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(thrown is ProtocolViolationException, $"Count {count} gave {thrown?.GetType().Name ?? "a packet"}: {thrown?.Message}");
        Assert.True(allocated < AllocationLimit, $"Count {count} allocated {allocated} bytes.");
    }

    private static Dictionary<string, CountSite> BuildSites()
    {
        var sites = new Dictionary<string, CountSite>();

        void In(string name, int protocol, string packet, byte[] prefix, Func<int, byte[]>? write = null, bool loop = false) =>
            sites.Add($"{name} {protocol}", new CountSite(protocol, PacketFlow.Clientbound, packet, prefix, write ?? VarInt, loop));

        void Out(string name, int protocol, string packet, byte[] prefix) =>
            sites.Add($"{name} {protocol}", new CountSite(protocol, PacketFlow.Serverbound, packet, prefix, VarInt, false));

        // A set slot packet whose stack ends at the count of one component.
        void Component(string component, int protocol, byte[] prefix, string? part = null, bool loop = false) =>
            In(part is null ? component : $"{component} {part}", protocol, "container_set_slot", [.. protocol < 768 ? [0] : VarInt(0), .. VarInt(0), .. I16(3), .. SlotHead, .. VarInt(ComponentId(protocol, component)), .. prefix], loop: loop);

        foreach (int protocol in new[] { 756, 764, 766, 767, 778 })
            In("container items", protocol, "container_set_content", [0, .. VarInt(0)]);

        foreach (int protocol in new[] { 755, 756, 765, 766, 767 })
            Out("clicked slots", protocol, "container_click", [0, .. protocol == 755 ? [] : VarInt(0), .. I16(0), 0, .. VarInt(0)]);

        foreach (int protocol in new[] { 768, 769, 770, 778 })
            Out("clicked slots", protocol, "container_click", [.. VarInt(0), .. VarInt(0), .. I16(0), 0, .. VarInt(0)]);

        foreach (int protocol in new[] { 759, 764, 766, 767, 770, 778 })
            In("merchant offers", protocol, "merchant_offers", VarInt(1));

        foreach (int protocol in new[] { 766, 770, 778 })
            In("trade cost components", protocol, "merchant_offers", [.. VarInt(1), .. VarInt(1), .. VarInt(ItemTestRegistries.Stone), .. VarInt(1)]);

        foreach (int protocol in new[] { 766, 767, 778 })
        {
            Component("block_state", protocol, []);
            Component("bundle_contents", protocol, []);
            Component("charged_projectiles", protocol, []);
            Component("container", protocol, []);
            Component("tool", protocol, []);
        }

        Component("attribute_modifiers", 778, []);
        Component("profile", 767, [0, 0], loop: true);
        Component("profile", 778, [0, 0, 0], loop: true);
        In("metadata profile", 778, "set_entity_data", [.. VarInt(3), 8, 41, 0, 0, 0], loop: true);
        In("added components", 778, "container_set_slot", [.. VarInt(0), .. VarInt(0), .. I16(3), .. VarInt(1), .. VarInt(ItemTestRegistries.Stone)], static count => [.. VarInt(count), 0]);
        In("removed components", 778, "container_set_slot", [.. VarInt(0), .. VarInt(0), .. I16(3), .. VarInt(1), .. VarInt(ItemTestRegistries.Stone), 0]);
        Out("hashed components", 778, "container_click", [.. VarInt(0), .. VarInt(0), .. I16(0), 0, .. VarInt(0), .. VarInt(0), 1, .. VarInt(ItemTestRegistries.Stone), .. VarInt(1)]);

        foreach (int protocol in new[] { 768, 770, 775, 778 })
            In("recipe entries", protocol, "recipe_book_add", []);

        // Entry id, display type 0 (shapeless), then its slot list.
        In("recipe slots", 778, "recipe_book_add", [.. VarInt(1), .. VarInt(4), .. VarInt(0)]);

        In("recipe ingredients", 778, "recipe_book_add", [.. VarInt(1), .. VarInt(4), .. VarInt(0), .. VarInt(0), .. VarInt(0), .. VarInt(0), .. VarInt(0), .. VarInt(0), 1]);
        In("ingredient items", 778, "recipe_book_add", [.. VarInt(1), .. VarInt(4), .. VarInt(0), .. VarInt(0), .. VarInt(0), .. VarInt(0), .. VarInt(0), .. VarInt(0), 1, .. VarInt(1)]);
        In("displayed tag items", 778, "recipe_book_add", [.. VarInt(1), .. VarInt(4), .. VarInt(0), .. VarInt(1), .. VarInt(TagDisplay26_3)]);
        Component("repairable", 778, []);
        Component("tool", 778, VarInt(1), "blocks");
        In("attributes", 47, "update_attributes", VarInt(1), I32, loop: true);
        In("attributes", 754, "update_attributes", VarInt(1), I32, loop: true);
        In("map icons", 47, "map_item_data", [.. VarInt(1), 0]);
        In("map icons", 340, "map_item_data", [.. VarInt(1), 0, 0]);
        In("block changes", 47, "block_change_multi", [.. I32(0), .. I32(0)]);
        In("block changes", 754, "section_blocks_update", [.. I64(0), 0]);
        In("block changes", 778, "section_blocks_update", I64(0));
        In("exploded blocks", 47, "explode", [.. F32(0), .. F32(0), .. F32(0), .. F32(1)], I32);
        In("light arrays", 763, "light_update", [0, 0, 0, 0, 0, 0]);
        In("light arrays", 778, "light_update", [0, 0, 0, 0, 0, 0]);
        In("light mask", 763, "light_update", [0, 0]);
        Out("signed arguments", 759, "chat_command", [.. Str("say"), .. I64(0), .. I64(0)]);
        Out("signed arguments", 761, "chat_command", [.. Str("say"), .. I64(0), .. I64(0)]);
        Out("signed arguments", 778, "chat_command_signed", [.. Str("say"), .. I64(0), .. I64(0)]);
        Out("last seen messages", 760, "chat_command", [.. Str("say"), .. I64(0), .. I64(0), .. VarInt(0), 0]);
        return sites;
    }

    private static int ComponentId(int protocol, string component)
    {
        ItemComponentTable table = protocol switch
        {
            766 => ItemPacketCodecShared.Table766,
            767 => ItemPacketCodecShared.Table767,
            _ => ItemPacketCodecShared.Table778,
        };
        Assert.True(table.TryGetWireId(Identifier.Minecraft(component), out int id));
        return id;
    }

    private sealed record CountSite(int Protocol, PacketFlow Flow, string Packet, byte[] Prefix, Func<int, byte[]> Write, bool NegativeIsEmpty);
}
