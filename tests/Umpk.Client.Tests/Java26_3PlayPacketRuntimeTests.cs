using Umpk.Client.Events;
using Umpk.Client.Internal;
using Umpk.Client.Tests.Support;
using Umpk.Data.Java;
using Umpk.Game.Entities;
using Umpk.Game.Items;
using Umpk.Geometry;
using Umpk.Nbt;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Packets;
using Umpk.Text;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>Client state that follows from the play packets modeled from 26.3: forced rotation, vehicle correction, the death message, equipment, and the day time from the world clocks.</summary>
public sealed class Java26_3PlayPacketRuntimeTests
{
    private const int SelfId = 1;
    private const int VehicleId = 321;
    private const int RootId = 322;

    [Theory]
    [InlineData(777)]
    [InlineData(778)]
    [InlineData(779)]
    public async Task ServerRotationTurnsThePlayerAndIsConfirmed(int protocol)
    {
        ApplierHarness harness = await JoinedAsync(protocol);
        harness.State.Self.Yaw = 90;
        harness.State.Self.Pitch = 80;
        harness.Recorder.Packets.Clear();
        var corrected = new List<RotationCorrected>();
        using IDisposable subscription = harness.Events.Subscribe<RotationCorrected>(corrected.Add);

        await harness.ApplyAsync(new ClientboundPlayerRotationPacket(15, RelativeYaw: true, -5, RelativePitch: false));
        await harness.ApplyAsync(new ClientboundPlayerRotationPacket(30, RelativeYaw: false, 120, RelativePitch: true));

        Assert.Equal((30f, 90f), (harness.State.Self.Yaw, harness.State.Self.Pitch));
        Assert.Equal(
            [new ServerboundMovePlayerRotPacket(105, -5, false, false), new ServerboundMovePlayerRotPacket(30, 90, false, false)],
            harness.Recorder.Packets);
        Assert.Equal([new RotationCorrected(105, -5), new RotationCorrected(30, 90)], corrected);
    }

    [Fact]
    public async Task LookAtTurnsThePlayerTowardThePointWithoutAPacket()
    {
        ApplierHarness harness = await JoinedAsync(777);
        harness.State.Self.Position = new Vec3d(0, 64, 0);
        harness.Recorder.Packets.Clear();

        await harness.ApplyAsync(new ClientboundPlayerLookAtPacket(LookAnchor.Feet, new Vec3d(10, 74, 0), null, LookAnchor.Feet));
        AssertRotation(harness, -90, -45);

        // Level with the eyes, so only the eye anchor gives a zero pitch.
        await harness.ApplyAsync(new ClientboundPlayerLookAtPacket(LookAnchor.Eyes, new Vec3d(0, 64 + 1.62f, 10), null, LookAnchor.Feet));
        AssertRotation(harness, 0, 0);

        Assert.Empty(harness.Recorder.Packets);
    }

    [Fact]
    public async Task LookAtFollowsATrackedEntityAndFallsBackToThePacketPoint()
    {
        ApplierHarness harness = await JoinedAsync(777);
        harness.State.Self.Position = new Vec3d(0, 70, 0);
        Entity entity = await SpawnAsync(harness, VehicleId);
        entity.Position = new Vec3d(-10, 70, 0);

        await harness.ApplyAsync(new ClientboundPlayerLookAtPacket(LookAnchor.Feet, new Vec3d(10, 70, 0), VehicleId, LookAnchor.Feet));
        AssertRotation(harness, 90, 0);

        await harness.ApplyAsync(new ClientboundPlayerLookAtPacket(LookAnchor.Feet, new Vec3d(10, 70, 0), 999, LookAnchor.Feet));
        AssertRotation(harness, -90, 0);
    }

    [Theory]
    [InlineData(777)]
    [InlineData(779)]
    public async Task VehicleCorrectionMovesTheRootVehicleAndIsConfirmed(int protocol)
    {
        ApplierHarness harness = await JoinedAsync(protocol);
        Entity vehicle = await SpawnAsync(harness, VehicleId);
        Entity root = await SpawnAsync(harness, RootId);
        await harness.ApplyAsync(new ClientboundSetPassengersPacket(VehicleId, [SelfId]));
        await harness.ApplyAsync(new ClientboundSetPassengersPacket(RootId, [VehicleId]));
        Vec3d before = vehicle.Position;
        harness.Recorder.Packets.Clear();

        var correction = new ClientboundMoveVehiclePacket(5, 71, -3, 450, -30);
        await harness.ApplyAsync(correction);
        await harness.ApplyAsync(correction);

        Assert.Equal(new Vec3d(5, 71, -3), root.Position);
        Assert.Equal((90f, -30f), (root.Yaw, root.Pitch));
        Assert.Equal(before, vehicle.Position);
        var confirmed = new ServerboundMoveVehiclePacket(5, 71, -3, 90, -30, root.OnGround);
        Assert.Equal([confirmed, confirmed], harness.Recorder.Packets);
    }

