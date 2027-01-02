using Umpk.Client.Internal;
using Umpk.Client.Tests.Support;
using Umpk.Game.Entities;
using Umpk.Game.Registries;
using Umpk.Geometry;
using Umpk.Physics;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>The animals with their own way to move: strider, camel, nautilus and happy ghast. <c>VanillaMountTests</c> proves the movement itself.</summary>
public sealed partial class RidingTests
{
    private const string FungusStick = "warped_fungus_on_a_stick";

    /// <summary>A strider walks ahead by itself while the player holds its stick. It is slow on stone, and the server's own slowdown does not count twice.</summary>
    [Theory]
    [InlineData(736, false)]
    [InlineData(754, true)]
    [InlineData(762, false)]
    [InlineData(767, true)]
    [InlineData(770, false)]
    [InlineData(779, true)]
    public async Task AStriderFollowsTheFungus(int protocol, bool offHand)
    {
        await using BlockUseSession session = await AnimalAsync(protocol, "strider", held: offHand ? null : FungusStick, attributes: false);
        Entity strider = session.Client.State.Entities.Get(VehicleId)!;
        if (offHand)
            await session.Offhand(FungusStick);

        for (int tick = 0; tick < 20; tick++)
            Assert.Equal(AnimalPackets(protocol), Names(await TickAsync(session)));

        double speed = 0.175 * (protocol < 762 ? 0.23 : 0.66 * 0.35), kept = protocol < 770 ? 0.98 : 1.0;
        Assert.Equal(speed * 0.546 / (1 - 0.546 * kept), strider.Velocity.Z, 4);

        RegistryEntry<AttributeDefinition> attribute = Enumerable.Range(0, 64).Select(id => session.Client.State.Registries!.Attributes.TryGet(id, out RegistryEntry<AttributeDefinition> found) ? found : default)
            .First(found => found.Id.Path is { } path && path.EndsWith("movement_speed", StringComparison.Ordinal));
        await session.Send(new ClientboundUpdateAttributesPacket(VehicleId, [new AttributeSnapshot(protocol < 766 ? attribute.Id.ToString() : null, attribute.NetworkId, 0.175F,
            protocol < 762 ? [] : [new AttributeModifierEntry(Guid.Parse("9e362924-01de-4ddd-a2b2-d0f7a405a174"), protocol >= 767 ? "minecraft:suffocating" : null, -0.34F, 1)])]));
        double before = strider.Velocity.Z;
        await TickAsync(session, 5);
        Assert.Equal(before, strider.Velocity.Z, 4);

        // A boost arrives as metadata and is worth up to 2.15 times the speed.
        await session.Send(Metadata(protocol, 0, MetadataValue.VarInt(40)));
        await TickAsync(session, 20);
        Assert.InRange(strider.Velocity.Z, before * 2.0, before * 2.16);
    }

    /// <summary>Lava carries a strider, and the walk moves its rider up and down.</summary>
    [Theory]
    [InlineData(754)]
    [InlineData(779)]
    public async Task AStriderWalksOnLava(int protocol)
    {
        await using BlockUseSession session = await AnimalAsync(protocol, "strider", held: FungusStick, attributes: false);
        Entity strider = session.Client.State.Entities.Get(VehicleId)!;
        for (int x = 0; x < 16; x++)
            for (int z = 0; z < 16; z++)
                await session.Block(new BlockPos(x, (int)s_start.Y, z), "lava");

        // It rises from the ground to the surface first.
        await TickAsync(session, 30);
        var seats = new List<double>();
        for (int tick = 0; tick < 20; tick++)
        {
            await TickAsync(session);
            Assert.Equal(s_start.Y + 0.5, strider.Position.Y, 6);
            Assert.True(strider.OnGround);
            seats.Add(session.Client.State.Self.Position.Y - strider.Position.Y);
        }

        Assert.InRange(seats.Max() - seats.Min(), 0.08, 0.121);
        Assert.True(strider.Position.Z > s_start.Z + 2);
    }

    /// <summary>The release of the jump key makes a camel dash. The next dash has to wait.</summary>
    [Theory]
    [InlineData(762, "camel", 5)]
    [InlineData(764, "camel", 5)]
    [InlineData(769, "camel", 5)]
    [InlineData(771, "camel", 3)]
    [InlineData(774, "camel_husk", 3)]
    [InlineData(779, "camel", 3)]
    [InlineData(779, "camel_husk", 3)]
    public async Task ACamelDashes(int protocol, string type, int action)
    {
        await using BlockUseSession session = await AnimalAsync(protocol, type, attributes: false);
        Entity camel = session.Client.State.Entities.Get(VehicleId)!;
        await TimeAsync(session, 1000);
        await TickAsync(session, 2);
        await session.Client.Actions.Movement.SteerVehicleAsync(new MovementInput { Jump = true }, session.Token);
        await TickAsync(session, 11);
        await session.Client.Actions.Movement.SteerVehicleAsync(MovementInput.None, session.Token);
        Assert.Contains(new ServerboundPlayerCommandPacket(session.Client.State.Self.EntityId, action, 100), await TickAsync(session));
        await TickAsync(session);
        Assert.True(camel.Position.Y > s_start.Y + 0.4);
        Assert.True(camel.Position.Z > s_start.Z + 1);

        // No charge starts for 55 ticks.
        await session.Client.Actions.Movement.SteerVehicleAsync(new MovementInput { Jump = true }, session.Token);
        await TickAsync(session, 20);
        await session.Client.Actions.Movement.SteerVehicleAsync(MovementInput.None, session.Token);
        Assert.DoesNotContain(await TickAsync(session, 2), packet => packet is ServerboundPlayerCommandPacket);
    }

