using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Umpk;
using Umpk.Client;
using Umpk.Client.Events;
using Umpk.Data.Java;
using Umpk.Game.Inventory;
using Umpk.Game.Items;
using Umpk.Geometry;
using Umpk.Nbt;
using Umpk.Nbt.Snbt;
using Umpk.Protocol.Java;
using Umpk.Text;
using Xunit;
using Xunit.Abstractions;

namespace Umpk.IntegrationTests;

/// <summary>Drives the public menu and text actions against a real vanilla server and reads every outcome back from the server (block data, saved player data or the server log). Each action of each release is its own test. The actions of one release share one server; each starts from a cleared inventory and an empty test cell.</summary>
[Collection(LiveServerCollection.Name)]
[TestCaseOrderer("Umpk.IntegrationTests.MenuActionOrderer", "Umpk.IntegrationTests")]
public sealed partial class MenuActionsLiveTests(MenuActionsLiveTests.ReleaseServer release, ITestOutputHelper output) : IClassFixture<MenuActionsLiveTests.ReleaseServer>
{
    private const string Username = "UmpkMenu";
    private const int FirstPort = 25700;
    private const int PortPairs = 4;

    private static readonly (string Version, int Protocol)[] AllReleases =
    [
        ("26.4.1", 779), ("26.4", 778), ("26.3", 777), ("1.21.11", 774), ("1.20.4", 765), ("1.16.5", 754), ("1.14.4", 498), ("1.13.2", 404), ("1.12.2", 340), ("1.8.9", 47),
    ];

    private static readonly MenuAction[] AllActions = [.. Actions()];

    /// <summary>Every action of every release, newest release first. <c>UMPK_MENU_RELEASES</c> and <c>UMPK_MENU_ACTIONS</c> narrow the list with comma-separated names.</summary>
    public static TheoryData<string, int, string> Cases()
    {
        string? releases = Environment.GetEnvironmentVariable("UMPK_MENU_RELEASES");
        string? actions = Environment.GetEnvironmentVariable("UMPK_MENU_ACTIONS");
        var data = new TheoryData<string, int, string>();
        foreach ((string version, int protocol) in AllReleases)
            foreach (MenuAction action in AllActions)
                if (Selects(releases, version) && Selects(actions, action.Name))
                    data.Add(version, protocol, action.Name);

        return data;

        static bool Selects(string? filter, string name) => string.IsNullOrWhiteSpace(filter) || filter.Split(',').Contains(name);
    }

    /// <summary>Why a release cannot run an action, or null when it can.</summary>
    internal static string? SkipReason(int protocol, string action) => Find(action).Skip(protocol);

    /// <summary>The place of a test case in the run: the releases one after the other, and the actions in their listed order.</summary>
    internal static int Order(int protocol, string action) =>
        (Array.FindIndex(AllReleases, release => release.Protocol == protocol) * AllActions.Length) + Array.IndexOf(AllActions, Find(action));

    private static MenuAction Find(string name) => AllActions.Single(action => action.Name == name);

    [MenuActionTheory]
    [MemberData(nameof(Cases))]
    public async Task MenuAndTextActionsMatchVanillaOnTheServer(string version, int protocol, string action)
    {
        Session session = await release.StartAsync(version, protocol);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(75));
        try
        {
            await session.ResetAsync(limit.Token);
            await Find(action).Run(session, limit.Token);
            Report("PASS", string.Empty);
        }
        catch (Exception ex)
        {
            Report("FAIL", ex.GetType().Name + ": " + ex.Message.ReplaceLineEndings(" / "));
            await release.ReconnectAsync();
            throw;
        }

