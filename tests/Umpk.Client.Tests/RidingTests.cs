using System.Globalization;
using System.IO.Compression;
using Umpk.Client.Events;
using Umpk.Client.Internal;
using Umpk.Client.Tests.Support;
using Umpk.Data.Java;
using Umpk.Game.Entities;
using Umpk.Game.Registries;
using Umpk.Geometry;
using Umpk.Physics;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>The local player as a passenger: the seat, the packets of each tick, the held input and the dismount.</summary>
public sealed partial class RidingTests
{
    private const int VehicleId = 700;
    private const float InputScale = 0.98F;
    private static readonly Vec3d s_start = new(4.5, 66, 4.5);

    /// <summary>Every row is the distance between a player and the vehicle that the original client put it on.</summary>
    [Fact]
    public void EverySeatMatchesTheOriginalClients()
    {
        using Stream resource = typeof(RidingTests).Assembly.GetManifestResourceStream("Umpk.Client.Tests.Fixtures.RidingSeats.native.tsv.gz")!;
        using var reader = new StreamReader(new GZipStream(resource, CompressionMode.Decompress));
        var failures = new List<string>();
        int rows = 0;
        while (reader.ReadLine() is { } line)
        {
            string[] cells = line.Split('\t');
            (int protocol, string type, bool baby, int index, float yaw) = (Int(0), cells[1], Int(2) == 1, Int(3), Int(4));
            var expected = new Vec3d(Number(5), Number(6), Number(7));

            // A slime's seat follows its size and a boat's first seat moves when a second rider joins; both have their own tests.
            if (type is "slime" or "magma_cube" or "armor_stand" or "warden")
                continue;

            rows++;
            Entity vehicle = Vehicle(protocol, type);
            vehicle.Yaw = yaw;
            if (baby)
                vehicle.Metadata.Set(type == "piglin" && protocol >= 751 ? RidingProfile.BabyIndex(protocol) + 1 : RidingProfile.BabyIndex(protocol), MetadataValue.Boolean(true));
            Vec3d actual = RidingProfile.ForProtocol(protocol).SeatOffset(vehicle, index, index + 1, riderScale: 1, new SeatMotion(protocol).Shift(vehicle, index, gameTime: 0));
            if (actual.Subtract(expected).Length() > 2.1E-4)
                failures.Add($"{line}: {actual}");

            int Int(int cell) => int.Parse(cells[cell], CultureInfo.InvariantCulture);
            double Number(int cell) => double.Parse(cells[cell], CultureInfo.InvariantCulture);
        }

        Assert.True(failures.Count == 0, $"{failures.Count} of {rows}:\n{string.Join('\n', failures.Take(40))}");
        Assert.True(rows > 13_000);
    }

    /// <summary>1.8.9 <c>ux.al</c>, <c>pk.al</c> and <c>tn.al</c>; 1.9.4 <c>aag.k</c> and <c>wk.ay</c>.</summary>
    [Theory]
    [InlineData(47, "boat", 0.4, -0.65, 0)]
    [InlineData(47, "minecart", 0, -0.35, 0)]
    [InlineData(47, "pig", 0, 0.325, 0)]
    [InlineData(47, "horse", 0, 0.85, 0)]
    [InlineData(47, "cow", 0, 0.625, 0)]
    [InlineData(47, "chicken", 0, 0, -0.1)]
    [InlineData(107, "boat", 0, -0.45, 0)]
    [InlineData(340, "commandblock_minecart", 0, -0.35, 0)]
    [InlineData(340, "donkey", 0, 0.6, 0)]
    [InlineData(340, "llama", 0, 0.9029, -0.3)]
    [InlineData(404, "skeleton_horse", 0, 0.6625, 0)]
    public void TheSeatsBefore1Point14FollowTheDecompiledClients(int protocol, string type, double x, double y, double z)
        => AssertClose(new Vec3d(x, y, z), RidingProfile.ForProtocol(protocol).SeatOffset(Vehicle(protocol, type), 0, 1, 1));