    [Fact]
    public async Task VehicleCorrectionWithoutAVehicleDoesNothing()
    {
        ApplierHarness harness = await JoinedAsync(777);
        Entity other = await SpawnAsync(harness, VehicleId);
        Vec3d before = other.Position;
        await harness.ApplyAsync(new ClientboundSetPassengersPacket(VehicleId, [SelfId]));
        await harness.ApplyAsync(new ClientboundSetPassengersPacket(VehicleId, []));
        harness.Recorder.Packets.Clear();

        await harness.ApplyAsync(new ClientboundMoveVehiclePacket(5, 71, -3, 90, -30));

        Assert.Equal(before, other.Position);
        Assert.Empty(harness.Recorder.Packets);
    }

    [Fact]
    public async Task DeathMessageStaysUntilTheRespawn()
    {
        ApplierHarness harness = await JoinedAsync(778);
        var messages = new List<DeathMessageReceived>();
        using IDisposable subscription = harness.Events.Subscribe<DeathMessageReceived>(messages.Add);
        Component message = Component.Text("You fell");

        await harness.ApplyAsync(new ClientboundPlayerCombatKillPacket(99, Component.Text("Somebody else")));
        Assert.Null(harness.State.Self.DeathMessage);

        await harness.ApplyAsync(new ClientboundPlayerCombatKillPacket(SelfId, message));
        Assert.Equal(message, harness.State.Self.DeathMessage);
        Assert.Equal(message, Assert.Single(messages).Message);

        await harness.ApplyAsync(new ClientboundRespawnPacket(Spawn(0, "minecraft:overworld"), 0, null));
        Assert.Null(harness.State.Self.DeathMessage);
    }

    [Theory]
    [InlineData(777)]
    [InlineData(779)]
    public async Task EquipmentSlotsReachTheEntity(int protocol)
    {
        ApplierHarness harness = await JoinedAsync(protocol);
        Entity entity = await SpawnAsync(harness, VehicleId);
        var changed = new List<EntityEquipmentChanged>();
        using IDisposable subscription = harness.Events.Subscribe<EntityEquipmentChanged>(changed.Add);
        var sword = new ItemStack(JavaGameData.Registries(protocol).Items[Identifier.Minecraft("diamond_sword")], 1);

        await harness.ApplyAsync(Equipment(new EquipmentSlotItem(EquipmentSlot.MainHand, sword), new EquipmentSlotItem(EquipmentSlot.Head, sword)));
        await harness.ApplyAsync(Equipment(new EquipmentSlotItem(EquipmentSlot.Head, ItemStack.Empty)));

        Assert.Equal(sword, entity.Equipment[EquipmentSlot.MainHand]);
        Assert.Null(entity.Equipment[EquipmentSlot.Head]);
        Assert.Equal([EquipmentSlot.MainHand, EquipmentSlot.Head, EquipmentSlot.Head], changed.Select(static change => change.Slot));

        static ClientboundSetEquipmentPacket Equipment(params EquipmentSlotItem[] slots) =>
            new(VehicleId, EquipmentSlot.MainHand, null, null) { Slots = slots };
    }

    [Theory]
    [InlineData(775)]
    [InlineData(776)]
    [InlineData(777)]
    [InlineData(778)]
    [InlineData(779)]
    public async Task DayTimeComesFromTheClockOfTheDimension(int protocol)
    {
        ApplierHarness harness = Harness(protocol);
        await harness.ApplyAsync(new ClientboundConfigRegistryDataPacket(Identifier.Minecraft("world_clock"), [Known("overworld"), Known("the_end")]));
        await harness.ApplyAsync(new ClientboundConfigRegistryDataPacket(Identifier.Minecraft("dimension_type"), [Known("overworld"), Known("the_end"), Known("the_nether")]));
        await harness.ApplyAsync(Login());
        var times = new List<TimeChanged>();
        using IDisposable subscription = harness.Events.Subscribe<TimeChanged>(times.Add);

        await harness.ApplyAsync(Time(1000, new WorldClockUpdate(0, 6000, 0, 1), new WorldClockUpdate(1, 50, 0, 0)));
        Assert.Equal((1000L, 6000L), (harness.State.World.WorldAge, harness.State.World.TimeOfDay));

        // A packet without clocks advances every clock by its rate.
        await harness.ApplyAsync(Time(1020));
        Assert.Equal(6020, harness.State.World.TimeOfDay);

        await harness.ApplyAsync(new ClientboundRespawnPacket(Spawn(1, "minecraft:the_end"), 3, null));
        await harness.ApplyAsync(Time(1040));
        Assert.Equal(50, harness.State.World.TimeOfDay);

        await harness.ApplyAsync(new ClientboundRespawnPacket(Spawn(2, "minecraft:the_nether"), 3, null));
        await harness.ApplyAsync(Time(1060));
        Assert.Equal(0, harness.State.World.TimeOfDay);

        await harness.ApplyAsync(new ClientboundRespawnPacket(Spawn(0, "minecraft:overworld"), 3, null));
        await harness.ApplyAsync(Time(1080));
        Assert.Equal(6080, harness.State.World.TimeOfDay);
        Assert.Equal([6000L, 6020, 50, 0, 6080], times.Select(static time => time.TimeOfDay));
    }