        void Report(string outcome, string detail)
        {
            string line = $"RESULT | {version} | {action} | {outcome} | {detail}";
            release.Record(line);
            output.WriteLine(line);
        }
    }

    /// <summary>The server and the session of the release under test. Another release stops the previous server first, so that only one runs at a time.</summary>
    public sealed class ReleaseServer : IAsyncLifetime
    {
        private readonly List<string> _results = [];
        private readonly string? _evidence = Environment.GetEnvironmentVariable("UMPK_MENU_EVIDENCE");
        private string? _version;
        private LocalServer? _server;
        private Session? _session;
        private Exception? _startFailure;

        internal async Task<Session> StartAsync(string version, int protocol)
        {
            if (_version != version)
            {
                await StopAsync();
                _version = version;
                try
                {
                    ConfigureServerLogging(_evidence);
                    // Only one server runs at a time. Its predecessor used another pair.
                    int port = FirstPort + (Array.FindIndex(AllReleases, r => r.Version == version) % PortPairs);
                    using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(5));
                    _server = await LocalServer.StartAsync(
                        IntegrationConfig.ServerDir(version), JavaRuntimes.ForProtocol(protocol), TimeSpan.FromSeconds(180), limit.Token, port, port + PortPairs, prepare: PrepareServer);
                    _session = new Session(_server, version, protocol);
                    await _session.ConnectAsync(limit.Token);
                }
                catch (Exception ex)
                {
                    _startFailure = ex;
                }
            }

            return _startFailure is null ? _session! : throw new InvalidOperationException($"The {version} session did not start.", _startFailure);
        }

        internal void Record(string line) => _results.Add(line);

        // A session that cannot come back fails the actions that follow, not the one that broke it.
        internal async Task ReconnectAsync()
        {
            try
            {
                using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(2));
                await _session!.ReconnectAsync(limit.Token);
            }
            catch (Exception ex)
            {
                _startFailure = ex;
            }
        }

        public Task InitializeAsync() => Task.CompletedTask;

        public Task DisposeAsync() => StopAsync();

        private async Task StopAsync()
        {
            if (_session is not null)
                await _session.DisposeAsync();

            if (_server is not null)
            {
                if (!string.IsNullOrWhiteSpace(_evidence))
                {
                    await File.WriteAllTextAsync(Path.Combine(_evidence, $"menu-{_version}-server.log"), _server.LogText);
                    await File.WriteAllLinesAsync(Path.Combine(_evidence, $"menu-{_version}-results.txt"), _results);
                }

                await _server.DisposeAsync();
            }

            _session = null;
            _server = null;
            _startFailure = null;
            _version = null;
            _results.Clear();
        }
    }

    private static void PrepareServer(string directory)
    {
        string path = Path.Combine(directory, "server.properties");
        var overrides = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["level-type"] = "flat",
            ["gamemode"] = "0",
            ["difficulty"] = "0",
            ["spawn-monsters"] = "false",
            ["spawn-animals"] = "false",
            ["generate-structures"] = "false",
        };
        List<string> lines = [.. File.ReadAllLines(path).Where(line => !overrides.ContainsKey(line.Split('=')[0]))];
        lines.AddRange(overrides.Select(pair => pair.Key + "=" + pair.Value));
        File.WriteAllLines(path, lines);
    }

    // Vanilla logs a received dialog answer only at debug level (MinecraftServer.handleCustomClickAction), so the server child inherits a log4j configuration that raises that one logger.
    private static void ConfigureServerLogging(string? evidence)
    {
        string folder = string.IsNullOrWhiteSpace(evidence) ? Path.GetTempPath() : evidence;
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "menu-log4j2.xml");
        File.WriteAllText(path, """
            <?xml version="1.0" encoding="UTF-8"?>
            <Configuration status="WARN">
              <Appenders><Console name="SysOut" target="SYSTEM_OUT"><PatternLayout pattern="[%d{HH:mm:ss}] [%t/%level]: %msg%n"/></Console></Appenders>
              <Loggers>
                <Logger name="net.minecraft.server.MinecraftServer" level="debug"/>
                <Root level="info"><AppenderRef ref="SysOut"/></Root>
              </Loggers>
            </Configuration>
            """);
        Environment.SetEnvironmentVariable("JAVA_TOOL_OPTIONS", "-Dlog4j.configurationFile=" + path + " -Dlog4j2.configurationFile=" + path);
    }

    // Before 1.19 a chat line arrives as the chat.type.text translation, which prints its arguments only through a template.
    private sealed class ChatFormat : ITranslationSource
    {
        public static ChatFormat Instance { get; } = new();

        public bool TryResolve(string key, [NotNullWhen(true)] out string? template)
        {
            template = key == "chat.type.text" ? "<%s> %s" : null;
            return template is not null;
        }
    }

    internal sealed record ServerStack(int Slot, string Item, int Count, NbtCompound Data);

    private sealed record MenuAction(string Name, Func<Session, CancellationToken, Task> Run, Func<int, string?> Skip);

    internal sealed partial class Session(LocalServer server, string version, int protocol) : IAsyncDisposable
    {
        private UmpkClient? _client;
        private int? _feetY;

        public int Protocol => protocol;

        public string Version => version;

        public UmpkClient Client => _client ?? throw new InvalidOperationException("Not connected.");

        public bool Legacy => protocol < 393;

        public BlockPos Cell => new(2, _feetY!.Value, 0);

        public string CellText => string.Create(CultureInfo.InvariantCulture, $"{Cell.X} {Cell.Y} {Cell.Z}");

        public async Task ConnectAsync(CancellationToken ct)
        {
            Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? negotiated));
            _client = new UmpkClientBuilder()
                .UseVersion(negotiated!)
                .UseProfile(new GameProfile(Guid.NewGuid(), Username))
                .UseStaticRegistries(JavaGameData.Registries(protocol))
                .Build();
            await _client.ConnectAsync(new ServerEndpoint("127.0.0.1", (ushort)server.ServerPort), ct);
            await _client.Spawned.WaitAsync(TimeSpan.FromSeconds(30), ct);
            await Task.Delay(2000, ct);
            await ConsoleAsync($"op {Username}", ct);
            if (_feetY is { } joined)
            {
                // On a loaded machine a rejoin outruns chunk loading, and the server then refuses commands at the test cell.
                var ground = new BlockPos(2, joined - 1, 0);
                await WaitAsync(c => c.State.World.GetBlockStateId(ground) != 0, "the test cell's chunk", ct, 30);
                await Task.Delay(3000, ct);
            }

            // Measured on the first join only: a rejoin can be read before the server has placed the player.
            Vec3d position = await OnLoopAsync(c => c.State.Self.Position, ct);
            _feetY ??= (int)Math.Floor(position.Y + 0.01);
        }

        /// <summary>A failed action can leave the client's view wrong (ghost items the server never corrects), so the next action starts on a new session.</summary>
        public async Task ReconnectAsync(CancellationToken ct)
        {
            if (_client is not null)
                await _client.DisposeAsync();

            _client = null;
            await Task.Delay(1500, ct);
            await ConnectAsync(ct);
        }

        public async ValueTask DisposeAsync()
        {
            if (_client is not null)
                await _client.DisposeAsync();

        }

        public ValueTask<T> OnLoopAsync<T>(Func<UmpkClient, T> read, CancellationToken ct) => new(Client.InvokeAsync(read, ct));

        public async Task ConsoleAsync(string command, CancellationToken ct)
        {
            await server.SendConsoleAsync(command, ct);
            await Task.Delay(200, ct);
        }

        public int LogMark() => server.LogText.Length;

        public string LogSince(int mark)
        {
            string log = server.LogText;
            return log[Math.Min(mark, log.Length)..];
        }

        public async Task<string> WaitLogAsync(int mark, string needle, CancellationToken ct, int seconds = 10)
        {
            var end = DateTime.UtcNow.AddSeconds(seconds);
            while (true)
            {
                foreach (string line in LogSince(mark).Split('\n'))
                    if (line.Contains(needle, StringComparison.Ordinal))
                    {
                        await Task.Delay(100, ct);
                        return LogSince(mark).Split('\n').First(l => l.Contains(needle, StringComparison.Ordinal)).TrimEnd('\r');
                    }

                if (DateTime.UtcNow > end)
                    Assert.Fail($"Server log never showed '{needle}'. Log tail: {Tail(LogSince(mark), 500)}");

                await Task.Delay(100, ct);
            }
        }

        private static string Tail(string text, int length) => text.Length > length ? text[^length..] : text;

        public async Task WaitAsync(Func<UmpkClient, bool> condition, string what, CancellationToken ct, int seconds = 10)
        {
            var end = DateTime.UtcNow.AddSeconds(seconds);
            while (!await OnLoopAsync(condition, ct))
            {
                if (DateTime.UtcNow > end)
                    Assert.Fail($"Timed out waiting for {what}. Client: {await OnLoopAsync(Describe, ct)}");

                await Task.Delay(100, ct);
            }
        }

        private static string Describe(UmpkClient c)
        {
            var text = new StringBuilder($"window={c.State.Inventory.OpenWindowId} cursor={Name(c.State.Inventory.Cursor)}x{c.State.Inventory.Cursor.Count} player=[{Dump(c.State.Inventory.PlayerSlots)}]");
            if (c.State.Inventory.ContainerSlots is { } slots)
                text.Append(CultureInfo.InvariantCulture, $" container=[{Dump(slots)}]");

            return text.ToString();
        }

        private static string Dump(IReadOnlyList<ItemStack> slots) =>
            string.Join(' ', slots.Select((stack, i) => (stack, i)).Where(p => !p.stack.IsEmpty).Select(p => $"{p.i}:{Name(p.stack)}x{p.stack.Count}"));

        public static string Name(ItemStack stack) => stack.IsEmpty ? "air" : stack.Item.Id.Path;

        public async Task ResetAsync(CancellationToken ct)
        {
            if (await OnLoopAsync(c => c.State.Inventory.HasOpenContainer, ct))
                await Client.Actions.Inventory.CloseAsync(ct);

            if (await OnLoopAsync(c => c.State.Dialogs.IsShowing, ct))
                await Client.Actions.Dialog.CancelAsync(ct);

            await ConsoleAsync(protocol < 393 ? $"gamemode 0 {Username}" : $"gamemode survival {Username}", ct);
            await ConsoleAsync($"setblock {CellText} minecraft:air", ct);
            await ConsoleAsync(protocol >= 315 ? "kill @e[type=item]" : "kill @e[type=Item]", ct);
            await ConsoleAsync(protocol >= 315 ? "kill @e[type=villager]" : "kill @e[type=Villager]", ct);
            // A villager pays experience for a trade, and an orb that arrives after the reset raises the level.
            await ConsoleAsync($"kill @e[type={(protocol >= 393 ? "experience_orb" : protocol >= 315 ? "xp_orb" : "XPOrb")}]", ct);
            await ConsoleAsync($"clear {Username}", ct);
            await ConsoleAsync(protocol < 393 ? $"xp -1000L {Username}" : $"xp set {Username} 0 levels", ct);
            await ConsoleAsync(string.Create(CultureInfo.InvariantCulture, $"tp {Username} 0.5 {_feetY} 0.5"), ct);
            await Client.Actions.Inventory.SelectHeldSlotAsync(0, ct);
            await WaitAsync(c => c.State.Inventory.PlayerSlots.All(s => s.IsEmpty), "an emptied inventory", ct);
            await Task.Delay(300, ct);
        }

        public async Task GiveAsync(string slot, string item, int count, CancellationToken ct, int damage = 0)
        {
            string command = protocol >= 755
                ? $"item replace entity {Username} {slot} with minecraft:{item} {count}"
                : protocol >= 393
                    ? $"replaceitem entity {Username} {slot} minecraft:{item} {count}"
                    : $"replaceitem entity {Username} slot.{slot} minecraft:{item} {count} {damage}";
            int window = PlayerIndex(slot);
            await ConsoleAsync(command, ct);
            await WaitAsync(c => c.State.Inventory.PlayerSlots[window].Count == count, $"the {item} given to {slot}", ct);
        }

        private static int PlayerIndex(string slot)
        {
            if (slot == "weapon.offhand")
                return 45;

            int number = int.Parse(slot[(slot.IndexOf('.', StringComparison.Ordinal) + 1)..], CultureInfo.InvariantCulture);
            return slot.StartsWith("hotbar", StringComparison.Ordinal) ? 36 + number : 9 + number;
        }

        public async Task FillAsync(int slot, string item, int count, CancellationToken ct, int damage = 0)
        {
            string command = protocol >= 755
                ? $"item replace block {CellText} container.{slot} with minecraft:{item} {count}"
                : protocol >= 393
                    ? $"replaceitem block {CellText} container.{slot} minecraft:{item} {count}"
                    : $"replaceitem block {CellText} slot.container.{slot} minecraft:{item} {count} {damage}";
            await ConsoleAsync(command, ct);
        }

        public async Task PlaceBlockByConsoleAsync(string block, CancellationToken ct)
        {
            for (int attempt = 0; attempt < 5 && await OnLoopAsync(c => c.State.World.GetBlockStateId(Cell) == 0, ct); attempt++)
            {
                await ConsoleAsync($"setblock {CellText} {block}", ct);
                await Task.Delay(800, ct);
            }

            await WaitAsync(c => c.State.World.GetBlockStateId(Cell) != 0, $"{block} at the test cell", ct);
            await Task.Delay(300, ct);
        }

        public async Task UseCellAsync(CancellationToken ct)
        {
            await Client.Actions.Movement.LookAtAsync(new Vec3d(Cell.X + 0.5, Cell.Y + 0.5, Cell.Z + 0.5), ct);
            await Task.Delay(150, ct);
            await Client.Actions.Interaction.PlaceBlockAsync(Cell, Direction.Up, new Vec3d(0.5, 1.0, 0.5), ct: ct);
        }

        public async Task OpenAsync(string block, CancellationToken ct)
        {
            await PlaceBlockByConsoleAsync(block, ct);
            await OpenPlacedAsync(ct);
        }

        public async Task OpenPlacedAsync(CancellationToken ct)
        {
            await Client.Actions.Inventory.SelectHeldSlotAsync(8, ct);
            await Task.Delay(200, ct);
            for (int attempt = 0; attempt < 3 && !await OnLoopAsync(c => c.State.Inventory.HasOpenContainer, ct); attempt++)
            {
                await UseCellAsync(ct);
                await Task.Delay(800, ct);
            }

            await WaitAsync(c => c.State.Inventory.HasOpenContainer, "an open container", ct);
            await Task.Delay(300, ct);
        }

        public Task ClickAsync(ClickAction click, CancellationToken ct) => Client.Actions.Inventory.ClickAsync(click, ct);

        public Task LeftAsync(int slot, CancellationToken ct) => ClickAsync(new ClickAction.Pickup(slot, MouseButton.Left), ct);

        public Task RightAsync(int slot, CancellationToken ct) => ClickAsync(new ClickAction.Pickup(slot, MouseButton.Right), ct);

        public Task ShiftAsync(int slot, CancellationToken ct) => Client.Actions.Inventory.QuickMoveAsync(slot, ct);

        public async Task DragAsync(MouseButton button, int[] slots, CancellationToken ct)
        {
            await ClickAsync(new ClickAction.Drag(DragStage.Start, button), ct);
            foreach (int slot in slots)
                await ClickAsync(new ClickAction.Drag(DragStage.Add, button, slot), ct);

            await ClickAsync(new ClickAction.Drag(DragStage.End, button, Slots: slots), ct);
        }

        private static NbtCompound ParseBlockData(string text, int protocol)
        {
            // 1.8 prints list elements with their index ("0:{...}") and a trailing comma, which SNBT does not have.
            if (protocol < 107)
                text = TrailingComma().Replace(ListIndex().Replace(text, string.Empty), "$1");

            return SnbtParser.ParseCompound(text);
        }

        [GeneratedRegex(@"(?<=[\[,])\d+:")]
        private static partial Regex ListIndex();

        [GeneratedRegex(@",([\]}])")]
        private static partial Regex TrailingComma();

        public async Task<NbtCompound> BlockDataAsync(CancellationToken ct)
        {
            await Task.Delay(500, ct);
            int mark = LogMark();
            string marker = Legacy ? "The data tag did not change: " : "has the following block data: ";
            await ConsoleAsync(Legacy ? $"blockdata {CellText} {{}}" : $"data get block {CellText}", ct);
            string line = await WaitLogAsync(mark, marker, ct);
            return ParseBlockData(line[(line.IndexOf(marker, StringComparison.Ordinal) + marker.Length)..], protocol);
        }

        private static ServerStack ToStack(NbtCompound item, int slot) => new(
            slot,
            item.GetString("id").Replace("minecraft:", string.Empty, StringComparison.Ordinal),
            item.ContainsKey("count") ? item.GetInt("count") : item.ContainsKey("Count") ? item.GetInt("Count") : 1,
            item);

        public static List<ServerStack> Stacks(NbtCompound holder, string key) =>
            holder.TryGet(key, out NbtList? list) ? [.. list.Cast<NbtCompound>().Select(i => ToStack(i, i.GetByte("Slot"))).OrderBy(s => s.Slot)] : [];

        /// <summary>The player data the server writes on <c>save-all</c>, which every release has.</summary>
        public async Task<NbtCompound> PlayerDataAsync(CancellationToken ct)
        {
            await Task.Delay(500, ct);
            int mark = LogMark();
            await ConsoleAsync("save-all", ct);
            await WaitLogAsync(mark, "Saved the ", ct, 30);
            string file = Directory.EnumerateFiles(server.WorkDirectory, "*.dat", SearchOption.AllDirectories)
                .Where(f => Path.GetFileName(Path.GetDirectoryName(f)) == "playerdata" || Path.GetDirectoryName(f)!.EndsWith(Path.Combine("players", "data"), StringComparison.Ordinal))
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .First();
            using var buffer = new MemoryStream();
            await using (var gzip = new GZipStream(File.OpenRead(file), CompressionMode.Decompress))
                await gzip.CopyToAsync(buffer, ct);

            return (NbtCompound)NbtReader.Read(buffer.ToArray(), NbtWireFormat.JavaNamedRoot);
        }

        /// <summary>The saved inventory, keyed in player-window slot numbers (9-44 storage and hotbar, 45 offhand).</summary>
        public static SortedDictionary<int, ServerStack> Inventory(NbtCompound player)
        {
            var result = new SortedDictionary<int, ServerStack>();
            foreach (ServerStack stack in Stacks(player, "Inventory"))
            {
                int window = stack.Slot switch { >= 0 and <= 8 => 36 + stack.Slot, >= 9 and <= 35 => stack.Slot, -106 => 45, >= 100 and <= 103 => 108 - stack.Slot, _ => -1 };
                if (window >= 0)
                    result[window] = stack;

            }

            if (player.TryGet("equipment", out NbtCompound? equipment) && equipment.TryGet("offhand", out NbtCompound? offhand))
                result[45] = ToStack(offhand, -106);

            return result;
        }

        private static string Text(IEnumerable<(int Slot, string Item, int Count)> stacks) => string.Join(' ', stacks.Select(s => $"{s.Slot}:{s.Item}x{s.Count}"));

        /// <summary>Asserts the server's saved inventory and then that the client's own view agrees with it.</summary>
        public async Task ExpectPlayerAsync(CancellationToken ct, params (int Slot, string Item, int Count)[] expected)
        {
            SortedDictionary<int, ServerStack> saved = Inventory(await PlayerDataAsync(ct));
            string want = Text(expected.OrderBy(e => e.Slot));
            string got = Text(saved.Select(p => (p.Key, p.Value.Item, p.Value.Count)));
            Assert.True(want == got, $"server inventory: expected [{want}] but was [{got}]; client {await OnLoopAsync(Describe, ct)}");
            await ExpectClientMatchesServerPlayerAsync(saved, ct);
        }

        public async Task ExpectClientMatchesServerPlayerAsync(SortedDictionary<int, ServerStack> saved, CancellationToken ct)
        {
            string server = Text(saved.Where(p => p.Key >= 9).Select(p => (p.Key, p.Value.Item, p.Value.Count)));
            string client = await OnLoopAsync(
                c => c.State.Inventory.HasOpenContainer
                    ? string.Empty
                    : Text(c.State.Inventory.PlayerSlots.Select((s, i) => (i, Name(s), s.Count)).Where(p => p.i >= 9 && p.Item2 != "air")),
                ct);
            if (!await OnLoopAsync(c => c.State.Inventory.HasOpenContainer, ct))
                Assert.True(server == client, $"client inventory [{client}] differs from server [{server}]");

        }

        public async Task ExpectChestAsync(CancellationToken ct, params (int Slot, string Item, int Count)[] expected)
        {
            List<ServerStack> saved = Stacks(await BlockDataAsync(ct), "Items");
            string want = Text(expected.OrderBy(e => e.Slot));
            string got = Text(saved.Select(s => (s.Slot, s.Item, s.Count)));
            Assert.True(want == got, $"server chest: expected [{want}] but was [{got}]; client {await OnLoopAsync(Describe, ct)}");
            if (!await OnLoopAsync(c => c.State.Inventory.HasOpenContainer, ct))
                return;

            string client = await OnLoopAsync(
                c => Text(c.State.Inventory.ContainerSlots!.Take(27).Select((s, i) => (i, Name(s), s.Count)).Where(p => p.Item2 != "air")), ct);
            Assert.True(got == client, $"client chest [{client}] differs from server chest [{got}]");
        }

        public async Task<int> CursorCountAsync(CancellationToken ct) => await OnLoopAsync(c => c.State.Inventory.Cursor.Count, ct);
    }
}

