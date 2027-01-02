using Umpk.Client.Internal;
using Umpk.Client.Tests.Support;
using Umpk.Game.Entities;
using Umpk.Geometry;
using Umpk.Physics;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>A boat that the local player steers: the client moves it, reports it and ignores the server's movement packets for it.</summary>
public sealed partial class RidingTests
{
    private const int OtherId = 701;
    private static readonly MovementInput s_forward = new() { Forward = true };

    /// <summary>The order of <c>AbstractBoat.tick</c> and <c>LocalPlayer.tick</c>: the paddles leave with the boat's own tick, its place after the player's rotation and input.</summary>
    [Theory]
    [InlineData(477)]
    [InlineData(498)]
    [InlineData(578)]
    [InlineData(736)]
    [InlineData(754)]
    [InlineData(758)]
    [InlineData(763)]
    [InlineData(767)]
    [InlineData(768)]
    [InlineData(769)]
    [InlineData(770)]
    [InlineData(773)]
    [InlineData(774)]
    [InlineData(776)]
    [InlineData(777)]
    [InlineData(778)]
    [InlineData(779)]
    public async Task ASteeredBoatMovesAndReportsItsPlace(int protocol)
    {
        await using BlockUseSession session = await BoatAsync(protocol);
        Entity boat = session.Client.State.Entities.Get(VehicleId)!;
        Assert.Equal(SteeringPackets(protocol), Names(await TickAsync(session)));

        // The keys reach the boat after it moved, so the first tick only takes them.
        await session.Client.Actions.Movement.SteerVehicleAsync(s_forward, session.Token);
        List<IPacket> pressed = await TickAsync(session);
        Assert.Equal(new ServerboundPaddleBoatPacket(false, false), Assert.Single(pressed.OfType<ServerboundPaddleBoatPacket>()));
        Assert.Equal(s_start.Z, boat.Position.Z);

        for (int tick = 0; tick < 20; tick++)
        {
            List<IPacket> packets = await TickAsync(session);
            Assert.Equal(SteeringPackets(protocol), Names(packets));
            Assert.Equal(new ServerboundPaddleBoatPacket(true, true), Assert.Single(packets.OfType<ServerboundPaddleBoatPacket>()));
            Assert.Equal(
                new ServerboundMoveVehiclePacket(boat.Position.X, boat.Position.Y, boat.Position.Z, boat.Yaw, boat.Pitch, protocol >= 769 && boat.OnGround),
                Assert.Single(packets.OfType<ServerboundMoveVehiclePacket>()));
            AssertSeated(session, boat);
        }

        Assert.Equal(s_start.Y, boat.Position.Y, 9);
        Assert.InRange(boat.Position.Z, s_start.Z + 1, s_start.Z + 4);
        Assert.True(boat.OnGround);
        Assert.True(boat.Velocity.Z > 0.05);
    }

    /// <summary>The boat turns its rider. Through 26.2 the player reports the rotation from before the seat turned it.</summary>
    [Theory]
    [InlineData(754, 1)]
    [InlineData(774, 1)]
    [InlineData(776, 1)]
    [InlineData(777, 0)]
    [InlineData(779, 0)]
    public async Task ABoatTurnsItsRider(int protocol, int ticksLate)
    {
        await using BlockUseSession session = await BoatAsync(protocol);
        Entity boat = session.Client.State.Entities.Get(VehicleId)!;
        await session.Client.Actions.Movement.SteerVehicleAsync(new MovementInput { Right = true }, session.Token);
        var yaws = new List<float>();
        for (int tick = 0; tick < 6; tick++)
        {
            List<IPacket> packets = await TickAsync(session);
            yaws.Add(session.Client.State.Self.Yaw);
            Assert.Equal(boat.Yaw, session.Client.State.Self.Yaw);
            if (tick >= ticksLate)
                Assert.Equal(yaws[tick - ticksLate], Assert.Single(packets.OfType<ServerboundMovePlayerRotPacket>()).Yaw);
        }

        Assert.True(yaws[^1] > 3F);
    }