    [Theory]
    [InlineData(107, 13, 1, 0.6)]
    [InlineData(210, 14, 4, 0.6625)]
    [InlineData(210, 14, 2, 0.85)]
    public void AHorseBefore1Point11SitsByItsVariant(int protocol, int index, int variant, double y)
    {
        Entity horse = Vehicle(protocol, "horse");
        horse.Metadata.Set(index, MetadataValue.VarInt(variant));
        AssertClose(new Vec3d(0, y, 0), RidingProfile.ForProtocol(protocol).SeatOffset(horse, 0, 1, 1));
    }

    /// <summary>Boat.positionRider: the first of two riders moves 0.2 to the front.</summary>
    [Theory]
    [InlineData(340, "boat", -0.45)]
    [InlineData(763, "chest_boat", -0.45)]
    [InlineData(779, "oak_boat", -0.4125)]
    public void TheFirstOfTwoBoatRidersMovesToTheFront(int protocol, string type, double y)
    {
        Entity boat = Vehicle(protocol, type);
        boat.Yaw = 90;
        AssertClose(new Vec3d(-0.2, y, 0), RidingProfile.ForProtocol(protocol).SeatOffset(boat, 0, 2, 1));
        AssertClose(new Vec3d(0.6, y, 0), RidingProfile.ForProtocol(protocol).SeatOffset(boat, 1, 2, 1));
    }

    [Theory]
    [InlineData(340, 12, 4, 1.18)]
    [InlineData(754, 15, 4, 1.2106)]
    [InlineData(763, 16, 1, 0.04015)]
    [InlineData(765, 16, 1, -0.095425)]
    [InlineData(774, 16, 4, 1.4175)]
    [InlineData(779, 18, 2, 0.40875)]
    public void ASlimeSeatGrowsWithTheSlime(int protocol, int index, int size, double y)
    {
        Entity slime = Vehicle(protocol, "slime");
        slime.Metadata.Set(index, MetadataValue.VarInt(size));
        AssertClose(new Vec3d(0, y, 0), RidingProfile.ForProtocol(protocol).SeatOffset(slime, 0, 1, 1));
    }

    [Theory]
    [InlineData(340, 11, 0, 1.13125)]
    [InlineData(340, 11, 1, 0.390625)]
    [InlineData(340, 11, 16, -0.35)]
    [InlineData(779, 15, 0, 1.375)]
    [InlineData(779, 15, 1, 0.3875)]
    [InlineData(779, 15, 17, -0.6)]
    public void AnArmorStandSeatFollowsItsFlags(int protocol, int index, int flags, double y)
    {
        Entity stand = Vehicle(protocol, "armor_stand");
        stand.Metadata.Set(index, MetadataValue.Byte((sbyte)flags));
        AssertClose(new Vec3d(0, y, 0), RidingProfile.ForProtocol(protocol).SeatOffset(stand, 0, 1, 1));
    }

    /// <summary>The scale attribute scales the vehicle's attachment point, and the rider's own scale scales the point that it sits with.</summary>
    [Fact]
    public void TheScaleAttributeMovesTheSeat()
    {
        Entity pig = Vehicle(779, "pig");
        pig.Attributes.GetOrCreate(JavaGameData.Registries(779).Attributes[Identifier.Minecraft("scale")]).BaseValue = 2;
        AssertClose(new Vec3d(0, (0.26875 + 0.6) * 2 - 0.6, 0), RidingProfile.ForProtocol(779).SeatOffset(pig, 0, 1, 1));
        AssertClose(new Vec3d(0, (0.26875 + 0.6) * 2 - 0.3, 0), RidingProfile.ForProtocol(779).SeatOffset(pig, 0, 1, 0.5));
    }