public sealed partial class MenuActionsLiveTests
{
    // Player-window slot numbers that vanilla uses as fixed points.
    private const int HotbarFirst = 36;
    private const int HotbarLast = 44;

    private static string? Everywhere(int protocol) => null;

    private static Func<int, string?> From(int first, string reason) => protocol => protocol >= first ? null : reason;

    private static MenuAction Act(string name, Func<Session, CancellationToken, Task> run, Func<int, string?>? skip = null) => new(name, run, skip ?? Everywhere);

    private static IEnumerable<MenuAction> Actions()
    {
        Func<int, string?> fourteen = From(477, "the menu block arrived in 1.14");
        Func<int, string?> dialogs = From(771, "dialogs arrived in 1.21.6");

        yield return Act("held-slot", HeldSlotAsync);
        yield return Act("player-window-clicks", PlayerWindowClicksAsync);
        yield return Act("click-left", (s, ct) => ChestAsync(s, ct, 10, async () =>
        {
            await s.LeftAsync(0, ct);
            await s.LeftAsync(1, ct);
            await s.ExpectChestAsync(ct, (1, "stone", 10));
        }));
        yield return Act("click-right", (s, ct) => ChestAsync(s, ct, 10, async () =>
        {
            await s.RightAsync(0, ct);
            await s.RightAsync(2, ct);
            await s.LeftAsync(3, ct);
            await s.ExpectChestAsync(ct, (0, "stone", 5), (2, "stone", 1), (3, "stone", 4));
        }));
        yield return Act("click-shift", (s, ct) => ChestAsync(s, ct, 10, async () =>
        {
            await s.ShiftAsync(0, ct);
            await s.ExpectChestAsync(ct);
            await s.WaitAsync(c => c.State.Inventory.GetSlot(62).Count == 10, "the stack in the last hotbar slot", ct);
            await s.ShiftAsync(62, ct);
            await s.ExpectChestAsync(ct, (0, "stone", 10));
        }));
        yield return Act("click-swap-hotbar", SwapHotbarAsync);
        yield return Act("click-swap-offhand", SwapOffhandAsync, From(735, "a container click can name the offhand (button 40) only from 1.16"));
        yield return Act("click-drop", (s, ct) => ChestAsync(s, ct, 10, async () =>
        {
            await s.ClickAsync(new ClickAction.Throw(0, false), ct);
            await s.ExpectChestAsync(ct, (0, "stone", 9));
            await s.WaitAsync(c => c.State.Entities.All.Any(e => e.Type.Id.Path == "item"), "a dropped item entity", ct);
            await s.ClickAsync(new ClickAction.Throw(0, true), ct);
            await s.ExpectChestAsync(ct);
        }));
        yield return Act("click-outside", (s, ct) => ChestAsync(s, ct, 10, async () =>
        {
            await s.RightAsync(0, ct);
            await s.RightAsync(-999, ct);
            await s.LeftAsync(1, ct);
            await s.ExpectChestAsync(ct, (0, "stone", 5), (1, "stone", 4));
        }));
        yield return Act("drag-left", (s, ct) => ChestAsync(s, ct, 10, async () =>
        {
            await s.LeftAsync(0, ct);
            await s.DragAsync(MouseButton.Left, [1, 2, 3], ct);
            await s.LeftAsync(4, ct);
            await s.ExpectChestAsync(ct, (1, "stone", 3), (2, "stone", 3), (3, "stone", 3), (4, "stone", 1));
        }));
        yield return Act("drag-right", (s, ct) => ChestAsync(s, ct, 10, async () =>
        {
            await s.LeftAsync(0, ct);
            await s.DragAsync(MouseButton.Right, [1, 2, 3], ct);
            await s.LeftAsync(4, ct);
            await s.ExpectChestAsync(ct, (1, "stone", 1), (2, "stone", 1), (3, "stone", 1), (4, "stone", 7));
        }));
        yield return Act("drag-middle-creative", (s, ct) => ChestAsync(s, ct, 10, async () =>
        {
            await s.ConsoleAsync(s.Legacy ? $"gamemode 1 {Username}" : $"gamemode creative {Username}", ct);
            await s.LeftAsync(0, ct);
            await s.DragAsync(MouseButton.Middle, [1, 2], ct);
            await s.ExpectChestAsync(ct, (1, "stone", 64), (2, "stone", 64));
        }));
        yield return Act("collect", CollectAsync);
        yield return Act("clone-creative", (s, ct) => ChestAsync(s, ct, 10, async () =>
        {
            await s.ConsoleAsync(s.Legacy ? $"gamemode 1 {Username}" : $"gamemode creative {Username}", ct);
            await Task.Delay(300, ct);
            await s.ClickAsync(new ClickAction.CloneSlot(0), ct);
            await s.LeftAsync(1, ct);
            await s.ExpectChestAsync(ct, (0, "stone", 10), (1, "stone", 64));
        }));
        yield return Act("rapid-clicks", (s, ct) => ChestAsync(s, ct, 10, async () =>
        {
            foreach (int slot in (int[])[0, 5, 5, 6, 6, 7])
                await s.LeftAsync(slot, ct);

            await s.ExpectChestAsync(ct, (7, "stone", 10));
        }));
        yield return Act("close-with-carried", CloseWithCarriedAsync);
        yield return Act("server-close", (s, ct) => ChestAsync(s, ct, 1, async () =>
        {
            await s.ConsoleAsync($"setblock {s.CellText} minecraft:air", ct);
            await s.WaitAsync(c => !c.State.Inventory.HasOpenContainer, "the server closing the container", ct);
        }));
        yield return Act("creative-set-slot", CreativeSetSlotAsync);
        yield return Act("craft-table-clicks", (s, ct) => CraftAsync(s, ct, table: true));
        yield return Act("craft-inventory-clicks", (s, ct) => CraftAsync(s, ct, table: false));
        yield return Act("recipe-place", (s, ct) => RecipeAsync(s, ct, makeAll: false), From(335, "the recipe book arrived in 1.12"));
        yield return Act("recipe-place-all", (s, ct) => RecipeAsync(s, ct, makeAll: true), From(335, "the recipe book arrived in 1.12"));
        yield return Act("furnace", FurnaceAsync);
        yield return Act("stonecutter-button", StonecutterAsync, fourteen);
        yield return Act("enchanting-button", EnchantAsync);
        yield return Act("loom-button", LoomAsync, fourteen);
        yield return Act("lectern-buttons", LecternAsync, fourteen);
        yield return Act("villager-trade", TradeAsync);
        yield return Act("villager-price", PriceAsync, From(477, "prices change from 1.14"));
        yield return Act("anvil-rename", AnvilAsync);
        yield return Act("anvil-result", (s, ct) => ResultAsync(s, ct, "anvil", [Worn(s), Worn(s)], "iron_sword"));
        yield return Act("smithing-result", SmithAsync, From(735, "the smithing table got its menu in 1.16"));
        yield return Act("grindstone-result", (s, ct) => ResultAsync(s, ct, "grindstone", [Worn(s), Worn(s)], "iron_sword"), fourteen);
        yield return Act("cartography-result", CartographyAsync, fourteen);
        yield return Act("stonecutter-result", (s, ct) => ResultAsync(s, ct, "stonecutter", ["stone"], null, button: 0), fourteen);
        // Before 1.19 the button is the ordinal of the pattern, and ordinal 0 is the base, which a loom refuses. Later it is the index in the list of selectable patterns.
        yield return Act("loom-result", (s, ct) => ResultAsync(s, ct, "loom", ["white_banner", "red_dye"], "white_banner", button: s.Protocol < 759 ? 1 : 0, result: 3), fourteen);
        yield return Act("book-edit", (s, ct) => BookAsync(s, ct, title: null));
        yield return Act("book-sign", (s, ct) => BookAsync(s, ct, title: "My Title"));
        yield return Act("sign-update", SignAsync);
        yield return Act("dialog-custom", DialogCustomAsync, dialogs);
        yield return Act("dialog-exit", DialogExitAsync, dialogs);
        yield return Act("dialog-run-command", (s, ct) => DialogCommandAsync(s, ct, """{type:"minecraft:run_command",command:"/me pressed-run"}""", "pressed-run"), dialogs);
        yield return Act("dialog-dynamic-command", (s, ct) => DialogCommandAsync(s, ct, """{type:"minecraft:dynamic/run_command",template:"/me said $(name)"}""", "said abc"), dialogs);
        yield return Act("chat", (s, ct) => ChatAsync(s, ct, "umpk-chat-" + s.Protocol.ToString(CultureInfo.InvariantCulture)));
        yield return Act("chat-long", LongChatAsync);
        yield return Act("command-signable", async (s, ct) =>
        {
            int mark = s.LogMark();
            await s.Client.Actions.Chat.SendCommandAsync("/me waves-hello", ct);
            await s.WaitLogAsync(mark, $"* {Username} waves-hello", ct);
        });
        yield return Act("command-effect", async (s, ct) =>
        {
            await s.Client.Actions.Chat.SendCommandAsync($"give {Username} minecraft:diamond 3", ct);
            await s.WaitAsync(c => !c.State.Inventory.GetSlot(HotbarFirst).IsEmpty, "the given diamonds", ct);
            await s.ExpectPlayerAsync(ct, (HotbarFirst, "diamond", 3));
        });
        yield return Act("tab-complete-literal", (s, ct) => CompleteAsync(s, ct, "/gamem", "gamemode"));
        yield return Act("tab-complete-player", (s, ct) => CompleteAsync(s, ct, "/tell Umpk", Username));
        yield return Act("tab-complete-item", (s, ct) => CompleteAsync(s, ct, $"/give {Username} minecraft:diamond_sw", "minecraft:diamond_sword"));
    }

