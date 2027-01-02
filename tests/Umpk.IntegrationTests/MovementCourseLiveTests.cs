using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using Umpk.Client;
using Umpk.Client.Navigation;
using Umpk.Data.Java;
using Umpk.Geometry;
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
    ];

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

        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(6));
        CancellationToken ct = timeout.Token;
        int port = GamePort + ((protocol - 770) * 2);
        await using LocalServer server = await LocalServer.StartAsync(source, JavaRuntimes.ForProtocol(protocol), TimeSpan.FromMinutes(3), ct, port, port + 1);
        await using UmpkClient client = new UmpkClientBuilder()
            .UseVersion(version!)
            .UseProfile(new GameProfile(Guid.NewGuid(), Username))
            .UseStaticRegistries(JavaGameData.Registries(protocol))
            .Build();
        var corrections = new ConcurrentQueue<string>();
        client.PacketFrameObserved += observation =>
        {
            if (observation.DecodedPacket is ClientboundPlayerPositionPacket correction)
                corrections.Enqueue(correction.ToString()!);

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
            foreach (string command in station.Build)
                await server.SendConsoleAsync($"execute positioned 0 0 {origin.Z} run {command}", ct);

            corrections.Clear();
            await server.SendConsoleAsync(Invariant($"tp {Username} 1.5 100 {origin.Z + 0.5} -90 0"), ct);
            var start = new Vec3d(1.5, 100, origin.Z + 0.5);
            bool ready = await WaitUntilAsync(
                () => !corrections.IsEmpty && (client.State.Self.Position - start).Length() < 0.1 && client.State.IsLocalChunkLoaded
                    && !client.State.World.GetBlock(new BlockPos(1, 99, origin.Z)).IsAir,
                ct);
            if (!ready)
            {
                failures.Add($"{station.Name}: the start never became usable at {client.State.Self.Position}");
                continue;
            }

            await Task.Delay(300, ct);
            corrections.Clear();
            int logBefore = server.LogText.Length;
            Vec3d target = station.Target + new Vec3d(0, 0, origin.Z);
            string outcome;
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(TimeSpan.FromSeconds(25));
                MoveResult result = await client.Navigation.MoveToVerifiedAsync(target, limit.Token);
                outcome = result.Outcome.ToString();
                if (!result.Reached)
                    failures.Add($"{station.Name}: {result}");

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
            if ((actual - believed).Length() > 0.01)
                failures.Add($"{station.Name}: the client is at {believed}, the server has {actual}");
            if (!corrections.IsEmpty)
                failures.Add($"{station.Name}: {corrections.Count} corrections, first {corrections.First()}");
            if (MovementWarning().Match(server.LogText, logBefore) is { Success: true } warning)
                failures.Add($"{station.Name}: {warning.Value}");

        }

        Assert.True(failures.Count == 0, string.Join('\n', failures));
        Assert.Equal(ClientStatus.Playing, client.Status);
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

    [GeneratedRegex("[^\n]*moved (too quickly|wrongly)[^\n]*")]
    private static partial Regex MovementWarning();

    private sealed record Station(string Name, string[] Build, Vec3d Target, int FirstProtocol = 0);
}
