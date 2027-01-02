using System.Collections.Concurrent;
using System.Globalization;
using Umpk.Client;
using Umpk.Client.Actions;
using Umpk.Client.State;
using Umpk.Data.Java;
using Umpk.Game.Inventory;
using Umpk.Game.Items;
using Umpk.Game.Registries;
using Umpk.Geometry;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Codecs;
using Umpk.TestKit;
using Xunit;
using Xunit.Abstractions;

namespace Umpk.IntegrationTests;

/// <summary>Against real vanilla servers: the slots that the client predicts for a click are the slots that the server computes.</summary>
/// <remarks>
/// <para>From 1.17.1 the server answers each slot or cursor that differs from the prediction with a packet of its own, so a correct prediction gets no such packet. Through 1.16.5 the server only compares the clicked stack and then hides its changes, so each scene ends with a click that the server must reject. The rejection brings the whole window, and it must equal what the client predicted.</para>
/// <para>A scene is a block to open (or the player's own window), the items to hold, and the clicks. The items are <c>m0</c> to <c>m26</c> for the main inventory and <c>h0</c> to <c>h8</c> for the hotbar. Each click is a letter and a window slot, see <see cref="Session.RunAsync"/>. A trailing <c>?</c> marks a click that depends on data the server never sends, <c>=</c> one that changes nothing, <c>+</c> one after which the server fills the result slot, and <c>*</c> one that changes slots and makes the server send the whole window.</para>
/// </remarks>
[Collection(LiveServerCollection.Name)]
public sealed class InventoryClickLiveTests(ITestOutputHelper output)
{
    private const string Username = "UmpkClickTest";
    private const int FirstPort = 25_760;
    private const int PlayerSlots = 36;
    private const int LastTransactionProtocol = 754;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    public static TheoryData<string, int, int> Versions => new()
    {
        { "1.8", 47, 0 },
        { "1.12.2", 340, 1 },
        { "1.16.5", 754, 2 },
        { "1.20.4", 765, 3 },
        { "1.21.11", 774, 4 },
        { "26.2", 776, 5 },
        { "26.3", 777, 6 },
        { "26.4", 778, 7 },
        { "26.4.1", 779, 8 },
    };

    [NightlyTheory]
    [MemberData(nameof(Versions))]
    public async Task ServerComputesThePredictedSlots(string versionName, int protocol, int leg)
    {
        using var ct = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        await using Session session = await Session.StartAsync(versionName, protocol, FirstPort + (leg * 2), ct.Token);

        var problems = new List<string>();
        Scene[] scenes = [.. Scenes(protocol)];
        foreach (Scene scene in scenes)
            problems.AddRange((await session.RunAsync(scene)).Select(problem => $"{scene.Name}: {problem}"));

        output.WriteLine($"[{versionName}/{protocol}] {scenes.Length} scenes, {scenes.Sum(scene => scene.Clicks.Split(' ').Length)} clicks, {problems.Count} problems");
        Assert.True(problems.Count == 0, string.Join('\n', problems));
    }

