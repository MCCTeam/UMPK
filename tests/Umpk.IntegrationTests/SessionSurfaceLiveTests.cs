using System.Globalization;
using System.Text.RegularExpressions;
using Umpk.Client;
using Umpk.Client.Events;
using Umpk.Data.Java;
using Umpk.Game.Entities;
using Umpk.Game.Items;
using Umpk.Geometry;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Packets;
using Umpk.Protocol.Java.Transport;
using Xunit;
using Xunit.Abstractions;

namespace Umpk.IntegrationTests;

/// <summary>Against real vanilla servers: the connection properties of the status and login handshakes, the code of conduct, item pickup and explosion knockback.</summary>
[Collection(LiveServerCollection.Name)]
public sealed partial class SessionSurfaceLiveTests(ITestOutputHelper output)
{
    private const string Username = "UmpkSurface";
    private const string AllowedId = "umpk-allowed";
    private const string Contact = "operator@example.test";
    private const string Conduct = "Be kind.\nNo griefing.";
    private const int FirstPropertiesProtocol = 778;
    private const int FirstShrinkingPickupProtocol = 735;
    private const int FirstItemComponentsProtocol = 766;
    private const int FirstLowercaseFuseProtocol = 765;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    public static TheoryData<string, int> HandshakeVersions => new()
    {
        { "26.3", 777 },
        { "26.4", 778 },
        { "26.4.1", 779 },
    };

    public static TheoryData<string, int> PickupVersions => new()
    {
        { "1.15.2", 578 },
        { "1.16.5", 754 },
        { "1.21.11", 774 },
        { "26.3", 777 },
        { "26.4", 778 },
        { "26.4.1", 779 },
    };

    public static TheoryData<string, int> ExplosionVersions => new()
    {
        { "1.16.5", 754 },
        { "1.21.11", 774 },
        { "26.3", 777 },
        { "26.4", 778 },
    };

    /// <summary>From 26.4 <c>allowed-connection-ids</c> closes every connection without a listed <c>_id</c>, before the server looks at the intention. 26.3 has no such setting and ignores what follows the host.</summary>
    [NightlyTheory]
    [MemberData(nameof(HandshakeVersions))]
    public async Task ConnectionIdGatesTheStatusPingAndTheLogin(string release, int protocol)
    {
        using var budget = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        CancellationToken ct = budget.Token;
        await using LocalServer server = await StartAsync(release, protocol, ct, $"allowed-connection-ids={AllowedId},other", $"status-contact-details={Contact}");
        bool gated = protocol >= FirstPropertiesProtocol;
        ServerEndpoint plain = ServerEndpoint.Parse($"127.0.0.1:{server.ServerPort}");
        ServerEndpoint allowed = ServerEndpoint.Parse($"{AllowedId}@127.0.0.1:{server.ServerPort}?key=a+b");
        ServerEndpoint refused = ServerEndpoint.Parse($"stranger@127.0.0.1:{server.ServerPort}");

        // A server that has just reported "Done" still closes status pings until it has built its first status, so the refusals below mean something only after one answered ping.
        ServerStatus? status = null;
        for (DateTime deadline = DateTime.UtcNow + Patience; status is null; await Task.Delay(100, ct))
        {
            try
            {
                status = await PingAsync(allowed, ct);
            }
            catch (ConnectionClosedException) when (DateTime.UtcNow < deadline)
            {
            }
        }

        foreach (ServerEndpoint endpoint in new[] { plain, refused })
        {
            Exception? ping = await Record.ExceptionAsync(() => PingAsync(endpoint, ct));
            Exception? login = await Record.ExceptionAsync(() => JoinAsync(endpoint, protocol, policies: null, ct));
            output.WriteLine($"[{protocol}] id={endpoint.Properties?["_id"] ?? "none"} ping={ping?.GetType().Name ?? "answered"} login={login?.GetType().Name ?? "joined"}");
            if (gated)
            {
                Assert.IsType<ConnectionClosedException>(ping);
                Assert.IsType<ConnectionClosedException>(login);
            }
            else
            {
                Assert.Null(ping);
                Assert.Null(login);
            }
        }

        status = await PingAsync(allowed, ct);
        Assert.Equal(protocol, status.Protocol);
        Assert.Equal(gated ? Contact : null, status.Contact);
        VersionNegotiation detected = await new ServerVersionNegotiator().DetectAsync(allowed, ct: ct);
        Assert.Equal(protocol, detected.Version?.Version.Protocol);
        await JoinAsync(allowed, protocol, policies: null, ct);
        output.WriteLine($"[{protocol}] id={AllowedId} ping=answered contact={status.Contact ?? "none"} login=joined");
    }