    /// <summary>The server sends the boat's movement to its driver too. Only a vehicle correction moves it, and the client answers that with the place it took.</summary>
    [Theory]
    [InlineData(498)]
    [InlineData(754)]
    [InlineData(767)]
    [InlineData(768)]
    [InlineData(770)]
    [InlineData(774)]
    [InlineData(779)]
    public async Task OnlyACorrectionMovesASteeredBoat(int protocol)
    {
        await using BlockUseSession session = await BoatAsync(protocol);
        Entity boat = session.Client.State.Entities.Get(VehicleId)!;
        await TickAsync(session);
        Vec3d here = boat.Position;

        await session.Send(new ClientboundMoveEntityPosPacket(VehicleId, 4096, 0, 0, false));
        await session.Send(new ClientboundMoveEntityPosRotPacket(VehicleId, 4096, 0, 0, 64, 0, false));
        await session.Send(new ClientboundMoveEntityRotPacket(VehicleId, 64, 0, false));
        if (protocol >= 768)
            await session.Send(new ClientboundEntityPositionSyncPacket(VehicleId, new PositionMoveRotation(here.Add(3, 0, 0), Vec3d.Zero, 90, 0), false)
            {
                Path = protocol >= 777 ? new EntityPositionPath.Linear(here.Add(3, 0, 0)) { HeadYRot = 0 } : null,
            });
        else
            await MoveVehicleAsync(session, protocol, here.Add(3, 0, 0));

        await session.Barrier();
        Assert.Equal(here, boat.Position);
        Assert.Equal(0F, boat.Yaw);
        await TickAsync(session);
        Assert.Equal(here, boat.Position);

        Vec3d corrected = here.Add(0, 0, 2);
        int seen = session.ObservedOutbound.Count;
        await session.Send(new ClientboundMoveVehiclePacket(corrected.X, corrected.Y, corrected.Z, 90, 0));
        await session.Barrier();
        Assert.Equal(
            new ServerboundMoveVehiclePacket(corrected.X, corrected.Y, corrected.Z, 90, 0, protocol >= 769 && boat.OnGround),
            Assert.Single(session.ObservedOutbound.Skip(seen).OfType<ServerboundMoveVehiclePacket>()));

        await session.Client.Actions.Movement.SteerVehicleAsync(s_forward, session.Token);
        for (int tick = 0; tick < 10; tick++)
            await TickAsync(session);

        // A boat with a yaw of 90 degrees drives toward negative x.
        Assert.Equal(corrected.Z, boat.Position.Z, 3);
        Assert.InRange(boat.Position.X, corrected.X - 3, corrected.X - 0.3);
    }

    /// <summary>A push from the server adds to the boat's own movement.</summary>
    [Theory]
    [InlineData(754)]
    [InlineData(779)]
    public async Task TheServerCanPushASteeredBoat(int protocol)
    {
        await using BlockUseSession session = await BoatAsync(protocol);
        Entity boat = session.Client.State.Entities.Get(VehicleId)!;
        await TickAsync(session);
        boat.Velocity = new Vec3d(0.5, 0, 0);
        await TickAsync(session);
        Assert.InRange(boat.Position.X, s_start.X + 0.2, s_start.X + 0.5);
    }