    private static IEnumerable<Scene> Scenes(int protocol)
    {
        bool legacyIds = protocol < 393;
        string log = legacyIds ? "log" : "oak_log";
        string pumpkin = legacyIds ? "pumpkin" : "carved_pumpkin";
        string lapis = legacyIds ? "dye/4" : "lapis_lazuli";
        // Through 1.16.5 an accepted click hides the new result slot, so these scenes ask for the window first.
        string reveal = protocol <= LastTransactionProtocol ? " !" : "";

        yield return new("equip", null, $"m0:iron_helmet m1:diamond_boots m2:{(protocol >= 107 ? "shield" : "bow")} m3:{pumpkin}*5", "q9 q10 q11 q12 q5");
        yield return new("worn pumpkin", null, $"m0:{pumpkin}*5", protocol >= 107 ? "q9 q5 l36 l5 l20" : "q9 l36 l5 l20");
        yield return new("sort", null, "m0:stone*10 m5:stone*60 h4:stone*60", "q9 q40 q36");
        yield return new("unstackable", null, "m0:iron_sword h0:iron_sword m1:snowball*10 h1:snowball*12", "q9 q10");
        yield return new("number keys", null, "m0:stone*5 h2:dirt*3 m4:bread", $"s9,2 s13,0 s5,2= s9,40{(protocol >= 735 ? "" : "=")}");
        yield return new("cursor", null, "m0:stone*10 m1:stone*7 m2:dirt*3", "l9 r10 l11 l5= l12 l10 a9 l9 r9 l10");
        if (protocol >= 766)
            yield return new("cleared cursor", null, "m0:stone*10 m1:dirt*3", "l9 c q10 l36 c");
        yield return new("drag", null, "m0:stone*10", "l9 dl10,11,12 l9 l10 dr13,14 l15 l9 dl16");
        yield return new("player grid", null, $"m0:{log}*3 m1:{log}*2", protocol < 335 ? "l9 l1* q0* l10 l1* l0* l20 q1*" : "l9 l1+ q0 l10 l1+ l0 l20 q1");

        yield return new("chest", "chest", "m0:stone*10 h1:stone*60 m3:iron_sword", "q27 q55 q30 q0 q1", Slots: 27);
        yield return new("chest number keys", "chest", "m0:stone*10 h1:dirt*3", "q27 s0,1 s0,0", Slots: 27);
        yield return new("dispenser", "dispenser", "m0:stone*10", "q9 q0", Slots: 9);
        yield return new("hopper", "hopper", "m0:stone*10", "q5 q0", Slots: 5);
        yield return new("crafting table", "crafting_table", $"m0:{log}*3 h3:dirt*2", protocol >= 573 ? $"q10+{reveal} q0 q40 q1" : "q10 q40", Slots: 10, Result: 0);
        yield return new("furnace", "furnace", "m0:iron_ore*5 m1:dirt*3", protocol >= 768 ? "q3 q4? q0" : "q3? q4? q0", Slots: 3);
        if (protocol == 47)
            yield return new("brewing stand", "brewing_stand", "m0:glass_bottle*5 m1:nether_wart*4", "q4 q5?", Slots: 4);
        else
            yield return new("brewing stand", "brewing_stand", "m0:glass_bottle*5 m1:nether_wart*4 m2:dirt*3", legacyIds ? "q5 q6? q7?" : "q5 q6 q7 q3", Slots: 5);
        yield return new("enchanting table", "enchanting_table", $"m0:book*5 m1:{lapis}*3", "q2 q3 q0 q1", Slots: 2);
        yield return new("anvil", "anvil", "m0:iron_sword m1:dirt*3 m2:stone", "q3 q4 q5= q0", Slots: 3, Result: 2);
        yield return new("beacon", "beacon", "m0:emerald m1:emerald*2 m2:dirt", "q1 q2 q3 q0", Slots: 1);
        if (protocol >= 315)
            yield return new("shulker box", "white_shulker_box", "m0:stone*5 m1:red_shulker_box", "q27 q28= q0", Slots: 27);
        if (protocol >= 766)
            yield return new("crafter", "crafter", "m0:stone*5", "q9 q0", Slots: 9, Result: 45, Extra: 1);
        if (protocol >= 477)
        {
            yield return new("grindstone", "grindstone", "m0:iron_sword m1:iron_sword m2:dirt*3", $"q3 q5= q4+{reveal} q5 q2", Slots: 3, Result: 2);
            yield return new("stonecutter", "stonecutter", "m0:stone*5", protocol >= 777 ? "q2 b0+ q1" : "q2? b0+ q1", Slots: 2, Result: 1);
            yield return new("loom", "loom", "m0:white_banner*2 m1:red_dye*3 m2:dirt*2", "q4 q5 q6 q0", Slots: 4, Result: 3);
            yield return new("cartography table", "cartography_table", "m0:paper*3 m1:dirt*2", "q3 q4 q1", Slots: 3, Result: 2);
        }
        if (protocol >= 768)
            yield return new("smithing table", "smithing_table", "m0:netherite_upgrade_smithing_template m1:diamond_sword m2:netherite_ingot*2 m3:dirt*2", "q4 q5 q6+ q7 q3", Slots: 4, Result: 3);
        else if (protocol >= 735)
            yield return new("smithing table", "smithing_table", "m0:dirt*2", protocol >= 762 ? "q4?" : "q3?", Slots: protocol >= 762 ? 4 : 3, Result: protocol >= 762 ? 3 : 2);

        // Last, because the player can pick the thrown items up again.
        yield return new("throw", null, "m0:stone*5", "t9 T9");
    }

    /// <summary>One window and the clicks in it.</summary>
    /// <param name="Name">The name for the report.</param>
    /// <param name="Block">The block to open, or null for the player's own window.</param>
    /// <param name="Items">The items to hold.</param>
    /// <param name="Clicks">The clicks, in order.</param>
    /// <param name="Slots">The window slots in front of the player's slots.</param>
    /// <param name="Result">The slot that the server fills from the others, or -1.</param>
    /// <param name="Extra">The window slots behind the player's slots.</param>
    private sealed record Scene(string Name, string? Block, string Items, string Clicks, int Slots = 9, int Result = -1, int Extra = 0)
    {
        public int ResultSlot => Block is null ? 0 : Result;
    }