    private static async Task ChestAsync(Session s, CancellationToken ct, int count, Func<Task> body)
    {
        await s.PlaceBlockByConsoleAsync("minecraft:chest", ct);
        await s.FillAsync(0, "stone", count, ct);
        await s.OpenPlacedAsync(ct);
        await s.WaitAsync(c => c.State.Inventory.ContainerSlots![0].Count == count, "the filled chest", ct);
        await body();
    }

    private static async Task HeldSlotAsync(Session s, CancellationToken ct)
    {
        foreach (int slot in (int[])[4, 7, 2])
        {
            await s.Client.Actions.Inventory.SelectHeldSlotAsync(slot, ct);
            await Task.Delay(300, ct);
            Assert.Equal(slot, (await s.PlayerDataAsync(ct)).GetInt("SelectedItemSlot"));
            Assert.Equal(slot, await s.OnLoopAsync(c => c.State.Self.HeldSlot, ct));
        }
    }

    private static async Task PlayerWindowClicksAsync(Session s, CancellationToken ct)
    {
        await s.GiveAsync("hotbar.0", "stone", 10, ct);
        await s.LeftAsync(36, ct);
        await s.LeftAsync(20, ct);
        await s.ExpectPlayerAsync(ct, (20, "stone", 10));
        await s.ShiftAsync(20, ct);
        await s.ExpectPlayerAsync(ct, (36, "stone", 10));
        await s.RightAsync(36, ct);
        await s.LeftAsync(9, ct);
        await s.ExpectPlayerAsync(ct, (9, "stone", 5), (36, "stone", 5));
    }

