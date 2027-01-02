using Umpk.Client.Internal;
using Umpk.Client.Tests.Support;
using Umpk.Game.Entities;
using Umpk.Game.Items;
using Umpk.Game.Registries;
using Umpk.Geometry;
using Umpk.Physics;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>A saddled animal that the local player steers.</summary>
public sealed partial class RidingTests
{
    /// <summary>The client moves a saddled horse along the player's view and reports its place. A horse has no paddles.</summary>
    [Theory]
    [InlineData(735)]
    [InlineData(754)]
    [InlineData(758)]
    [InlineData(762)]
    [InlineData(765)]
    [InlineData(766)]
    [InlineData(767)]
    [InlineData(768)]
    [InlineData(769)]
    [InlineData(770)]
    [InlineData(774)]
    [InlineData(775)]
    [InlineData(777)]
    [InlineData(779)]
    public async Task ASaddledHorseWalksAndReportsItsPlace(int protocol)
    {
        await using BlockUseSession session = await AnimalAsync(protocol, "horse");
        Entity horse = session.Client.State.Entities.Get(VehicleId)!;
        await TickAsync(session);
        await session.Client.Actions.Movement.SteerVehicleAsync(s_forward, session.Token);
        await session.Client.Actions.Movement.SetRotationAsync(0, 30, session.Token);
        await TickAsync(session);
        Assert.Equal(s_start.Z, horse.Position.Z);
        for (int tick = 0; tick < 15; tick++)
        {
            List<IPacket> packets = await TickAsync(session);
            Assert.Equal(AnimalPackets(protocol), Names(packets));
            Assert.Equal(
                new ServerboundMoveVehiclePacket(horse.Position.X, horse.Position.Y, horse.Position.Z, horse.Yaw, 15F, protocol >= 769 && horse.OnGround),
                Assert.Single(packets.OfType<ServerboundMoveVehiclePacket>()));
            AssertSeated(session, horse);
        }

        Assert.True(horse.OnGround);

        // At full speed a tick covers 0.25 * 0.98 / (1 - 0.546) blocks on stone.
        Assert.InRange(horse.Position.Z, s_start.Z + 6, s_start.Z + 15 * 0.54);

        await session.Client.Actions.Movement.SetRotationAsync(-90, 0, session.Token);
        await TickAsync(session);
        Assert.Equal(-90F, horse.Yaw);
    }

    /// <summary>A server leaves out the attributes that nothing touched. The animal then has the speed of its type.</summary>
    [Theory]
    [InlineData(754, "horse", 0.225)]
    [InlineData(754, "zombie_horse", 0.2)]
    [InlineData(773, "zombie_horse", 0.2)]
    [InlineData(774, "zombie_horse", 0.225)]
    [InlineData(779, "skeleton_horse", 0.2)]
    [InlineData(779, "donkey", 0.175)]
    [InlineData(779, "mule", 0.175)]
    [InlineData(779, "horse", 0.225)]
    public async Task AnAnimalWithoutAttributesHasTheSpeedOfItsType(int protocol, string type, double speed)
    {
        await using BlockUseSession session = await AnimalAsync(protocol, type, attributes: false);
        Entity animal = session.Client.State.Entities.Get(VehicleId)!;
        await session.Client.Actions.Movement.SteerVehicleAsync(s_forward, session.Token);
        for (int tick = 0; tick < 25; tick++)
            await TickAsync(session);

        // Each tick adds 0.98 of the speed, and the friction of stone leaves 0.546 of the sum. Through 1.21.4 the client also takes a fiftieth of the speed before the tick.
        double kept = protocol < 770 ? 0.98 : 1.0;
        Assert.Equal(speed * 0.98 * 0.546 / (1 - 0.546 * kept), animal.Velocity.Z, 4);
    }