    /// <summary>Only the front seat steers. The second rider follows the server as on any vehicle.</summary>
    [Theory]
    [InlineData(498)]
    [InlineData(754)]
    [InlineData(770)]
    [InlineData(773)]
    [InlineData(779)]
    public async Task TheSecondRiderDoesNotSteer(int protocol)
    {
        await using BlockUseSession session = await BoatAsync(protocol, mount: false);
        Entity boat = session.Client.State.Entities.Get(VehicleId)!;
        await SpawnAsync(session, protocol, "pig", OtherId);
        await session.Send(new ClientboundSetPassengersPacket(VehicleId, [OtherId, session.Client.State.Self.EntityId]));
        await session.Barrier();
        await session.Client.Actions.Movement.SteerVehicleAsync(s_forward, session.Token);
        for (int tick = 0; tick < 5; tick++)
            Assert.DoesNotContain(await TickAsync(session), packet => packet is ServerboundPaddleBoatPacket or ServerboundMoveVehiclePacket);

        Assert.Equal(s_start, boat.Position);
        Vec3d moved = s_start.Add(1, 0, 0);
        await MoveVehicleAsync(session, protocol, moved);
        for (int tick = 0; tick < 12; tick++)
            await TickAsync(session);

        AssertClose(moved, boat.Position);

        // Once the other rider leaves, the player has the front seat.
        await MountAsync(session, protocol);
        Assert.Equal(SteeringPackets(protocol), Names(await TickAsync(session)));
    }

    /// <summary>After the ride the boat belongs to the server again.</summary>
    [Theory]
    [InlineData(498)]
    [InlineData(767)]
    [InlineData(770)]
    [InlineData(773)]
    [InlineData(779)]
    public async Task ALeftBoatFollowsTheServerAgain(int protocol)
    {
        await using BlockUseSession session = await BoatAsync(protocol);
        Entity boat = session.Client.State.Entities.Get(VehicleId)!;
        await session.Client.Actions.Movement.SteerVehicleAsync(s_forward, session.Token);
        for (int tick = 0; tick < 5; tick++)
            await TickAsync(session);

        await DismountFromServerAsync(session, protocol);
        Assert.DoesNotContain(await TickAsync(session), packet => packet is ServerboundPaddleBoatPacket or ServerboundMoveVehiclePacket);
        await MoveVehicleAsync(session, protocol, s_start.Add(2, 0, 2));
        for (int tick = 0; tick < 12; tick++)
            await TickAsync(session);

        AssertClose(s_start.Add(2, 0, 2), boat.Position);
    }

    /// <summary><c>AbstractBoat.canCollideWith</c>: a boat stops at what can be pushed, and passes what cannot.</summary>
    [Theory]
    [InlineData(754, "pig", true)]
    [InlineData(754, "armor_stand", false)]
    [InlineData(779, "pig", true)]
    [InlineData(779, "oak_boat", true)]
    [InlineData(779, "armor_stand", false)]
    public async Task ABoatStopsAtEntities(int protocol, string type, bool stops)
    {
        await using BlockUseSession session = await BoatAsync(protocol);
        Entity boat = session.Client.State.Entities.Get(VehicleId)!;
        await SpawnAsync(session, protocol, type, OtherId);
        Entity other = session.Client.State.Entities.Get(OtherId)!;
        other.Position = s_start.Add(0, 0, 3);
        await session.Client.Actions.Movement.SteerVehicleAsync(s_forward, session.Token);
        for (int tick = 0; tick < 40; tick++)
        {
            await TickAsync(session);
            other.Position = s_start.Add(0, 0, 3);
        }

        if (stops)
            Assert.InRange(boat.Position.Z, s_start.Z + 0.5, s_start.Z + 2.4);
        else
            Assert.True(boat.Position.Z > s_start.Z + 3);
    }