    private sealed class Session(LocalServer server, UmpkClient client, int protocol, IReadOnlyDictionary<int, string> packets, CancellationToken ct) : IAsyncDisposable
    {
        private readonly ConcurrentQueue<string> _answers = new();
        private IDisposable? _tap;
        private BlockPos _block;
        private int _statistics;
        private int _contents;

        private bool UsesTransactions => protocol <= LastTransactionProtocol;

        public static async Task<Session> StartAsync(string versionName, int protocol, int port, CancellationToken ct)
        {
            string source = IntegrationConfig.ServerDir(versionName);
            Assert.True(Directory.Exists(source), $"Server directory for {versionName} not provisioned ({source}). Set UMPK_SERVER_ROOT.");
            Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
            bool named = protocol >= 477;
            var properties = new Dictionary<string, string> { ["level-type"] = protocol >= 759 ? "minecraft:flat" : "flat", ["gamemode"] = named ? "survival" : "0", ["difficulty"] = named ? "peaceful" : "0", ["view-distance"] = "3" };
            LocalServer server = await LocalServer.StartAsync(source, JavaRuntimes.ForProtocol(protocol), TimeSpan.FromSeconds(180), ct, port, port + 1, properties: properties);
            UmpkClient client = new UmpkClientBuilder()
                .UseVersion(version!)
                .UseProfile(new GameProfile(Guid.NewGuid(), Username))
                .UseStaticRegistries(JavaGameData.Registries(protocol))
                .ConfigureFeatures(f => { f.Physics = false; f.Pathfinding = false; })
                .ConfigureOptions(o => o.AutoSendPosition = false)
                .Build();
            var packets = version!.Protocol.GetRegistry(ProtocolPhase.Play, PacketFlow.Clientbound).Packets.ToDictionary(packet => packet.WireId, packet => packet.Type.Id.Path);
            var session = new Session(server, client, protocol, packets, ct);
            try
            {
                session._tap = client.ObservePackets(session.Observe);
                await client.ConnectAsync(new ServerEndpoint("127.0.0.1", (ushort)port), ct);
                await session.WaitAsync(() => client.State.Self.IsLoaded, "the spawn");
                Vec3d position = await client.InvokeAsync(static c => c.State.Self.Position, ct);
                session._block = new BlockPos((int)Math.Floor(position.X) + 1, (int)Math.Floor(position.Y), (int)Math.Floor(position.Z));
                await server.SendConsoleAsync($"setblock {session._block.X} {session._block.Y + 1} {session._block.Z} minecraft:air", ct);
                return session;
            }
            catch
            {
                await session.DisposeAsync();
                throw;
            }
        }

        /// <summary>Runs the clicks: <c>q</c> quick-move, <c>l</c> and <c>r</c> left and right click, <c>a</c> double click, <c>s</c> number key (slot, key), <c>dl</c> and <c>dr</c> drag, <c>t</c> and <c>T</c> throw one or all, <c>b</c> window button, <c>c</c> a command that empties the cursor, and <c>!</c> the rejected click.</summary>
        /// <returns>One line per click that the server computed differently.</returns>
        public async Task<IReadOnlyList<string>> RunAsync(Scene scene)
        {
            var problems = new List<string>();
            await OpenAsync(scene);
            foreach (string click in scene.Clicks.Split(' '))
            {
                _answers.Clear();
                if (click == "!")
                {
                    problems.AddRange(await ResyncAsync(scene));
                    continue;
                }

                if (click == "c")
                {
                    await server.SendConsoleAsync($"item replace entity {Username} player.cursor with minecraft:air", ct);
                    await WaitAsync(() => client.State.Inventory.Cursor.IsEmpty, "the empty cursor");
                    continue;
                }

                char mark = click[^1];
                string body = mark is '?' or '=' or '+' or '*' ? click[..^1] : click;
                if (body[0] == 'b')
                    await client.Actions.Inventory.ClickContainerButtonAsync(Number(body[1..]), ct: ct);
                else
                {
                    List<ClickResult> results = [];
                    foreach (ClickAction action in Parse(body))
                        results.Add(await client.Actions.Inventory.ClickAsync(action, ct));
                    bool incomplete = results.Any(result => result.TouchedServerAuthoritativeSlot);
                    bool changed = results.Any(result => result.ChangedSlots.Count > 0);
                    if (incomplete != (mark is '?' or '*'))
                        problems.Add($"{click}: the prediction is {(incomplete ? "incomplete" : "complete")}");
                    if (changed == (mark is '?' or '='))
                        problems.Add($"{click}: the prediction changes {(changed ? "a slot" : "no slot")}");
                }

                await SettleAsync();
                // Through 1.16.5 many menus send their slots in the middle of an accepted click, so only the rejection is a correction.
                string[] corrections = [.. _answers.Where(answer => UsesTransactions ? answer == "rejection" : answer != $"slot {scene.ResultSlot}")];
                if (mark is not ('?' or '*') && corrections.Length > 0)
                    problems.Add($"{click}: {string.Join(", ", corrections)} against {Describe()}");
                if (mark == '+' && !UsesTransactions)
                    await WaitAsync(() => !client.State.Inventory.GetSlot(scene.ResultSlot).IsEmpty, $"the result of {scene.Name}");
            }

            if (!client.State.Inventory.Cursor.IsEmpty)
                problems.Add($"the scene ends with {client.State.Inventory.Cursor} on the cursor");
            else if (UsesTransactions)
                problems.AddRange(await ResyncAsync(scene));
            return problems;
        }

