using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Umpk.Client;
using Umpk.Client.Movement;
using Umpk.Client.Navigation;
using Umpk.Client.Plugins;
using Umpk.Data.Java;
using Umpk.Geometry;
using Umpk.Physics;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Packets;
using Xunit;
using Xunit.Abstractions;

namespace Umpk.IntegrationTests;

/// <summary>Walks a player over terrain that exercises one movement rule at a time on a real server, and compares where the client believes it stands with where the server put it.</summary>
/// <remarks>The server checks every movement report against its own collision. A wrong simulation shows up as a position correction or as a warning in the server log, and both fail the test.</remarks>
[Collection(LiveServerCollection.Name)]
public sealed partial class MovementCourseLiveTests(ITestOutputHelper output)
{
    private const string Username = "UmpkCourseTest";
    private const int GamePort = 25_610;

    private const string Floor = "fill ~0 99 ~-2 ~24 99 ~2 stone";

    private static readonly MovementInput Idle = MovementInput.None;
    private static readonly MovementInput Forward = new() { Forward = true };
    private static readonly MovementInput Swim = new() { Forward = true, Sprint = true };
    private static readonly MovementInput Sneak = new() { Sneak = true };
    private static readonly MovementInput Jump = new() { Jump = true };

    private static readonly Station[] Stations =
    [
        new("flat run", ["fill ~0 99 ~-1 ~20 99 ~1 stone"], new Vec3d(18.5, 100, 0.5)),
        new("diagonal around a wall", ["fill ~0 99 ~-4 ~12 99 ~4 stone", "fill ~5 100 ~-4 ~5 102 ~2 stone"], new Vec3d(10.5, 100, -2.5)),
        new("full block steps", ["fill ~0 99 ~-1 ~2 99 ~1 stone", "fill ~3 99 ~-1 ~4 100 ~1 stone", "fill ~5 99 ~-1 ~6 101 ~1 stone", "fill ~7 99 ~-1 ~9 102 ~1 stone"], new Vec3d(8.5, 103, 0.5)),
        new("stairs and slabs", ["fill ~0 99 ~-1 ~2 99 ~1 stone", "fill ~3 100 ~-1 ~3 100 ~1 stone_slab", "fill ~4 100 ~-1 ~4 100 ~1 stone", "fill ~5 101 ~-1 ~5 101 ~1 stone_stairs[facing=east]", "fill ~6 101 ~-1 ~9 101 ~1 stone"], new Vec3d(8.5, 102, 0.5)),
        new("two block gap", ["fill ~0 99 ~-1 ~3 99 ~1 stone", "fill ~6 99 ~-1 ~10 99 ~1 stone"], new Vec3d(8.5, 100, 0.5)),
        new("three block drop", ["fill ~0 99 ~-1 ~3 99 ~1 stone", "fill ~0 96 ~-1 ~10 96 ~1 stone"], new Vec3d(8.5, 97, 0.5)),
        new("ladder", ["fill ~0 99 ~-1 ~4 99 ~1 stone", "fill ~5 99 ~-1 ~8 104 ~1 stone", "fill ~4 100 ~0 ~4 104 ~0 ladder[facing=west]"], new Vec3d(7.5, 105, 0.5)),
        new("water crossing", ["fill ~0 97 ~-2 ~12 99 ~2 stone", "fill ~3 98 ~-1 ~8 99 ~1 water"], new Vec3d(11.5, 100, 0.5)),
        new("ice", ["fill ~0 99 ~-2 ~3 99 ~2 stone", "fill ~4 99 ~-2 ~10 99 ~2 packed_ice", "fill ~11 99 ~-2 ~18 99 ~2 stone"], new Vec3d(14.5, 100, 0.5)),
        new("soul sand", ["fill ~0 99 ~-1 ~3 99 ~1 stone", "fill ~4 99 ~-1 ~7 99 ~1 soul_sand", "fill ~8 99 ~-1 ~12 99 ~1 stone"], new Vec3d(10.5, 100, 0.5)),
        new("slime", ["fill ~0 99 ~-1 ~3 99 ~1 stone", "fill ~4 99 ~-1 ~7 99 ~1 slime_block", "fill ~8 99 ~-1 ~12 99 ~1 stone"], new Vec3d(10.5, 100, 0.5)),
        new("honey", ["fill ~0 99 ~-1 ~3 99 ~1 stone", "fill ~4 99 ~-1 ~7 99 ~1 honey_block", "fill ~8 99 ~-1 ~12 99 ~1 stone"], new Vec3d(10.5, 100, 0.5)),
        new("brittle ice", ["fill ~0 98 ~-2 ~18 98 ~2 stone", "fill ~0 99 ~-2 ~3 99 ~2 stone", "fill ~4 99 ~-2 ~10 99 ~2 brittle_ice", "fill ~11 99 ~-2 ~18 99 ~2 stone"], new Vec3d(14.5, 100, 0.5), FirstProtocol: 778),
        new("surface swim", [.. Pool], new Vec3d(1.5, 100, 0.5), Keys: [(60, Swim), (20, Forward)], Start: new Vec3d(1.5, 98.6, 0.5)),
        new("dive and surface", [.. Pool], new Vec3d(1.5, 100, 0.5), Keys: [(20, Swim), (20, Swim with { Jump = true }), (30, Idle)], Start: new Vec3d(1.5, 96, 0.5), Pitch: 25),
        new("sneak down in water", [.. Pool], new Vec3d(1.5, 100, 0.5), Keys: [(40, Sneak), (20, Sneak with { Forward = true }), (30, Jump)], Start: new Vec3d(1.5, 98.6, 0.5)),
        new("sweet berries", [Floor, "fill ~4 99 ~-1 ~7 99 ~1 grass_block", "fill ~4 100 ~-1 ~7 100 ~1 sweet_berry_bush[age=1]"], new Vec3d(1.5, 100, 0.5), Keys: [(90, Forward), (20, Forward with { Jump = true })]),
        new("powder snow", [Floor, "fill ~4 100 ~-1 ~7 101 ~1 powder_snow"], new Vec3d(1.5, 100, 0.5), Keys: [(100, Forward), (30, Forward with { Jump = true })]),
        new("fall into powder snow", [Floor, "fill ~0 100 ~-1 ~3 103 ~1 powder_snow"], new Vec3d(1.5, 100, 0.5), Keys: [(70, Idle)], Start: new Vec3d(1.5, 112, 0.5)),
        new("honey wall slide", [Floor, "fill ~3 100 ~-1 ~3 120 ~1 honey_block"], new Vec3d(1.5, 100, 0.5), Keys: [(130, Forward), (10, Idle)], Start: new Vec3d(2.2, 118, 0.5)),
        new("bed bounce", [Floor, "setblock ~1 100 ~0 white_bed[part=foot,facing=east]", "setblock ~2 100 ~0 white_bed[part=head,facing=east]"], new Vec3d(1.5, 100, 0.5), Keys: [(100, Idle)], Start: new Vec3d(1.5, 106, 0.5)),
        new("slime bounce", [Floor, "fill ~0 100 ~-1 ~3 100 ~1 slime_block"], new Vec3d(1.5, 100, 0.5), Keys: [(160, Idle)], Start: new Vec3d(1.5, 106, 0.5)),
        new("shelf mushroom bounce", [Floor, "fill ~0 100 ~-1 ~0 100 ~1 stone", "setblock ~1 100 ~0 shelf_mushroom[facing=east,age=1]"], new Vec3d(1.5, 100, 0.5), FirstProtocol: 777, Keys: [(100, Idle)], Start: new Vec3d(1.5, 106, 0.5)),
        new("rising bubble column", [.. Column("soul_sand")], new Vec3d(1.5, 100, 0.5), Keys: [(120, Idle)], Start: new Vec3d(1.5, 100, 0.5), Settles: true),
        new("sinking bubble column", [.. Column("magma_block")], new Vec3d(1.5, 100, 0.5), Keys: [(60, Idle), (40, Jump)], Start: new Vec3d(1.5, 109, 0.5), Settles: true),
        new("waterfall beside ice", [.. Waterfall("ice")], new Vec3d(1.5, 100, 0.5), Keys: [(50, Idle), (30, Jump)], Start: new Vec3d(1.5, 108, 0.5), Settles: true),
        new("waterfall beside packed ice", [.. Waterfall("packed_ice")], new Vec3d(1.5, 100, 0.5), Keys: [(50, Idle), (30, Jump)], Start: new Vec3d(1.5, 108, 0.5), Settles: true),
        new("waterfall beside honey", [.. Waterfall("honey_block")], new Vec3d(1.5, 100, 0.5), Keys: [(50, Idle), (30, Jump)], Start: new Vec3d(1.5, 108, 0.5), Settles: true),
        new("waterfall beside brittle ice", [.. Waterfall("brittle_ice")], new Vec3d(1.5, 100, 0.5), FirstProtocol: 778, Keys: [(50, Idle), (30, Jump)], Start: new Vec3d(1.5, 108, 0.5), Settles: true),
    ];

