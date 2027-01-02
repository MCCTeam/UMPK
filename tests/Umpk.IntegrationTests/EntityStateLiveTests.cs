using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Umpk.Client;
using Umpk.Client.Actions;
using Umpk.Client.Events;
using Umpk.Client.State;
using Umpk.Data.Java;
using Umpk.Game.Entities;
using Umpk.Game.Items;
using Umpk.Game.Players;
using Umpk.Geometry;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Packets;
using Umpk.Protocol.Java.Transport;
using Xunit;
using Xunit.Abstractions;

namespace Umpk.IntegrationTests;

/// <summary>Compares the entity state of the client with what real vanilla servers say about the same entities: worn items, leashes, the vehicle of the player, the place of hanging entities, and the last death location.</summary>
[Collection(LiveServerCollection.Name)]
public sealed partial class EntityStateLiveTests(ITestOutputHelper output)
{
    private const string Name = "UmpkState";
    private const int ServerPort = 25744;

    public static TheoryData<string, int> Versions => new()
    {
        { "1.12.2", 340 },
        { "1.16.5", 754 },
        { "1.20.4", 765 },
        { "1.21.11", 774 },
        { "26.2", 776 },
        { "26.3", 777 },
        { "26.4", 778 },
        { "26.4.1", 779 },
    };

    [NightlyTheory]
    [MemberData(nameof(Versions))]
    public async Task EntityStateMatchesTheVanillaServer(string release, int protocol)
    {
        await using Session session = await Session.StartAsync(release, protocol, output);
        List<(string, Func<Session, Task>)> checks =
        [
            ("item frames", FramesAsync),
            ("paintings", PaintingsAsync),
            ("leashes", LeashesAsync),
            ("vehicle", VehicleAsync),
            ("equipment", EquipmentAsync),
        ];
        if (protocol >= 759)
            checks.Add(("last death location", LastDeathAsync));

        await session.RunAsync(checks);
    }

    private static async Task FramesAsync(Session session)
    {
        bool flat = session.Protocol < 393;
        foreach (Direction direction in flat ? new[] { Direction.South, Direction.West, Direction.North, Direction.East } : Enum.GetValues<Direction>())
        {
            var anchor = new BlockPos(3, 152, -3);
            BlockPos support = anchor.Offset(direction.Opposite());
            await session.SendAsync($"setblock {support.X} {support.Y} {support.Z} minecraft:stone");
            int facing = flat ? Horizontal(direction) : (int)direction;
            await session.AssertPlaceAsync("item_frame", anchor, $"Facing:{facing}b");
            await session.SendAsync($"setblock {support.X} {support.Y} {support.Z} minecraft:air");
        }
    }

    private static async Task PaintingsAsync(Session session)
    {
        bool legacy = session.Protocol < 393;
        string motive = session.Protocol < 759 ? "Motive" : "variant", facing = session.Protocol < 759 ? "Facing" : "facing";
        foreach ((string name, string old) in new[] { ("bomb", "Bomb"), ("pool", "Pool"), ("graham", "Graham"), ("skull_and_roses", "SkullAndRoses"), ("pointer", "Pointer") })
            foreach ((BlockPos anchor, Direction direction) in new[] { (new BlockPos(0, 151, 3), Direction.North), (new BlockPos(-5, 151, 0), Direction.East) })
                await session.AssertPlaceAsync("painting", anchor, $"{motive}:\"{(legacy ? old : "minecraft:" + name)}\",{facing}:{Horizontal(direction)}b");
    }