    private static async Task SwapHotbarAsync(Session s, CancellationToken ct)
    {
        await s.GiveAsync("hotbar.0", "stick", 5, ct);
        await ChestAsync(s, ct, 10, async () =>
        {
            await s.ClickAsync(new ClickAction.Swap(0, 0), ct);
            // 1.8.9 Container.slotClick mode 2 does not trade places: with an occupied hotbar slot and a container slot, it moves the hotbar stack to the first empty inventory slot and empties the container slot.
            if (s.Protocol < 107)
            {
                await s.ExpectChestAsync(ct);
                await s.Client.Actions.Inventory.CloseAsync(ct);
                await s.ExpectPlayerAsync(ct, (HotbarFirst, "stone", 10), (HotbarFirst + 1, "stick", 5));
                return;
            }

            await s.ExpectChestAsync(ct, (0, "stick", 5));
            await s.Client.Actions.Inventory.CloseAsync(ct);
            await s.ExpectPlayerAsync(ct, (HotbarFirst, "stone", 10));
        });
    }

    private static Task SwapOffhandAsync(Session s, CancellationToken ct) => ChestAsync(s, ct, 10, async () =>
    {
        await s.ClickAsync(new ClickAction.Swap(0, 40), ct);
        await s.ExpectChestAsync(ct);
        await s.Client.Actions.Inventory.CloseAsync(ct);
        await s.ExpectPlayerAsync(ct, (45, "stone", 10));
    });

    private static async Task CollectAsync(Session s, CancellationToken ct)
    {
        await s.GiveAsync("hotbar.0", "stone", 4, ct);
        await s.PlaceBlockByConsoleAsync("minecraft:chest", ct);
        await s.FillAsync(0, "stone", 5, ct);
        await s.FillAsync(1, "stone", 7, ct);
        await s.FillAsync(2, "stone", 3, ct);
        await s.OpenPlacedAsync(ct);
        await s.WaitAsync(c => c.State.Inventory.ContainerSlots![2].Count == 3, "the filled chest", ct);
        await s.LeftAsync(0, ct);
        await s.ClickAsync(new ClickAction.PickupAll(0), ct);
        await s.LeftAsync(3, ct);
        await s.ExpectChestAsync(ct, (3, "stone", 19));
        await s.Client.Actions.Inventory.CloseAsync(ct);
        await s.ExpectPlayerAsync(ct);
    }

    // AbstractContainerMenu.removed returns the carried stack to the inventory from 1.17; 1.16.5 and older drop it into the world.
    private static Task CloseWithCarriedAsync(Session s, CancellationToken ct) => ChestAsync(s, ct, 10, async () =>
    {
        await s.LeftAsync(0, ct);
        await s.Client.Actions.Inventory.CloseAsync(ct);
        Assert.False(await s.OnLoopAsync(c => c.State.Inventory.HasOpenContainer, ct));
        if (s.Protocol >= 755)
        {
            await s.ExpectPlayerAsync(ct, (HotbarFirst, "stone", 10));
        }
        else
        {
            await s.WaitAsync(
                c => c.State.Entities.All.Any(e => e.Type.Id.Path == "item") || c.State.Inventory.PlayerSlots.Any(i => i.Count == 10),
                "the carried stack dropped on close", ct);
        }

        await s.ExpectChestAsync(ct);
    });

    private static async Task CreativeSetSlotAsync(Session s, CancellationToken ct)
    {
        await s.ConsoleAsync(s.Legacy ? $"gamemode 1 {Username}" : $"gamemode creative {Username}", ct);
        await Task.Delay(300, ct);
        (ItemStack stone, ItemStack diamond) = await s.OnLoopAsync(
            c =>
            {
                Assert.True(c.State.Registries!.Items.TryGet(Identifier.Minecraft("stone"), out var first));
                Assert.True(c.State.Registries!.Items.TryGet(Identifier.Minecraft("diamond"), out var second));
                return (new ItemStack(first, 7), new ItemStack(second, 3));
            },
            ct);
        var expected = new List<(int, string, int)> { (9, "diamond", 3), (38, "stone", 7) };
        await s.Client.Actions.Inventory.CreativeSetSlotAsync(38, stone, ct);
        await s.Client.Actions.Inventory.CreativeSetSlotAsync(9, diamond, ct);
        if (s.Protocol >= 107)
        {
            await s.Client.Actions.Inventory.CreativeSetSlotAsync(45, stone, ct);
            expected.Add((45, "stone", 7));
        }

        await s.ExpectPlayerAsync(ct, [.. expected]);
    }

    private static string Planks(Session s) => s.Legacy ? "planks" : "oak_planks";

    private static async Task CraftAsync(Session s, CancellationToken ct, bool table)
    {
        await s.GiveAsync("hotbar.0", Planks(s), 4, ct);
        if (table)
            await s.OpenAsync("minecraft:crafting_table", ct);

        await s.LeftAsync(table ? 37 : 36, ct);
        foreach (int slot in table ? (int[])[1, 2, 4, 5] : [1, 2, 3, 4])
            await s.RightAsync(slot, ct);

        // A vanilla client shows the result here. The take below does not depend on seeing it, so a hidden result and a failed take are told apart.
        await Task.Delay(700, ct);
        string shown = await s.OnLoopAsync(c => Session.Name(c.State.Inventory.GetSlot(0)), ct);
        await s.ShiftAsync(0, ct);
        await Task.Delay(300, ct);
        if (table)
            await s.Client.Actions.Inventory.CloseAsync(ct);

        await s.ExpectPlayerAsync(ct, (HotbarLast, "crafting_table", 1));
        Assert.Equal("crafting_table", shown);
    }

