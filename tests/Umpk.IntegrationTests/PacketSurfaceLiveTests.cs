using System.Buffers;
using System.Diagnostics;
using System.IO.Pipelines;
using System.Text.RegularExpressions;
using Umpk.Client;
using Umpk.Client.Actions;
using Umpk.Client.Events;
using Umpk.Client.State;
using Umpk.Data.Java;
using Umpk.Game.Entities;
using Umpk.Game.Items;
using Umpk.Game.Items.Components;
using Umpk.Game.Players;
using Umpk.Geometry;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Umpk.Protocol.Java.Transport;
using Umpk.Text;
using Xunit;
using Xunit.Abstractions;
using ResolvableProfile = Umpk.Game.Entities.ResolvableProfile;

namespace Umpk.IntegrationTests;

/// <summary>Plays the packets that are modeled from 26.3 against real vanilla servers, and the painting and profile holders of the versions before it. The server judges what the client sent: each check reads its answer from the server console or from a packet that only the server can start.</summary>
[Collection(LiveServerCollection.Name)]
public sealed partial class PacketSurfaceLiveTests(ITestOutputHelper output)
{
    private const string Name = "UmpkSurface";
    private const int ServerPort = 25740;
    private const int CustomStatType = 8;
    private const int DeathsStat = 32;
    private static readonly Vec3d Home = new(0.5, 150, 0.5);
    private static readonly BlockPos Sign = new(2, 150, 0);

    public static TheoryData<string, int> Versions => new()
    {
        { "26.3", 777 },
        { "26.4", 778 },
        { "26.4.1", 779 },
    };

    public static TheoryData<string, int> HolderVersions => new()
    {
        { "1.21.1", 767 },
        { "1.21.3", 768 },
        { "1.21.4", 769 },
        { "1.21.5", 770 },
        { "1.21.8", 772 },
        { "1.21.10", 773 },
        { "1.21.11", 774 },
        { "26.1.2", 775 },
        { "26.2", 776 },
    };

    [NightlyTheory]
    [MemberData(nameof(Versions))]
    public async Task PacketsFollowTheVanillaServer(string release, int protocol)
    {
        await using Session session = await Session.StartAsync(release, protocol, output);
        await session.RunAsync(
            [
                ("the first login has no previous game mode", FirstLoginAsync),
                ("rotate", RotateAsync),
                ("teleport facing", FacingAsync),
                ("vehicle correction", VehicleCorrectionAsync),
                ("sign, both sides", SignAsync),
                ("registered painting", RegisteredPaintingAsync),
                ("entity profiles", ProfilesAsync),
                ("game rules", GameRulesAsync),
                ("death message and host respawn", DeathAsync),
                ("previous game mode", PreviousGameModeAsync),
                ("immediate respawn", ImmediateRespawnAsync),
                ("statistics", StatisticsAsync),
                ("world clocks", WorldClocksAsync),
            ]);
    }

    /// <summary>Entity holders and clocks of 1.21 to 26.2. The servers up to 1.21.4 accept an inline painting variant from a command; later servers accept a registered one only.</summary>
    [NightlyTheory]
    [MemberData(nameof(HolderVersions))]
    public async Task EntityHoldersDecodeOnEarlierVersions(string release, int protocol)
    {
        await using Session session = await Session.StartAsync(release, protocol, output);
        var checks = new List<(string, Func<Session, Task>)> { ("registered painting", RegisteredPaintingAsync) };
        if (protocol >= 775)
            checks.Add(("game rules", GameRulesAsync));
        if (protocol <= 769)
            checks.Add(("inline painting", InlinePaintingAsync));
        if (protocol >= 773)
            checks.Add(("entity profiles", ProfilesAsync));
        if (protocol >= 775)
            checks.Add(("world clocks", WorldClocksAsync));

        await session.RunAsync(checks);
    }

    private static Task FirstLoginAsync(Session session)
    {
        ClientboundLoginPacket login = Assert.Single(session.Seen.OfType<ClientboundLoginPacket>());
        Assert.Equal(-1, login.SpawnInfo.PreviousGameType);
        Assert.Equal((int)GameMode.Survival, login.SpawnInfo.GameType);
        return Task.CompletedTask;
    }

