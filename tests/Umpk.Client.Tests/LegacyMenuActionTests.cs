using System.Buffers;
using Microsoft.Extensions.Logging.Abstractions;
using Umpk.Client.Actions;
using Umpk.Client.Events;
using Umpk.Client.Internal;
using Umpk.Client.State;
using Umpk.Client.Tests.Support;
using Umpk.Data.Java;
using Umpk.Game.Inventory;
using Umpk.Game.Items;
using Umpk.Game.Items.Components;
using Umpk.Hosting;
using Umpk.Nbt;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Umpk.TestKit.Server;
using Umpk.Text;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>Books and villager trades on the versions whose form is an item stack or a plugin channel. The expected bytes come from the official servers' own stack and offer classes.</summary>
public sealed class LegacyMenuActionTests
{
    private const int OffHand = 40;
    private static readonly string[] Pages = ["first page", "a \"quoted\" <b> & 'c' = \\ é€\nnext"];

    private const string EditBody = "01820100000A000009000570616765730800000002000A66697273742070616765002361202271756F74656422203C623E202620276327203D205C20C3A9E282AC0A6E65787400";
    private const string SignBody = "01820100000A000009000570616765730800000002000A66697273742070616765002361202271756F74656422203C623E202620276327203D205C20C3A9E282AC0A6E657874080006617574686F72000553746576650800057469746C6500084D79205469746C6500";
    private const string SignBody47 = "01830100000A000009000570616765730800000002000C22666972737420706167652200472261205C2271756F7465645C22205C7530303363625C7530303365205C7530303236205C7530303237635C7530303237205C7530303364205C5C20C3A9E282AC5C6E6E65787422080006617574686F72000553746576650800057469746C6500084D79205469746C6500";

    private const string LegacyOffers = "00000005020184030000000104020000000000000000010000000701540100000001930100000A000009001253746F726564456E6368616E746D656E74730A000000010200036C766C00030200026964002200000101840C000000010000000C0000000C";
    private const string ShortIdOffers = "000000050202B1030001D7020000000000000100000007022D010002C5010A000009001253746F726564456E6368616E746D656E74730A000000010200036C766C00030200026964002200000102B10C00010000000C0000000C";
    private const string PresentIdOffers = "000000050201B605030001DC0302000000000000010000000701B204010001CA05010A000009001253746F726564456E6368616E746D656E74730A000000010200036C766C00030200026964002200000101B6050C00010000000C0000000C";

    [Theory]
    [InlineData(47, null, "MC|BEdit", EditBody)]
    [InlineData(107, null, "MC|BEdit", EditBody)]
    [InlineData(340, null, "MC|BEdit", EditBody)]
    [InlineData(47, "My Title", "MC|BSign", SignBody47)]
    [InlineData(107, "My Title", "MC|BSign", SignBody)]
    [InlineData(340, "My Title", "MC|BSign", SignBody)]
    public async Task EditBook_BeforeTheFlattening_SendsTheBookOnItsPluginChannel(int protocol, string? title, string channel, string body)
    {
        Harness harness = WithBook(protocol, slot: 2, held: 2);

        await harness.Actions.EditBookAsync(2, Pages, title);

        Assert.Empty(harness.Sink.Packets);
        AssertChannel(harness, channel, body);
    }

    [Theory]
    [InlineData(393, 2, null)]
    [InlineData(401, 2, 0)]
    [InlineData(401, OffHand, 1)]
    [InlineData(404, 2, 0)]
    [InlineData(753, 2, 0)]
    [InlineData(753, OffHand, 1)]
    [InlineData(754, 2, 2)]
    [InlineData(754, 7, 7)]
    [InlineData(754, OffHand, OffHand)]
    public async Task EditBook_UpTo1_16_5_SendsTheBookStack(int protocol, int slot, int? handOrSlot)
    {
        Harness harness = WithBook(protocol, slot, held: 2);

        await harness.Actions.EditBookAsync(slot, Pages);
        await harness.Actions.EditBookAsync(slot, Pages, " My Title ");

        var edit = Assert.IsType<ServerboundLegacyEditBookPacket>(harness.Sink.Packets[0]);
        var sign = Assert.IsType<ServerboundLegacyEditBookPacket>(harness.Sink.Packets[1]);
        Assert.Equal((false, handOrSlot), (edit.Signing, edit.HandOrSlot));
        Assert.Equal((true, handOrSlot), (sign.Signing, sign.HandOrSlot));
        Assert.Equal("writable_book", edit.Book.Item.Id.Path);
        Assert.Equal("writable_book", sign.Book.Item.Id.Path);
        NbtCompound edited = Tag(edit.Book), signed = Tag(sign.Book);
        Assert.Equal(Pages, edited.GetList("pages")!.Cast<NbtString>().Select(page => page.Value));
        Assert.False(edited.ContainsKey("title"));
        Assert.Equal(Pages, signed.GetList("pages")!.Cast<NbtString>().Select(page => page.Value));
        Assert.Equal("Steve", signed.GetString("author"));
        Assert.Equal("My Title", signed.GetString("title"));
    }