    private static async Task RecipeAsync(Session s, CancellationToken ct, bool makeAll)
    {
        await s.ConsoleAsync($"recipe take {Username} *", ct);
        await s.GiveAsync("hotbar.0", Planks(s), 8, ct);
        await s.ConsoleAsync($"recipe give {Username} minecraft:crafting_table", ct);
        await s.OpenAsync("minecraft:crafting_table", ct);
        var recipe = Identifier.Minecraft("crafting_table");
        if (s.Protocol >= 768)
        {
            await s.WaitAsync(c => c.State.Recipes.Displays.Values.Any(r => r.ResultId == recipe), "the unlocked recipe display", ct);
            int display = await s.OnLoopAsync(c => c.State.Recipes.Displays.Values.First(r => r.ResultId == recipe).DisplayId, ct);
            await s.Client.Actions.Inventory.PlaceRecipeAsync(display, makeAll, ct: ct);
        }
        else if (s.Protocol < 393)
        {
            // 1.12.2 names a recipe by its crafting-manager number; the book holds the one recipe just given.
            await s.WaitAsync(c => c.State.Recipes.UnlockedRecipeIds.Count == 1, "the unlocked recipe", ct);
            int id = await s.OnLoopAsync(c => c.State.Recipes.UnlockedRecipeIds.Single(), ct);
            await s.Client.Actions.Inventory.PlaceRecipeAsync(id, makeAll, ct: ct);
        }
        else
        {
            await s.Client.Actions.Inventory.PlaceRecipeByNameAsync(recipe, makeAll, ct: ct);
        }

        await s.WaitAsync(c => Session.Name(c.State.Inventory.GetSlot(0)) == "crafting_table", "the placed recipe's result", ct);
        await s.ShiftAsync(0, ct);
        await Task.Delay(500, ct);
        await s.Client.Actions.Inventory.CloseAsync(ct);
        await Task.Delay(500, ct);
        SortedDictionary<int, ServerStack> saved = Session.Inventory(await s.PlayerDataAsync(ct));
        Assert.Equal(makeAll ? 2 : 1, saved.Values.Where(i => i.Item == "crafting_table").Sum(i => i.Count));
        Assert.Equal(makeAll ? 0 : 4, saved.Values.Where(i => i.Item.EndsWith("planks", StringComparison.Ordinal)).Sum(i => i.Count));
        await s.ExpectClientMatchesServerPlayerAsync(saved, ct);
    }

    private static async Task FurnaceAsync(Session s, CancellationToken ct)
    {
        await s.GiveAsync("hotbar.0", "iron_ore", 1, ct);
        await s.GiveAsync("hotbar.1", "coal", 2, ct);
        await s.OpenAsync("minecraft:furnace", ct);
        await s.ShiftAsync(30, ct);
        await s.ShiftAsync(31, ct);
        List<ServerStack> items = Session.Stacks(await s.BlockDataAsync(ct), "Items");
        Assert.Equal("0:iron_orex1 1:coalx1", string.Join(' ', items.Select(i => $"{i.Slot}:{i.Item}x{i.Count}")));
        await s.WaitAsync(c => Session.Name(c.State.Inventory.GetSlot(2)) == "iron_ingot", "the smelted ingot", ct, 20);
        await s.ShiftAsync(2, ct);
        await Task.Delay(300, ct);
        await s.Client.Actions.Inventory.CloseAsync(ct);
        await s.ExpectPlayerAsync(ct, (HotbarLast, "iron_ingot", 1));
    }

    private static async Task StonecutterAsync(Session s, CancellationToken ct)
    {
        await s.GiveAsync("hotbar.0", "stone", 1, ct);
        await s.OpenAsync("minecraft:stonecutter", ct);
        await s.ShiftAsync(29, ct);
        await s.WaitAsync(c => Session.Name(c.State.Inventory.GetSlot(0)) == "stone", "the stonecutter input", ct);
        await s.Client.Actions.Inventory.ClickContainerButtonAsync(0, ct: ct);
        await s.WaitAsync(c => !c.State.Inventory.GetSlot(1).IsEmpty, "the stonecutter result", ct);
        (string result, int count) = await s.OnLoopAsync(c => (Session.Name(c.State.Inventory.GetSlot(1)), c.State.Inventory.GetSlot(1).Count), ct);
        await s.ShiftAsync(1, ct);
        await Task.Delay(500, ct);
        await s.Client.Actions.Inventory.CloseAsync(ct);
        SortedDictionary<int, ServerStack> saved = Session.Inventory(await s.PlayerDataAsync(ct));
        Assert.Equal($"{result}x{count}", string.Join(' ', saved.Values.Select(i => $"{i.Item}x{i.Count}")));
        await s.ExpectClientMatchesServerPlayerAsync(saved, ct);
    }

