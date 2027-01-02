using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Umpk.Client;
using Umpk.Client.Events;
using Umpk.Data.Java;
using Umpk.Game.Entities;
using Umpk.Game.Players;
using Umpk.Geometry;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Packets;
using Xunit;
using Xunit.Abstractions;

namespace Umpk.IntegrationTests;

/// <summary>Drives the public player actions against a vanilla server and judges each outcome from the server console: entity data, selectors, statistics and log lines.</summary>
/// <remarks>Every step runs even after an earlier one fails, so one run reports the whole matrix for a release. <c>UMPK_LIFECYCLE_RELEASES</c> and <c>UMPK_LIFECYCLE_STEPS</c> narrow a run.</remarks>
[Collection(LiveServerCollection.Name)]
public sealed class PlayerLifecycleLiveTests(ITestOutputHelper output)
{
    private const int BasePort = 25_850;

    private static readonly (string Release, int Protocol)[] Releases =
    [
        ("26.4.1", 779), ("26.4", 778), ("26.3", 777), ("1.21.11", 774), ("1.20.4", 765), ("1.16.5", 754), ("1.12.2", 340), ("1.8.9", 47),
    ];

    public static TheoryData<string, int> Legs
    {
        get
        {
            var data = new TheoryData<string, int>();
            string? filter = Environment.GetEnvironmentVariable("UMPK_LIFECYCLE_RELEASES");
            foreach ((string release, int protocol) in Releases)
                if (string.IsNullOrWhiteSpace(filter) || filter.Split(',').Contains(release))
                    data.Add(release, protocol);

            return data;
        }
    }

    private const string TitleGap = "the combined title packet of 1.9 to 1.16 has no decoder yet";

    private static readonly Step[] Steps =
    [
        new("game-mode", 0, null, r => r.GameModesAsync()),
        new("death-respawn", 0, null, r => r.DeathAndRespawnAsync()),
        new("sneak", 0, null, r => r.SneakAsync()),
        new("sprint", 0, null, r => r.SprintAsync()),
        new("attack-cooldown", 0, null, r => r.AttackAsync()),
        new("shear", 0, null, r => r.ShearAsync()),
        new("feed", 0, null, r => r.FeedAsync()),
        new("ride-pig", 0, null, r => r.RideAsync("pig")),
        new("ride-boat", 0, null, r => r.RideAsync("boat")),
        new("ride-minecart", 0, null, r => r.RideAsync("minecart")),
        new("sleep", 0, null, r => r.SleepAsync()),
        new("eat", 0, null, r => r.EatAsync()),
        new("drink-milk", 0, null, r => r.DrinkAsync()),
        new("shoot-bow-walking", 0, null, r => r.ShootWhileWalkingAsync()),
        new("eat-walking", 0, null, r => r.EatWhileWalkingAsync()),
        new("spectator-teleport", 0, null, r => r.SpectatorTeleportAsync()),
        new("command-block", 393, "UpdateCommandBlockAsync is 1.13+; older releases use a plugin channel", r => r.CommandBlockAsync()),
        new("speed-effect", 0, null, r => r.SpeedAsync()),
        new("jump-boost", 0, null, r => r.JumpBoostAsync()),
        new("slow-falling", 393, "slow_falling was added in 1.13", r => r.SlowFallingAsync()),
        new("levitation", 107, "levitation was added in 1.9", r => r.LevitationAsync()),
        new("speed-attribute", 735, "the attribute command was added in 1.16", r => r.AttributeAsync()),
        new("world-border", 0, null, r => r.BorderAsync()),
        new("time-weather", 0, null, r => r.TimeWeatherAsync()),
        new("experience", 0, null, r => r.ExperienceAsync()),
        new("title", 0, null, r => r.TitleAsync()) { Gap = protocol => protocol is >= 107 and < 755 ? TitleGap : null },
        new("action-bar", 315, "title actionbar was added in 1.11", r => r.ActionBarAsync()) { Gap = protocol => protocol < 755 ? TitleGap : null },
        new("boss-bar", 393, "the bossbar command was added in 1.13", r => r.BossBarAsync()),
        new("scoreboard-team", 0, null, r => r.ScoreboardAsync()),
        new("dimension-command", 735, "execute in <dimension> with run tp needs 1.16 here", r => r.DimensionCommandAsync()),
        new("nether-portal", 0, null, r => r.PortalAsync()),
        new("kick-reconnect", 0, null, r => r.KickReconnectAsync()),
        new("transfer", 766, "transfer packets were added in 1.20.5", r => r.TransferAsync()),
        new("cookies", int.MaxValue, "no vanilla console command stores or requests a cookie", _ => Task.CompletedTask),
    ];