    private static async Task LeashesAsync(Session session)
    {
        Guid self = session.Client.State.Self.Uuid;
        Entity led = await session.SummonAsync("pig", new Vec3d(2.5, 150, 0.5), $"NoAI:1b,NoGravity:1b,{session.Leash($"{{{session.UuidTag(self)}}}")}");
        await session.UntilAsync(() => led.LeashHolderId == session.Client.State.Self.EntityId, "the client is the holder");
        Assert.Null(led.LeashHolder);
        if (session.Protocol >= 393)
            await session.AskAsync($"data get entity @e[tag=made,limit=1] {session.LeashTag}", "I;");
        await session.SendAsync(session.Protocol < 393 ? "tp @e[tag=made] 2.5 180 0.5" : "teleport @e[tag=made,limit=1] 2.5 180 0.5");
        await session.UntilAsync(() => led.LeashHolderId is null, "the leash to the client broke");
        await session.SendAsync("kill @e[tag=made]");

        var id = new Guid("00000000-0000-0000-0000-00000000004d");
        await session.SendAsync($"summon {session.TypeName("armor_stand")} 3.5 150 2.5 {{NoGravity:1b,Tags:[\"holder\"],{session.UuidTag(id)}}}");
        await session.UntilAsync(() => session.Client.State.Entities.OfType("armor_stand").Any(), "the holder spawned");
        Entity holder = session.Client.State.Entities.OfType("armor_stand").Single();
        led = await session.SummonAsync("pig", new Vec3d(2.5, 150, 0.5), $"NoAI:1b,NoGravity:1b,{session.Leash($"{{{session.UuidTag(id)}}}")}");
        await session.UntilAsync(() => ReferenceEquals(led.LeashHolder, holder), "the armor stand is the holder");
        await session.SendAsync("kill @e[tag=holder]");
        await session.UntilAsync(() => led is { LeashHolder: null, LeashHolderId: null }, "the leash fell with its holder");
        await session.SendAsync("kill @e[tag=made]");

        // The server makes the knot itself when it restores a leash to a fence.
        await session.SendAsync("setblock 4 150 -4 " + (session.Protocol < 393 ? "minecraft:fence" : "minecraft:oak_fence"));
        string fence = session.Leash(session.Protocol < 766 ? "{X:4,Y:150,Z:-4}" : "[I;4,150,-4]");
        led = await session.SummonAsync("pig", new Vec3d(2.5, 150, -2.5), $"NoAI:1b,NoGravity:1b,{fence}");
        await session.UntilAsync(() => led.LeashHolder?.Type.Id.Path == "leash_knot", "the knot is the holder");
        await session.AssertServerPlaceAsync(led.LeashHolder!, "@e[type=" + session.TypeName("leash_knot") + (session.Protocol < 393 ? "]" : ",limit=1]"));
        await session.SendAsync("kill @e[tag=made]");
        await session.SendAsync("kill @e[type=" + session.TypeName("leash_knot") + "]");
    }

    private static async Task VehicleAsync(Session session)
    {
        SelfState self = session.Client.State.Self;
        Assert.Null(self.Vehicle);
        foreach (bool remove in new[] { false, true })
        {
            Entity cart = await session.SummonAsync("minecart", new Vec3d(2.5, 150, 0.5), "NoGravity:1b");
            await session.Client.Actions.Interaction.InteractEntityAsync(cart.Id, ct: session.Token);
            await session.UntilAsync(() => ReferenceEquals(self.Vehicle, cart), "the client rides the minecart");
            await session.AskAsync(
                session.Protocol < 393 ? $"testfor {Name} {{RootVehicle:{{Entity:{{id:\"minecraft:minecart\"}}}}}}" : $"data get entity {Name} RootVehicle.Entity.id",
                session.Protocol < 393 ? "Found " + Name : "minecraft:minecart");
            if (remove)
                await session.SendAsync("kill @e[tag=made]");
            else
                await session.GoHomeAsync();
            await session.UntilAsync(() => self.Vehicle is null, "the client got off");
            await session.SendAsync("kill @e[tag=made]");
            await session.GoHomeAsync();
        }
    }