    private static async Task EnchantAsync(Session s, CancellationToken ct)
    {
        await s.ConsoleAsync(s.Legacy ? $"xp 30L {Username}" : $"xp set {Username} 30 levels", ct);
        await s.GiveAsync("hotbar.0", "diamond_sword", 1, ct);
        if (s.Legacy)
            await s.GiveAsync("hotbar.1", "dye", 3, ct, damage: 4);
        else
            await s.GiveAsync("hotbar.1", "lapis_lazuli", 3, ct);

        await s.OpenAsync("minecraft:enchanting_table", ct);
        await s.ShiftAsync(29, ct);
        await s.ShiftAsync(30, ct);
        await s.WaitAsync(c => c.State.Inventory.Properties.TryGetValue(0, out int cost) && cost > 0, "the enchantment costs", ct);
        await Task.Delay(300, ct);
        await s.Client.Actions.Inventory.ClickContainerButtonAsync(0, ct: ct);
        await Task.Delay(700, ct);
        await s.ShiftAsync(0, ct);
        await s.ShiftAsync(1, ct);
        await s.Client.Actions.Inventory.CloseAsync(ct);
        NbtCompound player = await s.PlayerDataAsync(ct);
        SortedDictionary<int, ServerStack> saved = Session.Inventory(player);
        Assert.Equal(29, player.GetInt("XpLevel"));
        Assert.Contains(s.Legacy ? "ench:[" : "nchant", SnbtPrinter.Print(Assert.Single(saved.Values, i => i.Item == "diamond_sword").Data), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(2, saved.Values.Where(i => i.Item is "lapis_lazuli" or "dye").Sum(i => i.Count));
        await s.ExpectClientMatchesServerPlayerAsync(saved, ct);
    }

    private static async Task LoomAsync(Session s, CancellationToken ct)
    {
        await s.GiveAsync("hotbar.0", "white_banner", 1, ct);
        await s.GiveAsync("hotbar.1", "red_dye", 1, ct);
        await s.OpenAsync("minecraft:loom", ct);
        await s.ShiftAsync(31, ct);
        await s.ShiftAsync(32, ct);
        await s.WaitAsync(c => !c.State.Inventory.GetSlot(0).IsEmpty && !c.State.Inventory.GetSlot(1).IsEmpty, "the loom inputs", ct);
        // Before 1.19 the button is the ordinal of the pattern, and ordinal 0 is the base, which a loom refuses. Later it is the index in the list of selectable patterns.
        await s.Client.Actions.Inventory.ClickContainerButtonAsync(s.Protocol < 759 ? 1 : 0, ct: ct);
        await s.WaitAsync(c => !c.State.Inventory.GetSlot(3).IsEmpty, "the loom result", ct);
        await s.ShiftAsync(3, ct);
        await Task.Delay(500, ct);
        await s.Client.Actions.Inventory.CloseAsync(ct);
        SortedDictionary<int, ServerStack> saved = Session.Inventory(await s.PlayerDataAsync(ct));
        ServerStack banner = Assert.Single(saved.Values);
        Assert.Contains("atterns", SnbtPrinter.Print(banner.Data), StringComparison.Ordinal);
        await s.ExpectClientMatchesServerPlayerAsync(saved, ct);
    }

    private static async Task LecternAsync(Session s, CancellationToken ct)
    {
        string give = s.Protocol >= 766
            ? """written_book[written_book_content={title:"t",author:"a",pages:["one","two","three"]}]"""
            : """written_book{title:"t",author:"a",pages:['{"text":"one"}','{"text":"two"}','{"text":"three"}']}""";
        await s.ConsoleAsync(s.Protocol >= 755 ? $"item replace entity {Username} hotbar.0 with {give}" : $"replaceitem entity {Username} hotbar.0 {give}", ct);
        await s.WaitAsync(c => Session.Name(c.State.Inventory.GetSlot(HotbarFirst)) == "written_book", "the written book", ct);
        await s.PlaceBlockByConsoleAsync("minecraft:lectern", ct);
        await s.UseCellAsync(ct);
        await s.WaitAsync(c => c.State.Inventory.GetSlot(HotbarFirst).IsEmpty, "the book placed on the lectern", ct);
        await s.OpenPlacedAsync(ct);
        await s.Client.Actions.Inventory.ClickContainerButtonAsync(2, ct: ct);
        Assert.Equal(1, (await s.BlockDataAsync(ct)).GetInt("Page"));
        await s.Client.Actions.Inventory.ClickContainerButtonAsync(2, ct: ct);
        Assert.Equal(2, (await s.BlockDataAsync(ct)).GetInt("Page"));
        await s.Client.Actions.Inventory.ClickContainerButtonAsync(1, ct: ct);
        Assert.Equal(1, (await s.BlockDataAsync(ct)).GetInt("Page"));
    }

    private static async Task TradeAsync(Session s, CancellationToken ct)
    {
        string count = s.Protocol >= 766 ? "count:1" : "Count:1b";
        string Offer(string result) => $$"""{buy:{id:"minecraft:emerald",{{count}}},sell:{id:"minecraft:{{result}}",{{count}}},maxUses:99}""";
        string job = s.Protocol >= 477
            ? """VillagerData:{profession:"minecraft:farmer",level:5,type:"minecraft:plains"},Xp:250"""
            : "Profession:0,Career:1,CareerLevel:10";
        string name = s.Protocol >= 315 ? "villager" : "Villager";
        await s.ConsoleAsync(
            string.Create(CultureInfo.InvariantCulture, $"summon {name} {s.Cell.X + 0.5} {s.Cell.Y} {s.Cell.Z + 0.5} {{NoAI:1b,PersistenceRequired:1b,{job},Offers:{{Recipes:[{Offer("apple")},{Offer("diamond")}]}}}}"),
            ct);
        await s.WaitAsync(c => c.State.Entities.All.Any(e => e.Type.Id.Path == "villager"), "the villager", ct);
        int villager = await s.OnLoopAsync(c => c.State.Entities.All.First(e => e.Type.Id.Path == "villager").Id, ct);
        await s.GiveAsync("hotbar.0", "emerald", 1, ct);
        await s.Client.Actions.Inventory.SelectHeldSlotAsync(8, ct);
        await s.Client.Actions.Movement.LookAtAsync(new Vec3d(s.Cell.X + 0.5, s.Cell.Y + 1.5, s.Cell.Z + 0.5), ct);
        await Task.Delay(300, ct);
        await s.Client.Actions.Interaction.InteractEntityAsync(villager, ct: ct);
        await s.WaitAsync(c => c.State.Inventory.HasOpenContainer, "the merchant window", ct);
        await s.WaitAsync(c => c.State.Inventory.Trades is { Offers.Count: 2 }, "the two offers", ct);
        await s.Client.Actions.Inventory.SelectTradeAsync(1, ct);
        await Task.Delay(700, ct);
        if (await s.OnLoopAsync(c => c.State.Inventory.GetSlot(0).IsEmpty, ct))
        {
            await s.LeftAsync(30, ct);
            await s.LeftAsync(0, ct);
        }

        await s.WaitAsync(c => Session.Name(c.State.Inventory.GetSlot(2)) == "diamond", "the selected trade's result", ct);
        await s.ShiftAsync(2, ct);
        await Task.Delay(500, ct);
        await s.Client.Actions.Inventory.CloseAsync(ct);
        SortedDictionary<int, ServerStack> saved = Session.Inventory(await s.PlayerDataAsync(ct));
        Assert.Equal("diamondx1", string.Join(' ', saved.Values.Select(i => $"{i.Item}x{i.Count}")));
        await s.ExpectClientMatchesServerPlayerAsync(saved, ct);
    }

    /// <summary>The Hero of the Village effect lowers the price and the demand raises it. One emerald less than the reported price must buy nothing, and the sale must take exactly the reported price.</summary>
    private static async Task PriceAsync(Session s, CancellationToken ct)
    {
        string Count(int count) => s.Protocol >= 766 ? $"count:{count}" : $"Count:{count}b";
        // Servers of 1.14.1 to 1.14.3 charge for the demand but do not send it.
        int demand = s.Protocol is 480 or 485 or 490 ? 0 : 10;
        await s.ConsoleAsync($"effect give {Username} minecraft:hero_of_the_village 600", ct);
        await s.ConsoleAsync(
            string.Create(CultureInfo.InvariantCulture, $$"""summon villager {{s.Cell.X + 0.5}} {{s.Cell.Y}} {{s.Cell.Z + 0.5}} {NoAI:1b,PersistenceRequired:1b,VillagerData:{profession:"minecraft:farmer",level:5,type:"minecraft:plains"},Xp:250,Offers:{Recipes:[{buy:{id:"minecraft:emerald",{{Count(10)}}},sell:{id:"minecraft:apple",{{Count(1)}}},maxUses:99,demand:{{demand}},priceMultiplier:0.05f}]} }"""),
            ct);
        await s.WaitAsync(c => c.State.Entities.All.Any(e => e.Type.Id.Path == "villager"), "the villager", ct);
        int villager = await s.OnLoopAsync(c => c.State.Entities.All.First(e => e.Type.Id.Path == "villager").Id, ct);
        await s.GiveAsync("hotbar.0", "emerald", 64, ct);
        await s.Client.Actions.Inventory.SelectHeldSlotAsync(8, ct);
        await s.Client.Actions.Movement.LookAtAsync(new Vec3d(s.Cell.X + 0.5, s.Cell.Y + 1.5, s.Cell.Z + 0.5), ct);
        await Task.Delay(300, ct);
        await s.Client.Actions.Interaction.InteractEntityAsync(villager, ct: ct);
        await s.WaitAsync(c => c.State.Inventory.Trades is { Offers.Count: 1 }, "the offer", ct);
        int price = await s.OnLoopAsync(c => c.State.Inventory.Trades!.Offers[0].AdjustedFirstCost.Count, ct);
        Assert.Equal(demand == 0 ? 7 : 12, price);

        await s.LeftAsync(30, ct);
        for (int i = 1; i < price; i++)
            await s.RightAsync(0, ct);

        await Task.Delay(500, ct);
        Assert.True(await s.OnLoopAsync(c => c.State.Inventory.GetSlot(2).IsEmpty, ct), $"{price - 1} emeralds already buy the apple");
        await s.RightAsync(0, ct);
        await s.WaitAsync(c => Session.Name(c.State.Inventory.GetSlot(2)) == "apple", $"the apple for {price} emeralds", ct);
        await s.LeftAsync(30, ct);
        await s.ShiftAsync(2, ct);
        await Task.Delay(500, ct);
        await s.Client.Actions.Inventory.CloseAsync(ct);
        await s.ConsoleAsync($"effect clear {Username}", ct);
        SortedDictionary<int, ServerStack> saved = Session.Inventory(await s.PlayerDataAsync(ct));
        Assert.Equal($"applex1 emeraldx{64 - price}", string.Join(' ', saved.Values.Select(i => $"{i.Item}x{i.Count}").Order(StringComparer.Ordinal)));
        await s.ExpectClientMatchesServerPlayerAsync(saved, ct);
    }

    private static async Task AnvilAsync(Session s, CancellationToken ct)
    {
        await s.ConsoleAsync(s.Legacy ? $"xp 5L {Username}" : $"xp set {Username} 5 levels", ct);
        await s.GiveAsync("hotbar.0", "stick", 1, ct);
        await s.OpenAsync("minecraft:anvil", ct);
        await s.ShiftAsync(30, ct);
        await s.WaitAsync(c => !c.State.Inventory.GetSlot(0).IsEmpty, "the anvil input", ct);
        await s.Client.Actions.Inventory.RenameItemAsync("Renamed", ct);
        await s.WaitAsync(c => !c.State.Inventory.GetSlot(2).IsEmpty, "the anvil result", ct);
        await Task.Delay(500, ct);
        await s.ShiftAsync(2, ct);
        await Task.Delay(500, ct);
        await s.Client.Actions.Inventory.CloseAsync(ct);
        NbtCompound player = await s.PlayerDataAsync(ct);
        SortedDictionary<int, ServerStack> saved = Session.Inventory(player);
        Assert.Contains("Renamed", SnbtPrinter.Print(Assert.Single(saved.Values).Data), StringComparison.Ordinal);
        Assert.Equal(4, player.GetInt("XpLevel"));
        await s.ExpectClientMatchesServerPlayerAsync(saved, ct);
    }

    private static string Worn(Session s) => s.Protocol >= 766 ? "iron_sword[damage=100]" : s.Legacy ? "iron_sword" : "iron_sword{Damage:100}";

    /// <summary>Puts each input in with a plain click, and expects the result. Then takes out each input in turn, which clears the result, and puts it back, which brings the result again. A shift-click takes it.</summary>
    private static async Task ResultAsync(Session s, CancellationToken ct, string block, string[] inputs, string? expected, int? button = null, int? result = null, bool given = false)
    {
        int slot = result ?? inputs.Length, hotbar = slot + 28;
        await s.ConsoleAsync(s.Legacy ? $"xp 30L {Username}" : $"xp set {Username} 30 levels", ct);
        for (int i = 0; i < inputs.Length && !given; i++)
            await s.GiveAsync($"hotbar.{i}", inputs[i], 1, ct, damage: inputs[i] == "iron_sword" ? 100 : 0);

        await s.OpenAsync("minecraft:" + block, ct);
        for (int i = 0; i < inputs.Length; i++)
        {
            await s.LeftAsync(hotbar + i, ct);
            await s.LeftAsync(i, ct);
        }

        await ResultShowsAsync("the result");
        for (int i = 0; i < inputs.Length; i++)
        {
            await s.LeftAsync(i, ct);
            await s.WaitAsync(c => c.State.Inventory.GetSlot(slot).IsEmpty, $"the result cleared without input {i}", ct);
            await s.LeftAsync(i, ct);
            await ResultShowsAsync($"the result with input {i} again");
        }

        string shown = await s.OnLoopAsync(c => Session.Name(c.State.Inventory.GetSlot(slot)), ct);
        Assert.Equal(expected ?? shown, shown);

        await s.ShiftAsync(slot, ct);
        await Task.Delay(700, ct);
        await s.Client.Actions.Inventory.CloseAsync(ct);
        SortedDictionary<int, ServerStack> saved = Session.Inventory(await s.PlayerDataAsync(ct));
        Assert.Equal(shown, Assert.Single(saved.Values).Item);
        await s.ExpectClientMatchesServerPlayerAsync(saved, ct);

        async Task ResultShowsAsync(string what)
        {
            if (button is { } id)
            {
                await Task.Delay(300, ct);
                await s.Client.Actions.Inventory.ClickContainerButtonAsync(id, ct: ct);
            }

            await s.WaitAsync(c => !c.State.Inventory.GetSlot(slot).IsEmpty, what, ct);
        }
    }

    private static Task SmithAsync(Session s, CancellationToken ct) =>
        ResultAsync(s, ct, "smithing_table", s.Protocol >= 763 ? ["netherite_upgrade_smithing_template", "diamond_sword", "netherite_ingot"] : ["diamond_sword", "netherite_ingot"], "netherite_sword");

    private static async Task CartographyAsync(Session s, CancellationToken ct)
    {
        // Only a map that a player opened has the saved data that the table reads.
        await s.GiveAsync("hotbar.0", "map", 1, ct);
        await s.Client.Actions.Interaction.UseItemAsync(ct: ct);
        await s.WaitAsync(c => Session.Name(c.State.Inventory.GetSlot(HotbarFirst)) == "filled_map", "the opened map", ct);
        await s.GiveAsync("hotbar.1", "paper", 1, ct);
        await ResultAsync(s, ct, "cartography_table", ["filled_map", "paper"], "filled_map", given: true);
    }

    private static async Task BookAsync(Session s, CancellationToken ct, string? title)
    {
        await s.GiveAsync("hotbar.0", "writable_book", 1, ct);
        await Task.Delay(300, ct);
        await s.Client.Actions.Inventory.EditBookAsync(0, ["first page text", "second page text"], title, ct);
        await Task.Delay(1000, ct);
        ServerStack book = Assert.Single(Session.Inventory(await s.PlayerDataAsync(ct)).Values);
        string data = SnbtPrinter.Print(book.Data);
        Assert.Equal(title is null ? "writable_book" : "written_book", book.Item);
        Assert.Contains("first page text", data, StringComparison.Ordinal);
        Assert.Contains("second page text", data, StringComparison.Ordinal);
        if (title is not null)
            Assert.Contains(title, data, StringComparison.Ordinal);

    }

    private static async Task SignAsync(Session s, CancellationToken ct)
    {
        await s.GiveAsync("hotbar.0", s.Protocol < 477 ? "sign" : "oak_sign", 1, ct);
        var ground = new BlockPos(s.Cell.X, s.Cell.Y - 1, s.Cell.Z);
        int opened = 0;
        using IDisposable subscription = s.Client.Events.Subscribe<SignEditorOpened>(_ => Interlocked.Increment(ref opened));
        await s.Client.Actions.Movement.LookAtAsync(new Vec3d(ground.X + 0.5, s.Cell.Y, ground.Z + 0.5), ct);
        await Task.Delay(300, ct);
        await s.Client.Actions.Interaction.PlaceBlockAsync(ground, Direction.Up, new Vec3d(0.5, 1.0, 0.5), ct: ct);
        await s.WaitAsync(_ => Volatile.Read(ref opened) > 0, "the sign editor", ct);
        await s.Client.Actions.Interaction.UpdateSignAsync(s.Cell, ["alpha line", "beta line", "gamma line", "delta line"], ct: ct);
        await Task.Delay(700, ct);
        string data = SnbtPrinter.Print(await s.BlockDataAsync(ct));
        foreach (string line in (string[])["alpha line", "beta line", "gamma line", "delta line"])
            Assert.Contains(line, data, StringComparison.Ordinal);

    }

    private static async Task ShowDialogAsync(Session s, CancellationToken ct, string action, string exit = "")
    {
        string inputs = """[{type:"minecraft:text",key:"name",label:"Name",initial:"abc"},{type:"minecraft:boolean",key:"flag",label:"Flag",initial:true},{type:"minecraft:number_range",key:"num",label:"Num",start:0,end:10,step:1,initial:3},{type:"minecraft:single_option",key:"pick",label:"Pick",options:[{id:"one"},{id:"two",initial:true}]}]""";
        await s.ConsoleAsync($$"""dialog show {{Username}} {type:"minecraft:multi_action",title:"Test",inputs:{{inputs}},actions:[{label:"go",action:{{action}}}]{{exit}}}""", ct);
        await s.WaitAsync(c => c.State.Dialogs.Current is not null, "the dialog", ct);
    }

    private static async Task DialogCustomAsync(Session s, CancellationToken ct)
    {
        const string action = """{type:"minecraft:dynamic/custom",id:"umpk:go"}""";
        await ShowDialogAsync(s, ct, action);
        int mark = s.LogMark();
        Assert.Equal(Umpk.Client.Actions.DialogClickOutcome.ActionSent, await s.Client.Actions.Dialog.ClickAsync(0, ct: ct));
        string line = await s.WaitLogAsync(mark, "Received custom click action umpk:go", ct);
        foreach (string value in (string[])["name:\"abc\"", "flag:1b", "num:3.0f", "pick:\"two\""])
            Assert.Contains(value, line, StringComparison.Ordinal);

        await ShowDialogAsync(s, ct, action);
        mark = s.LogMark();
        await s.Client.Actions.Dialog.ClickAsync(0, new Dictionary<string, string> { ["name"] = "typed", ["flag"] = "false", ["num"] = "7", ["pick"] = "one" }, ct);
        line = await s.WaitLogAsync(mark, "Received custom click action umpk:go", ct);
        foreach (string value in (string[])["name:\"typed\"", "flag:0b", "num:7.0f", "pick:\"one\""])
            Assert.Contains(value, line, StringComparison.Ordinal);

    }

    private static async Task DialogExitAsync(Session s, CancellationToken ct)
    {
        await ShowDialogAsync(
            s, ct, """{type:"minecraft:dynamic/custom",id:"umpk:go"}""", """,exit_action:{label:"leave",action:{type:"minecraft:custom",id:"umpk:leave"}}""");
        int mark = s.LogMark();
        await s.Client.Actions.Dialog.CancelAsync(ct);
        await s.WaitLogAsync(mark, "Received custom click action umpk:leave", ct);
        Assert.False(await s.OnLoopAsync(c => c.State.Dialogs.IsShowing, ct));
    }

    private static async Task DialogCommandAsync(Session s, CancellationToken ct, string action, string said)
    {
        await ShowDialogAsync(s, ct, action);
        int mark = s.LogMark();
        await s.Client.Actions.Dialog.ClickAsync(0, ct: ct);
        await s.WaitLogAsync(mark, $"* {Username} {said}", ct);
    }

    private static async Task ChatAsync(Session s, CancellationToken ct, string text)
    {
        var echo = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable subscription = s.Client.Events.Subscribe<ChatMessageReceived>(m =>
        {
            if (m.Message.ToPlainText(ChatFormat.Instance).Contains(text, StringComparison.Ordinal))
                echo.TrySetResult();

        });
        int mark = s.LogMark();
        await s.Client.Actions.Chat.SendChatAsync(text, ct);
        await s.WaitLogAsync(mark, text, ct);
        await echo.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
    }

    private static async Task LongChatAsync(Session s, CancellationToken ct)
    {
        string text = string.Join(' ', Enumerable.Range(0, 80).Select(i => "w" + i.ToString("000", CultureInfo.InvariantCulture)));
        int mark = s.LogMark();
        await s.Client.Actions.Chat.SendChatAsync(text, ct);
        await s.WaitLogAsync(mark, "w000 w001", ct);
        await s.WaitLogAsync(mark, "w079", ct);
        Assert.Equal(Umpk.Client.ClientStatus.Playing, s.Client.Status);
    }

    private static async Task CompleteAsync(Session s, CancellationToken ct, string input, string expected)
    {
        var result = await s.Client.Actions.Chat.CompleteAsync(input, input.Length, ct).WaitAsync(TimeSpan.FromSeconds(10), ct);
        string[] texts = [.. result.Suggestions.Select(x => x.Text.TrimStart('/'))];
        Assert.True(texts.Contains(expected), $"completion of '{input}' gave [{string.Join(", ", texts.Take(12))}]");
    }
}
