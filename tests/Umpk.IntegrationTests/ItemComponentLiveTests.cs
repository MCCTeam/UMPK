using System.Globalization;
using Umpk.Client;
using Umpk.Client.Actions;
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

/// <summary>Against real vanilla servers: the component hashes of a container click must be the ones the server computes for its own stack.</summary>
/// <remarks>
/// <para>The server compares the hashes of the changed slots and of the cursor with its stacks after it applied the click. It answers a difference with <c>container_set_slot</c> or <c>set_cursor_item</c>, and a stale state id with <c>container_set_content</c>. It stays silent when every hash matches. The server sends the requested statistics from the same thread, so their arrival marks the end of that answer.</para>
/// <para>Each leg has its own ports, so several test processes can run legs of this class at once.</para>
/// </remarks>
[Collection(LiveServerCollection.Name)]
public sealed class ItemComponentLiveTests(ITestOutputHelper output)
{
    private const string Username = "UmpkItemTest";
    private const int FirstPort = 25_760;
    private const int ChestSlots = 27;

    // Every item needs one chest slot to arrive in and one to move to.
    private const int BatchSize = ChestSlots / 2;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private static readonly HashSet<string> ResyncPackets = ["container_set_slot", "container_set_content", "set_cursor_item", "set_player_inventory"];

    public static TheoryData<string, int, int> Versions => new()
    {
        { "1.21.11", 774, 0 },
        { "26.2", 776, 1 },
        { "26.3", 777, 2 },
        { "26.4", 778, 3 },
        { "26.4.1", 779, 4 },
    };

    [NightlyTheory]
    [MemberData(nameof(Versions))]
    public async Task ServerAcceptsTheHashOfEveryComponent(string versionName, int protocol, int leg)
    {
        (string Component, string Value)[] items = [.. ComponentItems(protocol)];
        using var ct = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        await using Session session = await Session.StartAsync(versionName, protocol, FirstPort + (leg * 2), ct.Token);
        await session.OpenChestAsync();

        var problems = new List<string>();
        foreach ((string Component, string Value)[] batch in items.Chunk(BatchSize))
        {
            (string Name, string? Component)[] given = [.. batch.Select(item => ($"stick[{Argument(item.Component, item.Value)}]", (string?)item.Component))];
            problems.AddRange(await session.MoveAsync(given, batchClicks: false));
        }

        output.WriteLine($"[{versionName}/{protocol}] {items.Length} items with {items.Select(item => item.Component).Distinct().Count()} components, {problems.Count} problems");
        Assert.True(problems.Count == 0, string.Join('\n', problems));
    }

    [NightlyTheory]
    [MemberData(nameof(Versions))]
    public async Task ServerAcceptsEveryDefaultStackAndRejectsAWrongHash(string versionName, int protocol, int leg)
    {
        using var ct = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        await using Session session = await Session.StartAsync(versionName, protocol, FirstPort + 10 + (leg * 2), ct.Token);
        await session.AssertWrongHashIsRejectedAsync();
        await session.OpenChestAsync();

        string[] names = [.. JavaGameData.Registries(protocol).Items.Select(item => item.Id.Path).Where(name => name != "air")];
        var problems = new List<string>();
        foreach (string[] batch in names.Chunk(BatchSize))
            problems.AddRange(await session.MoveAsync([.. batch.Select(name => (name, (string?)null))], batchClicks: true));

        output.WriteLine($"[{versionName}/{protocol}] {names.Length} default stacks, {problems.Count} problems");
        Assert.True(problems.Count == 0, string.Join('\n', problems));
    }

    private static string Argument(string component, string value) =>
        component == "max_damage" ? $"max_stack_size=1,{component}={value}" : $"{component}={value}";

    private static IEnumerable<(string Component, string Value)> ComponentItems(int protocol)
    {
        string path = Path.Combine(FixturePaths.RepoRoot(), "tests", "Umpk.IntegrationTests", "Fixtures", "item-components.txt");
        foreach (string line in File.ReadLines(path))
        {
            if (line.Length == 0 || line.StartsWith('#'))
                continue;

            string[] fields = line.Split(' ', 4);
            if (protocol >= int.Parse(fields[0], CultureInfo.InvariantCulture) && protocol <= int.Parse(fields[1], CultureInfo.InvariantCulture))
                yield return (fields[2], fields[3]);
        }
    }

    /// <summary>One server and one client, with a chest next to the player.</summary>
    private sealed class Session(LocalServer server, UmpkClient client, IReadOnlyDictionary<int, string> packets, CancellationToken ct) : IAsyncDisposable
    {
        private readonly List<string> _resyncs = [];
        private IDisposable? _tap;
        private BlockPos _chest;
        private int _statistics;