    private static async Task RotateAsync(Session session)
    {
        ClientboundPlayerRotationPacket packet = await session.ExpectAsync<ClientboundPlayerRotationPacket>(_ => true, $"rotate {Name} 33.5 -12.5");
        session.Note(packet);
        SelfState self = session.Client.State.Self;
        await session.UntilAsync(() => self.Yaw == 33.5F && self.Pitch == -12.5F, "the client turned");
        await Task.Delay(500, session.Token);
        await session.AskAsync($"data get entity {Name} Rotation", "[33.5f, -12.5f]");
    }

    private static async Task FacingAsync(Session session)
    {
        ClientboundPlayerLookAtPacket point = await session.ExpectAsync<ClientboundPlayerLookAtPacket>(_ => true, $"teleport {Name} 0.5 150 0.5 facing 10.5 150 0.5");
        session.Note(point);
        Assert.Null(point.EntityId);
        SelfState self = session.Client.State.Self;
        await session.UntilAsync(() => Math.Abs(self.Yaw + 90) < 0.01 && Math.Abs(self.Pitch) < 0.01, "the client faced the point");

        await session.Server.SendConsoleAsync("summon minecraft:armor_stand 0.5 150 4.5 {NoGravity:1b,Tags:[\"face\"]}", session.Token);
        ClientboundPlayerLookAtPacket entity = await session.ExpectAsync<ClientboundPlayerLookAtPacket>(
            _ => true, $"teleport {Name} 0.5 150 0.5 facing entity @e[tag=face,limit=1] feet");
        session.Note(entity);
        Assert.NotNull(entity.EntityId);
        await session.UntilAsync(() => Math.Abs(self.Yaw) < 0.01 && Math.Abs(self.Pitch) < 0.01, "the client faced the entity");
        await Task.Delay(500, session.Token);
        string rotation = await session.AskAsync($"data get entity {Name} Rotation", "[");
        Assert.Matches(@"\[-?0\.0f, -?0\.0f\]", rotation);
        await session.Server.SendConsoleAsync("kill @e[tag=face]", session.Token);
    }

    private static async Task VehicleCorrectionAsync(Session session)
    {
        await session.Server.SendConsoleAsync("summon minecraft:oak_boat 0.5 150.5 0.5 {NoGravity:1b,Tags:[\"boat\"]}", session.Token);
        ClientboundSetPassengersPacket mounted = await session.ExpectAsync<ClientboundSetPassengersPacket>(
            packet => packet.Passengers.Contains(session.Client.State.Self.EntityId), $"ride {Name} mount @e[tag=boat,limit=1]");
        await Task.Delay(1000, session.Token);

        // The client never drives a vehicle by itself, so the test writes the movement that the server has to refuse.
        ClientboundMoveVehiclePacket correction = await session.ExpectAsync<ClientboundMoveVehiclePacket>(
            _ => true, () => session.SendVehicleMoveAsync(new Vec3d(60.5, 150.5, 0.5)));
        session.Note(correction);
        Assert.Contains("moved too quickly", session.Server.LogText, StringComparison.Ordinal);
        Assert.Equal((0.5, 0.5), (correction.X, correction.Z));
        Assert.True(session.Client.State.Entities.TryGet(mounted.VehicleId, out Entity? boat));
        await session.UntilAsync(() => boat!.Position == new Vec3d(correction.X, correction.Y, correction.Z), "the boat stands at the corrected place");
        int corrections = session.Seen.OfType<ClientboundMoveVehiclePacket>().Count();
        await Task.Delay(1500, session.Token);
        Assert.Equal(corrections, session.Seen.OfType<ClientboundMoveVehiclePacket>().Count());
        string position = await session.AskAsync("data get entity @e[tag=boat,limit=1] Pos", "[");
        Assert.Contains("[0.5d, ", position, StringComparison.Ordinal);
        await session.Server.SendConsoleAsync($"ride {Name} dismount", session.Token);
        await session.Server.SendConsoleAsync("kill @e[tag=boat]", session.Token);
        await session.GoHomeAsync();
    }