    [NightlyTheory]
    [MemberData(nameof(HandshakeVersions))]
    public async Task CodeOfConductMustBeAcceptedToJoin(string release, int protocol)
    {
        using var budget = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        CancellationToken ct = budget.Token;
        await using LocalServer server = await StartAsync(release, protocol, ct, "enable-code-of-conduct=true");
        ServerEndpoint endpoint = ServerEndpoint.Parse($"127.0.0.1:{server.ServerPort}");

        ConnectionClosedException noPolicy = await Assert.ThrowsAsync<ConnectionClosedException>(() => JoinAsync(endpoint, protocol, policies: null, ct));
        ConnectionClosedException declined = await Assert.ThrowsAsync<ConnectionClosedException>(
            () => JoinAsync(endpoint, protocol, static policies => policies.CodeOfConduct = new(static (_, _) => ValueTask.FromResult(false)), ct));
        Assert.Equal(Conduct, noPolicy.CodeOfConduct);
        Assert.Equal(Conduct, declined.CodeOfConduct);
        Assert.DoesNotContain("joined the game", server.LogText, StringComparison.Ordinal);

        string? shown = null;
        Exception? refusedJoin = await Record.ExceptionAsync(() => JoinAsync(endpoint, protocol, policies => policies.CodeOfConduct = new(async (text, token) =>
        {
            shown = text;

            // Vanilla sends a keep-alive in configuration every 15 seconds and drops the client that leaves one unanswered for another 15.
            await Task.Delay(TimeSpan.FromSeconds(35), token);
            return true;
        }), ct));
        Assert.True(refusedJoin is null, $"{refusedJoin}\n{server.LogText}");
        Assert.Equal(Conduct, shown);
        Assert.Contains($"{Username} joined the game", server.LogText, StringComparison.Ordinal);
        output.WriteLine($"[{protocol}] default and declining policies were refused, the accepting one joined after 35 seconds");
    }

    /// <summary>A player with room for 4 of 64 stones takes them without any packet, so the server's stack is then smaller than the client's. The full pickup that follows reports 60, which leaves 4 on the client from 1.16 and removes the entity before.</summary>
    [NightlyTheory]
    [MemberData(nameof(PickupVersions))]
    public async Task PickupAfterAPartialPickupFollowsTheEra(string release, int protocol)
    {
        using var budget = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        CancellationToken ct = budget.Token;
        await using LocalServer server = await StartAsync(release, protocol, ct, "difficulty=peaceful");
        await using UmpkClient client = Build(protocol, physics: true, policies: null);
        await JoinOnPlatformAsync(client, server, ct);
        await server.SendConsoleAsync($"gamemode survival {Username}", ct);
        await server.SendConsoleAsync($"give {Username} minecraft:dirt 2240", ct);
        await server.SendConsoleAsync($"give {Username} minecraft:stone 60", ct);
        await server.SendConsoleAsync($"execute at {Username} run kill @e[type=minecraft:item]", ct);

        var taken = new TaskCompletionSource<(int? Amount, int? Left)>(TaskCreationOptions.RunContinuationsAsynchronously);
        int item = 0;
        using IDisposable pickups = client.Events.Subscribe<PacketReceived>(received =>
        {
            // The event follows the appliers, so the store already shows the effect of this packet.
            if (received.Packet is ClientboundTakeItemEntityPacket take && take.ItemEntityId == Volatile.Read(ref item))
                taken.TrySetResult((take.Amount, StackOf(client.State.Entities.Get(take.ItemEntityId))));
        });

        string count = protocol >= FirstItemComponentsProtocol ? "count:64" : "Count:64b";

        // The delay lets the client see the full stack before the player can touch it.
        await server.SendConsoleAsync($"execute at {Username} run summon minecraft:item ~ ~ ~ {{Tags:[\"pick\"],PickupDelay:40s,Item:{{id:\"minecraft:stone\",{count}}}}}", ct);
        Entity found = await WaitForAsync(client, () => client.State.Entities.All.FirstOrDefault(static e => StackOf(e) == 64), ct);
        Volatile.Write(ref item, found.Id);
        string query = $"data get entity @e[tag=pick,limit=1] {(protocol >= FirstItemComponentsProtocol ? "Item.count" : "Item.Count")}";

        DateTime deadline = DateTime.UtcNow + Patience;
        while (int.Parse(NumberField().Match(await AskAsync(server, query, ct)).Groups[1].Value, CultureInfo.InvariantCulture) is var onServer && onServer != 60)
        {
            Assert.True(onServer == 64 && DateTime.UtcNow < deadline, $"The server's stack is {onServer}, not 60.");
            await Task.Delay(100, ct);
        }

        Assert.Equal(64, await client.InvokeAsync(_ => StackOf(client.State.Entities.Get(found.Id)), ct));
        Assert.False(taken.Task.IsCompleted);

        await server.SendConsoleAsync($"clear {Username} minecraft:dirt 64", ct);
        (int? amount, int? left) = await taken.Task.WaitAsync(Patience, ct);
        output.WriteLine($"[{protocol}] server=60 client=64 taken={amount} left on the client={left?.ToString(CultureInfo.InvariantCulture) ?? "removed"}");
        Assert.Equal(60, amount);
        Assert.Equal(protocol >= FirstShrinkingPickupProtocol ? 4 : null, left);
        await WaitForAsync(client, () => client.State.Entities.Get(found.Id) is null ? client : null, ct);
        await client.DisconnectAsync(CancellationToken.None);
    }