    [Theory]
    [InlineData(340)]
    [InlineData(753)]
    [InlineData(754)]
    public async Task EditBook_DropsEmptyPagesAtTheEnd_ButKeepsOne(int protocol)
    {
        Harness harness = WithBook(protocol, slot: 0, held: 0);

        await harness.Actions.EditBookAsync(0, ["", "text", "", ""]);
        await harness.Actions.EditBookAsync(0, ["", ""]);

        Assert.Equal(["", "text"], SentPages(harness, 0));
        Assert.Equal([""], SentPages(harness, 1));
    }

    [Theory]
    [InlineData(47, 3)]
    [InlineData(340, OffHand)]
    [InlineData(393, OffHand)]
    [InlineData(753, 3)]
    public async Task EditBook_WhereTheWireNamesAHand_RefusesABookInAnotherSlot(int protocol, int slot)
    {
        Harness harness = WithBook(protocol, slot, held: 0);

        await Assert.ThrowsAsync<InvalidOperationException>(() => harness.Actions.EditBookAsync(slot, Pages));

        Assert.Empty(harness.Sink.Packets);
        Assert.Empty(harness.Sink.Frames);
    }

    [Theory]
    [InlineData(47)]
    [InlineData(340)]
    [InlineData(754)]
    public async Task EditBook_UpTo1_16_5_NeedsAWritableBookInTheSlot(int protocol)
    {
        var harness = new Harness(protocol);

        await Assert.ThrowsAsync<InvalidOperationException>(() => harness.Actions.EditBookAsync(0, Pages));

        Assert.Empty(harness.Sink.Packets);
        Assert.Empty(harness.Sink.Frames);
    }

    [Theory]
    [InlineData(47)]
    [InlineData(107)]
    [InlineData(340)]
    public async Task SelectTrade_BeforeTheFlattening_SendsTheIndexOnItsPluginChannel(int protocol)
    {
        var harness = new Harness(protocol);

        await harness.Actions.SelectTradeAsync(1);

        Assert.Empty(harness.Sink.Packets);
        AssertChannel(harness, "MC|TrSel", "00000001");
    }

    [Theory]
    [InlineData(393)]
    [InlineData(776)]
    public async Task SelectTrade_FromTheFlattening_SendsThePacket(int protocol)
    {
        var harness = new Harness(protocol);

        await harness.Actions.SelectTradeAsync(1);

        Assert.Equal(new ServerboundSelectTradePacket(1), Assert.Single(harness.Sink.Packets));
        Assert.Empty(harness.Sink.Frames);
    }

