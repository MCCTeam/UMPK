using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Umpk.Client;
using Umpk.Client.Events;
using Umpk.Client.State;
using Umpk.Data.Java;
using Umpk.Game.Entities;
using Umpk.Game.Players;
using Umpk.Geometry;
using Umpk.Physics;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Packets;
using Umpk.Protocol.Java.Transport;
using Xunit;
using Xunit.Abstractions;

namespace Umpk.IntegrationTests;

/// <summary>Rides vehicles on real vanilla servers: the client sits where the server says, the held input moves a minecart, the client steers a boat without a correction, sneaking gets off, and the walk after that needs no correction.</summary>
[Collection(LiveServerCollection.Name)]
public sealed partial class VehicleRidingLiveTests(ITestOutputHelper output)
{
    private const string Name = "UmpkRide";
    private const int ServerPort = 25690;
    private static readonly Vec3d s_home = new(0.5, 150, 0.5);

    public static TheoryData<string, int> Versions => new()
    {
        { "1.8.9", 47 },
        { "1.9.4", 110 },
        { "1.12.2", 340 },
        { "1.13.2", 404 },
        { "1.14.4", 498 },
        { "1.16.5", 754 },
        { "1.21.1", 767 },
        { "1.21.4", 769 },
        { "1.21.11", 774 },
        { "26.2", 776 },
        { "26.3", 777 },
        { "26.4", 778 },
        { "26.4.1", 779 },
    };

    [NightlyTheory]
    [MemberData(nameof(Versions))]
    public async Task ThePlayerRidesAsTheVanillaServerSays(string release, int protocol)
    {
        await using Session session = await Session.StartAsync(release, protocol, output);
        List<Exception> failures = [];
        (string, Func<Task>)[] rides =
        [
            ("minecart", session.RideMinecartAsync),
            // A 1.8 server moves the boat itself, and the client reads the speed of an animal from 1.16 on.
            .. protocol < 107 ? [("boat", () => session.RideAsync("boat", ""))] : new (string, Func<Task>)[] { ("boat on water", session.DriveOverWaterAsync), ("boat on ice", session.DriveOverIceAsync) },
            ("pig", () => session.RideAsync("pig", protocol >= 770 ? "NoAI:1b,equipment:{saddle:{id:\"minecraft:saddle\",count:1}}" : "NoAI:1b,Saddle:1b")),
            ("horse", () => session.RideAsync("horse", "NoAI:1b,Tame:1b")),
            .. protocol < 735 ? [] : new (string, Func<Task>)[]
            {
                ("saddled horse", () => session.DriveAnimalAsync("horse")),
                ("saddled donkey", () => session.DriveAnimalAsync("donkey")),
                ("saddled pig", () => session.DriveAnimalAsync("pig")),
                ("strider", () => session.DriveAnimalAsync("strider")),
            },
            .. protocol < 762 ? [] : new (string, Func<Task>)[] { ("camel", () => session.DriveAnimalAsync("camel")), ("sitting camel", () => session.DriveAnimalAsync("camel", sits: true)) },
            .. protocol < 771 ? [] : new (string, Func<Task>)[] { ("happy ghast", () => session.FlyAsync("happy_ghast")) },
            .. protocol < 774 ? [] : new (string, Func<Task>)[]
            {
                ("camel husk", () => session.DriveAnimalAsync("camel_husk")),
                ("nautilus", () => session.FlyAsync("nautilus")),
                ("zombie nautilus", () => session.FlyAsync("zombie_nautilus")),
            },
        ];
        foreach ((string name, Func<Task> ride) in rides)
        {
            try
            {
                await ride();
                Assert.Equal(ClientStatus.Playing, session.Client.Status);
                session.Note($"PASS {name}");
            }
            catch (Exception failure) when (!session.Token.IsCancellationRequested)
            {
                session.Note($"FAIL {name}: {failure.Message}");
                failures.Add(new InvalidOperationException($"{release}: {name}", failure));
                await session.CleanAsync();
            }
        }

        if (failures.Count > 0)
            throw new AggregateException(failures);
    }

    [GeneratedRegex(@"-?\d+(\.\d+)?(E-?\d+)?")]
    private static partial Regex Numbers();

    /// <summary>One vanilla server and one client that stands on a platform at 150.</summary>
    private sealed partial class Session : IAsyncDisposable
    {
        private readonly string _release;
        private readonly LocalServer _server;
        private readonly ITestOutputHelper _output;
        private readonly CancellationTokenSource _budget = new(TimeSpan.FromMinutes(10));
        private readonly ConcurrentQueue<PositionCorrected> _corrections = new();
        private string? _summoned;
        private int _vehicleCorrections;