    /// <summary>The player follows the vehicle and neither falls nor walks. Each tick sends what the original LocalPlayer sends as a passenger.</summary>
    [Theory]
    [InlineData(47)]
    [InlineData(340)]
    [InlineData(404)]
    [InlineData(498)]
    [InlineData(754)]
    [InlineData(763)]
    [InlineData(767)]
    [InlineData(768)]
    [InlineData(770)]
    [InlineData(774)]
    [InlineData(776)]
    [InlineData(777)]
    [InlineData(779)]
    public async Task APassengerFollowsItsVehicleAndSendsVanillasPackets(int protocol)
    {
        await using BlockUseSession session = await RidingAsync(protocol, "minecart");
        Entity cart = session.Client.State.Entities.Get(VehicleId)!;

        List<IPacket> first = await TickAsync(session);
        Assert.Equal(IdlePackets(protocol), Names(first));
        AssertSeated(session, cart);

        await MoveVehicleAsync(session, protocol, s_start.Add(1, 0.5, -1));
        List<IPacket> second = await TickAsync(session);
        Assert.Equal(IdlePackets(protocol), Names(second));
        AssertSeated(session, cart);
        Assert.Equal(Vec3d.Zero, session.Client.State.Self.Velocity);
        Assert.False(session.Client.State.Self.OnGround);

        await session.Client.Actions.Movement.SteerVehicleAsync(new MovementInput { Forward = true, Right = true, Jump = true }, session.Token);
        List<IPacket> steered = await TickAsync(session);
        if (protocol < 768)
        {
            Assert.Equal(["move_player_rot", "steer"], Names(steered));
            Assert.Equal(new ServerboundSteerVehiclePacket(-InputScale, InputScale, 1), Assert.Single(steered.OfType<ServerboundSteerVehiclePacket>()));
        }
        else
        {
            Assert.Equal(["player_input", "move_player_rot", "client_tick_end"], Names(steered));
            Assert.Equal(new ServerboundPlayerInputPacket(true, false, false, true, true, false, false), Assert.Single(steered.OfType<ServerboundPlayerInputPacket>()));
        }

        List<IPacket> held = await TickAsync(session);
        Assert.Equal(IdlePackets(protocol), Names(held));
        if (protocol < 768)
            Assert.Equal(new ServerboundSteerVehiclePacket(-InputScale, InputScale, 1), Assert.Single(held.OfType<ServerboundSteerVehiclePacket>()));
    }

    /// <summary>The dismount presses sneak the way the era reads it, waits for the server, and lets go after one tick on foot.</summary>
    [Theory]
    [InlineData(47)]
    [InlineData(340)]
    [InlineData(498)]
    [InlineData(754)]
    [InlineData(767)]
    [InlineData(769)]
    [InlineData(770)]
    [InlineData(774)]
    [InlineData(779)]
    public async Task DismountPressesSneakUntilTheServerTakesThePlayerOff(int protocol)
    {
        await using BlockUseSession session = await RidingAsync(protocol, "pig");
        await TickAsync(session);

        Task dismount = session.Client.Actions.Movement.DismountAsync(session.Token);
        await session.Client.InvokeAsync(_ => true, session.Token);
        List<IPacket> pressed = await TickAsync(session);
        Assert.True(session.Client.State.Self.Sneaking);
        Assert.False(dismount.IsCompleted);
        if (protocol < 768)
        {
            Assert.Equal(["move_player_rot", "steer"], Names(pressed));
            ServerboundSteerVehiclePacket steer = Assert.Single(pressed.OfType<ServerboundSteerVehiclePacket>());
            Assert.Equal(2, steer.Flags);
        }
        else
        {
            Assert.Equal(protocol < 771 ? [new ServerboundPlayerCommandPacket(session.Client.State.Self.EntityId, 0, 0)] : [], pressed.OfType<ServerboundPlayerCommandPacket>());
            Assert.True(Assert.Single(pressed.OfType<ServerboundPlayerInputPacket>()).Shift);
        }

        await DismountFromServerAsync(session, protocol);
        Assert.Null(session.Client.State.Self.Vehicle);
        List<IPacket> onFoot = await TickAsync(session);
        await dismount.WaitAsync(session.Token);
        onFoot.AddRange(await TickAsync(session));
        Assert.False(session.Client.State.Self.Sneaking);

        // Through 1.21.1 the steer packet carried the key, so the press shows up on foot together with the release.
        Assert.Equal(protocol < 768 ? [0, 1] : protocol < 771 ? [1] : Array.Empty<int>(), onFoot.OfType<ServerboundPlayerCommandPacket>().Select(command => command.Action));
        if (protocol >= 768)
            Assert.False(Assert.Single(onFoot.OfType<ServerboundPlayerInputPacket>()).Shift);
    }