    [Theory]
    [InlineData(47, "MC|TrList", LegacyOffers)]
    [InlineData(340, "MC|TrList", LegacyOffers)]
    [InlineData(393, "minecraft:trader_list", ShortIdOffers)]
    [InlineData(404, "minecraft:trader_list", PresentIdOffers)]
    public async Task OffersOnThePluginChannel_ReachTheOpenMerchantWindow(int protocol, string channel, string body)
    {
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using FakeJavaServer server = FakeJavaServer.Create();
        await using UmpkClient client = ScriptedServer.BuildClient(server, version: version);
        int received = 0;
        using IDisposable subscription = client.Events.Subscribe<TradeOffersReceived>(offers => received += offers.WindowId);
        Task connect = client.ConnectAsync(new ServerEndpoint("test", 25565), timeout.Token);
        await ScriptedServer.DriveToPlayAsync(server, version!, timeout.Token);
        await connect;
        int payloadId = new WireIndex(version!).ClientboundPlay(Identifier.Minecraft("custom_payload"));

        await client.InvokeAsync(c => c.State.Inventory.OpenWindowId = 4, timeout.Token);
        await server.SendFrameAsync(payloadId, Payload(channel, body), timeout.Token);
        await server.SendFrameAsync(payloadId, Payload(channel, body[..60]), timeout.Token);
        await Settle(client, server, version!, 1, timeout.Token);
        Assert.Null(await client.InvokeAsync(c => c.State.Inventory.Trades, timeout.Token));

        await client.InvokeAsync(c => c.State.Inventory.OpenWindowId = 5, timeout.Token);
        await server.SendFrameAsync(payloadId, Payload(channel, body), timeout.Token);
        await Settle(client, server, version!, 2, timeout.Token);

        MerchantOffers trades = Assert.IsType<MerchantOffers>(await client.InvokeAsync(c => c.State.Inventory.Trades, timeout.Token));
        Assert.Equal(5, received);
        Assert.Equal(2, trades.Offers.Count);
        MerchantOffer open = trades.Offers[0], closed = trades.Offers[1];
        Assert.Equal(("emerald", 3, "apple", 2), (open.BaseFirstCost.Item.Id.Path, open.BaseFirstCost.Count, open.Result.Item.Id.Path, open.Result.Count));
        Assert.Null(open.SecondCost);
        Assert.Equal((1, 7, false), (open.Uses, open.MaxUses, open.IsSoldOut));
        Assert.Equal(("book", "emerald", 12, "enchanted_book"), (closed.BaseFirstCost.Item.Id.Path, closed.SecondCost!.Item.Id.Path, closed.SecondCost.Count, closed.Result.Item.Id.Path));
        Assert.Equal((12, 12, true), (closed.Uses, closed.MaxUses, closed.IsSoldOut));
        Assert.Single(Tag(closed.Result).GetList("StoredEnchantments")!);
    }

    [Theory]
    [InlineData(47, "MC|TrList", LegacyOffers)]
    [InlineData(404, "minecraft:trader_list", PresentIdOffers)]
    public async Task OffersWithoutTheInventoryFeature_LeaveTheSessionOpen(int protocol, string channel, string body)
    {
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using FakeJavaServer server = FakeJavaServer.Create();
        await using UmpkClient client = ScriptedServer.BuildClient(server, version: version, features: static features => features.Inventory = false);
        Task connect = client.ConnectAsync(new ServerEndpoint("test", 25565), timeout.Token);
        await ScriptedServer.DriveToPlayAsync(server, version!, timeout.Token);
        await connect;

        await server.SendFrameAsync(new WireIndex(version!).ClientboundPlay(Identifier.Minecraft("custom_payload")), Payload(channel, body), timeout.Token);
        await ScriptedServer.SendAsync(server, version!.Protocol, ProtocolPhase.Play, new ClientboundSetHealthPacket(7F, 20, 5F), timeout.Token);
        while (client.LastDisconnect is null && await client.InvokeAsync(static c => c.State.Self.Health, timeout.Token) != 7F)
            await Task.Delay(5, timeout.Token);

        Assert.Null(client.LastDisconnect);
    }

    /// <summary>Through 1.13.2 the server sends the contents of a merchant window before the packet that opens it, so neither this client nor a vanilla one can use them. The window still shows the player's slots, which the client already has.</summary>
    [Theory]
    [InlineData(47)]
    [InlineData(340)]
    [InlineData(404)]
    public async Task AMerchantWindow_ShowsThePlayersSlotsWithoutItsContents(int protocol)
    {
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
        var harness = new ApplierHarness(version!);
        harness.State.Registries = JavaGameData.Registries(protocol);
        InventoryState inventory = harness.State.Inventory;
        Assert.True(harness.State.Registries.Items.TryGet(Identifier.Minecraft("emerald"), out var emerald));
        inventory.SetSlot(InventoryState.PlayerWindowId, 36, new ItemStack(emerald, 5));
        ItemStack[] contents = [.. Enumerable.Repeat(ItemStack.Empty, 39)];
        contents[30] = new ItemStack(emerald, 5);

        await harness.ApplyAsync(new ClientboundContainerSetContentPacket(7, 0, contents, ItemStack.Empty));
        await harness.ApplyAsync(new ClientboundOpenScreenPacket(7, -1, Component.Text("Trader"), "minecraft:villager", 3, null));

        Assert.Equal(39, inventory.ContainerSlots!.Count);
        Assert.Equal(5, inventory.GetSlot(30).Count);
        var actions = new InventoryActions(harness.Recorder, new ClientSessionServices
        {
            Version = version!,
            Options = new ClientOptions(),
            Policies = new ClientPolicies(),
            State = harness.State,
            Wire = new WireIndex(version!),
            Logger = NullLogger.Instance,
            Scheduler = new ChannelSessionScheduler(),
        });
        await actions.ClickAsync(new ClickAction.Pickup(30, MouseButton.Left));
        ServerboundContainerClickPacket sent = Assert.IsType<ServerboundContainerClickPacket>(Assert.Single(harness.Recorder.Packets));
        Assert.Equal((30, 5), (sent.Slot, sent.LegacyClickedItem!.Count));
        Assert.Equal(5, inventory.Cursor.Count);
        Assert.True(inventory.PlayerSlots[36].IsEmpty);
    }