    /// <summary>The release of the jump key sends the charge, and the horse jumps in the next tick.</summary>
    [Theory]
    [InlineData(754, 5)]
    [InlineData(767, 5)]
    [InlineData(770, 5)]
    [InlineData(771, 3)]
    [InlineData(779, 3)]
    public async Task ReleasingTheJumpKeyMakesTheHorseJump(int protocol, int action)
    {
        await using BlockUseSession session = await AnimalAsync(protocol, "horse");
        Entity horse = session.Client.State.Entities.Get(VehicleId)!;
        await session.Client.Actions.Movement.SteerVehicleAsync(new MovementInput { Jump = true }, session.Token);
        for (int tick = 0; tick < 6; tick++)
            Assert.DoesNotContain(await TickAsync(session), packet => packet is ServerboundPlayerCommandPacket);

        await session.Client.Actions.Movement.SteerVehicleAsync(MovementInput.None, session.Token);
        List<IPacket> released = await TickAsync(session);
        Assert.Equal(new ServerboundPlayerCommandPacket(session.Client.State.Self.EntityId, action, 50), released[0]);
        Assert.Equal(s_start.Y, horse.Position.Y, 6);
        Assert.DoesNotContain(await TickAsync(session), packet => packet is ServerboundPlayerCommandPacket);
        Assert.True(horse.Position.Y > s_start.Y + 0.3);
        Assert.False(horse.OnGround);
    }

    /// <summary>The client reports no place for an animal that it does not simulate, and the server's movement packets move that one.</summary>
    [Theory]
    [InlineData(754, "horse", false, null)]
    [InlineData(779, "horse", false, null)]
    [InlineData(754, "pig", true, null)]
    [InlineData(779, "pig", true, null)]
    [InlineData(779, "pig", false, "carrot_on_a_stick")]
    [InlineData(754, "strider", true, "warped_fungus_on_a_stick")]
    [InlineData(779, "strider", true, "warped_fungus_on_a_stick")]
    [InlineData(779, "camel", true, null)]
    [InlineData(779, "happy_ghast", true, null)]
    [InlineData(779, "nautilus", true, null)]
    [InlineData(779, "llama", true, null)]
    public async Task AnAnimalThatIsNotSimulatedSendsNoPlace(int protocol, string type, bool saddled, string? held)
    {
        await using BlockUseSession session = await AnimalAsync(protocol, type, saddled, held);
        Entity animal = session.Client.State.Entities.Get(VehicleId)!;
        await session.Client.Actions.Movement.SteerVehicleAsync(new MovementInput { Forward = true, Jump = true }, session.Token);
        for (int tick = 0; tick < 5; tick++)
            Assert.DoesNotContain(await TickAsync(session), packet => packet is ServerboundMoveVehiclePacket or ServerboundPaddleBoatPacket);

        await session.Client.Actions.Movement.SteerVehicleAsync(MovementInput.None, session.Token);
        Assert.DoesNotContain(await TickAsync(session), packet => packet is ServerboundMoveVehiclePacket or ServerboundPlayerCommandPacket);
        Assert.Equal(s_start, animal.Position);
    }

    /// <summary>A pig walks ahead by itself while the player holds the carrot on a stick in either hand, and stops being the client's when the player puts it away.</summary>
    [Theory]
    [InlineData(735, false)]
    [InlineData(754, true)]
    [InlineData(767, false)]
    [InlineData(770, true)]
    [InlineData(775, false)]
    [InlineData(779, true)]
    public async Task APigFollowsTheCarrot(int protocol, bool offHand)
    {
        await using BlockUseSession session = await AnimalAsync(protocol, "pig", saddled: true, offHand ? null : "carrot_on_a_stick");
        Entity pig = session.Client.State.Entities.Get(VehicleId)!;
        if (offHand)
            await session.Offhand("carrot_on_a_stick");

        for (int tick = 0; tick < 20; tick++)
            Assert.Equal(AnimalPackets(protocol), Names(await TickAsync(session)));

        double walked = pig.Position.Z - s_start.Z;
        Assert.InRange(walked, 0.5, 3);

        // A boost arrives as metadata and is worth up to 2.15 times the speed.
        int boost = RidingProfile.BabyIndex(protocol) + (protocol is < 770 or >= 775 ? 2 : 1);
        await session.Send(new ClientboundSetEntityDataPacket(VehicleId, new EntityMetadataList([new(boost, MetadataValue.VarInt(40))], [])));
        double start = pig.Position.Z;
        for (int tick = 0; tick < 20; tick++)
            await TickAsync(session);
        Assert.True(pig.Position.Z - start > walked * 1.5);

        if (offHand)
            return;

        await session.Hold("stone");
        Assert.DoesNotContain(await TickAsync(session), packet => packet is ServerboundMoveVehiclePacket);
    }