    /// <summary>After the dismount the player falls and walks from where the server put it.</summary>
    [Theory]
    [InlineData(47)]
    [InlineData(340)]
    [InlineData(754)]
    [InlineData(767)]
    [InlineData(774)]
    [InlineData(779)]
    public async Task FreeMovementStartsAgainAtTheServersPosition(int protocol)
    {
        await using BlockUseSession session = await RidingAsync(protocol, "horse");
        await TickAsync(session);
        await DismountFromServerAsync(session, protocol);
        var ground = new Vec3d(2.5, 65, 2.5);
        await PositionAsync(session, ground, 9);

        List<IPacket> packets = await TickAsync(session);

        Assert.DoesNotContain(packets, packet => packet is ServerboundSteerVehiclePacket);
        Assert.Equal(ground.X, session.Client.State.Self.Position.X);
        Assert.Equal(ground.Z, session.Client.State.Self.Position.Z);
        Assert.InRange(session.Client.State.Self.Position.Y, ground.Y - 0.1, ground.Y);
    }

    /// <summary>From 1.21.2 a passenger confirms a teleport without moving. 1.16 gets off on every position packet, and 1.17 to 1.19.3 on one that asks for it.</summary>
    [Theory]
    [InlineData(340, false, true, true)]
    [InlineData(578, false, true, true)]
    [InlineData(735, false, false, true)]
    [InlineData(754, false, false, true)]
    [InlineData(755, false, true, true)]
    [InlineData(755, true, false, true)]
    [InlineData(761, true, false, true)]
    [InlineData(762, false, true, true)]
    [InlineData(767, false, true, true)]
    [InlineData(768, false, true, false)]
    [InlineData(779, false, true, false)]
    public async Task APositionPacketActsOnAPassengerAsInVanilla(int protocol, bool dismount, bool stays, bool moves)
    {
        await using BlockUseSession session = await RidingAsync(protocol, "pig");
        await TickAsync(session);
        Vec3d seat = session.Client.State.Self.Position;
        var target = new Vec3d(9.5, 70, 9.5);
        int changes = 0;
        session.Client.Events.Subscribe<EntityPassengersChanged>(_ => changes++);

        await session.Send(new ClientboundPlayerPositionPacket(target.X, target.Y, target.Z, 0, 0, 0, 9, new PositionMoveRotation(target, Vec3d.Zero, 0, 0)) { DismountVehicle = dismount });
        int seen = session.ObservedOutbound.Count;
        await session.Barrier();

        Assert.Equal(stays, session.Client.State.Self.Vehicle is not null);
        Assert.Equal(stays ? 0 : 1, changes);
        Assert.Equal(moves ? target : seat, session.Client.State.Self.Position);
        IPacket[] answer = [.. session.ObservedOutbound.Skip(seen)];
        Assert.Equal(9, Assert.Single(answer.OfType<ServerboundAcceptTeleportationPacket>()).TeleportId);
        if (answer.OfType<ServerboundMovePlayerPosRotPacket>().SingleOrDefault() is { } echo)
            Assert.Equal(moves ? target : seat, new Vec3d(echo.X, echo.Y, echo.Z));
    }