    private static async Task EquipmentAsync(Session session)
    {
        Entity stand = await session.SummonAsync("armor_stand", new Vec3d(2.5, 150, 0.5), "NoGravity:1b");
        await Wear(stand, "armor.head", EquipmentSlot.Head, "iron_helmet");
        await Wear(stand, "weapon.mainhand", EquipmentSlot.MainHand, "iron_sword");
        await Wear(stand, "weapon.offhand", EquipmentSlot.OffHand, "shield");
        await Wear(stand, "armor.head", EquipmentSlot.Head, null);
        await session.SendAsync("kill @e[tag=made]");
        if (session.Protocol < 766)
            return;

        Entity horse = await session.SummonAsync("horse", new Vec3d(2.5, 150, 0.5), "NoAI:1b,NoGravity:1b,Tame:1b");
        await Wear(horse, "armor.body", EquipmentSlot.Body, "iron_horse_armor");
        if (session.Protocol >= 770)
            await Wear(horse, "saddle", EquipmentSlot.Saddle, "saddle");
        await session.SendAsync("kill @e[tag=made]");

        async Task Wear(Entity entity, string place, EquipmentSlot slot, string? item)
        {
            string id = "minecraft:" + (item ?? "air");
            await session.SendAsync(
                session.Protocol < 393 ? $"replaceitem entity @e[tag=made] slot.{place} {id}"
                : session.Protocol < 755 ? $"replaceitem entity @e[tag=made,limit=1] {place} {id}"
                : $"item replace entity @e[tag=made,limit=1] {place} with {id}");
            await session.UntilAsync(
                () => entity.TryGetEquipment(slot, out IMetadataSlot? worn) && (item is null ? worn is null : worn is ItemStack stack ? stack.Item.Id == Identifier.Minecraft(item) : session.Protocol < 393 && worn is { IsEmpty: false }),
                $"{slot} holds {id}");
            session.Note($"{entity.Type.Id.Path} {slot} = {id}");
        }
    }

    private static async Task LastDeathAsync(Session session)
    {
        SelfState self = session.Client.State.Self;
        Assert.Null(self.LastDeathLocation);
        await session.SendAsync($"kill {Name}");
        await session.UntilAsync(() => self.Health <= 0, "the client died");
        await session.Client.Actions.Session.RespawnAsync(session.Token);
        await session.UntilAsync(() => self.LastDeathLocation is not null, "the respawn named the death");
        string line = await session.AskAsync($"data get entity {Name} LastDeathLocation", "minecraft:overworld");
        int[] place = [.. Numbers().Matches(line[line.IndexOf("I;", StringComparison.Ordinal)..]).Take(3).Select(static match => int.Parse(match.Value, CultureInfo.InvariantCulture))];
        Assert.Equal(("minecraft:overworld", new BlockPos(place[0], place[1], place[2])), self.LastDeathLocation);
    }

    private static int Horizontal(Direction direction) => direction switch
    {
        Direction.South => 0,
        Direction.West => 1,
        Direction.North => 2,
        _ => 3,
    };

    [GeneratedRegex(@"-?\d+(\.\d+)?(E-?\d+)?")]
    private static partial Regex Numbers();

    /// <summary>One vanilla server and one client that stands on a platform at 150.</summary>
    private sealed class Session : IAsyncDisposable
    {
        private readonly string _release;
        private readonly LocalServer _server;
        private readonly ITestOutputHelper _output;
        private readonly CancellationTokenSource _budget = new(TimeSpan.FromMinutes(6));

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
                .Build();
        }

        internal UmpkClient Client { get; }

        internal int Protocol { get; }

        internal CancellationToken Token => _budget.Token;

        internal string LeashTag => Protocol < 766 ? "Leash" : "leash";

        /// <summary>The summon data of a leash. Before 1.14 the server ignores it without the second tag.</summary>
        internal string Leash(string holder) => $"{(Protocol < 477 ? "Leashed:1b," : "")}{LeashTag}:{holder}";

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
            await UntilAsync(() => Client.State.Self.HasSpawned, "the client spawned");