    /// <summary>A creative player takes no damage, so the server sends no motion packet after the blast: what moves the player is the knockback of the explosion packet, or from 26.4 the impulse that replaced it.</summary>
    [NightlyTheory]
    [MemberData(nameof(ExplosionVersions))]
    public async Task ExplosionPushesThePlayer(string release, int protocol)
    {
        using var budget = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        CancellationToken ct = budget.Token;
        await using LocalServer server = await StartAsync(release, protocol, ct, "difficulty=peaceful");
        await using UmpkClient client = Build(protocol, physics: true, policies: null);
        await JoinOnPlatformAsync(client, server, ct);

        var pushed = new TaskCompletionSource<(Vec3d Knockback, Vec3d Velocity)>(TaskCreationOptions.RunContinuationsAsynchronously);
        int motions = 0;
        using IDisposable blasts = client.Events.Subscribe<PacketReceived>(received =>
        {
            switch (received.Packet)
            {
                case ClientboundExplodePacket explode when protocol < FirstPropertiesProtocol:
                    pushed.TrySetResult((explode.Knockback ?? new Vec3d(explode.LegacyMotionX, explode.LegacyMotionY, explode.LegacyMotionZ), client.State.Self.Velocity));
                    break;
                case ClientboundAddEntityMotionPacket impulse when impulse.EntityId == client.State.Self.EntityId:
                    // The player stood still, so the velocity after the impulse is the impulse.
                    pushed.TrySetResult((client.State.Self.Velocity, client.State.Self.Velocity));
                    break;
                case ClientboundSetEntityMotionPacket motion when motion.EntityId == client.State.Self.EntityId:
                    Interlocked.Increment(ref motions);
                    break;
            }
        });

        await server.SendConsoleAsync($"summon minecraft:tnt 2.5 201 0.5 {{{(protocol >= FirstLowercaseFuseProtocol ? "fuse" : "Fuse")}:0s}}", ct);
        (Vec3d knockback, Vec3d velocity) = await pushed.Task.WaitAsync(Patience, ct);
        await WaitForAsync(client, () => client.State.Self.OnGround && client.State.Self.Position.X < 0 ? client : null, ct);
        MatchCollection position = NumberField().Matches(await AskAsync(server, $"data get entity {Username} Pos", ct));
        double x = double.Parse(position[0].Groups[1].Value, CultureInfo.InvariantCulture);
        output.WriteLine($"[{protocol}] knockback={knockback} velocity={velocity} motionPackets={motions} serverX={x:F3}");

        Assert.True(knockback.X < -0.1, $"The blast did not push west: {knockback}");
        Assert.Equal(knockback.X, velocity.X);
        Assert.Equal(knockback.Z, velocity.Z);
        Assert.Equal(0, motions);
        Assert.True(x < 0, $"The server still has the player at x={x}.");
        await client.DisconnectAsync(CancellationToken.None);
    }

    private static Task<ServerStatus> PingAsync(ServerEndpoint endpoint, CancellationToken ct) =>
        JavaStatus.QueryAsync(endpoint, new JavaStatusOptions { Timeout = TimeSpan.FromSeconds(20) }, ct, DnsSrvResolver.Passthrough, factory: null);