    /// <summary>1.8 Entity.mountEntity(null) puts the rider on top of the vehicle. Later clients wait for the server.</summary>
    [Theory]
    [InlineData(47, 0.9)]
    [InlineData(340, 0.325)]
    public async Task OnlyThe1Point8ClientStepsOnTopOfTheVehicle(int protocol, double y)
    {
        await using BlockUseSession session = await RidingAsync(protocol, "pig");
        await TickAsync(session);
        await DismountFromServerAsync(session, protocol);
        AssertClose(s_start.Add(0, y, 0), session.Client.State.Self.Position);
    }

    /// <summary>A boat turns a new rider to its front from 1.18.2 and keeps every rider within 105 degrees of it from 1.9.</summary>
    [Theory]
    [InlineData(47, 170F, 170F)]
    [InlineData(340, 170F, 105F)]
    [InlineData(757, 170F, 105F)]
    [InlineData(758, 0F, 105F)]
    [InlineData(779, 0F, 105F)]
    public async Task ABoatLimitsTheRidersYaw(int protocol, float mounted, float turned)
    {
        await using BlockUseSession session = await SessionAsync(protocol);
        await SpawnAsync(session, protocol, protocol >= 768 ? "oak_boat" : "boat");
        await session.Client.Actions.Movement.SetRotationAsync(170F, 0F, session.Token);
        await MountAsync(session, protocol);
        await TickAsync(session);
        Assert.Equal(protocol is 340 or 757 ? 105F : mounted, session.Client.State.Self.Yaw);

        await session.Client.Actions.Movement.SetRotationAsync(170F, 0F, session.Token);
        await TickAsync(session);
        Assert.Equal(turned, session.Client.State.Self.Yaw);
    }

    /// <summary>The server can close the connection before it takes the player off. Nothing would end the wait then.</summary>
    [Theory]
    [InlineData(754)]
    [InlineData(779)]
    public async Task ADismountEndsWithTheSession(int protocol)
    {
        await using BlockUseSession session = await RidingAsync(protocol, "pig");
        Task dismount = session.Client.Actions.Movement.DismountAsync();
        await session.Client.InvokeAsync(_ => true, session.Token);

        await session.Server.DisposeAsync();

        await Assert.ThrowsAsync<ConnectionClosedException>(() => dismount.WaitAsync(session.Token));
        Assert.False(session.Client.State.Self.Sneaking);
    }

    /// <summary>Two callers share the key. It stays down until the last one stops waiting.</summary>
    [Fact]
    public async Task ACancelledDismountLeavesTheKeyToTheOther()
    {
        await using BlockUseSession session = await RidingAsync(779, "pig");
        using var first = new CancellationTokenSource();
        using var second = new CancellationTokenSource();
        Task cancelled = session.Client.Actions.Movement.DismountAsync(first.Token);
        Task waiting = session.Client.Actions.Movement.DismountAsync(second.Token);
        Assert.True(await session.Client.InvokeAsync(client => client.State.Self.Sneaking, session.Token));

        await first.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
        Assert.True(session.Client.State.Self.Sneaking);

        await second.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        Assert.False(session.Client.State.Self.Sneaking);
    }

    /// <summary>An awaited handler holds up the ticks, so the wait could never end.</summary>
    [Fact]
    public async Task ADismountInsideAHandlerIsRefused()
    {
        await using BlockUseSession session = await RidingAsync(779, "pig");
        Task[] refused = await session.Client.InvokeAsync(client => new[] { client.Actions.Movement.DismountAsync(session.Token) }, session.Token);
        await Assert.ThrowsAsync<InvalidOperationException>(() => refused[0]);
        Assert.False(session.Client.State.Self.Sneaking);
    }

    [Fact]
    public async Task SteeringAndDismountingNeedAVehicle()
    {
        await using BlockUseSession session = await SessionAsync(779);
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.Client.Actions.Movement.SteerVehicleAsync(new MovementInput { Forward = true }, session.Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.Client.Actions.Movement.DismountAsync(session.Token));
    }