    /// <summary>A boat has the exact box of what it meets: a slime by its size, a young animal by its age.</summary>
    [Theory]
    [InlineData(754, "slime", 1, 0.2601)]
    [InlineData(779, "slime", 1, 0.26)]
    [InlineData(779, "slime", 4, 1.04)]
    [InlineData(754, "pig", 0, 0.45)]
    [InlineData(754, "pig", -1, 0.225)]
    [InlineData(779, "pig", -1, 0.225)]
    [InlineData(754, "goat", 0, 0.45)]
    [InlineData(754, "strider", -1, 0.225)]
    [InlineData(762, "camel", -1, 0.3825)]
    [InlineData(779, "oak_boat", 0, 0.6875)]
    [InlineData(754, "boat", 0, 0.6875)]
    public async Task ABoatMeetsTheExactBoxes(int protocol, string type, int sizeOrAge, double halfWidth)
    {
        if (type == "goat")
            protocol = 755;

        await using BlockUseSession session = await BoatAsync(protocol);
        Entity boat = session.Client.State.Entities.Get(VehicleId)!;
        await SpawnAsync(session, protocol, type, OtherId);
        Entity other = session.Client.State.Entities.Get(OtherId)!;
        if (sizeOrAge > 0)
            await session.Send(new ClientboundSetEntityDataPacket(OtherId, new EntityMetadataList([new(protocol >= 776 ? 18 : RidingProfile.BabyIndex(protocol), MetadataValue.VarInt(sizeOrAge))], [])));
        else if (sizeOrAge < 0)
            await session.Send(new ClientboundSetEntityDataPacket(OtherId, new EntityMetadataList([new(RidingProfile.BabyIndex(protocol), MetadataValue.Boolean(true))], [])));
        await session.Barrier();
        other.Position = s_start.Add(0, 0, 3);
        await session.Client.Actions.Movement.SteerVehicleAsync(s_forward, session.Token);
        for (int tick = 0; tick < 40; tick++)
        {
            await TickAsync(session);
            other.Position = s_start.Add(0, 0, 3);
        }

        Assert.Equal(other.Position.Z - halfWidth - 1.375 / 2, boat.Position.Z, 4);
    }

    /// <summary><c>AbstractBoat.tick</c> stops a boat that nobody here controls, so a new ride starts at rest.</summary>
    [Theory]
    [InlineData(498)]
    [InlineData(754)]
    [InlineData(779)]
    public async Task ABoatIsAtRestWhenThePlayerBoardsItAgain(int protocol)
    {
        await using BlockUseSession session = await BoatAsync(protocol);
        Entity boat = session.Client.State.Entities.Get(VehicleId)!;
        await session.Client.Actions.Movement.SteerVehicleAsync(s_forward, session.Token);
        await TickAsync(session, 10);
        Assert.True(boat.Velocity.Z > 0.05);

        await DismountFromServerAsync(session, protocol);
        await TickAsync(session);
        Assert.Equal(Vec3d.Zero, boat.Velocity);

        boat.Velocity = new Vec3d(0.3, 0, 0);
        Vec3d here = boat.Position;
        await MountAsync(session, protocol);
        await TickAsync(session, 3);
        Assert.Equal(here.X, boat.Position.X, 9);
        Assert.Equal(here.Z, boat.Position.Z, 9);
    }

    /// <summary>From 26.3 the events that end a bubble column act on the client's boat.</summary>
    [Theory]
    [InlineData(776, 72, false)]
    [InlineData(777, 72, true)]
    [InlineData(779, 72, true)]
    public async Task ABubbleColumnThrowsABoatUp(int protocol, sbyte id, bool moves)
    {
        await using BlockUseSession session = await BoatAsync(protocol);
        Entity boat = session.Client.State.Entities.Get(VehicleId)!;
        await TickAsync(session);
        await session.Send(new ClientboundEntityEventPacket(VehicleId, id));
        await TickAsync(session);
        Assert.Equal(moves, boat.Position.Y > s_start.Y + 0.4);
    }

    private static string[] SteeringPackets(int protocol) => protocol < 768
        ? ["paddle_boat", "move_player_rot", "steer", "move_vehicle"]
        : ["paddle_boat", "move_player_rot", "move_vehicle", "client_tick_end"];

    /// <summary>A boat on a stone floor, with the player in it unless <paramref name="mount"/> is off.</summary>
    private static async Task<BlockUseSession> BoatAsync(int protocol, bool mount = true)
    {
        BlockUseSession session = await SessionAsync(protocol);
        for (int x = 0; x < 16; x++)
            for (int z = 0; z < 16; z++)
                await session.Block(new BlockPos(x, (int)s_start.Y - 1, z), "stone");

        await SpawnAsync(session, protocol, protocol >= 768 ? "oak_boat" : "boat");
        if (mount)
            await MountAsync(session, protocol);

        return session;
    }
}