            // The teleport loads the chunks, and the platform catches the player. A creative player survives the fall that the server already counted.
            await SendAsync($"gamemode creative {Name}");
            await SendAsync($"tp {Name} 0.5 155 0.5");
            await Task.Delay(1500, Token);
            await SendAsync("fill -7 149 -7 7 149 7 minecraft:stone");
            await SendAsync("fill -3 150 4 3 155 4 minecraft:stone");
            await SendAsync("fill -6 150 -3 -6 155 3 minecraft:stone");
            await GoHomeAsync();
            await SendAsync($"gamemode survival {Name}");
            await UntilAsync(() => Client.State.Self.GameMode == GameMode.Survival, "the client is in survival mode");
        }

        internal Task SendAsync(string command) => _server.SendConsoleAsync(command, Token);

        internal async Task GoHomeAsync()
        {
            await SendAsync($"tp {Name} 0.5 150 0.5 0 0");
            await UntilAsync(() => Client.State.Self.Position.Subtract(new Vec3d(0.5, 150, 0.5)).LengthSqr() < 0.25, "the client stands on the platform");
            await Task.Delay(300, Token);
        }

        /// <summary>An entity name of 1.11 and later.</summary>
        internal string TypeName(string type) => "minecraft:" + type;

        internal string UuidTag(Guid uuid)
        {
            byte[] bytes = uuid.ToByteArray(bigEndian: true);
            int Part(int index) => System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(index * 4));
            return Protocol < 735
                ? $"UUIDMost:{System.Buffers.Binary.BinaryPrimitives.ReadInt64BigEndian(bytes)}L,UUIDLeast:{System.Buffers.Binary.BinaryPrimitives.ReadInt64BigEndian(bytes.AsSpan(8))}L"
                : $"UUID:[I;{Part(0)},{Part(1)},{Part(2)},{Part(3)}]";
        }

        /// <summary>Summons one entity with the tag <c>made</c> and returns the client's view of it.</summary>
        internal async Task<Entity> SummonAsync(string type, Vec3d place, string data)
        {
            HashSet<Entity> known = [.. await Client.InvokeAsync(static client => client.State.Entities.All.ToArray(), Token)];
            await SendAsync(FormattableString.Invariant($"summon {TypeName(type)} {place.X} {place.Y} {place.Z} {{Tags:[\"made\"],{data}}}"));
            Entity? found = null;
            await UntilAsync(
                async () =>
                {
                    Entity[] all = await Client.InvokeAsync(static client => client.State.Entities.All.ToArray(), Token);
                    found = all.FirstOrDefault(entity => !known.Contains(entity) && entity.Type.Id.Path == type);
                    return found is not null;
                },
                $"{type} spawned");
            return found!;
        }

        /// <summary>Summons a hanging entity, compares its place with the server's, and removes it.</summary>
        internal async Task AssertPlaceAsync(string type, BlockPos anchor, string data)
        {
            string block = Protocol < 770 ? $"TileX:{anchor.X},TileY:{anchor.Y},TileZ:{anchor.Z}" : $"block_pos:[I;{anchor.X},{anchor.Y},{anchor.Z}]";
            Entity entity = await SummonAsync(type, new Vec3d(anchor.X + 0.5, anchor.Y, anchor.Z + 0.5), $"{data},{block}");

            // The size of a painting may follow in a second packet.
            await Task.Delay(200, Token);
            await AssertServerPlaceAsync(entity, Protocol < 393 ? "@e[tag=made]" : "@e[tag=made,limit=1]");
            await SendAsync("kill @e[tag=made]");
            await UntilAsync(() => Client.State.Entities.Get(entity.Id) is null, $"{type} was removed");
        }

        internal async Task AssertServerPlaceAsync(Entity entity, string selector)
        {
            Vec3d position = await Client.InvokeAsync(_ => entity.Position, Token);
            if (Protocol < 393)
            {
                await AskAsync(FormattableString.Invariant($"testfor {selector} {{Pos:[{position.X}d,{position.Y}d,{position.Z}d]}}"), "Found ");
                return;
            }

            string line = await AskAsync($"data get entity {selector} Pos", "data: [");
            double[] place = [.. Numbers().Matches(line[line.IndexOf("data: [", StringComparison.Ordinal)..]).Select(static match => double.Parse(match.Value, CultureInfo.InvariantCulture))];
            Assert.Equal(new Vec3d(place[0], place[1], place[2]), position);
        }

        /// <summary>Runs a console command and returns the first line behind it that holds the expected text.</summary>
        internal async Task<string> AskAsync(string command, string expected)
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

            Note(answer!.Trim());
            return answer!;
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
                    await SendAsync("kill @e[tag=made]");
                }
            }

            if (failures.Count > 0)
                throw new AggregateException(failures);
        }

        internal void Note(object line) => _output.WriteLine($"[{_release}] {line}");

        internal Task UntilAsync(Func<bool> condition, string what) => UntilAsync(() => Task.FromResult(condition()), what);

        private async Task UntilAsync(Func<Task<bool>> condition, string what)
        {
            var clock = Stopwatch.StartNew();
            while (!await condition())
            {
                if (clock.Elapsed > TimeSpan.FromSeconds(20))
                    throw new TimeoutException($"Waited 20 s until {what}. Client: {Client.Status}, {Client.LastDisconnect}.");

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