    [Fact]
    public void ClocksKeepPartialTicksAndUseTheServersDimensionType()
    {
        var clocks = new WorldClockState();
        var slow = new NbtCompound();
        slow.Put("default_clock", new NbtString("vector:slow"));
        clocks.RecordContents(new ClientboundConfigRegistryDataPacket(Identifier.Minecraft("world_clock"), [Known("overworld"), new PackedRegistryEntry(Identifier.Parse("vector:slow"), null)]));
        clocks.RecordContents(new ClientboundConfigRegistryDataPacket(
            Identifier.Minecraft("dimension_type"),
            [new PackedRegistryEntry(Identifier.Minecraft("overworld"), slow), new PackedRegistryEntry(Identifier.Parse("vector:still"), new NbtCompound())]));

        clocks.Apply(Time(100, new WorldClockUpdate(1, 10, 0.5f, 0.25f)));
        Assert.Equal(10, clocks.DayTime(Identifier.Minecraft("overworld")));
        clocks.Apply(Time(101));
        Assert.Equal(10, clocks.DayTime(Identifier.Minecraft("overworld")));
        clocks.Apply(Time(102));
        Assert.Equal(11, clocks.DayTime(Identifier.Minecraft("overworld")));
        Assert.Equal(0, clocks.DayTime(Identifier.Parse("vector:still")));

        clocks.ResetClocks();
        Assert.Equal(0, clocks.DayTime(Identifier.Minecraft("overworld")));
        clocks.Apply(Time(500, new WorldClockUpdate(1, 7, 0, 1)));
        Assert.Equal(7, clocks.DayTime(Identifier.Minecraft("overworld")));
    }

    private static PackedRegistryEntry Known(string path) => new(Identifier.Minecraft(path), null);

    private static ClientboundSetTimePacket Time(long gameTime, params WorldClockUpdate[] clocks) =>
        new(gameTime, DayTime: 0, TickDayTime: false, ClockUpdates: []) { Clocks = clocks };

    private static void AssertRotation(ApplierHarness harness, float yaw, float pitch)
    {
        Assert.Equal(yaw, harness.State.Self.Yaw, 3);
        Assert.Equal(pitch, harness.State.Self.Pitch, 3);
    }

    private static ApplierHarness Harness(int protocol)
    {
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
        return new ApplierHarness(version!, new ClientFeatures { Physics = true, Entities = true });
    }

    private static async Task<ApplierHarness> JoinedAsync(int protocol)
    {
        ApplierHarness harness = Harness(protocol);
        await harness.ApplyAsync(Login());
        return harness;
    }

    private static ClientboundLoginPacket Login() => new(
        PlayerId: SelfId, Hardcore: false, Dimensions: [], MaxPlayers: 20, ViewDistance: 8, SimulationDistance: 8, ReducedDebugInfo: false, ShowDeathScreen: true,
        DoLimitedCrafting: false, SpawnInfo: Spawn(0, "minecraft:overworld"), OnlineMode: false, EnforcesSecureChat: false, Legacy: null);

    private static CommonPlayerSpawnInfo Spawn(int type, string dimension) => new(
        DimensionTypeId: type, Dimension: dimension, Seed: 0, GameType: 0, PreviousGameType: -1, IsDebug: false, IsFlat: false, LastDeathDimensionAndPos: null, PortalCooldown: 0, SeaLevel: 63);

    private static async Task<Entity> SpawnAsync(ApplierHarness harness, int id)
    {
        await harness.ApplyAsync(new ClientboundAddEntityPacket(
            id, Guid.NewGuid(), TypeId: 0, X: 1, Y: 70, Z: 1, XRot: 0, YRot: 0, YHeadRot: 0, Data: 0, VelocityX: 0, VelocityY: 0, VelocityZ: 0, ModernVelocityRaw: null));
        Assert.True(harness.State.Entities.TryGet(id, out Entity? entity));
        return entity!;
    }
}