        private Session(string release, JavaVersion version, LocalServer server, ITestOutputHelper output)
        {
            _release = release;
            _server = server;
            _output = output;
            Protocol = version.Version.Protocol;
            Client = new UmpkClientBuilder()
                .UseVersion(version)
                .UseProfile(new GameProfile(Guid.NewGuid(), Name))
                .UseStaticRegistries(JavaGameData.Registries(Protocol))
                .ConfigureFeatures(static features => { features.Physics = true; features.Pathfinding = true; })
                .Build();
        }

        internal UmpkClient Client { get; }

        internal CancellationToken Token => _budget.Token;

        private int Protocol { get; }

        private bool Modern => Protocol >= 393;

        private SelfState Self => Client.State.Self;

        internal static async Task<Session> StartAsync(string release, int protocol, ITestOutputHelper output)
        {
            Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
            LocalServer server = await LocalServer.StartAsync(
                IntegrationConfig.ServerDir(release), JavaRuntimes.ForProtocol(protocol), TimeSpan.FromMinutes(3), port: ServerPort, rconPort: ServerPort + 1,
                properties: new Dictionary<string, string> { ["gamemode"] = protocol < 393 ? "0" : "survival", ["force-gamemode"] = "false", ["difficulty"] = protocol < 393 ? "0" : "peaceful" });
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

        private async Task JoinAsync()
        {
            await SendAsync("difficulty peaceful");
            if (Protocol >= 477)
                await SendAsync("forceload add -16 -16 15 15");
            await Client.ConnectAsync(new ServerEndpoint("127.0.0.1", ServerPort), Token);
            Client.Events.Subscribe<PositionCorrected>(_corrections.Enqueue);
            Client.Events.Subscribe<PacketReceived>(received => _vehicleCorrections += received.Packet is ClientboundMoveVehiclePacket ? 1 : 0);
            await UntilAsync(() => Self.IsLoaded, "the client loaded");

            // The teleport loads the chunks, and the platform catches the player. A creative player survives the fall that the server already counted.
            await SendAsync($"gamemode {(Modern ? "creative" : "1")} {Name}");
            await SendAsync($"tp {Name} 0.5 155 0.5");
            await Task.Delay(1500, Token);
            await SendAsync("fill -7 149 -7 7 149 7 minecraft:stone");
            await SendAsync("fill -7 150 -7 7 156 7 minecraft:air");
            await SendAsync("fill 3 150 -5 3 150 5 minecraft:rail");
            await SendAsync("setblock 3 150 6 minecraft:stone");
            await SendAsync($"tp {Name} 0.5 150 0.5 0 0");
            await UntilAsync(() => (Self.Position - s_home).Length() < 0.1, "the client stands on the platform");
            await Task.Delay(1000, Token);
            await SendAsync($"gamemode {(Modern ? "survival" : "0")} {Name}");
            await UntilAsync(() => Self.GameMode == GameMode.Survival, "the client is in survival mode");
        }

        /// <summary>The server moves the minecart only because it reads the rider's forward key.</summary>
        internal async Task RideMinecartAsync()
        {
            Entity cart = await MountAsync("minecart", new Vec3d(3.5, 150, -1.5), "");
            await Task.Delay(500, Token);
            double start = cart.Position.Z;
            await Client.Actions.Movement.SetRotationAsync(0, 0, Token);
            await Client.Actions.Movement.SteerVehicleAsync(new MovementInput { Forward = true }, Token);
            double largest = 0;
            await UntilAsync(
                async () =>
                {
                    (Vec3d rider, Vec3d vehicle) = await Client.InvokeAsync(client => (client.State.Self.Position, cart.Position), Token);
                    largest = Math.Max(largest, (rider - vehicle).Multiply(1, 0, 1).Length());
                    return vehicle.Z > start + 4;
                },
                "the steered minecart moved four blocks");
            await Client.Actions.Movement.SteerVehicleAsync(MovementInput.None, Token);
            Note($"the minecart moved from {start} to {cart.Position.Z}; largest horizontal distance {largest}");
            Assert.InRange(largest, 0, 0.5);
            await RestAsync(cart);
            await AssertSeatAndDismountAsync(cart);
        }

        /// <summary>A vehicle that the server moves with a command while the client sits on it.</summary>
        internal async Task RideAsync(string type, string data)
        {
            Entity vehicle = await MountAsync(type, new Vec3d(2.5, 150, 0.5), data);
            await Task.Delay(500, Token);
            await AssertSeatAsync();
            await SendAsync($"tp {_summoned} -2.5 150 -2.5");
            await UntilAsync(() => (vehicle.Position - new Vec3d(-2.5, 150, -2.5)).Multiply(1, 0, 1).Length() < 0.05, $"the {type} moved");
            await RestAsync(vehicle);
            await AssertSeatAndDismountAsync(vehicle);
        }

        internal async Task CleanAsync()
        {
            if (_summoned is not null)
                await SendAsync($"kill {_summoned}");
            _summoned = null;
            await SendAsync($"tp {Name} 0.5 150 0.5 0 0");
            await Task.Delay(1000, Token);
        }

        private async Task<Entity> MountAsync(string type, Vec3d place, string data, string? held = null)
        {
            HashSet<Entity> known = [.. await EntitiesAsync()];
            string name = Protocol >= 315 ? "minecraft:" + type : type switch { "minecart" => "MinecartRideable", "horse" => "EntityHorse", "boat" => "Boat", _ => "Pig" };

            // Wild pigs and horses live on the ground below the platform and can come into view at any time.
            (_summoned, string mark) = Modern ? ("@e[tag=ridden,limit=1]", "Tags:[\"ridden\"]") : Protocol >= 107 ? ("@e[tag=ridden]", "Tags:[\"ridden\"]") : ("@e[name=ridden]", "CustomName:\"ridden\"");
            await SendAsync(FormattableString.Invariant($"summon {name} {place.X} {place.Y} {place.Z} {{{mark}{(data.Length > 0 ? "," : "")}{data}}}"));

            // The pig of an earlier ride drops its saddle, and a click with a saddle in the hand opens the window of a horse.
            await SendAsync($"clear {Name}");
            if (held is not null)
                await SendAsync($"give {Name} minecraft:{held}");
            await UntilAsync(() => Client.State.Inventory.PlayerSlots[36 + Self.HeldSlot] is var stack && (held is null ? stack.IsEmpty : !stack.IsEmpty && stack.Item.Id.Path == held), $"the hand holds {held ?? "nothing"}");
            Entity? found = null;
            await UntilAsync(async () => (found = (await EntitiesAsync()).FirstOrDefault(entity => !known.Contains(entity) && entity.Type.Id.Path == type && (entity.Position - place).Length() < 2)) is not null, $"{type} spawned");
            await Client.Actions.Interaction.InteractEntityAsync(found!.Id, ct: Token);
            try
            {
                await UntilAsync(() => ReferenceEquals(Self.Vehicle, found), $"the client rides the {type}");
            }
            catch (TimeoutException timeout)
            {
                throw new TimeoutException($"{timeout.Message} Clicked {found.Id} at {found.Position}, tracked: {ReferenceEquals(Client.State.Entities.Get(found.Id), found)}, vehicle: {Self.Vehicle?.Id}, sneaking: {Self.Sneaking}, window: {Client.State.Inventory.OpenWindowId}, held: {Client.State.Inventory.PlayerSlots[36 + Self.HeldSlot]}.");
            }

            return found;
        }

        private async Task AssertSeatAndDismountAsync(Entity vehicle)
        {
            await AssertSeatAsync();
            (Vec3d rider, Vec3d seat) = await Client.InvokeAsync(client => (client.State.Self.Position, vehicle.Position), Token);
            Note($"{vehicle.Type.Id.Path}: rider - vehicle = {rider - seat}, vehicle yaw {vehicle.Yaw}");

            await Client.Actions.Movement.DismountAsync(Token);
            Assert.Null(Self.Vehicle);
            await Task.Delay(1000, Token);
            Note($"off at {Self.Position}");
            await AssertServerPositionAsync(0.05);
            await SendAsync($"kill {_summoned}");
            _summoned = null;
            await Task.Delay(300, Token);

            int before = _corrections.Count;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(Token);
            limit.CancelAfter(TimeSpan.FromSeconds(20));
            var walk = await Client.Navigation.MoveToVerifiedAsync(s_home, limit.Token);
            Assert.True(walk.Reached, walk.ToString());
            await Task.Delay(500, Token);
            Assert.True(_corrections.Count == before, "corrected to " + string.Join(", ", _corrections.Skip(before)));
            await AssertServerPositionAsync(0.05);
        }

        /// <summary>Compares the seat on both sides. A horse rears at random, and each side moves the rider with its own animation, so a horse gets some time to come down.</summary>
        private async Task AssertSeatAsync()
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    await AssertServerPositionAsync(0.01);
                    return;
                }
                catch (Xunit.Sdk.XunitException moved) when (attempt < 6 && Self.Vehicle?.Type.Id.Path is "horse" or "donkey")
                {
                    Note($"attempt {attempt}: {moved.Message}");
                    await Task.Delay(500, Token);
                }
            }
        }

        /// <summary>Compares the player's position on both sides. Before 1.13 no command prints it, so the server marks it with an armor stand. Servers through 1.13.2 never tell a client about the first move of a new entity, which is the 1/16 block that a minecart climbs onto the rail. A 1.8 server also sends places in steps of 1/32 block, and a move only from 4/32 on.</summary>
        private async Task AssertServerPositionAsync(double tolerance)
        {
            Vec3d position = await Client.InvokeAsync(static client => client.State.Self.Position, Token);
            if (!Modern)
            {
                string stand = Protocol >= 315 ? "minecraft:armor_stand" : "ArmorStand";
                await SendAsync($"execute {Name} ~ ~ ~ summon {stand} ~ ~ ~ {{NoGravity:1b}}");
                Entity? mark = null;
                await UntilAsync(async () => (mark = (await EntitiesAsync()).FirstOrDefault(static entity => entity.Type.Id.Path == "armor_stand")) is not null, "the mark spawned");
                Vec3d marked = mark!.Position;
                await SendAsync($"kill @e[type={stand}]");
                await UntilAsync(() => Client.State.Entities.Get(mark.Id) is null, "the mark is gone");
                Assert.True((marked - position).Length() < tolerance + (Protocol < 107 ? 0.15 : 0.0625), $"server {marked}, client {position}");
                return;
            }

            // The saved position of a passenger has the X and Z of its vehicle and its own Y.
            Vec3d server = await ServerPositionAsync(Name);
            if (Self.Vehicle is { } vehicle)
                position = new Vec3d(vehicle.Position.X, position.Y, vehicle.Position.Z);
            Assert.True((server - position).Length() < tolerance + (Protocol < 477 ? 0.0625 : 0), $"server {server}, client {position}");
        }

        private async Task<Vec3d> ServerPositionAsync(string entity)
        {
            string line = await AskAsync($"data get entity {entity} Pos", "data: [");
            double[] place = [.. Numbers().Matches(line[line.IndexOf("data: [", StringComparison.Ordinal)..]).Select(static match => double.Parse(match.Value, CultureInfo.InvariantCulture))];
            return new Vec3d(place[0], place[1], place[2]);
        }

        private async Task RestAsync(Entity vehicle)
        {
            Vec3d last = vehicle.Position;
            await UntilAsync(
                async () =>
                {
                    await Task.Delay(700, Token);
                    Vec3d now = await Client.InvokeAsync(_ => vehicle.Position, Token);
                    bool rests = (now - last).Length() < 1E-4;
                    last = now;
                    return rests;
                },
                "the vehicle rests");
        }

        private Task<Entity[]> EntitiesAsync() => Client.InvokeAsync(static client => client.State.Entities.All.ToArray(), Token);

        private Task SendAsync(string command) => _server.SendConsoleAsync(command, Token);

        /// <summary>Runs a console command and returns the first line behind it that holds the expected text.</summary>
        private async Task<string> AskAsync(string command, string expected)
        {
            int from = _server.LogText.Length;
            await SendAsync(command);
            string? answer = null;
            try
            {
                await UntilAsync(() => (answer = _server.LogText[from..].Split('\n').FirstOrDefault(line => line.Contains(expected, StringComparison.Ordinal) && line.Contains("]:", StringComparison.Ordinal))) is not null, command);
            }
            catch (TimeoutException)
            {
                throw new TimeoutException($"'{command}' did not answer with '{expected}': {_server.LogText[from..]}");
            }

            return answer!;
        }

        internal void Note(object line) => _output.WriteLine($"[{_release}] {line}");

        private Task UntilAsync(Func<bool> condition, string what) => UntilAsync(() => Task.FromResult(condition()), what);

        private async Task UntilAsync(Func<Task<bool>> condition, string what)
        {
            var clock = Stopwatch.StartNew();
            while (!await condition())
            {
                if (clock.Elapsed > TimeSpan.FromSeconds(20))
                    throw new TimeoutException($"Waited 20 s until {what}. Client: {Client.Status} at {Self.Position}, {Client.LastDisconnect}.");

                await Task.Delay(50, Token);
            }
        }

        public async ValueTask DisposeAsync()
        {
            _output.WriteLine(_server.LogText);
            await Client.DisposeAsync();
            await _server.DisposeAsync();
            _budget.Dispose();
        }
    }
}