        public async ValueTask DisposeAsync()
        {
            _tap?.Dispose();
            await client.DisposeAsync();
            await server.DisposeAsync();
        }

        private static int Number(string text) => int.Parse(text, CultureInfo.InvariantCulture);

        private static IEnumerable<ClickAction> Parse(string click)
        {
            if (click[0] == 'd')
            {
                MouseButton button = click[1] == 'l' ? MouseButton.Left : MouseButton.Right;
                int[] slots = [.. click[2..].Split(',').Select(Number)];
                return [new ClickAction.Drag(DragStage.Start, button), .. slots.Select(slot => new ClickAction.Drag(DragStage.Add, button, slot)), new ClickAction.Drag(DragStage.End, button, Slots: slots)];
            }

            int[] numbers = [.. click[1..].Split(',').Select(Number)];
            return
            [
                click[0] switch
                {
                    'q' => new ClickAction.QuickMove(numbers[0], MouseButton.Left),
                    'l' => new ClickAction.Pickup(numbers[0], MouseButton.Left),
                    'r' => new ClickAction.Pickup(numbers[0], MouseButton.Right),
                    'a' => new ClickAction.PickupAll(numbers[0]),
                    's' => new ClickAction.Swap(numbers[0], numbers[1]),
                    't' => new ClickAction.Throw(numbers[0], false),
                    'T' => new ClickAction.Throw(numbers[0], true),
                    _ => throw new ArgumentOutOfRangeException(nameof(click), click, "Unknown click."),
                },
            ];
        }

        private async Task OpenAsync(Scene scene)
        {
            await client.Actions.Inventory.CloseAsync(ct);
            await SettleAsync();
            await server.SendConsoleAsync($"clear {Username}", ct);
            await WaitAsync(() => !client.State.Inventory.HasOpenContainer && client.State.Inventory.PlayerSlots.Skip(5).All(static stack => stack.IsEmpty), $"the empty inventory before {scene.Name}");
            // The items come first: a window that opens before them gets them a second time on the next server tick, after the first click.
            var held = new List<int>();
            foreach (string item in scene.Items.Split(' '))
            {
                string[] parts = item.Split(':', '*');
                int index = Number(parts[0][1..]);
                bool hotbar = parts[0][0] == 'h';
                held.Add(index + (hotbar ? 36 : 9));
                string slot = (protocol < 393 ? "slot." : "") + (hotbar ? "hotbar." : "inventory.") + index.ToString(CultureInfo.InvariantCulture);
                string[] name = parts[1].Split('/');
                string stack = $"minecraft:{name[0]} {(parts.Length > 2 ? parts[2] : "1")}{(name.Length > 1 ? " " + name[1] : "")}";
                await server.SendConsoleAsync(protocol >= 755 ? $"item replace entity {Username} {slot} with {stack}" : $"replaceitem entity {Username} {slot} {stack}", ct);
            }
            await WaitAsync(() => held.All(slot => !client.State.Inventory.PlayerSlots[slot].IsEmpty), $"the items of {scene.Name}");
            await SettleAsync();

            if (scene.Block is { } block)
            {
                string at = $"{_block.X} {_block.Y} {_block.Z}";
                // The client has to see the old block go, or it would open that one just before it disappears.
                await server.SendConsoleAsync($"setblock {at} minecraft:air", ct);
                await WaitAsync(() => client.State.World.GetBlock(_block).Block.Id.Path == "air", "the cleared block");
                await server.SendConsoleAsync($"setblock {at} minecraft:{block}", ct);
                await WaitAsync(() => client.State.World.GetBlock(_block).Block.Id.Path == block, block);
                await client.Actions.Interaction.PlaceBlockAsync(_block, Direction.Up, new Vec3d(0.5, 0.875, 0.5), ct: ct);
                await WaitAsync(() => client.State.Inventory.HasOpenContainer && client.State.Inventory.ActiveSlotCount == scene.Slots + PlayerSlots + scene.Extra, $"the window of {block}");
            }
            await SettleAsync();
        }