    /// <summary>A server up to 1.16.5 ignores the clicks between a rejection and its acknowledgement. An incomplete prediction asks for a rejection, so what follows has to wait for the answer.</summary>
    [Theory]
    [InlineData(47, false)]
    [InlineData(340, false)]
    [InlineData(754, false)]
    [InlineData(340, true)]
    [InlineData(754, true)]
    public async Task TheClickAfterAnIncompletePrediction_WaitsForTheWholeWindow(int protocol, bool button)
    {
        var window = new FurnaceWindow(protocol);
        await window.Actions.QuickMoveAsync(3);
        short action = Assert.IsType<ServerboundContainerClickPacket>(Assert.Single(window.Sent)).ActionNumber;

        Task next = button ? window.Actions.ClickContainerButtonAsync(0) : window.Actions.QuickMoveAsync(4);
        await window.Harness.ApplyAsync(new ClientboundContainerSetSlotPacket(-1, 0, -1, ItemStack.Empty));
        Assert.False(next.IsCompleted);
        await window.Harness.ApplyAsync(new ClientboundTransactionPacket(FurnaceWindow.Id, action, Accepted: false));
        await window.Harness.ApplyAsync(new ClientboundContainerSetContentPacket(FurnaceWindow.Id, 0, [.. Enumerable.Repeat(ItemStack.Empty, 39)], ItemStack.Empty));
        Assert.False(next.IsCompleted);
        await window.Harness.ApplyAsync(new ClientboundContainerSetSlotPacket(-1, 0, -1, ItemStack.Empty));
        await next.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(new ServerboundTransactionPacket(FurnaceWindow.Id, action, Accepted: true), window.Sent[1]);
        Assert.Equal(button ? typeof(ServerboundContainerButtonClickPacket) : typeof(ServerboundContainerClickPacket), window.Sent[2].GetType());
    }

    [Theory]
    [InlineData(47)]
    [InlineData(754)]
    public async Task TheWaitForARejectedClick_EndsWithItsWindow(int protocol)
    {
        var window = new FurnaceWindow(protocol);
        await window.Actions.QuickMoveAsync(3);
        Task next = window.Actions.QuickMoveAsync(36);
        Assert.False(next.IsCompleted);

        window.Harness.State.Inventory.CloseContainer();

        await next.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(2, window.Sent.Count);
    }

    [Fact]
    public async Task TheWaitForARejectedClick_IsBounded()
    {
        var window = new FurnaceWindow(754, TimeSpan.FromMilliseconds(50));
        await window.Actions.QuickMoveAsync(3);

        await window.Actions.QuickMoveAsync(4).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(2, window.Sent.Count);
    }

    [Fact]
    public async Task AVersionWithoutTransactions_DoesNotWait()
    {
        var window = new FurnaceWindow(755);
        await window.Actions.QuickMoveAsync(3);

        Task next = window.Actions.QuickMoveAsync(4);

        Assert.True(next.IsCompletedSuccessfully);
        Assert.Equal(2, window.Sent.Count);
    }

    /// <summary>Sends a window property behind the earlier frames and waits until the client applied it, so those frames are handled too.</summary>
    private static async Task Settle(UmpkClient client, FakeJavaServer server, JavaVersion version, short value, CancellationToken ct)
    {
        await ScriptedServer.SendAsync(server, version.Protocol, ProtocolPhase.Play, new ClientboundContainerSetDataPacket(5, 0, value), ct);
        while (await client.InvokeAsync(c => c.State.Inventory.Properties.GetValueOrDefault(0), ct) != value)
            await Task.Delay(5, ct);
    }

    private static byte[] Payload(string channel, string hex)
    {
        var body = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(body);
        writer.WriteString(channel);
        writer.WriteBytes(Convert.FromHexString(hex));
        return body.WrittenSpan.ToArray();
    }