    /// <summary>From 1.21.9 a horse turns the player that gets on to its own view. Before, it turns with the player at once.</summary>
    [Theory]
    [InlineData(772, "horse", 50F)]
    [InlineData(773, "horse", 0F)]
    [InlineData(779, "donkey", 0F)]
    [InlineData(779, "pig", 50F)]
    public async Task AHorseTurnsItsNewRider(int protocol, string type, float yaw)
    {
        await using BlockUseSession session = await AnimalAsync(protocol, type, held: type == "pig" ? "carrot_on_a_stick" : null, mount: false);
        await session.Client.Actions.Movement.SetRotationAsync(50, 20, session.Token);
        await MountAsync(session, protocol);
        await TickAsync(session);
        Assert.Equal(yaw, session.Client.State.Self.Yaw);
        Assert.Equal(yaw, session.Client.State.Entities.Get(VehicleId)!.Yaw);
        Assert.Equal(yaw == 0F ? 0F : 20F, session.Client.State.Self.Pitch);
    }

    /// <summary>A horse slides along a wall that it meets at an angle.</summary>
    [Theory]
    [InlineData(754, "stone")]
    [InlineData(779, "stone")]
    [InlineData(779, "glass")]
    public async Task AWallStopsAHorse(int protocol, string block)
    {
        await using BlockUseSession session = await AnimalAsync(protocol, "horse");
        Entity horse = session.Client.State.Entities.Get(VehicleId)!;
        for (int z = 0; z < 16; z++)
            for (int y = 0; y < 3; y++)
                await session.Block(new BlockPos(1, (int)s_start.Y + y, z), block);

        await TickAsync(session);
        await session.Client.Actions.Movement.SetRotationAsync(35.5F, 0, session.Token);
        await session.Client.Actions.Movement.SteerVehicleAsync(s_forward, session.Token);
        for (int tick = 0; tick < 18; tick++)
            await TickAsync(session);
        Assert.Equal(2 + 1.3964844F / 2, horse.Position.X, 4);
        Assert.True(horse.Position.Z > s_start.Z + 4);
    }

    /// <summary>The server's movement packets do not move a steered horse. A correction does, the client answers it, and the horse walks on from there.</summary>
    [Theory]
    [InlineData(754)]
    [InlineData(767)]
    [InlineData(779)]
    public async Task OnlyACorrectionMovesASteeredHorse(int protocol)
    {
        await using BlockUseSession session = await AnimalAsync(protocol, "horse");
        Entity horse = session.Client.State.Entities.Get(VehicleId)!;
        await TickAsync(session);
        await session.Send(new ClientboundMoveEntityPosPacket(VehicleId, 4096, 0, 0, false));
        await session.Barrier();
        Assert.Equal(s_start, horse.Position);

        Vec3d corrected = s_start.Add(2, 0, 2);
        int seen = session.ObservedOutbound.Count;
        await session.Send(new ClientboundMoveVehiclePacket(corrected.X, corrected.Y, corrected.Z, 0, 0));
        await session.Barrier();
        Assert.Equal(
            new ServerboundMoveVehiclePacket(corrected.X, corrected.Y, corrected.Z, 0, 0, protocol >= 769 && horse.OnGround),
            Assert.Single(session.ObservedOutbound.Skip(seen).OfType<ServerboundMoveVehiclePacket>()));

        await session.Client.Actions.Movement.SteerVehicleAsync(s_forward, session.Token);
        for (int tick = 0; tick < 5; tick++)
            await TickAsync(session);
        Assert.Equal(corrected.X, horse.Position.X, 6);
        Assert.InRange(horse.Position.Z, corrected.Z + 0.2, corrected.Z + 3);
    }