    /// <summary>The keys belong to one ride: the next vehicle starts without them.</summary>
    [Theory]
    [InlineData(754)]
    [InlineData(779)]
    public async Task TheHeldInputEndsWithTheRide(int protocol)
    {
        await using BlockUseSession session = await RidingAsync(protocol, "minecart");
        await session.Client.Actions.Movement.SteerVehicleAsync(new MovementInput { Forward = true }, session.Token);
        await TickAsync(session);
        await DismountFromServerAsync(session, protocol);
        await TickAsync(session);
        await MountAsync(session, protocol);
        List<IPacket> packets = await TickAsync(session);

        Assert.DoesNotContain(packets, packet => packet is ServerboundSteerVehiclePacket { Forward: not 0 } or ServerboundPlayerInputPacket { Forward: true });
    }

    /// <summary>A caller may steer as soon as <c>Vehicle</c> is set, before the first tick of the ride.</summary>
    [Theory]
    [InlineData(754)]
    [InlineData(779)]
    public async Task InputFromBeforeTheFirstTickOfTheRideCounts(int protocol)
    {
        await using BlockUseSession session = await RidingAsync(protocol, "minecart");
        await session.Client.Actions.Movement.SteerVehicleAsync(new MovementInput { Forward = true }, session.Token);
        Assert.Contains(await TickAsync(session), packet => packet is ServerboundSteerVehiclePacket { Forward: InputScale } or ServerboundPlayerInputPacket { Forward: true });
    }

    /// <summary>The ordinary sneak action sends what the era's passenger sends, once.</summary>
    [Theory]
    [InlineData(340)]
    [InlineData(767)]
    [InlineData(768)]
    [InlineData(770)]
    [InlineData(771)]
    [InlineData(779)]
    public async Task TheSneakActionReachesTheServerFromAVehicle(int protocol)
    {
        await using BlockUseSession session = await RidingAsync(protocol, "pig");
        await TickAsync(session);
        await session.Client.Actions.Movement.SteerVehicleAsync(new MovementInput { Forward = true }, session.Token);
        await TickAsync(session);
        int seen = session.ObservedOutbound.Count;

        await session.Client.Actions.Movement.SetSneakingAsync(true, session.Token);
        await TickAsync(session);
        await TickAsync(session);

        IPacket[] sent = [.. session.ObservedOutbound.Skip(seen)];
        Assert.Equal(protocol is >= 768 and < 771 ? 1 : 0, sent.Count(packet => packet is ServerboundPlayerCommandPacket));
        if (protocol < 768)
            Assert.All(sent.OfType<ServerboundSteerVehiclePacket>(), steer => Assert.Equal(2, steer.Flags));
        else
            Assert.Equal(new ServerboundPlayerInputPacket(true, false, false, false, false, true, false), Assert.Single(sent.OfType<ServerboundPlayerInputPacket>()));
    }

    /// <summary>The place in the passenger list is the seat: the second rider of a boat sits behind.</summary>
    [Theory]
    [InlineData(340)]
    [InlineData(779)]
    public async Task ThePassengerListGivesTheSeat(int protocol)
    {
        await using BlockUseSession session = await SessionAsync(protocol);
        await SpawnAsync(session, protocol, protocol >= 768 ? "oak_boat" : "boat");
        await SpawnAsync(session, protocol, "pig", VehicleId + 1);
        int self = session.Client.State.Self.EntityId;
        await session.Send(new ClientboundSetPassengersPacket(VehicleId, [VehicleId + 1, self]));
        await TickAsync(session);
        Assert.Equal(s_start.Z - 0.6, session.Client.State.Self.Position.Z, 5);

        await session.Send(new ClientboundSetPassengersPacket(VehicleId, [self, VehicleId + 1]));
        await TickAsync(session);
        Assert.Equal(s_start.Z + 0.2, session.Client.State.Self.Position.Z, 5);

        await session.Send(new ClientboundSetPassengersPacket(VehicleId, [self]));
        await TickAsync(session);
        Assert.Equal(s_start.Z, session.Client.State.Self.Position.Z, 5);
    }