    private static async Task JoinAsync(ServerEndpoint endpoint, int protocol, Action<ClientPolicies>? policies, CancellationToken ct)
    {
        await using UmpkClient client = Build(protocol, physics: false, policies);
        Assert.True(await client.ConnectAndWaitForSpawnAsync(endpoint, ct));
        await client.DisconnectAsync(CancellationToken.None);
    }

    /// <summary>Joins and stands on a flat platform away from the terrain. The client must send its position: the server starts to show an entity in a chunk it sent late only when the player moves or reports a position.</summary>
    private static async Task JoinOnPlatformAsync(UmpkClient client, LocalServer server, CancellationToken ct)
    {
        Assert.True(await client.ConnectAndWaitForSpawnAsync(ServerEndpoint.Parse($"127.0.0.1:{server.ServerPort}"), ct));
        await server.SendConsoleAsync("forceload add -16 -16 15 15", ct);
        await server.SendConsoleAsync("fill -15 200 -15 15 200 15 minecraft:obsidian", ct);
        await server.SendConsoleAsync($"tp {Username} 0.5 201 0.5", ct);
        await WaitForAsync(client, () => client.State.Self is { OnGround: true } self && self.Position == new Vec3d(0.5, 201, 0.5) ? client : null, ct);
    }

    private static UmpkClient Build(int protocol, bool physics, Action<ClientPolicies>? policies)
    {
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
        return new UmpkClientBuilder()
            .UseVersion(version!)
            .UseProfile(new GameProfile(Guid.NewGuid(), Username))
            .UseStaticRegistries(JavaGameData.Registries(protocol))
            .ConfigurePolicies(policies ?? (static _ => { }))
            .ConfigureFeatures(features => { features.Physics = physics; features.Pathfinding = false; })
            .ConfigureOptions(options => options.AutoSendPosition = physics)
            .Build();
    }

    private static Task<LocalServer> StartAsync(string release, int protocol, CancellationToken ct, params string[] properties)
    {
        string source = IntegrationConfig.ServerDir(release);
        Assert.True(Directory.Exists(source), $"Server directory for {release} not provisioned ({source}). Set UMPK_SERVER_ROOT.");
        return LocalServer.StartAsync(
            source, JavaRuntimes.ForProtocol(protocol), TimeSpan.FromMinutes(3), ct, port: 25680, rconPort: 25681,
            directory =>
            {
                File.AppendAllLines(Path.Combine(directory, "server.properties"), [string.Empty, .. properties]);
                string folder = Path.Combine(directory, "codeofconduct");
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "en_us.txt"), Conduct);
            });
    }

    private static async Task<string> AskAsync(LocalServer server, string command, CancellationToken ct)
    {
        const string marker = "has the following entity data: ";
        int before = server.LogText.Length;
        await server.SendConsoleAsync(command, ct);
        DateTime deadline = DateTime.UtcNow + Patience;
        while (true)
        {
            string log = server.LogText;
            int answer = log.IndexOf(marker, before, StringComparison.Ordinal);
            int end = answer < 0 ? -1 : log.IndexOf('\n', answer);
            if (end >= 0)
                return log[(answer + marker.Length)..end];

            Assert.True(DateTime.UtcNow < deadline, $"No answer to '{command}'.\n{log[^Math.Min(2_000, log.Length)..]}");
            await Task.Delay(50, ct);
        }
    }

    // The probe reads session state, so it runs on the client's own loop.
    private static async Task<T> WaitForAsync<T>(UmpkClient client, Func<T?> probe, CancellationToken ct)
        where T : class
    {
        DateTime deadline = DateTime.UtcNow + Patience;
        while (true)
        {
            if (await client.InvokeAsync(_ => probe(), ct) is { } found)
                return found;

            if (DateTime.UtcNow >= deadline)
            {
                string entities = await client.InvokeAsync(_ => string.Join("; ", client.State.Entities.All.Select(static e => $"{e.Id} {e.Type.Id} {e.Position} x{StackOf(e)} {e.CarriedItem?.GetType().Name}")), ct);
                Assert.Fail($"The expected state did not arrive; status {client.Status}, position {client.State.Self.Position}, entities: {entities}");
            }

            await Task.Delay(50, ct);
        }
    }

    private static int? StackOf(Entity? entity) => entity?.CarriedItem is ItemStack stack ? stack.Count : null;

    [GeneratedRegex(@"(-?\d+(?:\.\d+)?)")]
    private static partial Regex NumberField();
}