    private static async Task SignAsync(Session session)
    {
        await session.Server.SendConsoleAsync($"setblock {Sign.X} {Sign.Y} {Sign.Z} minecraft:oak_sign[rotation=0]", session.Token);
        await WriteSideAsync(2.5, front: true, ["UMPK front", "line é", "", "4"]);
        await WriteSideAsync(-1.5, front: false, ["UMPK back", "", "3", ""]);
        await session.Server.SendConsoleAsync($"setblock {Sign.X} {Sign.Y} {Sign.Z} minecraft:air", session.Token);
        await session.GoHomeAsync();

        async Task WriteSideAsync(double z, bool front, string[] lines)
        {
            await session.TeleportAsync(new Vec3d(2.5, 150, z));
            ClientboundOpenSignEditorPacket opened = await session.ExpectAsync<ClientboundOpenSignEditorPacket>(
                _ => true, () => session.Client.Actions.Interaction.PlaceBlockAsync(Sign, front ? Direction.South : Direction.North, new Vec3d(0.5, 0.5, 0.5), ct: session.Token));
            session.Note(opened);
            Assert.Equal((Sign, front), (opened.Pos, opened.IsFrontText));
            await session.Client.Actions.Interaction.UpdateSignAsync(Sign, lines, front, session.Token);
            await Task.Delay(500, session.Token);
            string stored = await session.AskAsync($"data get block {Sign.X} {Sign.Y} {Sign.Z} {(front ? "front_text" : "back_text")}.messages", "[");
            Assert.Contains($"[{string.Join(", ", lines.Select(static line => $"\"{line}\""))}]", stored, StringComparison.Ordinal);
        }
    }

    private static async Task RegisteredPaintingAsync(Session session)
    {
        MetadataValue value = await session.SummonAsync(
            "minecraft:painting 0 151 3", "{variant:\"minecraft:bomb\",facing:2b,Tags:[\"made\"]}", MetadataValueKind.VarInt, static metadata => metadata.Index > 7);
        ClientboundConfigRegistryDataPacket registry = Assert.Single(
            session.Seen.OfType<ClientboundConfigRegistryDataPacket>(), static packet => packet.Registry == Identifier.Minecraft("painting_variant"));
        Assert.Equal(Identifier.Minecraft("bomb"), registry.Entries[value.AsVarInt()].Id);
    }

    private static async Task InlinePaintingAsync(Session session)
    {
        MetadataValue value = await session.SummonAsync(
            "minecraft:painting 0 151 3", "{variant:{asset_id:\"vector:art\",width:1,height:2},facing:2b,Tags:[\"made\"]}", MetadataValueKind.PaintingVariant);
        PaintingVariantDetails variant = value.AsPaintingVariant();
        Assert.Equal((1, 2, Identifier.Parse("vector:art")), (variant.Width, variant.Height, variant.AssetId));
    }

    private static async Task ProfilesAsync(Session session)
    {
        MetadataValue full = await session.SummonAsync(
            "minecraft:mannequin 1.5 150 1.5",
            "{profile:{id:[I;19088743,-1985229329,-1898133862,1985229328],name:\"Vector\",properties:[{name:\"textures\",value:\"dmFsdWU=\",signature:\"c2ln\"}]},Tags:[\"made\"]}",
            MetadataValueKind.ResolvableProfile);
        ResolvableProfile profile = full.AsResolvableProfile();
        Assert.Equal((true, "Vector", (Guid?)new Guid("01234567-89ab-cdef-8edc-c69a76543210")), (profile.IsResolved, profile.Name, profile.Id));
        Assert.Equal(new Umpk.Game.Entities.ProfileProperty("textures", "dmFsdWU=", "c2ln"), Assert.Single(profile.Properties));

        MetadataValue partial = await session.SummonAsync(
            "minecraft:mannequin 1.5 150 1.5",
            "{profile:{name:\"Vector\",texture:\"vector:skin\",cape:\"vector:cape\",elytra:\"vector:wings\",model:\"slim\"},Tags:[\"made\"]}",
            MetadataValueKind.ResolvableProfile);
        ResolvableProfile patched = partial.AsResolvableProfile();
        Assert.False(patched.IsResolved);
        Assert.Equal(new ResolvableSkinPatch(Identifier.Parse("vector:skin"), Identifier.Parse("vector:cape"), Identifier.Parse("vector:wings"), true), patched.Skin);

        MetadataValue shown = await session.SummonAsync(
            "minecraft:item_display 1.5 151 1.5",
            "{item:{id:\"minecraft:player_head\",count:1,components:{\"minecraft:profile\":{name:\"Vector\",model:\"slim\"}}},Tags:[\"made\"]}",
            MetadataValueKind.Slot);
        ItemStack head = Assert.IsType<ItemStack>(shown.AsSlot());
        Assert.True(head.Components.TryGet(DataComponents.Profile, out ProfileComponent? component));
        Assert.Equal("Vector", component!.Profile.Name);
    }

    private static async Task GameRulesAsync(Session session)
    {
        Identifier keepInventory = Identifier.Minecraft("keep_inventory");
        Identifier tickSpeed = Identifier.Minecraft("random_tick_speed");
        SessionActions actions = session.Client.Actions.Session;

        // A player without operator rights gets no answer and changes nothing.
        await actions.SetGameRulesAsync([new(keepInventory, "true")], session.Token);
        await session.UntilAsync(() => session.Server.LogText.Contains("tried to set game rule values without required permissions", StringComparison.Ordinal), "the server refused the request");
        await session.AskAsync("gamerule minecraft:keep_inventory", "false");

        await session.AskAsync($"op {Name}", "operator");
        ClientboundGameRuleValuesPacket before = await session.ExpectAsync<ClientboundGameRuleValuesPacket>(_ => true, () => actions.RequestGameRulesAsync(session.Token));
        session.Note($"{before.Values.Count} game rules");

        // The server leaves out the one rule whose feature flag is off in a normal world.
        Assert.Equal(58, before.Values.Count);
        Assert.DoesNotContain(before.Values, static value => value.Key == Identifier.Minecraft("max_minecart_speed"));
        Assert.Contains(new(keepInventory, "false"), before.Values);
        Assert.Contains(new(tickSpeed, "3"), before.Values);

        ClientboundSystemChatPacket told = await session.ExpectAsync<ClientboundSystemChatPacket>(
            static packet => packet.Content.Content is TranslatableContent { Key: "commands.gamerule.set" },
            () => actions.SetGameRulesAsync([new(keepInventory, "true"), new(tickSpeed, "12")], session.Token));
        session.Note(((TranslatableContent)told.Content.Content).Key);
        await session.AskAsync("gamerule minecraft:keep_inventory", "true");
        await session.AskAsync("gamerule minecraft:random_tick_speed", "12");
        ClientboundGameRuleValuesPacket after = await session.ExpectAsync<ClientboundGameRuleValuesPacket>(_ => true, () => actions.RequestGameRulesAsync(session.Token));
        Assert.Contains(new(keepInventory, "true"), after.Values);
        Assert.Contains(new(tickSpeed, "12"), after.Values);
    }

    private static async Task DeathAsync(Session session)
    {
        SelfState self = session.Client.State.Self;
        Assert.False(self.ImmediateRespawn);
        ClientboundPlayerCombatKillPacket kill = await session.ExpectAsync<ClientboundPlayerCombatKillPacket>(_ => true, $"kill {Name}");
        session.Note(kill.Message.ToPlainText());
        Assert.Equal(self.EntityId, kill.PlayerId);
        await session.UntilAsync(() => self.Health <= 0, "the client is dead");
        Assert.Equal(kill.Message, self.DeathMessage);

        // The death screen is on, so nothing respawns until the host asks.
        int respawns = session.Seen.OfType<ClientboundRespawnPacket>().Count();
        await Task.Delay(1500, session.Token);
        Assert.Equal(respawns, session.Seen.OfType<ClientboundRespawnPacket>().Count());
        Assert.Equal(RespawnOutcome.Confirmed, await session.Client.Actions.Session.RespawnAsync(session.Token));
        Assert.Null(self.DeathMessage);
        await session.GoHomeAsync();
    }

    private static async Task PreviousGameModeAsync(Session session)
    {
        await session.ExpectAsync<ClientboundGameEventPacket>(static packet => packet is { Event: 3, Param: 1 }, $"gamemode creative {Name}");
        ClientboundRespawnPacket respawn = await session.ExpectAsync<ClientboundRespawnPacket>(_ => true, $"execute in minecraft:the_nether run teleport {Name} 0.5 200 0.5");
        session.Note(respawn.SpawnInfo!);
        Assert.Equal(((int)GameMode.Creative, (int)GameMode.Survival), (respawn.SpawnInfo!.GameType, respawn.SpawnInfo.PreviousGameType));
        Assert.Equal(GameMode.Creative, session.Client.State.Self.GameMode);
        await session.ExpectAsync<ClientboundRespawnPacket>(_ => true, $"execute in minecraft:overworld run teleport {Name} 0.5 150 0.5");
        await session.ExpectAsync<ClientboundGameEventPacket>(static packet => packet is { Event: 3, Param: 0 }, $"gamemode survival {Name}");
        ClientboundRespawnPacket back = await KillAndRespawnAsync(session);
        Assert.Equal(((int)GameMode.Survival, (int)GameMode.Creative), (back.SpawnInfo!.GameType, back.SpawnInfo.PreviousGameType));
        await session.GoHomeAsync();

        static async Task<ClientboundRespawnPacket> KillAndRespawnAsync(Session session)
        {
            await session.ExpectAsync<ClientboundPlayerCombatKillPacket>(_ => true, $"kill {Name}");
            return await session.ExpectAsync<ClientboundRespawnPacket>(_ => true, () => session.Client.Actions.Session.RespawnAsync(session.Token));
        }
    }

    private static async Task ImmediateRespawnAsync(Session session)
    {
        SelfState self = session.Client.State.Self;
        await session.ExpectAsync<ClientboundGameEventPacket>(static packet => packet is { Event: 11, Param: 1 }, "gamerule minecraft:immediate_respawn true");
        await session.UntilAsync(() => self.ImmediateRespawn, "the death screen is off");

        // Nothing in this test asks for the respawn.
        ClientboundRespawnPacket respawn = await session.ExpectAsync<ClientboundRespawnPacket>(_ => true, $"kill {Name}");
        session.Note(respawn.SpawnInfo!);
        await session.UntilAsync(() => self.Health > 0, "the client lives again");
        await session.GoHomeAsync();
        await session.ExpectAsync<ClientboundGameEventPacket>(static packet => packet is { Event: 11, Param: 0 }, "gamerule minecraft:immediate_respawn false");
        await session.UntilAsync(() => !self.ImmediateRespawn, "the death screen is on");
    }

    private static async Task StatisticsAsync(Session session)
    {
        string score = await session.AskAsync($"scoreboard players get {Name} deaths", "has ");
        int deaths = int.Parse(Regex.Match(score, @"has (\d+) ").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(3, deaths);
        ClientboundAwardStatsPacket packet = await session.ExpectAsync<ClientboundAwardStatsPacket>(_ => true, () => session.Client.Actions.Session.RequestStatisticsAsync(session.Token));
        session.Note($"{packet.Values.Count} statistics");
        Assert.Contains(new StatisticValue(CustomStatType, DeathsStat, deaths), packet.Values);
    }

    private static async Task WorldClocksAsync(Session session)
    {
        ClientState state = session.Client.State;
        await session.Server.SendConsoleAsync($"gamemode spectator {Name}", session.Token);
        ClientboundSetTimePacket set = await session.ExpectAsync<ClientboundSetTimePacket>(
            static packet => packet.Clocks is { Count: > 0 } clocks && clocks.Any(static clock => clock.TotalTicks is >= 6000 and < 6100), "time set 6000");
        session.Note(string.Join(", ", set.Clocks!));
        await session.UntilAsync(() => state.World.TimeOfDay is >= 6000 and < 6400, "the day time follows the overworld clock");

        await session.Server.SendConsoleAsync("time of minecraft:the_end set 15000", session.Token);
        await Task.Delay(1500, session.Token);
        Assert.InRange(state.World.TimeOfDay, 6000, 6600);

        await session.Server.SendConsoleAsync("time pause", session.Token);
        await Task.Delay(1500, session.Token);
        long paused = state.World.TimeOfDay;
        await Task.Delay(2500, session.Token);
        Assert.Equal(paused, state.World.TimeOfDay);
        await session.AskAsync("time query time", paused.ToString(System.Globalization.CultureInfo.InvariantCulture));

        await session.Server.SendConsoleAsync("time resume", session.Token);
        await session.Server.SendConsoleAsync("time rate 20", session.Token);
        await session.UntilAsync(() => state.World.TimeOfDay > paused + 800, "the faster clock runs ahead");
        await session.Server.SendConsoleAsync("time rate 1", session.Token);

        await session.ExpectAsync<ClientboundRespawnPacket>(_ => true, $"execute in minecraft:the_end run teleport {Name} 0.5 150 0.5");
        await session.UntilAsync(() => state.World.TimeOfDay is >= 15000 and < 16500, "the day time follows the clock of the end");
        await session.ExpectAsync<ClientboundRespawnPacket>(_ => true, $"execute in minecraft:overworld run teleport {Name} 0.5 150 0.5");
        await session.UntilAsync(() => state.World.TimeOfDay is >= 6800 and < 15000, "the day time follows the overworld clock again");
    }

    /// <summary>One server with one joined client that records every packet.</summary>
    private sealed class Session : IAsyncDisposable
    {
        private readonly CancellationTokenSource _budget = new(TimeSpan.FromMinutes(8));
        private readonly ITestOutputHelper _output;
        private readonly InjectingConnectionFactory _connections = new();
        private readonly Lock _gate = new();
        private readonly List<object> _seen = [];
        private readonly HashSet<int> _summoned = [];
        private readonly string _release;
        private readonly JavaVersion _version;

        private Session(string release, JavaVersion version, LocalServer server, ITestOutputHelper output)
        {
            (_release, _version, Server, _output) = (release, version, server, output);
            Client = new UmpkClientBuilder()
                .UseVersion(version)
                .UseProfile(new GameProfile(Guid.NewGuid(), Name))
                .UseStaticRegistries(JavaGameData.Registries(version.Version.Protocol))
                .UseConnectionFactory(_connections)
                .Build();
            Client.Events.Subscribe<PacketReceived>(received =>
            {
                if (received.Packet is not { } packet)
                    return;

                lock (_gate)
                    _seen.Add(packet);
            });
        }

        internal LocalServer Server { get; }

        internal UmpkClient Client { get; }

        internal CancellationToken Token => _budget.Token;

        internal IReadOnlyList<object> Seen
        {
            get
            {
                lock (_gate)
                    return [.. _seen];
            }
        }

        internal static async Task<Session> StartAsync(string release, int protocol, ITestOutputHelper output)
        {
            Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
            LocalServer server = await LocalServer.StartAsync(
                IntegrationConfig.ServerDir(release), JavaRuntimes.ForProtocol(protocol), TimeSpan.FromMinutes(3), port: ServerPort, rconPort: ServerPort + 1, prepare: SurvivalByDefault);
            var session = new Session(release, version!, server, output);
            try
            {
                await session.JoinAsync();
                return session;
            }
            catch
            {
                await session.DisposeAsync();
                throw;
            }
        }

        /// <summary>The shared seeds start new players in creative mode. These checks need a player who can die and who has no game mode history.</summary>
        private static void SurvivalByDefault(string directory)
        {
            string path = Path.Combine(directory, "server.properties");
            string[] kept = File.Exists(path) ? [.. File.ReadAllLines(path).Where(static line => !line.StartsWith("gamemode=", StringComparison.Ordinal) && !line.StartsWith("force-gamemode=", StringComparison.Ordinal))] : [];
            File.WriteAllLines(path, [.. kept, "gamemode=survival"]);
        }

        private async Task JoinAsync()
        {
            foreach (string command in new[] { "difficulty peaceful", "scoreboard objectives add deaths minecraft.custom:minecraft.deaths", "forceload add -16 -16 15 15" })
                await Server.SendConsoleAsync(command, Token);
            await Client.ConnectAsync(new ServerEndpoint("127.0.0.1", ServerPort), Token);
            await UntilAsync(() => Client.State.Self.IsLoaded, "the client loaded");
            await Server.SendConsoleAsync("fill -6 149 -6 6 149 6 minecraft:stone", Token);
            await Server.SendConsoleAsync("fill -3 150 4 3 153 4 minecraft:stone", Token);
            await GoHomeAsync();
        }

        /// <summary>Runs every check, so one failure does not hide the next, and then fails with all of them.</summary>
        internal async Task RunAsync(IEnumerable<(string Name, Func<Session, Task> Check)> checks)
        {
            List<Exception> failures = [];
            foreach ((string name, Func<Session, Task> check) in checks)
            {
                try
                {
                    await check(this);
                    Assert.Equal(ClientStatus.Playing, Client.Status);
                    Note($"PASS {name}");
                }
                catch (Exception failure) when (!Token.IsCancellationRequested)
                {
                    Note($"FAIL {name}: {failure.Message}");
                    failures.Add(new InvalidOperationException($"{_release}: {name}", failure));
                }
            }

            if (failures.Count > 0)
                throw new AggregateException(failures);
        }

        internal void Note(object line) => _output.WriteLine($"[{_release}] {line}");

        internal Task GoHomeAsync() => TeleportAsync(Home);

        internal async Task TeleportAsync(Vec3d target)
        {
            await Server.SendConsoleAsync(FormattableString.Invariant($"execute in minecraft:overworld run teleport {Name} {target.X} {target.Y} {target.Z} 0 0"), Token);
            await UntilAsync(() => Client.State.Self.Position.Subtract(target).LengthSqr() < 0.25, $"the client stands at {target}");
            await Task.Delay(300, Token);
        }

        internal Task<T> ExpectAsync<T>(Func<T, bool> wanted, string command) => ExpectAsync(wanted, () => Server.SendConsoleAsync(command, Token));

        /// <summary>Starts an action and waits for the first matching packet that arrives after it.</summary>
        internal async Task<T> ExpectAsync<T>(Func<T, bool> wanted, Func<Task> start)
        {
            int from = Seen.Count;
            await start();
            T? found = default;
            await UntilAsync(
                () =>
                {
                    foreach (T packet in Seen.Skip(from).OfType<T>())
                        if (wanted(packet))
                        {
                            found = packet;
                            return true;
                        }

                    return false;
                },
                $"{typeof(T).Name} arrived");
            return found!;
        }

        /// <summary>Runs a console command and returns the first line behind it that holds the expected text.</summary>
        internal async Task<string> AskAsync(string command, string expected)
        {
            int from = Server.LogText.Length;
            await Server.SendConsoleAsync(command, Token);
            string? answer = null;
            try
            {
                await UntilAsync(() => (answer = Server.LogText[from..].Split('\n').FirstOrDefault(line => line.Contains(expected, StringComparison.Ordinal) && line.Contains("]:", StringComparison.Ordinal))) is not null, command);
            }
            catch (TimeoutException)
            {
                throw new TimeoutException($"'{command}' did not answer with '{expected}': {Server.LogText[from..]}");
            }

            Note(answer!.Trim());
            return answer!;
        }

        /// <summary>Summons one entity and returns its first metadata value of a kind, then removes the entity.</summary>
        internal async Task<MetadataValue> SummonAsync(string place, string data, MetadataValueKind kind, Func<EntityDataEntry, bool>? wanted = null)
        {
            bool Matches(EntityDataEntry entry) => entry.Value.Kind == kind && wanted?.Invoke(entry) != false;
            // An entity that spawns by itself can send a value of the same kind: the size of a large slime is 4.
            Identifier type = Identifier.Parse(place[..place.IndexOf(' ', StringComparison.Ordinal)]);
            bool IsSummoned(int id) => !_summoned.Contains(id) && Client.State.Entities.TryGet(id, out Entity? entity) && entity.Type.Id == type;
            ClientboundSetEntityDataPacket packet = await ExpectAsync<ClientboundSetEntityDataPacket>(
                packet => IsSummoned(packet.EntityId) && packet.Metadata.Entries.Any(Matches), $"summon {place} {data}");
            _summoned.Add(packet.EntityId);
            Assert.Empty(packet.Metadata.RawTail);
            MetadataValue value = packet.Metadata.Entries.First(Matches).Value;
            Note($"{place} -> {kind} {(kind == MetadataValueKind.VarInt ? value.AsVarInt() : string.Empty)}");
            await Server.SendConsoleAsync("kill @e[tag=made]", Token);
            return value;
        }

        /// <summary>Writes one serverbound vehicle movement behind the client's next frame.</summary>
        internal Task SendVehicleMoveAsync(Vec3d position)
        {
            Assert.True(_version.Protocol.TryGetRegistry(ProtocolPhase.Play, PacketFlow.Serverbound, out PhaseRegistry registry));
            int id = registry.Packets.Single(static packet => packet.Type.Id == Identifier.Minecraft("move_vehicle")).WireId;
            var body = new ArrayBufferWriter<byte>();
            var writer = new PacketWriter(body);
            writer.WriteVarInt(id);
            writer.WriteDouble(position.X);
            writer.WriteDouble(position.Y);
            writer.WriteDouble(position.Z);
            writer.WriteFloat(0);
            writer.WriteFloat(0);
            writer.WriteBool(false);
            var frame = new ArrayBufferWriter<byte>();
            var framed = new PacketWriter(frame);
            framed.WriteVarInt(body.WrittenCount);
            _connections.Inject([.. frame.WrittenSpan, .. body.WrittenSpan]);
            return Task.CompletedTask;
        }

        internal async Task UntilAsync(Func<bool> condition, string what)
        {
            var clock = Stopwatch.StartNew();
            while (!condition())
            {
                if (clock.Elapsed > TimeSpan.FromSeconds(20))
                    throw new TimeoutException($"Waited 20 s until {what}. Client: {Client.Status}, {Client.LastDisconnect}.");

                await Task.Delay(50, Token);
            }
        }

        public async ValueTask DisposeAsync()
        {
            _output.WriteLine(Server.LogText);
            await Client.DisposeAsync();
            await Server.DisposeAsync();
            _budget.Dispose();
        }
    }

    /// <summary>A TCP connection that can add a raw frame behind a frame of the client. The test server has compression and encryption off, so the added bytes are the frame itself.</summary>
    private sealed class InjectingConnectionFactory : IConnectionFactory
    {
        private readonly TcpConnectionFactory _tcp = new();
        private byte[]? _pending;

        internal void Inject(byte[] frame) => Volatile.Write(ref _pending, frame);

        public async ValueTask<IDuplexPipe> ConnectAsync(ServerEndpoint endpoint, CancellationToken ct)
        {
            IDuplexPipe inner = await _tcp.ConnectAsync(endpoint, ct);
            return new Pipe(inner, new Writer(inner.Output, this));
        }

        private sealed class Pipe(IDuplexPipe inner, PipeWriter writer) : IDuplexPipe, IAsyncDisposable
        {
            public PipeReader Input => inner.Input;

            public PipeWriter Output => writer;

            public async ValueTask DisposeAsync()
            {
                if (inner is IAsyncDisposable disposable)
                    await disposable.DisposeAsync();
            }
        }

        private sealed class Writer(PipeWriter inner, InjectingConnectionFactory owner) : PipeWriter
        {
            public override void Advance(int bytes) => inner.Advance(bytes);

            public override Memory<byte> GetMemory(int sizeHint = 0) => inner.GetMemory(sizeHint);

            public override Span<byte> GetSpan(int sizeHint = 0) => inner.GetSpan(sizeHint);

            public override void CancelPendingFlush() => inner.CancelPendingFlush();

            public override void Complete(Exception? exception = null) => inner.Complete(exception);

            public override ValueTask CompleteAsync(Exception? exception = null) => inner.CompleteAsync(exception);

            public override ValueTask<FlushResult> FlushAsync(CancellationToken cancellationToken = default)
            {
                if (Interlocked.Exchange(ref owner._pending, null) is { } frame)
                    inner.Write(frame);

                return inner.FlushAsync(cancellationToken);
            }
        }
    }
}