        public static async Task<Session> StartAsync(string versionName, int protocol, int port, CancellationToken ct)
        {
            string source = IntegrationConfig.ServerDir(versionName);
            Assert.True(Directory.Exists(source), $"Server directory for {versionName} not provisioned ({source}). Set UMPK_SERVER_ROOT.");
            Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
            var properties = new Dictionary<string, string> { ["level-type"] = "minecraft:flat", ["gamemode"] = "survival", ["difficulty"] = "peaceful", ["view-distance"] = "3" };
            LocalServer server = await LocalServer.StartAsync(source, JavaRuntimes.ForProtocol(protocol), TimeSpan.FromSeconds(180), ct, port, port + 1, properties: properties);
            UmpkClient client = new UmpkClientBuilder()
                .UseVersion(version!)
                .UseProfile(new GameProfile(Guid.NewGuid(), Username))
                .UseStaticRegistries(JavaGameData.Registries(protocol))
                .ConfigureFeatures(f => { f.Physics = false; f.Pathfinding = false; })
                .ConfigureOptions(o => o.AutoSendPosition = false)
                .Build();
            var packets = version!.Protocol.GetRegistry(ProtocolPhase.Play, PacketFlow.Clientbound).Packets.ToDictionary(packet => packet.WireId, packet => packet.Type.Id.Path);
            var session = new Session(server, client, packets, ct);
            try
            {
                session._tap = client.ObservePackets(session.Observe);
                await client.ConnectAsync(new ServerEndpoint("127.0.0.1", (ushort)port), ct);
                await session.WaitAsync(() => client.State.Self.HasSpawned && client.State.Self.Position != default && client.State.IsLocalChunkLoaded, "the spawn");
                return session;
            }
            catch
            {
                await session.DisposeAsync();
                throw;
            }
        }

        public async Task OpenChestAsync()
        {
            Vec3d position = await client.InvokeAsync(static c => c.State.Self.Position, ct);
            _chest = new BlockPos((int)Math.Floor(position.X) + 1, (int)Math.Floor(position.Y), (int)Math.Floor(position.Z));
            await server.SendConsoleAsync($"setblock {Chest} minecraft:chest", ct);
            await server.SendConsoleAsync($"setblock {_chest.X} {_chest.Y + 1} {_chest.Z} minecraft:air", ct);
            await server.SendConsoleAsync($"clear {Username}", ct);
            await WaitAsync(() => client.State.World.GetBlock(_chest).Block.Id.Path == "chest", "the chest");
            await client.Actions.Interaction.PlaceBlockAsync(_chest, Direction.Up, new Vec3d(0.5, 0.875, 0.5), ct: ct);
            await WaitAsync(() => client.State.Inventory is { HasOpenContainer: true, ActiveSlotCount: ChestSlots + 36 }, "the chest menu");
        }

        /// <summary>Gives the items, carries each from the inventory into the chest and on to another chest slot, and removes them again.</summary>
        /// <returns>One line per item that the server refused to give, that the client did not receive, or whose hash the server answered with a resync.</returns>
        public async Task<IReadOnlyList<string>> MoveAsync(IReadOnlyList<(string Name, string? Component)> items, bool batchClicks)
        {
            var problems = new List<string>();
            List<(string Name, string? Component)> given = await GiveAsync(items, problems);
            await SettleAsync();
            var moved = new List<int>();
            for (int i = 0; i < given.Count; i++)
            {
                int slot = InventorySlot(i);
                if (client.State.Inventory.GetSlot(slot).IsEmpty)
                    problems.Add($"{given[i].Name}: the client did not receive the stack");
                else if (given[i].Component is { } component && !HasPatch(client.State.Inventory.GetSlot(slot), component))
                    problems.Add($"{given[i].Name}: the stack has no {component} in its patch");
                else
                    moved.Add(i);
            }

            foreach (int[] group in moved.Chunk(batchClicks ? BatchSize : 1))
            {
                TakeResyncs();
                foreach (int i in group)
                    foreach (int slot in (int[])[InventorySlot(i), i, i, i + BatchSize])
                        await client.Actions.Inventory.ClickAsync(new ClickAction.Pickup(slot, MouseButton.Left), ct);

                await SettleAsync();
                string[] resyncs = TakeResyncs();
                if (resyncs.Length > 0)
                    problems.Add($"{string.Join(", ", group.Select(i => given[i].Name))}: {string.Join(", ", resyncs)}");
            }

            await server.SendConsoleAsync($"data modify block {Chest} Items set value []", ct);
            await server.SendConsoleAsync($"clear {Username}", ct);
            await WaitAsync(() => Enumerable.Range(0, ChestSlots + 36).All(slot => client.State.Inventory.GetSlot(slot).IsEmpty), "the empty chest");
            await SettleAsync();
            return problems;
        }