    /// <summary>A horse that the server lets stand on its hind legs stays in place.</summary>
    [Theory]
    [InlineData(754)]
    [InlineData(779)]
    public async Task AStandingHorseStays(int protocol)
    {
        await using BlockUseSession session = await AnimalAsync(protocol, "horse");
        Entity horse = session.Client.State.Entities.Get(VehicleId)!;
        // The horse starts without a speed, so it meets the floor in its second tick.
        await TickAsync(session);
        await TickAsync(session);
        Assert.True(horse.OnGround);
        await session.Send(HorseFlags(protocol, 0x26));
        await session.Client.Actions.Movement.SteerVehicleAsync(s_forward, session.Token);
        for (int tick = 0; tick < 10; tick++)
            await TickAsync(session);
        Assert.Equal(s_start.Z, horse.Position.Z);

        await session.Send(HorseFlags(protocol, 0x06));
        for (int tick = 0; tick < 10; tick++)
            await TickAsync(session);
        Assert.True(horse.Position.Z > s_start.Z + 0.5);
    }

    private static string[] AnimalPackets(int protocol) => [.. SteeringPackets(protocol).Where(name => name != "paddle_boat")];

    private static ClientboundSetEntityDataPacket HorseFlags(int protocol, sbyte flags) =>
        new(VehicleId, new EntityMetadataList([new(RidingProfile.BabyIndex(protocol) + (protocol >= 775 ? 2 : 1), MetadataValue.Byte(flags))], []));

    /// <summary>An animal on a stone floor with the player on it and its keys released.</summary>
    private static async Task<BlockUseSession> AnimalAsync(int protocol, string type, bool saddled = true, string? held = null, bool attributes = true, bool mount = true)
    {
        BlockUseSession session = await SessionAsync(protocol);
        for (int x = 0; x < 16; x++)
            for (int z = 0; z < 16; z++)
                await session.Block(new BlockPos(x, (int)s_start.Y - 1, z), "stone");

        if (held is not null)
            await session.Hold(held);
        await SpawnAsync(session, protocol, type);
        RegistryAccess registries = session.Client.State.Registries!;
        if (attributes)
            await session.Send(new ClientboundUpdateAttributesPacket(VehicleId, [Attribute("movement_speed", 0.25), .. type == "pig" ? Array.Empty<AttributeSnapshot>() : [Attribute("jump_strength", 0.7)]]));
        if (protocol >= 770)
        {
            if (saddled)
                await session.Send(new ClientboundSetEquipmentPacket(VehicleId, EquipmentSlot.MainHand, null, null) { Slots = [new EquipmentSlotItem(EquipmentSlot.Saddle, new ItemStack(registries.Items[Identifier.Minecraft("saddle")], 1))] });
        }
        else if (type == "pig")
            await session.Send(new ClientboundSetEntityDataPacket(VehicleId, new EntityMetadataList([new(RidingProfile.BabyIndex(protocol) + 1, MetadataValue.Boolean(saddled))], [])));
        else if (type.EndsWith("horse", StringComparison.Ordinal))
            await session.Send(HorseFlags(protocol, (sbyte)(saddled ? 0x06 : 0x02)));

        if (mount)
        {
            await MountAsync(session, protocol);
            Assert.NotNull(session.Client.State.Self.Vehicle);
        }

        return session;

        AttributeSnapshot Attribute(string name, double value)
        {
            RegistryEntry<AttributeDefinition> entry = Enumerable.Range(0, 64).Select(id => registries.Attributes.TryGet(id, out RegistryEntry<AttributeDefinition> found) ? found : default)
                .First(found => found.Id.Path is { } path && (path == name || path.EndsWith("." + name, StringComparison.Ordinal)));
            return new AttributeSnapshot(protocol < 766 ? entry.Id.ToString() : null, entry.NetworkId, value, []);
        }
    }
}