    private static string[] Pool => ["fill ~0 92 ~-3 ~22 99 ~3 stone", "fill ~1 93 ~-2 ~21 99 ~2 water"];

    private static string[] Column(string floor) => ["fill ~0 98 ~-1 ~3 110 ~1 glass", $"fill ~1 98 ~0 ~1 98 ~0 {floor}", "fill ~1 99 ~0 ~1 110 ~0 water"];

    /// <summary>A shaft of falling water. Leaves hold the water but have no full face, so only the named wall can turn the flow downwards.</summary>
    private static string[] Waterfall(string wall) => ["fill ~0 99 ~-1 ~3 112 ~1 oak_leaves[persistent=true]", "fill ~0 99 ~-1 ~3 99 ~1 stone", $"fill ~2 100 ~0 ~2 112 ~0 {wall}", "fill ~1 100 ~0 ~1 112 ~0 air", "fill ~1 112 ~0 ~1 112 ~0 water"];

    public static TheoryData<string, int> Versions => new()
    {
        { "1.21.5", 770 },
        { "26.2", 776 },
        { "26.3", 777 },
        { "26.4", 778 },
        { "26.4.1", 779 },
    };

    [NightlyTheory]
    [MemberData(nameof(Versions))]
    public async Task EveryStation_IsReachedWithoutACorrection(string versionName, int protocol)
    {
        string source = IntegrationConfig.ServerDir(versionName);
        Assert.True(Directory.Exists(source), $"Server directory for {versionName} not provisioned ({source}). Set UMPK_SERVER_ROOT.");
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));

        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(9));
        CancellationToken ct = timeout.Token;
        int port = GamePort + ((protocol - 770) * 2);
        await using LocalServer server = await LocalServer.StartAsync(source, JavaRuntimes.ForProtocol(protocol), TimeSpan.FromMinutes(3), ct, port, port + 1);
        var keys = new KeyDriver();
        await using UmpkClient client = new UmpkClientBuilder()
            .UseVersion(version!)
            .UseProfile(new GameProfile(Guid.NewGuid(), Username))
            .UseStaticRegistries(JavaGameData.Registries(protocol))
            .AddPlugin(keys)
            .Build();
        var corrections = new ConcurrentQueue<string>();
        var reports = new ConcurrentQueue<Vec3d>();
        client.PacketFrameObserved += observation =>
        {
            if (observation.DecodedPacket is ClientboundPlayerPositionPacket correction)
                corrections.Enqueue(correction.ToString()!);

            if (observation.DecodedPacket is ServerboundMovePlayerPosPacket move)
                reports.Enqueue(new Vec3d(move.X, move.Y, move.Z));

            if (observation.DecodedPacket is ServerboundMovePlayerPosRotPacket turn)
                reports.Enqueue(new Vec3d(turn.X, turn.Y, turn.Z));

        };

        await client.ConnectAsync(new ServerEndpoint("127.0.0.1", (ushort)port), ct);
        Assert.True(await client.Spawned.WaitAsync(ct));
        await server.SendConsoleAsync($"gamemode survival {Username}", ct);
        await server.SendConsoleAsync($"effect give {Username} resistance 600 4 true", ct);
        await server.SendConsoleAsync("difficulty peaceful", ct);

        var failures = new List<string>();
        for (int i = 0; i < Stations.Length; i++)
        {
            Station station = Stations[i];
            if (protocol < station.FirstProtocol)
                continue;

            var origin = new BlockPos(0, 0, i * 16);
            await server.SendConsoleAsync($"forceload add 0 {origin.Z - 8} 24 {origin.Z + 8}", ct);

            // The world has a random seed, so a hill or a tree may stand where the station goes.
            await BuildAsync(server, $"execute positioned 0 0 {origin.Z} run fill ~0 90 ~-5 ~25 122 ~5 air", ct);
            foreach (string command in station.Build)
                await BuildAsync(server, $"execute positioned 0 0 {origin.Z} run {command}", ct);

            // Water and bubble columns spread a block every five ticks.
            if (station.Settles)
                await Task.Delay(4500, ct);

            corrections.Clear();
            Vec3d start = (station.Start ?? new Vec3d(1.5, 100, 0.5)) + new Vec3d(0, 0, origin.Z);
            await server.SendConsoleAsync(Invariant($"tp {Username} {start.X} {start.Y} {start.Z} -90 {station.Pitch}"), ct);

            // A station that starts in the air or in water is already moving when the teleport is seen.
            double reach = station.Start is null ? 0.1 : 2.0;
            bool ready = await WaitUntilAsync(
                () => !corrections.IsEmpty && (client.State.Self.Position - start).Length() < reach && client.State.IsLocalChunkLoaded
                    && !client.State.World.GetBlock(new BlockPos(1, 99, origin.Z)).IsAir,
                ct);
            if (!ready)
            {
                failures.Add($"{station.Name}: the start never became usable at {client.State.Self.Position}");
                continue;
            }

            if (station.Start is null)
                await Task.Delay(300, ct);

            corrections.Clear();
            int logBefore = server.LogText.Length;
            Vec3d target = station.Target + new Vec3d(0, 0, origin.Z);
            string outcome;
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(TimeSpan.FromSeconds(25));
                if (station.Keys is { } script)
                {
                    await keys.HoldAsync(script, limit.Token);
                    outcome = "Held";
                }
                else
                {
                    MoveResult result = await client.Navigation.MoveToVerifiedAsync(target, limit.Token);
                    outcome = result.Outcome.ToString();
                    if (!result.Reached)
                        failures.Add($"{station.Name}: {result}");

                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                outcome = ex.GetType().Name;
                failures.Add($"{station.Name}: {ex.GetType().Name}: {ex.Message} at {client.State.Self.Position}");
            }

            await Task.Delay(500, ct);
            Vec3d actual = await ServerPositionAsync(server, ct);
            Vec3d believed = client.State.Self.Position;
            output.WriteLine($"[{protocol}] {station.Name}: {outcome} client={believed} server={actual} corrections={corrections.Count}");

            // A floating or bouncing body keeps moving while the server answers, so the answer may be any of the last second's reports.
            if ((actual - believed).Length() > 0.01 && !reports.TakeLast(20).Any(report => (actual - report).Length() < 0.001))
                failures.Add($"{station.Name}: the client is at {believed}, the server has {actual}");
            if (!corrections.IsEmpty)
                failures.Add($"{station.Name}: {corrections.Count} corrections, first {corrections.First()}");
            if (MovementWarning().Match(server.LogText, logBefore) is { Success: true } warning)
                failures.Add($"{station.Name}: {warning.Value}");

        }

        Assert.True(failures.Count == 0, string.Join('\n', failures));
        Assert.Equal(ClientStatus.Playing, client.Status);
    }

    /// <summary>Runs one building command and waits for its answer. A forced chunk takes a moment to load, so the command is repeated until it is.</summary>
    private static async Task BuildAsync(LocalServer server, string command, CancellationToken ct)
    {
        while (true)
        {
            int before = server.LogText.Length;
            await server.SendConsoleAsync(command, ct);
            Match match = Match.Empty;
            Assert.True(await WaitUntilAsync(() => (match = BuildAnswer().Match(server.LogText, before)).Success, ct), $"The server did not answer: {command}");
            if (!match.Value.Contains("not loaded", StringComparison.Ordinal))
                return;

            await Task.Delay(200, ct);
        }
    }

    private static async Task<Vec3d> ServerPositionAsync(LocalServer server, CancellationToken ct)
    {
        int before = server.LogText.Length;
        await server.SendConsoleAsync($"data get entity {Username} Pos", ct);
        Match match = Match.Empty;
        Assert.True(await WaitUntilAsync(() => (match = PositionAnswer().Match(server.LogText, before)).Success, ct), "The server did not report the player's position.");
        return new Vec3d(Number(1), Number(2), Number(3));

        double Number(int group) => double.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> condition, CancellationToken ct)
    {
        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
                return false;

            await Task.Delay(50, ct);
        }

        return true;
    }

    private static string Invariant(FormattableString text) => FormattableString.Invariant(text);

    [GeneratedRegex(@"entity data: \[(-?[\d.E-]+)d, (-?[\d.E-]+)d, (-?[\d.E-]+)d\]")]
    private static partial Regex PositionAnswer();

    [GeneratedRegex("Successfully filled|No blocks were filled|Changed the block|Could not set the block|not loaded")]
    private static partial Regex BuildAnswer();

    [GeneratedRegex("[^\n]*moved (too quickly|wrongly)[^\n]*")]
    private static partial Regex MovementWarning();

    /// <summary>One course. Without <paramref name="Keys"/> the navigator walks to <paramref name="Target"/>. With them, the listed keys are held for the given ticks and only the server's view of the result counts.</summary>
    private sealed record Station(
        string Name, string[] Build, Vec3d Target, int FirstProtocol = 0, (int Ticks, MovementInput Input)[]? Keys = null, Vec3d? Start = null, float Pitch = 0, bool Settles = false);

    /// <summary>Holds scripted keys on the session clock, in place of the idle step.</summary>
    /// <remarks>The client has no public surface for raw keys, so this reaches the same engine step that navigation uses.</remarks>
    private sealed class KeyDriver : IClientPlugin
    {
        private readonly ConcurrentQueue<MovementInput> _pending = new();
        private ClientPluginContext? _context;
        private IMovementLease? _lease;
        private TaskCompletionSource? _done;

        public string Id => "course-keys";

        public void Attach(ClientPluginContext context)
        {
            _context = context;
            context.Scheduler.OnTick(Tick);
        }

        public async Task HoldAsync((int Ticks, MovementInput Input)[] keys, CancellationToken ct)
        {
            _done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            foreach ((int ticks, MovementInput input) in keys)
                for (int i = 0; i < ticks; i++)
                    _pending.Enqueue(input);

            await _done.Task.WaitAsync(ct);
        }

        private void Tick()
        {
            if (!_pending.TryDequeue(out MovementInput input))
            {
                _lease?.Dispose();
                _lease = null;
                _done?.TrySetResult();
                return;
            }

            _lease ??= _context!.TryAcquireMovement("course") ?? throw new InvalidOperationException("Movement is already owned.");
            object physics = typeof(UmpkClient).GetField("_physics", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_context!.Client)!;
            physics.GetType().GetMethod("ApplyInput", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(physics, [input]);
        }
    }
}