    private static void AssertChannel(Harness harness, string channel, string hex)
    {
        (int wireId, byte[] payload) = Assert.Single(harness.Sink.Frames);
        Assert.Equal(harness.Services.Wire.ServerboundPlay(Identifier.Minecraft("custom_payload")), wireId);
        Assert.Equal(Convert.ToHexString(Payload(channel, hex)), Convert.ToHexString(payload));
    }

    private static NbtCompound Tag(ItemStack stack) =>
        stack.Components.TryGet(DataComponents.LegacyNbt, out LegacyNbtComponent? legacy) ? legacy.Nbt : throw new InvalidOperationException("The stack has no tag.");

    private static IEnumerable<string> SentPages(Harness harness, int index)
    {
        if (harness.Sink.Packets.Count != 0)
            return Tag(((ServerboundLegacyEditBookPacket)harness.Sink.Packets[index]).Book).GetList("pages")!.Cast<NbtString>().Select(page => page.Value);

        var reader = new PacketReader(harness.Sink.Frames[index].Payload);
        Assert.Equal("MC|BEdit", reader.ReadString());
        reader.ReadShort();
        reader.ReadByte();
        reader.ReadShort();
        return ((NbtCompound)reader.ReadNbt(NbtWireFormat.JavaNamedRoot)).GetList("pages")!.Cast<NbtString>().Select(page => page.Value);
    }

    private static Harness WithBook(int protocol, int slot, int held)
    {
        var harness = new Harness(protocol);
        Assert.True(harness.Services.State.Registries!.Items.TryGet(Identifier.Minecraft("writable_book"), out var book));
        harness.Services.State.Inventory.SetSlot(InventoryState.PlayerWindowId, slot == OffHand ? 45 : 36 + slot, new ItemStack(book, 1));
        harness.Services.State.Self.HeldSlot = held;
        return harness;
    }

    private sealed class Harness
    {
        private static readonly ChannelSessionScheduler Scheduler = new();

        public Harness(int protocol)
        {
            Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
            var state = new ClientState(new ClientFeatures().Normalized()) { Registries = JavaGameData.Registries(protocol) };
            state.Self.Username = "Steve";
            Services = new ClientSessionServices
            {
                Version = version!,
                Options = new ClientOptions(),
                Policies = new ClientPolicies(),
                State = state,
                Wire = new WireIndex(version!),
                Logger = NullLogger.Instance,
                Scheduler = Scheduler,
            };
            Actions = new InventoryActions(Sink, Services);
        }

        public RecordingSink Sink { get; } = new();

        public ClientSessionServices Services { get; }

        public InventoryActions Actions { get; }
    }

    /// <summary>An open furnace with iron ore and coal, whose quick moves the client cannot predict, driven through the real applier chain.</summary>
    private sealed class FurnaceWindow
    {
        public const int Id = 1;

        public FurnaceWindow(int protocol, TimeSpan? timeout = null)
        {
            Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
            Harness = new ApplierHarness(version!);
            Harness.State.Registries = JavaGameData.Registries(protocol);
            InventoryState inventory = Harness.State.Inventory;
            string? legacy = protocol < 477 ? "minecraft:furnace" : null;
            int menu = legacy is null && Harness.State.Registries.MenuTypes.TryGet(Identifier.Minecraft("furnace"), out var entry) ? entry.NetworkId : -1;
            inventory.OpenContainer(Id, 39, menu, null, legacy, MenuTypeResolver.Resolve(Harness.State.Registries, menu, legacy));
            inventory.SetSlot(Id, 3, Item("iron_ore"));
            inventory.SetSlot(Id, 4, Item("coal"));
            Actions = new InventoryActions(Harness.Recorder, new ClientSessionServices
            {
                Version = version!,
                Options = new ClientOptions { ActionTimeout = timeout ?? TimeSpan.FromSeconds(30) },
                Policies = new ClientPolicies(),
                State = Harness.State,
                Wire = new WireIndex(version!),
                Logger = NullLogger.Instance,
                Scheduler = new ChannelSessionScheduler(),
            });
        }

        public ApplierHarness Harness { get; }

        public InventoryActions Actions { get; }

        public List<object> Sent => Harness.Recorder.Packets;

        private ItemStack Item(string name)
        {
            Assert.True(Harness.State.Registries!.Items.TryGet(Identifier.Minecraft(name), out var entry));
            return new ItemStack(entry, 2);
        }
    }
}