        // A survival server ignores the creative packet, but the client believes it, so the click on that empty slot carries a stack that the server does not return.
        private async Task<IReadOnlyList<string>> ResyncAsync(Scene scene)
        {
            InventoryState inventory = client.State.Inventory;
            int first = inventory.HasOpenContainer ? scene.Slots : 9;
            int free = Enumerable.Range(0, PlayerSlots).Last(index => inventory.GetSlot(first + index).IsEmpty);
            ItemStack[] predicted = Snapshot();
            Assert.True(JavaGameData.Registries(protocol).Items.TryGet(Identifier.Minecraft("stick"), out RegistryEntry<ItemDefinition> stick));
            await client.Actions.Inventory.CreativeSetSlotAsync(9 + free, new ItemStack(stick, 1), ct);
            int contents = Volatile.Read(ref _contents);
            _answers.Clear();
            await client.Actions.Inventory.ClickAsync(new ClickAction.Pickup(first + free, MouseButton.Left), ct);
            await WaitAsync(() => Volatile.Read(ref _contents) > contents, $"the rejection in {scene.Name}");
            await SettleAsync();

            ItemStack[] actual = Snapshot();
            return [.. Enumerable.Range(0, actual.Length).Where(slot => slot != scene.ResultSlot && !actual[slot].Equals(predicted[slot])).Select(slot => $"slot {slot} holds {actual[slot]} instead of {predicted[slot]}")];
        }

        private ItemStack[] Snapshot() => [.. Enumerable.Range(0, client.State.Inventory.ActiveSlotCount).Select(client.State.Inventory.GetSlot)];

        private string Describe() => string.Join(" ", Snapshot().Select(static (stack, slot) => (stack, slot)).Where(static entry => !entry.stack.IsEmpty).Select(static entry => $"{entry.slot}:{entry.stack}"));

        private void Observe(in PacketFrame frame)
        {
            if (!frame.IsClientbound || frame.Phase != ProtocolPhase.Play || !packets.TryGetValue(frame.WireId, out string? name))
                return;

            switch (name)
            {
                case "award_stats" or "statistics":
                    Interlocked.Increment(ref _statistics);
                    break;
                case "container_set_content":
                    Interlocked.Increment(ref _contents);
                    _answers.Enqueue("whole window");
                    break;
                case "transaction" or "container_ack" when frame.Payload[^1] == 0:
                    _answers.Enqueue("rejection");
                    break;
                case "set_cursor_item" or "set_player_inventory":
                    _answers.Enqueue(name);
                    break;
                case "container_set_slot" or "set_slot":
                    var reader = new PacketReader(frame.Payload);
                    if (protocol >= 768)
                        reader.ReadVarInt();
                    else
                        reader.ReadByte();
                    if (protocol >= 756)
                        reader.ReadVarInt();
                    _answers.Enqueue($"slot {reader.ReadShort()}");
                    break;
            }
        }

        /// <summary>Waits until the server has answered everything sent so far and the client has applied the answer.</summary>
        private async Task SettleAsync()
        {
            int before = Volatile.Read(ref _statistics);
            await client.Actions.Session.RequestStatisticsAsync(ct);
            await WaitAsync(() => Volatile.Read(ref _statistics) > before, "the statistics");
            // The tap runs before the session loop applies the packets in front of the statistics.
            await client.InvokeAsync(static _ => true, ct);
        }

        private async Task WaitAsync(Func<bool> condition, string what)
        {
            DateTime deadline = DateTime.UtcNow + Patience;
            while (!await client.InvokeAsync(_ => condition(), ct))
            {
                Assert.True(DateTime.UtcNow < deadline, $"Timed out waiting for {what} ({client.Status}). The window holds {Describe()}.\n{server.LogText[^Math.Min(1_500, server.LogText.Length)..]}");
                await Task.Delay(5, ct);
            }
        }
    }
}