    /// <summary>A camel that sits keeps its place and heading until the rider wants to go ahead. It then stands up, which takes 52 ticks.</summary>
    [Theory]
    [InlineData(762)]
    [InlineData(764)]
    [InlineData(770)]
    [InlineData(779)]
    public async Task ASittingCamelStandsUpForItsRider(int protocol)
    {
        await using BlockUseSession session = await AnimalAsync(protocol, "camel", attributes: false);
        Entity camel = session.Client.State.Entities.Get(VehicleId)!;
        await TimeAsync(session, 1000);
        await TickAsync(session, 2);
        Vec3d start = camel.Position;
        double standing = session.Client.State.Self.Position.Y - camel.Position.Y;
        await session.Send(Metadata(protocol, 2, MetadataValue.VarLong(-900)));
        await session.Client.Actions.Movement.SetRotationAsync(70, 0, session.Token);
        await session.Client.Actions.Movement.SteerVehicleAsync(new MovementInput { Left = true }, session.Token);
        await TickAsync(session, 5);
        Assert.Equal(start.X, camel.Position.X);
        Assert.NotEqual(70F, camel.Yaw);
        Assert.Equal(70F, session.Client.State.Self.Yaw);
        Assert.Equal(standing - 1.23, session.Client.State.Self.Position.Y - camel.Position.Y, 4);

        await session.Client.Actions.Movement.SteerVehicleAsync(s_forward, session.Token);
        await TickAsync(session, 2);
        Assert.Equal(start.Z, camel.Position.Z);
        Assert.True(camel.Metadata.TryGet(RidingProfile.CamelPoseIndex(protocol), out MetadataValue pose) && pose.AsVarLong() is > 1000 and < 1012);
        await TickAsync(session, 48);
        Assert.Equal(start.Z, camel.Position.Z);
        await TickAsync(session, 20);
        Assert.NotEqual(start.Z, camel.Position.Z);
        Assert.Equal(70F, camel.Yaw);
        Assert.Equal(standing, session.Client.State.Self.Position.Y - camel.Position.Y, 4);
    }

    /// <summary>The rider's sprint makes a camel faster. It is reported after the place of the camel, and ends with the forward key.</summary>
    [Theory]
    [InlineData(762, 3)]
    [InlineData(767, 3)]
    [InlineData(770, 3)]
    [InlineData(779, 1)]
    public async Task ACamelSprints(int protocol, int start)
    {
        await using BlockUseSession session = await AnimalAsync(protocol, "camel", attributes: false);
        Entity camel = session.Client.State.Entities.Get(VehicleId)!;
        await TimeAsync(session, 1000);
        await session.Client.Actions.Movement.SteerVehicleAsync(s_forward, session.Token);
        await TickAsync(session, 12);
        double walking = camel.Velocity.Z;

        await session.Client.Actions.Movement.SteerVehicleAsync(new MovementInput { Forward = true, Sprint = true }, session.Token);
        List<IPacket> packets = await TickAsync(session);
        int place = packets.FindIndex(packet => packet is ServerboundMoveVehiclePacket);
        Assert.Equal(new ServerboundPlayerCommandPacket(session.Client.State.Self.EntityId, start, 0), packets[place + 1]);

        // The sprint lasts after the key goes up.
        await session.Client.Actions.Movement.SteerVehicleAsync(s_forward, session.Token);
        Assert.DoesNotContain(await TickAsync(session, 12), packet => packet is ServerboundPlayerCommandPacket);
        Assert.Equal(walking * 0.19 / 0.09, camel.Velocity.Z, 2);

        await session.Client.Actions.Movement.SteerVehicleAsync(MovementInput.None, session.Token);
        Assert.Contains(new ServerboundPlayerCommandPacket(session.Client.State.Self.EntityId, start + 1, 0), await TickAsync(session));
    }

    /// <summary>A horse takes no notice of the sprint key.</summary>
    [Fact]
    public async Task AHorseDoesNotSprint()
    {
        await using BlockUseSession session = await AnimalAsync(779, "horse");
        await session.Client.Actions.Movement.SteerVehicleAsync(new MovementInput { Forward = true, Sprint = true }, session.Token);
        Assert.DoesNotContain(await TickAsync(session, 5), packet => packet is ServerboundPlayerCommandPacket);
    }