    [NightlyTheory]
    [MemberData(nameof(Legs))]
    public async Task PlayerActionsHaveServerSideOutcomes(string release, int protocol)
    {
        string source = IntegrationConfig.ServerDir(release);
        Assert.True(Directory.Exists(source), $"Server directory for {release} not provisioned ({source}). Set UMPK_SERVER_ROOT.");
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));

        int port = BasePort + (Array.IndexOf(Releases, (release, protocol)) * 2);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(15));
        await using LocalServer server = await LocalServer.StartAsync(source, JavaRuntimes.ForProtocol(protocol), TimeSpan.FromMinutes(4), timeout.Token, port, port + 1,
            directory => Configure(directory, protocol));
        await using var run = new Run(server, version!, protocol, port, timeout.Token);
        await run.ConnectAsync();
        await run.PrepareWorldAsync();

        string? only = Environment.GetEnvironmentVariable("UMPK_LIFECYCLE_STEPS");
        var results = new List<string>();
        var failures = new List<string>();
        foreach (Step step in Steps)
        {
            if (!string.IsNullOrWhiteSpace(only) && !only.Split(',').Contains(step.Name))
                continue;

            if (protocol < step.FirstProtocol)
            {
                results.Add($"{release} | {step.Name} | SKIP | {step.SkipReason}");
                continue;
            }

            if (step.Gap?.Invoke(protocol) is { } gap)
            {
                results.Add($"{release} | {step.Name} | SKIP | {gap}");
                continue;
            }

            var watch = Stopwatch.StartNew();
            try
            {
                await run.ResetAsync();
                await step.Body(run).WaitAsync(TimeSpan.FromSeconds(90), timeout.Token);
                results.Add($"{release} | {step.Name} | PASS | {watch.Elapsed.TotalSeconds:0.0}s {run.Note}");
            }
            catch (Exception error) when (!timeout.IsCancellationRequested)
            {
                string where = string.Join(" < ", (error.StackTrace ?? string.Empty).Split('\n').Where(line => line.Contains("PlayerLifecycleLiveTests.cs", StringComparison.Ordinal)).Select(line => line[(line.LastIndexOf(':') + 1)..].Trim()));
                string line = $"{release} | {step.Name} | FAIL | {error.GetType().Name}: {error.Message.ReplaceLineEndings(" ")} at {where} status={run.Client.Status} lastDisconnect={run.Client.LastDisconnect?.Reason} {run.Client.LastDisconnect?.Fault?.Message}";
                line += " note=" + run.Note;
                results.Add(line);
                failures.Add(line);
            }

            output.WriteLine(results[^1]);
            await WriteEvidenceAsync(release, results, server);
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private static async Task WriteEvidenceAsync(string release, List<string> results, LocalServer server)
    {
        if (Environment.GetEnvironmentVariable("UMPK_LIFECYCLE_EVIDENCE") is not { Length: > 0 } evidence)
            return;

        Directory.CreateDirectory(evidence);
        await File.WriteAllLinesAsync(Path.Combine(evidence, release + "-results.txt"), results);
        await File.WriteAllTextAsync(Path.Combine(evidence, release + "-server.log"), server.LogText);
    }

    private static void Configure(string directory, int protocol)
    {
        string path = Path.Combine(directory, "server.properties");
        var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : [];
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["level-type"] = protocol < 735 ? "FLAT" : "flat",
            ["generate-structures"] = "false",
            ["allow-nether"] = "true",
            ["enable-command-block"] = "true",
            ["accepts-transfers"] = "true",
            ["gamemode"] = protocol < 477 ? "0" : "survival",
            ["difficulty"] = protocol < 477 ? "0" : "peaceful",
            ["pvp"] = "true",
        };
        lines.RemoveAll(line => values.Keys.Any(key => line.StartsWith(key + "=", StringComparison.Ordinal)));
        lines.AddRange(values.Select(pair => pair.Key + "=" + pair.Value));
        File.WriteAllLines(path, lines);
    }

    private sealed record Step(string Name, int FirstProtocol, string? SkipReason, Func<Run, Task> Body)
    {
        public Func<int, string?>? Gap { get; init; }
    }

    private sealed class Run(LocalServer server, JavaVersion version, int protocol, int port, CancellationToken ct) : IAsyncDisposable
    {
        private const string Name = "UmpkLife";
        private const int Floor = 100;

        private static readonly Guid NameId = Guid.Parse("5b1f0d3e-7b1a-4c55-9f55-0f1c2d3e4f50");
        private static readonly Guid OtherId = Guid.Parse("5b1f0d3e-7b1a-4c55-9f55-0f1c2d3e4f51");
        private readonly ConcurrentQueue<object> _packets = new();
        private readonly ConcurrentQueue<object> _events = new();
        private int _sync;

        public UmpkClient Client { get; private set; } = null!;

        public string Note { get; private set; } = string.Empty;

        private bool Modern => protocol >= 393;

        private static Vec3d Home => new(0.5, Floor, 0.5);

        private ServerEndpoint Endpoint => new("127.0.0.1", (ushort)port);

        public async ValueTask DisposeAsync()
        {
            if (Client is not null)
                await Client.DisposeAsync();

        }

        private UmpkClient Build(string name) => new UmpkClientBuilder()
            .UseVersion(version)
            .UseProfile(new GameProfile(name == Name ? NameId : OtherId, name))
            .UseStaticRegistries(JavaGameData.Registries(protocol))
            .ConfigureFeatures(f => { f.Physics = true; f.Pathfinding = true; })
            .Build();

        public async Task ConnectAsync()
        {
            if (Client is null)
            {
                Client = Build(Name);
                Client.PacketFrameObserved += observation =>
                {
                    if (observation.DecodedPacket is { } packet)
                        _packets.Enqueue(packet);

                };
            }

            await Client.ConnectAsync(Endpoint, ct);
            Client.Events.Subscribe<TitleChanged>(e => _events.Enqueue(e));
            Client.Events.Subscribe<SubtitleChanged>(e => _events.Enqueue(e));
            Client.Events.Subscribe<ActionBarChanged>(e => _events.Enqueue(e));
            await Until(c => c.State.Self.IsLoaded, "join");
        }

        public async Task PrepareWorldAsync()
        {
            await Console(Modern ? $"gamemode creative {Name}" : $"gamemode 1 {Name}");
            await Console($"tp {Name} 0.5 {Floor + 5} 0.5");
            await Task.Delay(1500, ct);
            await Console($"fill -30 {Floor - 1} -30 30 {Floor - 1} 30 stone");
            // Land while still in creative: the server keeps the fall distance of the drop through a teleport.
            await TeleportAsync(new Vec3d(0.5, Floor + 1, 0.5), settle: false);
            await Task.Delay(1500, ct);
            await Console(protocol >= 774 ? "gamerule spawn_mobs false" : "gamerule doMobSpawning false");
            await Console(protocol >= 774 ? "gamerule advance_time false" : "gamerule doDaylightCycle false");
            await Console(protocol >= 774 ? "gamerule advance_weather false" : "gamerule doWeatherCycle false");
            await Console(protocol >= 774 ? "gamerule respawn_radius 0" : "gamerule spawnRadius 0");
            await Console($"setworldspawn 0 {Floor} 0");
        }

        public async Task ResetAsync()
        {
            Note = string.Empty;
            if (Client.Status != ClientStatus.Playing)
                await ConnectAsync();

            bool elsewhere = await Read(c => c.State.Self.Health <= 0 || c.State.World.Dimension.DimensionName != Identifier.Minecraft("overworld"));
            if (elsewhere)
            {
                if (await Read(c => c.State.Self.Health > 0))
                    await Console($"kill {Name}");

                await Until(c => c.State.Self.Health <= 0, "reset death");
                await Client.Actions.Session.RespawnAsync(ct);
                await Until(c => c.State.Self.Health > 0 && c.State.IsLocalChunkLoaded, "reset respawn");
            }

            await Client.Actions.Movement.SetSneakingAsync(false, ct);
            await Client.Actions.Movement.SetSprintingAsync(false, ct);
            // A step can leave a creative player falling below the platform, and the server keeps that fall distance through a teleport, so land before survival.
            await Console(Modern ? $"gamemode creative {Name}" : $"gamemode 1 {Name}");
            await TeleportAsync(Home);
            await Task.Delay(1000, ct);
            await Console($"gamemode survival {Name}");
            await Console(Modern ? $"effect clear {Name}" : $"effect {Name} clear");
            await Console($"clear {Name}");
            await Console($"difficulty {(protocol < 477 ? "0" : "peaceful")}");
            await TeleportAsync(Home);
            // Two passes: the first can leave the drops of what it killed.
            string others = protocol < 315 ? "@e[type=!Player]" : Modern ? "@e[type=!minecraft:player]" : "@e[type=!player]";
            await Console($"kill {others}");
            await Console($"kill {others}");
            await Console($"fill -30 {Floor} -30 30 {Floor + 6} 30 air");
            await Console($"fill -30 {Floor - 1} -30 30 {Floor - 1} 30 stone");
            await Sync();
            await Client.Actions.Inventory.SelectHeldSlotAsync(0, ct);
            await Task.Delay(700, ct);
        }

        // ----- steps

        public async Task GameModesAsync()
        {
            foreach ((string word, int legacy, GameMode mode) in new[] { ("creative", 1, GameMode.Creative), ("adventure", 2, GameMode.Adventure), ("spectator", 3, GameMode.Spectator), ("survival", 0, GameMode.Survival) })
            {
                await Console($"gamemode {word} {Name}");
                await Until(c => c.State.Self.GameMode == mode, "client game mode " + word);
                Assert.True(await Passes(Modern ? $"execute if entity @a[name={Name},gamemode={word}]" : $"testfor @a[name={Name},m={legacy}]"), "server game mode " + word);
                Assert.Equal(mode is GameMode.Creative or GameMode.Spectator, await Read(c => c.State.Self.MayFly));
            }
        }

        public async Task DeathAndRespawnAsync()
        {
            await Objective("deaths", "deathCount");
            await Console($"kill {Name}");
            await Until(c => c.State.Self.Health <= 0, "client saw death");
            Assert.Equal(1, await Score("deaths"));
            Assert.Equal(Umpk.Client.Actions.RespawnOutcome.Confirmed, await Client.Actions.Session.RespawnAsync(ct));
            await Until(c => c.State.Self.Health == 20 && c.State.IsLocalChunkLoaded, "client health after respawn");
            await Task.Delay(1500, ct);
            Assert.Equal(20, await ServerHealth(), 3);
            await AssertServerPosition(await Read(c => c.State.Self.Position), 0.2);
            await TeleportAsync(Home);
            Vec3d before = await Read(c => c.State.Self.Position);
            Note = $"at {before} onGround={await Read(c => c.State.Self.OnGround)} floor={await Read(c => c.State.World.GetBlock(new BlockPos(0, Floor - 1, 0)).Block.Id.ToString())}";
            await Task.Delay(1500, ct);
            await WalkTo(new Vec3d(3.5, Floor, 0.5));
        }

        public async Task SneakAsync()
        {
            await Objective("crouch", Stat("crouch_one_cm", "crouchOneCm"));
            await Client.Actions.Movement.SetSneakingAsync(true, ct);
            await Task.Delay(500, ct);
            await WalkTo(new Vec3d(3.5, Floor, 0.5), 20);
            await Task.Delay(500, ct);
            int crouched = await Score("crouch");
            Note = $"crouch={crouched}cm";
            Assert.True(crouched > 100, $"server counted {crouched} cm of crouch walking; client sneaking={await Read(c => c.State.Self.Sneaking)}");
            await Client.Actions.Movement.SetSneakingAsync(false, ct);
            await Task.Delay(500, ct);
            await WalkTo(Home);
            await Task.Delay(500, ct);
            Assert.InRange(await Score("crouch") - crouched, 0, 40);
        }

        public async Task SprintAsync()
        {
            await Objective("sprint", Stat("sprint_one_cm", "sprintOneCm"));
            await Client.Actions.Movement.SetSprintingAsync(true, ct);
            int mark = _packets.Count;
            await WalkTo(new Vec3d(12.5, Floor, 0.5));
            await Task.Delay(500, ct);
            int sprinted = await Score("sprint");
            Note = $"sprint={sprinted}cm";
            Assert.True(sprinted > 300, $"server counted {sprinted} cm of sprinting over 12 blocks");
            AssertNoCorrection(mark);
        }

        public async Task AttackAsync()
        {
            await Objective("dealt", Stat("damage_dealt", "damageDealt"));
            string golem = protocol < 315 ? "VillagerGolem" : protocol < 477 ? "villager_golem" : "iron_golem";
            await Console($"give {Name} iron_axe 1");
            int id = await SummonAsync(golem, new Vec3d(2.5, Floor, 0.5), "{NoAI:1b,Silent:1b}");
            await HoldingAsync();
            await Task.Delay(2000, ct);
            await Client.Actions.Interaction.AttackEntityAsync(id, ct);
            await Task.Delay(700, ct);
            int first = await Score("dealt");
            await Task.Delay(1500, ct);
            await Client.Actions.Interaction.AttackEntityAsync(id, ct);
            await Task.Delay(700, ct);
            int second = await Score("dealt") - first;
            await Client.Actions.Interaction.AttackEntityAsync(id, ct);
            await Task.Delay(700, ct);
            int third = await Score("dealt") - first - second;
            Note = $"full={first},{second} after-0.7s={third} (tenths of a point)";
            Assert.True(first > 0, "the first hit dealt no damage");
            Assert.Equal(first, second);
            // An iron axe needs 22 ticks to recharge from 1.9, so a hit after 14 ticks is weaker there and full strength before.
            if (protocol < 107)
                Assert.Equal(first, third);
            else
                Assert.InRange(third, 1, first - 1);

        }

        public async Task ShearAsync()
        {
            await Console($"give {Name} shears 1");
            int id = await SummonAsync(Legacy("Sheep", "sheep"), new Vec3d(2.5, Floor, 0.5), "{NoAI:1b,Color:0b}");
            await HoldingAsync();
            await Client.Actions.Interaction.InteractEntityAsync(id, ct: ct);
            await Task.Delay(1000, ct);
            Assert.True(await EntityMatches("sheep", "Sheep", "{Sheared:1b}"), "server sheep not sheared");
        }

        public async Task FeedAsync()
        {
            await Console($"give {Name} wheat 2");
            int id = await SummonAsync(Legacy("Cow", "cow"), new Vec3d(2.5, Floor, 0.5), "{NoAI:1b}");
            await HoldingAsync();
            await Client.Actions.Interaction.InteractEntityAsync(id, ct: ct);
            await Until(c => c.State.Inventory.GetSlot(36).Count == 1, "wheat consumed");
            if (Modern)
                Assert.Matches(@"entity data: [1-9]\d*", await Reply("data get entity @e[type=minecraft:cow,limit=1] InLove", @"has the following entity data: .*"));
            else
                Assert.False(await Passes($"testfor @e[type={Legacy("Cow", "cow")}] {{InLove:0}}"), "server cow is not in love");

        }

        public async Task RideAsync(string kind)
        {
            (string type, string nbt) = kind switch
            {
                "pig" => (Legacy("Pig", "pig"), protocol >= 770 ? "{NoAI:1b,equipment:{saddle:{id:\"minecraft:saddle\",count:1}}}" : "{NoAI:1b,Saddle:1b}"),
                "boat" => (protocol >= 768 ? "oak_boat" : Legacy("Boat", "boat"), "{}"),
                _ => (Legacy("MinecartRideable", "minecart"), "{}"),
            };
            var at = new Vec3d(2.5, Floor, 0.5);
            int id = await SummonAsync(type, at, nbt);
            await Client.Actions.Interaction.InteractEntityAsync(id, ct: ct);
            await Task.Delay(1500, ct);
            if (Modern)
                Assert.Contains("entity data", await Reply($"data get entity {Name} RootVehicle.Entity.id", @"has the following entity data: .*|Found no elements.*"), StringComparison.Ordinal);

            Vec3d rider = await Read(c => c.State.Self.Position);
            Vec3d vehicle = await Read(c => c.State.Entities.Get(id)!.Position);
            Note = $"rider={rider} vehicle={vehicle}";
            if (Modern)
                await AssertServerPosition(rider, 0.1);
            else
                Assert.InRange((rider - vehicle).Length(), 0.05, 1.5);

            await Client.Actions.Movement.SetSneakingAsync(true, ct);
            await Task.Delay(1000, ct);
            await Client.Actions.Movement.SetSneakingAsync(false, ct);
            await Task.Delay(1000, ct);
            if (Modern)
                Assert.Contains("Found no elements", await Reply($"data get entity {Name} RootVehicle.Entity.id", @"has the following entity data: .*|Found no elements.*"), StringComparison.Ordinal);

            await AssertServerPosition(await Read(c => c.State.Self.Position), 0.3);
            await TeleportAsync(Home);
            int mark = _packets.Count;
            await WalkTo(new Vec3d(-4.5, Floor, 0.5));
            await Task.Delay(500, ct);
            AssertNoCorrection(mark);
            await AssertServerPosition(new Vec3d(-4.5, Floor, 0.5), 0.6);
        }

        public async Task SleepAsync()
        {
            await Objective("slept", Stat("sleep_in_bed", "sleepInBed"));
            if (Modern)
            {
                await Console($"setblock 2 {Floor} 0 red_bed[part=foot,facing=east]");
                await Console($"setblock 3 {Floor} 0 red_bed[part=head,facing=east]");
            }
            else
            {
                await Console($"setblock 2 {Floor} 0 bed 3");
                await Console($"setblock 3 {Floor} 0 bed 11");
            }

            await Console("time set 14000");
            await Task.Delay(1500, ct);
            await Client.Actions.Interaction.PlaceBlockAsync(new BlockPos(2, Floor, 0), Direction.Up, new Vec3d(.5, .5625, .5), ct: ct);
            await Task.Delay(1500, ct);
            bool sleeping = await ServerSleeping();
            if (protocol >= 393)
                Assert.Equal(1, await Score("slept"));

            Assert.True(sleeping, "server does not have the player in the bed");
            await Client.Actions.Movement.LeaveBedAsync(ct);
            await Task.Delay(1500, ct);
            Assert.False(await ServerSleeping(), "server still has the player in the bed after LeaveBedAsync");
            await AssertServerPosition(await Read(c => c.State.Self.Position), 0.3);
            await Console("time set 6000");
        }

        public async Task EatAsync()
        {
            await Console($"difficulty {(protocol < 477 ? "2" : "normal")}");
            await Console(Modern ? $"effect give {Name} hunger 4 255" : $"effect {Name} {(protocol < 315 ? "17" : "minecraft:hunger")} 4 255");
            await Until(c => c.State.Self.Food < 16, "hunger drained", 30);
            await Console(Modern ? $"effect clear {Name}" : $"effect {Name} clear");
            await Console($"give {Name} cooked_beef 4");
            await HoldingAsync();
            await Task.Delay(1000, ct);
            int before = await Read(c => c.State.Self.Food);
            await Client.Actions.Interaction.UseItemAsync(ct: ct);
            await Until(c => c.State.Inventory.GetSlot(36).Count == 3, "one beef eaten");
            await Task.Delay(500, ct);
            int after = await Read(c => c.State.Self.Food);
            Note = $"food {before}->{after}";
            Assert.True(after > before);
            Assert.True(Modern ? Number(await Reply($"data get entity {Name} foodLevel", @"entity data: -?\d+")) == after : await Passes($"testfor {Name} {{foodLevel:{after}}}"), "server food level differs");
        }

        public async Task DrinkAsync()
        {
            await Console(Modern ? $"effect give {Name} speed 120 0" : $"effect {Name} {(protocol < 315 ? "1" : "minecraft:speed")} 120 0");
            await Console($"give {Name} milk_bucket 1");
            await HoldingAsync();
            await Until(c => c.State.Self.ActiveEffects.Count == 1, "client effect");
            await Client.Actions.Interaction.UseItemAsync(ct: ct);
            await Until(c => c.State.Self.ActiveEffects.Count == 0, "milk cleared the effect");
            if (Modern)
            {
                string path = protocol >= 766 ? "active_effects[0]" : "ActiveEffects[0]";
                Assert.Contains("Found no elements", await Reply($"data get entity {Name} {path}", @"has the following entity data: .*|Found no elements.*"), StringComparison.Ordinal);
            }

        }

        public async Task SpectatorTeleportAsync()
        {
            var at = new Vec3d(12.5, Floor, 12.5);
            await Console($"gamemode spectator {Name}");
            await Until(c => c.State.Self.GameMode == GameMode.Spectator, "spectator");
            await using UmpkClient? other = protocol < 107 ? Build("UmpkMove") : null;
            Guid uuid;
            if (other is not null)
            {
                // Protocol 47 sends a UUID with a player spawn only, so the target is a second player.
                await other.ConnectAsync(Endpoint, ct);
                await UntilTrue(() => other.State.Self.HasSpawned, "second player joined");
                await Console(string.Create(CultureInfo.InvariantCulture, $"tp UmpkMove {at.X} {at.Y} {at.Z}"));
                await Task.Delay(1500, ct);
                uuid = await other.InvokeAsync(c => c.State.Self.Uuid, ct);
            }
            else
            {
                int id = await SummonAsync(Legacy("ArmorStand", "armor_stand"), at, "{NoGravity:1b}");
                uuid = await Read(c => c.State.Entities.Get(id)!.Uuid);
            }

            await Client.Actions.Interaction.SpectatorTeleportAsync(uuid, ct);
            await Task.Delay(1500, ct);
            await AssertServerPosition(at, 0.6);
            Assert.True((await Read(c => c.State.Self.Position) - at).Length() < 0.6, "client did not follow");
        }

        public async Task CommandBlockAsync()
        {
            await Console($"op {Name}");
            try
            {
                await Console($"gamemode creative {Name}");
                await Until(c => c.State.Self.GameMode == GameMode.Creative, "creative");
                await Console($"setblock 2 {Floor} 0 command_block");
                await Task.Delay(1500, ct);
                Assert.Equal(ClientStatus.Playing, Client.Status);
                await Client.Actions.Interaction.UpdateCommandBlockAsync(new BlockPos(2, Floor, 0), "say umpk-command-block", mode: 2, trackOutput: true, conditional: false, automatic: false, ct);
                await Task.Delay(1000, ct);
                Assert.Contains("umpk-command-block", await Reply($"data get block 2 {Floor} 0 Command", @"has the following block data: .*"), StringComparison.Ordinal);
                Assert.Equal(ClientStatus.Playing, Client.Status);
            }
            finally
            {
                await Console($"deop {Name}");
            }
        }

        public async Task SpeedAsync()
        {
            TimeSpan plain = await TimedRun();
            await TeleportAsync(Home);
            await Console(Modern ? $"effect give {Name} speed 60 3" : $"effect {Name} {(protocol < 315 ? "1" : "minecraft:speed")} 60 3");
            await Until(c => c.State.Self.ActiveEffects.Count == 1, "client effect");
            await Task.Delay(500, ct);
            Note = "client effects=" + await Read(c => string.Join(",", c.State.Self.ActiveEffects.Values.Select(effect => effect.ToString()))) + " attributes known=" + await Read(c => c.State.Self.Attributes.Known);
            TimeSpan fast = await TimedRun();
            Note = $"plain={plain.TotalSeconds:0.00}s speed={fast.TotalSeconds:0.00}s " + Note;
            Assert.True(fast < plain * 0.8, Note);
        }

        public async Task AttributeAsync()
        {
            string attribute = protocol >= 768 ? "minecraft:movement_speed" : "minecraft:generic.movement_speed";
            TimeSpan plain = await TimedRun();
            await TeleportAsync(Home);
            await Console($"attribute {Name} {attribute} base set 0.2");
            try
            {
                await Task.Delay(1000, ct);
                TimeSpan fast = await TimedRun();
                Note = $"plain={plain.TotalSeconds:0.00}s attribute={fast.TotalSeconds:0.00}s";
                Assert.True(fast < plain * 0.8, Note);
            }
            finally
            {
                await Console($"attribute {Name} {attribute} base set 0.1");
            }
        }

        /// <summary>A drawn bow leaves a fifth of the walking speed and no sprint, so six blocks take about seven seconds. The shot proves that the server had the bow drawn all the way.</summary>
        public async Task ShootWhileWalkingAsync()
        {
            TimeSpan plain = await TimedRun(6.5);
            await TeleportAsync(Home);
            await Console($"give {Name} bow 1");
            await Console($"give {Name} arrow 4");
            await Until(c => c.State.Inventory.GetSlot(36).Count == 1 && c.State.Inventory.GetSlot(37).Count == 4, "client holds the bow and the arrows");
            await Task.Delay(500, ct);
            await Client.Actions.Interaction.UseItemAsync(ct: ct);
            TimeSpan drawn = await TimedRun(6.5, seconds: 30);
            await Client.Actions.Interaction.ReleaseUseItemAsync(ct);
            await Until(c => c.State.Inventory.GetSlot(37).Count == 3, "one arrow shot");
            await TeleportAsync(Home);
            TimeSpan released = await TimedRun(6.5);
            Note = $"plain={plain.TotalSeconds:0.00}s drawn={drawn.TotalSeconds:0.00}s released={released.TotalSeconds:0.00}s";
            Assert.True(drawn.TotalSeconds is > 5 and < 12 && released < plain * 1.5, Note);
        }

        /// <summary>The server alone knows that a meal starts, and it lasts 32 ticks. The walk is slow for that long and quick afterwards.</summary>
        public async Task EatWhileWalkingAsync()
        {
            TimeSpan plain = await TimedRun(6.5);
            await TeleportAsync(Home);
            await Console($"difficulty {(protocol < 477 ? "2" : "normal")}");
            // An earlier meal can have left a full saturation, which drains first.
            await Console(Modern ? $"effect give {Name} hunger 20 255" : $"effect {Name} {(protocol < 315 ? "17" : "minecraft:hunger")} 20 255");
            await Until(c => c.State.Self.Food < 16, "hunger drained", 30);
            await Console(Modern ? $"effect clear {Name}" : $"effect {Name} clear");
            await Console($"give {Name} cooked_beef 4");
            await HoldingAsync();
            await Task.Delay(1000, ct);
            await Client.Actions.Interaction.UseItemAsync(ct: ct);
            TimeSpan eating = await TimedRun(6.5);
            await Until(c => c.State.Inventory.GetSlot(36).Count == 3, "one beef eaten");
            Note = $"plain={plain.TotalSeconds:0.00}s eating={eating.TotalSeconds:0.00}s";
            Assert.True((eating - plain).TotalSeconds is > 0.8 and < 3, Note);
        }

        private async Task<TimeSpan> TimedRun(double x = 20.5, int seconds = 15)
        {
            int mark = _packets.Count;
            var watch = Stopwatch.StartNew();
            var target = new Vec3d(x, Floor, 0.5);
            await WalkTo(target, seconds);
            watch.Stop();
            await Task.Delay(500, ct);
            AssertNoCorrection(mark);
            await AssertServerPosition(target, 0.6);
            return watch.Elapsed;
        }

        public async Task JumpBoostAsync()
        {
            await Console($"fill 4 {Floor} -3 10 {Floor} 3 stone");
            await Console(Modern ? $"effect give {Name} jump_boost 60 2" : $"effect {Name} {(protocol < 315 ? "8" : "minecraft:jump_boost")} 60 2");
            await Until(c => c.State.Self.ActiveEffects.Count == 1, "client effect");
            await Task.Delay(500, ct);
            int mark = _packets.Count;
            var target = new Vec3d(7.5, Floor + 1, 0.5);
            await WalkTo(target);
            await Task.Delay(1500, ct);
            AssertNoCorrection(mark);
            await AssertServerPosition(target, 0.6);
        }

        public async Task SlowFallingAsync()
        {
            TimeSpan plain = await FallAsync();
            await Console($"effect give {Name} slow_falling 60 0");
            await Until(c => c.State.Self.ActiveEffects.Count >= 1 && c.State.Self.ActiveEffects.Values.Any(e => e.Duration > 200), "client effect");
            int mark = _packets.Count;
            TimeSpan slow = await FallAsync();
            Note = $"plain={plain.TotalSeconds:0.0}s slow={slow.TotalSeconds:0.0}s";
            Assert.True(slow > plain * 1.5, Note);
            // The one packet is the teleport that started the fall.
            AssertNoCorrection(mark, teleports: 1);
            await AssertServerPosition(Home, 0.2);
        }

        private async Task<TimeSpan> FallAsync()
        {
            await Console(Modern ? $"effect give {Name} resistance 5 4" : $"effect {Name} minecraft:resistance 5 4");
            await Task.Delay(300, ct);
            // Under 10 blocks: a server before 1.21 can read the echo of a longer teleport as moving too quickly and send it again, whatever client echoed it.
            await TeleportAsync(new Vec3d(0.5, Floor + 9, 0.5), settle: false);
            var watch = Stopwatch.StartNew();
            await Until(c => c.State.Self.OnGround && c.State.Self.Position.Y < Floor + 0.1, "landed", 40);
            watch.Stop();
            await Task.Delay(1000, ct);
            return watch.Elapsed;
        }

        public async Task LevitationAsync()
        {
            await Console(Modern ? $"effect give {Name} resistance 60 4" : $"effect {Name} minecraft:resistance 60 4");
            await Until(c => c.State.Self.ActiveEffects.Count == 1, "client resistance");
            int mark = _packets.Count;
            await Console(Modern ? $"effect give {Name} levitation 3 1" : $"effect {Name} minecraft:levitation 3 1");
            await Until(c => c.State.Self.Position.Y > Floor + 2, "client rose", 10);
            await Until(c => c.State.Self.ActiveEffects.Count == 1, "levitation ended", 10);
            await Until(c => c.State.Self.OnGround && c.State.Self.Position.Y < Floor + 0.1, "landed again", 20);
            await Task.Delay(1000, ct);
            AssertNoCorrection(mark);
            await AssertServerPosition(Home, 0.2);
        }

        /// <summary>The planner refuses a goal beyond the border, so the border closes in front of a walk that is already under way.</summary>
        public async Task BorderAsync()
        {
            await Console("worldborder center 0.0 0.0");
            await Console("worldborder set 59999968");
            try
            {
                await Until(c => c.State.World.Border.Size > 1000 && c.State.World.Border.CenterX == 0, "wide client border");
                await TeleportAsync(new Vec3d(-7.5, Floor, 0.5));
                int mark = _packets.Count;
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(TimeSpan.FromSeconds(10));
                Task walk = Client.Actions.Movement.MoveToAsync(new Vec3d(14.5, Floor, 0.5), limit.Token);
                await Until(c => c.State.Self.Position.X > -6.5, "walk started");
                await Console("worldborder set 20");
                await Until(c => c.State.World.Border.Size == 20, "client border");
                double closedAt = await Read(c => c.State.Self.Position.X);
                string outcome = "completed";
                try
                {
                    await walk;
                }
                catch (Exception error) when (error is OperationCanceledException or InvalidOperationException && !ct.IsCancellationRequested)
                {
                    outcome = error.GetType().Name;
                }

                await Task.Delay(1000, ct);
                Vec3d end = await Read(c => c.State.Self.Position);
                Note = $"border closed at x={closedAt:0.###}, walk {outcome}, stopped at x={end.X:0.###}";
                Assert.InRange(closedAt, -7.5, 8.0);
                Assert.InRange(end.X, 9.0, 9.7001);
                // Before the server is asked where the player is: releases without the data command answer with a teleport.
                AssertNoCorrection(mark);
                await AssertServerPosition(end, 0.05);

                await Assert.ThrowsAsync<InvalidOperationException>(() => Client.Actions.Movement.MoveToAsync(new Vec3d(14.5, Floor, 0.5), ct));
            }
            finally
            {
                await Console("worldborder set 59999968");
            }
        }

        public async Task TimeWeatherAsync()
        {
            await Console("time set 13000");
            await Task.Delay(2500, ct);
            long held = await Read(c => c.State.World.TimeOfDay);
            Assert.True(held % 24000 == 13000, $"client time of day is {held} after 'time set 13000'");
            await Console("time set 6000");
            await Until(c => c.State.World.TimeOfDay % 24000 == 6000, "client time back");
            await Console("weather rain 600");
            await Until(c => c.State.World.IsRaining && c.State.World.RainLevel > 0.5f, "client rain", 20);
            await Console("weather thunder 600");
            await Until(c => c.State.World.ThunderLevel > 0.5f, "client thunder", 20);
            await Console("weather clear 600");
            await Until(c => !c.State.World.IsRaining && c.State.World.RainLevel < 0.5f, "client clear", 20);
        }

        public async Task ExperienceAsync()
        {
            await Console(Modern ? $"xp set {Name} 0 levels" : $"xp -1000L {Name}");
            await Console(Modern ? $"xp add {Name} 5 levels" : $"xp 5L {Name}");
            await Until(c => c.State.Self.ExperienceLevel == 5, "client level");
            Assert.True(Modern ? Number(await Reply($"data get entity {Name} XpLevel", @"entity data: -?\d+")) == 5 : await Passes($"testfor {Name} {{XpLevel:5}}"), "server level differs");
        }

        public async Task TitleAsync()
        {
            _events.Clear();
            await Console($"title {Name} subtitle {{\"text\":\"umpk-sub\"}}");
            await Console($"title {Name} title {{\"text\":\"umpk-title\"}}");
            await UntilTrue(() => _events.OfType<TitleChanged>().Any(e => e.Text.ToPlainText() == "umpk-title"), "title event");
            await UntilTrue(() => _events.OfType<SubtitleChanged>().Any(e => e.Text.ToPlainText() == "umpk-sub"), "subtitle event");
        }

        public async Task ActionBarAsync()
        {
            _events.Clear();
            await Console($"title {Name} actionbar {{\"text\":\"umpk-bar\"}}");
            await UntilTrue(() => _events.OfType<ActionBarChanged>().Any(e => e.Text.ToPlainText() == "umpk-bar"), "action bar event");
        }

        public async Task BossBarAsync()
        {
            await Console("bossbar add umpk:bar {\"text\":\"umpk-boss\"}");
            await Console($"bossbar set umpk:bar players {Name}");
            await Console("bossbar set umpk:bar value 25");
            await Until(c => c.State.BossBars.Bars.Any(bar => bar.Title.ToPlainText() == "umpk-boss" && Math.Abs(bar.Progress - 0.25f) < 0.001f), "client boss bar");
            await Console("bossbar remove umpk:bar");
            await Until(c => c.State.BossBars.Count == 0, "boss bar removed");
        }

        public async Task ScoreboardAsync()
        {
            await Objective("side", "dummy");
            await Console("scoreboard objectives setdisplay sidebar side");
            await Console($"scoreboard players set {Name} side 7");
            await Until(c => c.State.Scoreboard.TryGetScore("side", Name, out int value) && value == 7, "client score");
            await Until(c => c.State.Scoreboard.TryGetDisplay(Umpk.Game.Scoreboard.DisplaySlot.Sidebar, out string? shown) && shown == "side", "client sidebar");
            string prefix = protocol >= 393 ? "team" : "scoreboard teams";
            await Console($"{prefix} add crew");
            await Console($"{prefix} join crew {Name}");
            await Until(c => c.State.Scoreboard.TryGetMemberTeam(Name, out var team) && team.Name == "crew", "client team member");
            await Console($"{prefix} remove crew");
            await Console("scoreboard objectives remove side");
            await Until(c => !c.State.Scoreboard.TryGetTeam("crew", out _) && !c.State.Scoreboard.TryGetObjective("side", out _), "client removal");
        }

        public async Task DimensionCommandAsync()
        {
            foreach (string dimension in new[] { "the_nether", "the_end", "overworld" })
            {
                await Console($"gamemode creative {Name}");
                await Console($"execute in minecraft:{dimension} run tp {Name} 100.5 80 0.5");
                Identifier id = Identifier.Minecraft(dimension);
                await Until(c => c.State.World.Dimension.DimensionName == id && c.State.IsLocalChunkLoaded, "client dimension " + dimension, 30);
                await Task.Delay(1000, ct);
                Assert.Contains("minecraft:" + dimension, await Reply($"data get entity {Name} Dimension", @"has the following entity data: .*"), StringComparison.Ordinal);
                Assert.Equal(ClientStatus.Playing, Client.Status);
            }
        }

        public async Task PortalAsync()
        {
            await Console($"fill 4 {Floor - 1} 0 7 {Floor + 3} 0 obsidian");
            await Console(Modern ? $"fill 5 {Floor} 0 6 {Floor + 2} 0 nether_portal[axis=x]" : $"fill 5 {Floor} 0 6 {Floor + 2} 0 portal 1");
            await Task.Delay(1000, ct);
            int mark = _packets.Count;
            await Console($"tp {Name} 5.5 {Floor} 0.5");
            try
            {
                await Until(c => c.State.World.Dimension.DimensionName == Identifier.Minecraft("the_nether") && c.State.IsLocalChunkLoaded, "client entered the nether", 45);
            }
            catch (Xunit.Sdk.XunitException error)
            {
                Vec3d held = await Read(c => c.State.Self.Position);
                string packets = string.Join(",", _packets.Skip(mark).Select(packet => packet.GetType().Name).Where(name => name.Contains("Position", StringComparison.Ordinal) || name.Contains("Respawn", StringComparison.Ordinal)).Take(8));
                string server = Modern ? await Reply($"data get entity {Name} Pos", @"entity data: .*") + " " + await Reply($"data get entity {Name} Dimension", @"entity data: .*") : string.Empty;
                Assert.Fail($"{error.Message}; client at {held}; packets [{packets}]; server {server}");
            }

            await Task.Delay(2000, ct);
            if (Modern)
                Assert.Contains("the_nether", await Reply($"data get entity {Name} Dimension", @"has the following entity data: .*"), StringComparison.Ordinal);
            else
                Assert.True(await Passes($"testfor {Name} {{Dimension:-1}}"), "server dimension is not the nether");

            await AssertServerPosition(await Read(c => c.State.Self.Position), 0.6);
        }

        public async Task KickReconnectAsync()
        {
            await Console($"kick {Name} umpk-kick");
            await UntilTrue(() => Client.Status == ClientStatus.Disconnected, "client disconnected");
            Assert.Equal(DisconnectKind.Kick, Client.LastDisconnect!.Kind);
            Assert.Contains("umpk-kick", Client.LastDisconnect.Message?.ToPlainText() ?? "(no message)", StringComparison.Ordinal);
            await Task.Delay(1500, ct);
            int mark = server.LogText.Length;
            await ConnectAsync();
            await UntilTrue(() => server.LogText[mark..].Contains(Name + " joined the game", StringComparison.Ordinal), "server saw rejoin");
            await Task.Delay(1000, ct);
            await WalkTo(new Vec3d(3.5, Floor, 0.5));
        }

        public async Task TransferAsync()
        {
            const string Other = "UmpkMove";
            var factory = new Factory(() => Build(Other));
            await using var supervisor = new UmpkClientSupervisor(factory, new ClientSupervisorOptions { FollowServerTransfers = true });
            await supervisor.StartAsync(Endpoint, ct);
            await UntilTrue(() => supervisor.Client?.State.Self.HasSpawned == true, "second client joined");
            UmpkClient first = supervisor.Client!;
            int mark = server.LogText.Length;
            await Console($"transfer 127.0.0.1 {port} {Other}");
            await UntilTrue(() => !ReferenceEquals(supervisor.Client, first) && supervisor.Client?.Status == ClientStatus.Playing, "supervisor followed the transfer", 30);
            await UntilTrue(() => server.LogText[mark..].Contains(Other + " joined the game", StringComparison.Ordinal), "server saw the transferred join");
            await supervisor.StopAsync(ct);
        }

        // ----- helpers

        private string Legacy(string old, string flat) => protocol < 315 ? old : flat;

        private string Stat(string modern, string legacy) => Modern ? "minecraft.custom:minecraft." + modern : "stat." + legacy;

        private async Task Console(string command) => await server.SendConsoleAsync(command, ct);

        /// <summary>Waits until the server has run every command sent before this one.</summary>
        private async Task Sync()
        {
            string token = $"umpk-sync-{++_sync}-end";
            await Console("say " + token);
            await UntilTrue(() => server.LogText.Contains(token, StringComparison.Ordinal), "console sync", 30);
        }

        private async Task<string> Reply(string command, string pattern)
        {
            await Sync();
            int mark = server.LogText.Length;
            await Console(command);
            await Sync();
            string text = server.LogText[mark..];
            Match match = Regex.Match(text, pattern);
            Assert.True(match.Success, $"no reply matching '{pattern}' to '{command}': {text.ReplaceLineEndings(" ")}");
            return match.Value.TrimEnd('\r');
        }

        private async Task<bool> Passes(string command)
        {
            await Sync();
            int mark = server.LogText.Length;
            await Console(command);
            await Sync();
            string text = server.LogText[mark..];
            return Modern ? text.Contains("Test passed", StringComparison.Ordinal) : Regex.IsMatch(text, @"\]: Found ");
        }

        private static double Number(string reply) => double.Parse(Regex.Match(reply, @"-?\d+(\.\d+)?", RegexOptions.RightToLeft).Value, CultureInfo.InvariantCulture);

        private async Task Objective(string name, string criterion)
        {
            await Console("scoreboard objectives remove " + name);
            await Console($"scoreboard objectives add {name} {criterion}");
            if (criterion != "dummy")
                await Console($"scoreboard players add {Name} {name} 0");

            await Sync();
        }

        private async Task<int> Score(string objective)
        {
            string reply = Modern
                ? await Reply($"scoreboard players get {Name} {objective}", $@"{Name} has -?\d+ ")
                : await Reply($"scoreboard players add {Name} {objective} 0", $@"[^\n]*{Name}[^\n]*");
            return (int)Number(reply);
        }

        private async Task<Vec3d> ServerPosition()
        {
            const string Value = @"(-?\d+(?:\.\d+)?(?:E-?\d+)?)";
            string pattern = Modern ? $@"\[{Value}d, {Value}d, {Value}d\]" : $@"to {Value}, {Value}, {Value}";
            // A relative teleport by nothing makes a server without the data command print where it holds the player.
            string reply = await Reply(Modern ? $"data get entity {Name} Pos" : $"tp {Name} ~ ~ ~", pattern);
            Match match = Regex.Match(reply, pattern);
            return new Vec3d(Parse(match.Groups[1].Value), Parse(match.Groups[2].Value), Parse(match.Groups[3].Value));

            static double Parse(string text) => double.Parse(text, CultureInfo.InvariantCulture);
        }

        private async Task AssertServerPosition(Vec3d expected, double tolerance)
        {
            Vec3d actual = await ServerPosition();
            Assert.True((actual - expected).Length() <= tolerance, $"server position {actual}, expected {expected} within {tolerance}; client {await Read(c => c.State.Self.Position)}");
        }

        private async Task<double> ServerHealth()
        {
            if (Modern)
                return Number((await Reply($"data get entity {Name} Health", @"entity data: -?[\d.]+f")).TrimEnd('f'));

            // The health criterion is read only and scores only a change, so match the saved tag: a short on 1.8, a float later.
            return await Passes($"testfor {Name} {{Health:{(protocol < 107 ? "20s" : "20.0f")}}}") ? 20 : -1;
        }

        private async Task<bool> ServerSleeping()
        {
            if (!Modern)
                return await Passes($"testfor {Name} {{Sleeping:1b}}");

            return Number((await Reply($"data get entity {Name} SleepTimer", @"entity data: -?\d+s?")).TrimEnd('s')) > 0;
        }

        private async Task<bool> EntityMatches(string flat, string old, string nbt) => Modern
            ? await Passes($"execute if entity @e[type=minecraft:{flat},nbt={nbt}]")
            : await Passes($"testfor @e[type={Legacy(old, flat)}] {nbt}");

        private async Task<int> SummonAsync(string type, Vec3d at, string nbt)
        {
            HashSet<int> known = await Read(c => c.State.Entities.All.Select(e => e.Id).ToHashSet());
            await Console(string.Create(CultureInfo.InvariantCulture, $"summon {type} {at.X} {at.Y} {at.Z} {nbt}"));
            int id = -1;
            await Until(c =>
            {
                Entity? found = c.State.Entities.All.FirstOrDefault(e => !known.Contains(e.Id) && e.Id != c.State.Self.EntityId && (e.Position - at).Length() < 1.5);
                id = found?.Id ?? -1;
                return found is not null;
            }, "client saw " + type);
            await Task.Delay(500, ct);
            return id;
        }

        private Task HoldingAsync() => Until(c => !c.State.Inventory.GetSlot(36).IsEmpty, "client holds the item");

        private async Task TeleportAsync(Vec3d at, bool settle = true)
        {
            int mark = _packets.Count;
            await Console(string.Create(CultureInfo.InvariantCulture, $"tp {Name} {at.X} {at.Y} {at.Z}"));
            await UntilTrue(() => _packets.Skip(mark).OfType<ClientboundPlayerPositionPacket>().Any(), "teleport packet", 20);
            if (settle)
                await Until(c => c.State.IsLocalChunkLoaded && (c.State.Self.Position - at).Length() < 0.5, "settled at " + at, 30);

        }

        private void AssertNoCorrection(int mark, int teleports = 0)
        {
            ClientboundPlayerPositionPacket[] corrections = _packets.Skip(mark).OfType<ClientboundPlayerPositionPacket>().ToArray();
            Assert.True(corrections.Length == teleports, $"{corrections.Length} position corrections, {string.Join(" ; ", corrections.Select(c => $"({c.X},{c.Y},{c.Z}) flags={c.RelativeFlags}"))}");
        }

        private async Task WalkTo(Vec3d target, int seconds = 15)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(seconds));
            var result = await Client.Navigation.MoveToVerifiedAsync(target, limit.Token);
            Assert.True(result.Reached, $"walk to {target}: {result}");
        }

        private Task<T> Read<T>(Func<UmpkClient, T> read) => Client.InvokeAsync(read, ct);

        private async Task Until(Func<UmpkClient, bool> condition, string what, int seconds = 15)
        {
            var watch = Stopwatch.StartNew();
            while (!await Client.InvokeAsync(condition, ct))
            {
                Assert.True(watch.Elapsed < TimeSpan.FromSeconds(seconds), $"timed out: {what}");
                await Task.Delay(100, ct);
            }
        }

        private async Task UntilTrue(Func<bool> condition, string what, int seconds = 15)
        {
            var watch = Stopwatch.StartNew();
            while (!condition())
            {
                Assert.True(watch.Elapsed < TimeSpan.FromSeconds(seconds), $"timed out: {what}");
                await Task.Delay(100, ct);
            }
        }
    }

    private sealed class Factory(Func<UmpkClient> build) : IClientSessionFactory
    {
        public ValueTask<UmpkClient> CreateAsync(SessionAttempt attempt, CancellationToken ct) => ValueTask.FromResult(build());
    }
}