        /// <summary>The control. In survival mode the server ignores a creative slot packet, but the client believes it, so the next click carries the hash of a value that the server does not have.</summary>
        public async Task AssertWrongHashIsRejectedAsync()
        {
            const int Storage = 9;
            const int Hotbar = 36;
            await server.SendConsoleAsync($"clear {Username}", ct);
            await server.SendConsoleAsync($"give {Username} minecraft:stick[damage=1] 2", ct);
            await server.SendConsoleAsync($"give {Username} minecraft:stick[damage=2] 2", ct);
            await WaitAsync(() => !client.State.Inventory.PlayerSlots[Hotbar + 1].IsEmpty, "the control items");
            await SettleAsync();

            TakeResyncs();
            await ClickAsync(new ClickAction.Pickup(Hotbar, MouseButton.Left));
            await ClickAsync(new ClickAction.Pickup(Storage, MouseButton.Left));
            Assert.Empty(TakeResyncs());

            // Half of the wrong stack goes to the cursor and half stays, so the slot and the cursor both carry the wrong hash.
            ItemStack wrong = client.State.Inventory.PlayerSlots[Storage];
            Assert.Equal(2, wrong.Count);
            await client.Actions.Inventory.CreativeSetSlotAsync(Hotbar + 1, wrong, ct);
            await ClickAsync(new ClickAction.Pickup(Hotbar + 1, MouseButton.Right));
            Assert.Equal([$"container_set_slot {Hotbar + 1}", "set_cursor_item"], TakeResyncs());

            // The resync repairs the client, so the next click matches again.
            await ClickAsync(new ClickAction.Pickup(Hotbar + 1, MouseButton.Left));
            Assert.Empty(TakeResyncs());
        }

        private async Task ClickAsync(ClickAction action)
        {
            await client.Actions.Inventory.ClickAsync(action, ct);
            await SettleAsync();
        }

        public async ValueTask DisposeAsync()
        {
            _tap?.Dispose();
            await client.DisposeAsync();
            await server.DisposeAsync();
        }

        private string Chest => $"{_chest.X} {_chest.Y} {_chest.Z}";

        // The server fills the hotbar first. In the chest menu the hotbar follows the 27 other inventory slots.
        private static int InventorySlot(int index) => index < 9 ? ChestSlots + 27 + index : ChestSlots + index - 9;

        private static bool HasPatch(ItemStack stack, string component) =>
            stack.Components.Patch.Any(entry => !entry.IsRemoval && entry.Type.Id == Identifier.Minecraft(component));

        // The console answers each command in order: "Gave ..." or a syntax error that ends in a pointer to the offending place.
        private async Task<List<(string Name, string? Component)>> GiveAsync(IReadOnlyList<(string Name, string? Component)> items, List<string> problems)
        {
            int mark = server.LogText.Length;
            foreach ((string name, _) in items)
                await server.SendConsoleAsync($"give {Username} minecraft:{name}", ct);

            string[] answers = [];
            await WaitAsync(
                () =>
                {
                    answers = [.. server.LogText[mark..].Split('\n').Where(static line => line.Contains(": Gave ", StringComparison.Ordinal) || line.Contains("<--[HERE]", StringComparison.Ordinal))];
                    return answers.Length >= items.Count;
                },
                "the answers to /give");

            var given = new List<(string Name, string? Component)>();
            for (int i = 0; i < items.Count; i++)
                if (answers[i].Contains("<--[HERE]", StringComparison.Ordinal))
                    problems.Add($"{items[i].Name}: the server refused /give: {answers[i].Trim()}");
                else
                    given.Add(items[i]);

            return given;
        }

        private void Observe(in PacketFrame frame)
        {
            if (!frame.IsClientbound || frame.Phase != ProtocolPhase.Play || !packets.TryGetValue(frame.WireId, out string? name))
                return;

            if (name == "award_stats")
                Interlocked.Increment(ref _statistics);
            else if (ResyncPackets.Contains(name))
            {
                if (name == "container_set_slot")
                {
                    var reader = new PacketReader(frame.Payload);
                    reader.ReadVarInt();
                    reader.ReadVarInt();
                    name = $"{name} {reader.ReadShort()}";
                }

                lock (_resyncs)
                    _resyncs.Add(name);
            }
        }

        private string[] TakeResyncs()
        {
            lock (_resyncs)
            {
                string[] taken = [.. _resyncs];
                _resyncs.Clear();
                return taken;
            }
        }

        /// <summary>Waits until the server has answered everything sent so far and the client has applied the answer.</summary>
        private async Task SettleAsync()
        {
            int before = Volatile.Read(ref _statistics);
            await client.Actions.Session.RequestStatisticsAsync(ct);
            await WaitAsync(() => Volatile.Read(ref _statistics) > before, "the statistics");
        }

        private async Task WaitAsync(Func<bool> condition, string what) =>
            Assert.True(await TryWaitAsync(condition), $"Timed out waiting for {what} ({client.Status}).\n{server.LogText[^Math.Min(2_000, server.LogText.Length)..]}");

        private async Task<bool> TryWaitAsync(Func<bool> condition)
        {
            DateTime deadline = DateTime.UtcNow + Patience;
            while (!await client.InvokeAsync(_ => condition(), ct))
            {
                if (DateTime.UtcNow > deadline)
                    return false;

                await Task.Delay(5, ct);
            }

            return true;
        }
    }
}