    /// <summary>A nautilus swims where its rider looks, and dashes there too.</summary>
    [Theory]
    [InlineData(774, "nautilus")]
    [InlineData(774, "zombie_nautilus")]
    [InlineData(777, "nautilus")]
    [InlineData(779, "nautilus")]
    [InlineData(779, "zombie_nautilus")]
    public async Task ANautilusSwimsWhereItsRiderLooks(int protocol, string type)
    {
        await using BlockUseSession session = await AnimalAsync(protocol, type, attributes: false);
        Entity nautilus = session.Client.State.Entities.Get(VehicleId)!;
        for (int x = 2; x < 8; x++)
            for (int z = 0; z < 16; z++)
                for (int y = 0; y < 8; y++)
                    await session.Block(new BlockPos(x, (int)s_start.Y + y, z), "water");

        await TickAsync(session);
        await session.Client.Actions.Movement.SetRotationAsync(0, -30, session.Token);
        await session.Client.Actions.Movement.SteerVehicleAsync(s_forward, session.Token);
        await TickAsync(session, 15);
        Vec3d moved = nautilus.Position.Subtract(s_start);
        Assert.True(moved.Z > 1);
        Assert.Equal(Math.Tan(Math.PI / 6), moved.Y / moved.Z, 2);

        await session.Client.Actions.Movement.SteerVehicleAsync(new MovementInput { Jump = true }, session.Token);
        await TickAsync(session, 11);
        await session.Client.Actions.Movement.SteerVehicleAsync(MovementInput.None, session.Token);
        double slow = nautilus.Velocity.Z;
        Assert.Contains(new ServerboundPlayerCommandPacket(session.Client.State.Self.EntityId, 3, 100), await TickAsync(session));
        await TickAsync(session);
        Assert.True(nautilus.Velocity.Z > slow + 0.5);
    }

    /// <summary>A wild nautilus does not obey.</summary>
    [Fact]
    public async Task AWildNautilusIsNotSteered()
    {
        await using BlockUseSession session = await AnimalAsync(779, "nautilus", attributes: false);
        await session.Send(HorseFlags(779, 0));
        await session.Client.Actions.Movement.SteerVehicleAsync(s_forward, session.Token);
        Assert.DoesNotContain(await TickAsync(session, 3), packet => packet is ServerboundMoveVehiclePacket);
    }

    /// <summary>A happy ghast flies where its first rider looks and rises with the jump key. It keeps still while the server says so, and its other riders do not steer.</summary>
    [Theory]
    [InlineData(771)]
    [InlineData(774)]
    [InlineData(777)]
    [InlineData(779)]
    public async Task AHappyGhastFliesWithItsFirstRider(int protocol)
    {
        await using BlockUseSession session = await AnimalAsync(protocol, "happy_ghast", attributes: false);
        Entity ghast = session.Client.State.Entities.Get(VehicleId)!;
        await TickAsync(session);
        await session.Client.Actions.Movement.SteerVehicleAsync(new MovementInput { Jump = true }, session.Token);
        await TickAsync(session, 20);
        Assert.True(ghast.Position.Y > s_start.Y + 0.5);
        Assert.Equal(s_start.Z, ghast.Position.Z, 6);

        // Each tick turns the ghast by 8 percent of the way to the rider's view.
        await session.Client.Actions.Movement.SetRotationAsync(50, 60, session.Token);
        double height = ghast.Position.Y;
        await session.Client.Actions.Movement.SteerVehicleAsync(s_forward, session.Token);
        await TickAsync(session);
        Assert.Equal(4F, ghast.Yaw, 3);
        await TickAsync(session, 20);
        Assert.True(ghast.Position.Y < height);

        await session.Send(Metadata(protocol, 1, MetadataValue.Boolean(true)));
        Assert.DoesNotContain(await TickAsync(session, 3), packet => packet is ServerboundMoveVehiclePacket);
        await session.Send(Metadata(protocol, 1, MetadataValue.Boolean(false)));
        Assert.Contains(await TickAsync(session), packet => packet is ServerboundMoveVehiclePacket);

        await SpawnAsync(session, protocol, "pig", 701);
        await session.Send(new ClientboundSetPassengersPacket(VehicleId, [701, session.Client.State.Self.EntityId]));
        await session.Barrier();
        Assert.DoesNotContain(await TickAsync(session, 3), packet => packet is ServerboundMoveVehiclePacket);
    }

    /// <summary>A horse that the server lets stand on its hind legs carries its rider up and back.</summary>
    [Theory]
    [InlineData(754)]
    [InlineData(779)]
    public async Task ARearingHorseMovesItsRider(int protocol)
    {
        await using BlockUseSession session = await AnimalAsync(protocol, "horse");
        Entity horse = session.Client.State.Entities.Get(VehicleId)!;
        await TickAsync(session, 2);
        Vec3d seat = session.Client.State.Self.Position.Subtract(horse.Position);
        await session.Send(HorseFlags(protocol, 0x26));
        await TickAsync(session, 20);
        AssertClose(seat.Add(0, 0.15, -0.7), session.Client.State.Self.Position.Subtract(horse.Position));
        await session.Send(HorseFlags(protocol, 0x06));
        await TickAsync(session, 20);
        AssertClose(seat, session.Client.State.Self.Position.Subtract(horse.Position));
    }
}