    /// <summary>A walk cannot move a passenger, so it ends with a reason instead of waiting.</summary>
    [Fact]
    public async Task NavigationEndsWhileThePlayerRides()
    {
        await using BlockUseSession session = await SessionAsync(779, pathfinding: true);
        await SpawnAsync(session, 779, "minecart");
        await MountAsync(session, 779);
        await TickAsync(session);

        Task walk = session.Client.Navigation.MoveToVerifiedAsync(s_start.Add(1, 0, 0), session.Token);
        while (!walk.IsCompleted)
            await TickAsync(session);

        InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(() => walk);
        Assert.Contains("vehicle", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>Without physics the host owns the position, so the tick neither moves the player nor speaks for it.</summary>
    [Fact]
    public async Task RidingNeedsThePhysicsFeature()
    {
        await using BlockUseSession session = await BlockUseSession.Create(754, "stone");
        await SpawnAsync(session, 754, "minecart");
        await MountAsync(session, 754);
        Vec3d before = session.Client.State.Self.Position;
        Assert.DoesNotContain(await TickAsync(session), packet => packet is ServerboundSteerVehiclePacket or ServerboundMovePlayerRotPacket);
        Assert.Equal(before, session.Client.State.Self.Position);
        await Assert.ThrowsAsync<FeatureDisabledException>(() => session.Client.Actions.Movement.SteerVehicleAsync(new MovementInput { Forward = true }, session.Token));
        await Assert.ThrowsAsync<FeatureDisabledException>(() => session.Client.Actions.Movement.DismountAsync(session.Token));
    }

    /// <summary>1.8 to 1.14 slow the input as soon as sneak is down; 1.15 to 1.20.1 one tick later; 1.20.2 to 1.21.1 never while riding.</summary>
    [Theory]
    [InlineData(47, 0.3F, 0.3F)]
    [InlineData(498, 0.3F, 0.3F)]
    [InlineData(573, 1F, 0.3F)]
    [InlineData(763, 1F, 0.3F)]
    [InlineData(764, 1F, 1F)]
    [InlineData(767, 1F, 1F)]
    public async Task SneakingSlowsTheSteerInputAsInVanilla(int protocol, float first, float second)
    {
        await using BlockUseSession session = await RidingAsync(protocol, "minecart");
        await TickAsync(session);
        await session.Client.Actions.Movement.SteerVehicleAsync(new MovementInput { Forward = true, Sneak = true }, session.Token);
        Assert.Equal(first * InputScale, Assert.Single((await TickAsync(session)).OfType<ServerboundSteerVehiclePacket>()).Forward);
        Assert.Equal(second * InputScale, Assert.Single((await TickAsync(session)).OfType<ServerboundSteerVehiclePacket>()).Forward);
    }

    private static string[] IdlePackets(int protocol) => protocol < 768 ? ["move_player_rot", "steer"] : ["move_player_rot", "client_tick_end"];

    private static string[] Names(IEnumerable<IPacket> packets) => [.. packets.Select(packet => packet switch
    {
        ServerboundSteerVehiclePacket => "steer",
        ServerboundMovePlayerRotPacket => "move_player_rot",
        ServerboundPlayerInputPacket => "player_input",
        ServerboundClientTickEndPacket => "client_tick_end",
        ServerboundPaddleBoatPacket => "paddle_boat",
        ServerboundMoveVehiclePacket => "move_vehicle",
        _ => packet.GetType().Name,
    })];

    private static void AssertSeated(BlockUseSession session, Entity vehicle)
        => AssertClose(vehicle.Position.Add(RidingProfile.ForProtocol(session.Protocol).SeatOffset(vehicle, 0, 1, 1)), session.Client.State.Self.Position);

    private static void AssertClose(Vec3d expected, Vec3d actual) => Assert.True(actual.Subtract(expected).Length() < 1E-5, $"expected {expected}, got {actual}");

    private static async Task<List<IPacket>> TickAsync(BlockUseSession session)
    {
        await session.Barrier();
        int seen = session.ObservedOutbound.Count;
        await session.Tick();
        await session.Barrier();
        return [.. session.ObservedOutbound.Skip(seen).Where(packet => packet is not ServerboundPlayKeepAlivePacket)];
    }

    private static async Task<BlockUseSession> SessionAsync(int protocol, bool pathfinding = false)
    {
        BlockUseSession session = await BlockUseSession.Create(protocol, "stone", physics: true, pathfinding: pathfinding);
        if (protocol >= 769)
            for (int tick = 0; tick < 62; tick++)
                await session.Tick();
        await TickAsync(session);
        return session;
    }

    private static async Task<BlockUseSession> RidingAsync(int protocol, string type)
    {
        BlockUseSession session = await SessionAsync(protocol);
        await SpawnAsync(session, protocol, type);
        await MountAsync(session, protocol);
        Assert.NotNull(session.Client.State.Self.Vehicle);
        return session;
    }

    private static async Task SpawnAsync(BlockUseSession session, int protocol, string type, int entityId = VehicleId, Vec3d? place = null)
    {
        Vec3d at = place ?? s_start;
        RegistryAccess registries = JavaGameData.Registries(protocol);
        bool isObject = type.EndsWith("boat", StringComparison.Ordinal) || type.EndsWith("minecart", StringComparison.Ordinal);
        int id = (isObject ? registries.LegacyObjectTypes ?? registries.EntityTypes : registries.EntityTypes)[Identifier.Minecraft(type)].NetworkId;
        IPacket spawn = isObject || protocol >= 759
            ? new ClientboundAddEntityPacket(entityId, new Guid(entityId, 0, 0, new byte[8]), id, at.X, at.Y, at.Z, 0, 0, 0, 0, 0, 0, 0, null)
            : new ClientboundAddMobPacket(entityId, id, at.X, at.Y, at.Z, 0, 0, 0, 0, 0, 0, new EntityMetadataList([], []));
        await session.Send(spawn);
        await session.Barrier();
    }

    private static async Task MountAsync(BlockUseSession session, int protocol)
    {
        int self = session.Client.State.Self.EntityId;
        await session.Send(protocol == 47 ? new ClientboundSetEntityLinkPacket(self, VehicleId, false) : new ClientboundSetPassengersPacket(VehicleId, [self]));
        await session.Barrier();
    }

    private static async Task DismountFromServerAsync(BlockUseSession session, int protocol)
    {
        await session.Send(protocol == 47 ? new ClientboundSetEntityLinkPacket(session.Client.State.Self.EntityId, -1, false) : new ClientboundSetPassengersPacket(VehicleId, []));
        await session.Barrier();
    }

    private static async Task PositionAsync(BlockUseSession session, Vec3d position, int teleport)
    {
        await session.Send(new ClientboundPlayerPositionPacket(position.X, position.Y, position.Z, 0, 0, 0, teleport, new PositionMoveRotation(position, Vec3d.Zero, 0, 0)));
        await session.Barrier();
    }

    private static async Task MoveVehicleAsync(BlockUseSession session, int protocol, Vec3d position)
    {
        await session.Send(new ClientboundTeleportEntityPacket(VehicleId, position.X, position.Y, position.Z, 0, 0, false, protocol >= 768 ? new PositionMoveRotation(position, Vec3d.Zero, 0, 0) : null, 0));
        await session.Barrier();
    }

    private static Entity Vehicle(int protocol, string type)
    {
        RegistryAccess registries = JavaGameData.Registries(protocol);
        Identifier id = Identifier.Minecraft(type);
        RegistryEntry<EntityTypeDefinition> entry = registries.EntityTypes.TryGet(id, out RegistryEntry<EntityTypeDefinition> found) ? found : registries.LegacyObjectTypes![id];
        return new Entity(VehicleId, Guid.Empty, entry) { Position = s_start };
    }
}
