using Umpk.Client.Events;
using Umpk.Client.Snapshots;
using Umpk.Client.Tests.Support;
using Umpk.Data.Java;
using Umpk.Game.Entities;
using Umpk.Game.Items;
using Umpk.Game.Registries;
using Umpk.Geometry;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>What the entity packets leave behind: worn items from 1.16, leash holders, the vehicle of the local player, and the last death location.</summary>
public sealed class EntityStateTests
{
    private const int SelfId = 1;
    private const int HorseId = 321;
    private const int HolderId = 322;

    // Each body comes from the release's own ClientboundSetEquipmentPacket: a damaged diamond sword in the main hand, an empty head slot, three stones in the off hand, and from 1.20.5 two stones in the body slot.
    [Theory]
    [InlineData(754, "c1028001db04010a000003000644616d616765000000070085000101010300")]
    [InlineData(758, "c1028001cf05010a000003000644616d616765000000070085000101010300")]
    [InlineData(765, "c1028001c206010a03000644616d616765000000070085000101010300")]
    [InlineData(766, "c1028001c50601000307850081030100000602010000")]
    [InlineData(767, "c1028001c60601000307850081030100000602010000")]
    [InlineData(768, "c1028001dc0601000307850081030100000602010000")]
    [InlineData(769, "c1028001e50601000307850081030100000602010000")]
    [InlineData(770, "c1028001ee06010003078500810301000086020100000701a0060000")]
    [InlineData(774, "c1028001a807010003078500810301000086020100000701c5060000")]
    [InlineData(776, "c1028001c407010003078500810301000086020100000701e1060000")]
    public async Task VanillaEquipmentReachesTheEntity(int protocol, string body)
    {
        ApplierHarness harness = await JoinedAsync(protocol);
        Entity horse = await SpawnAsync(harness, HorseId, "horse");
        var changed = new List<EquipmentSlot>();
        using IDisposable subscription = harness.Events.Subscribe<EntityEquipmentChanged>(change => changed.Add(change.Slot));

        await harness.ApplyAsync(BoundDescriptorCodec.Clientbound(protocol, "set_equipment")
            .Decode(Convert.FromHexString(body), new PacketCodecContext(JavaGameData.Registries(protocol), IConnectionCodecState.Empty)));

        Assert.Equal((Identifier.Minecraft("diamond_sword"), 1), Worn(EquipmentSlot.MainHand));
        Assert.Equal((Identifier.Minecraft("stone"), 3), Worn(EquipmentSlot.OffHand));
        Assert.True(horse.TryGetEquipment(EquipmentSlot.Head, out IMetadataSlot? head));
        Assert.Null(head);
        List<EquipmentSlot> expected = [EquipmentSlot.MainHand, EquipmentSlot.Head, EquipmentSlot.OffHand];
        if (protocol >= 766)
        {
            expected.Add(EquipmentSlot.Body);
            Assert.Equal((Identifier.Minecraft("stone"), 2), Worn(EquipmentSlot.Body));
        }

        if (protocol >= 770)
        {
            expected.Add(EquipmentSlot.Saddle);
            Assert.Equal((Identifier.Minecraft("saddle"), 1), Worn(EquipmentSlot.Saddle));
        }

        Assert.Equal(expected, changed);

        (Identifier Item, int Count) Worn(EquipmentSlot slot)
        {
            var stack = Assert.IsType<ItemStack>(horse.Equipment[slot]);
            return (stack.Item.Id, stack.Count);
        }
    }

    [Theory]
    [InlineData(107)]
    [InlineData(340)]
    [InlineData(404)]
    [InlineData(477)]
    [InlineData(754)]
    [InlineData(767)]
    [InlineData(774)]
    [InlineData(779)]
    public async Task ALeashNamesItsHolderUntilItIsCut(int protocol)
    {
        ApplierHarness harness = await JoinedAsync(protocol);
        Entity horse = await SpawnAsync(harness, HorseId, "horse");
        Entity holder = await SpawnAsync(harness, HolderId, "pig");

        await harness.ApplyAsync(new ClientboundSetEntityLinkPacket(HorseId, HolderId, null));
        Assert.Same(holder, horse.LeashHolder);
        Assert.Equal(HolderId, horse.LeashHolderId);
        Assert.Equal(HolderId, EntitySnapshot.Project(horse).LeashHolderId);

        await harness.ApplyAsync(new ClientboundSetEntityLinkPacket(HorseId, protocol < 477 ? -1 : 0, null));
        Assert.Null(horse.LeashHolder);
        Assert.Null(horse.LeashHolderId);
    }

    /// <summary>The local player is no <see cref="Entity"/>, so the id names it as the holder.</summary>
    [Theory]
    [InlineData(47)]
    [InlineData(340)]
    [InlineData(754)]
    [InlineData(779)]
    public async Task ALeashToTheLocalPlayerIsKnownByItsId(int protocol)
    {
        ApplierHarness harness = await JoinedAsync(protocol);
        Entity horse = await SpawnAsync(harness, HorseId, "horse");
        Entity holder = await SpawnAsync(harness, HolderId, "pig");
        bool? leash = protocol == 47 ? true : null;
        await harness.ApplyAsync(new ClientboundSetEntityLinkPacket(HorseId, HolderId, leash));
        Assert.Same(holder, horse.LeashHolder);

        await harness.ApplyAsync(new ClientboundSetEntityLinkPacket(HorseId, SelfId, leash));

        Assert.Null(horse.LeashHolder);
        Assert.Equal(SelfId, horse.LeashHolderId);
    }

    /// <summary>From 1.14 the client keeps the holder's id and looks for the entity later. Earlier clients look once, at the packet.</summary>
    [Theory]
    [InlineData(47, false)]
    [InlineData(340, false)]
    [InlineData(404, false)]
    [InlineData(477, true)]
    [InlineData(754, true)]
    [InlineData(779, true)]
    public async Task AHolderThatSpawnsLaterIsFoundFrom1Point14(int protocol, bool waits)
    {
        ApplierHarness harness = await JoinedAsync(protocol);
        Entity horse = await SpawnAsync(harness, HorseId, "horse");

        await harness.ApplyAsync(new ClientboundSetEntityLinkPacket(HorseId, HolderId, protocol == 47 ? true : null));
        Assert.Null(horse.LeashHolder);
        Assert.Equal(waits ? HolderId : null, horse.LeashHolderId);

        Entity holder = await SpawnAsync(harness, HolderId, "pig");
        Assert.Same(waits ? holder : null, horse.LeashHolder);

        await harness.ApplyAsync(new ClientboundRemoveEntitiesPacket([HolderId]));
        Assert.Null(horse.LeashHolder);
    }

    /// <summary>A boat can be leashed from 1.21. Players and armor stands never can.</summary>
    [Theory]
    [InlineData(766, "boat", false)]
    [InlineData(767, "boat", true)]
    [InlineData(779, "oak_boat", true)]
    [InlineData(779, "bamboo_raft", true)]
    [InlineData(779, "player", false)]
    [InlineData(779, "armor_stand", false)]
    [InlineData(340, "armor_stand", false)]
    public async Task OnlyLeashableEntitiesTakeAHolder(int protocol, string type, bool leashable)
    {
        ApplierHarness harness = await JoinedAsync(protocol);
        Entity source = await SpawnAsync(harness, HorseId, type);
        Entity holder = await SpawnAsync(harness, HolderId, "pig");

        await harness.ApplyAsync(new ClientboundSetEntityLinkPacket(HorseId, HolderId, null));

        Assert.Same(leashable ? holder : null, source.LeashHolder);
    }

    [Theory]
    [InlineData(107)]
    [InlineData(340)]
    [InlineData(754)]
    [InlineData(765)]
    [InlineData(779)]
    public async Task TheLocalPlayerKnowsItsVehicle(int protocol)
    {
        ApplierHarness harness = await JoinedAsync(protocol);
        Entity horse = await SpawnAsync(harness, HorseId, "horse");
        Entity other = await SpawnAsync(harness, HolderId, "pig");
        Assert.Null(harness.State.Self.Vehicle);

        await harness.ApplyAsync(new ClientboundSetPassengersPacket(HorseId, [SelfId]));
        Assert.Same(horse, harness.State.Self.Vehicle);
        Assert.Equal(HorseId, SelfSnapshot.Project(harness.State).VehicleId);

        await harness.ApplyAsync(new ClientboundSetPassengersPacket(HolderId, [SelfId]));
        await harness.ApplyAsync(new ClientboundSetPassengersPacket(HorseId, []));
        Assert.Same(other, harness.State.Self.Vehicle);

        await harness.ApplyAsync(new ClientboundSetPassengersPacket(HolderId, []));
        Assert.Null(harness.State.Self.Vehicle);
        Assert.Null(SelfSnapshot.Project(harness.State).VehicleId);
    }

    /// <summary>1.8 mounts with the attach packet, whose vehicle id is -1 for a dismount.</summary>
    [Fact]
    public async Task TheLocalPlayerKnowsItsVehicleOn1Point8()
    {
        ApplierHarness harness = await JoinedAsync(47);
        Entity horse = await SpawnAsync(harness, HorseId, "horse");
        var changed = new List<int>();
        using IDisposable subscription = harness.Events.Subscribe<EntityPassengersChanged>(change => changed.Add(change.VehicleId));

        await harness.ApplyAsync(new ClientboundSetEntityLinkPacket(SelfId, HorseId, false));
        Assert.Same(horse, harness.State.Self.Vehicle);

        await harness.ApplyAsync(new ClientboundSetEntityLinkPacket(SelfId, -1, false));
        Assert.Null(harness.State.Self.Vehicle);
        Assert.Equal([HorseId, HorseId], changed);
    }

    /// <summary>The server sends no passenger list for a vehicle that it removes, and the client gets off by itself.</summary>
    [Theory]
    [InlineData(47)]
    [InlineData(754)]
    [InlineData(779)]
    public async Task RemovingTheVehicleDismountsTheLocalPlayer(int protocol)
    {
        ApplierHarness harness = await JoinedAsync(protocol);
        await SpawnAsync(harness, HorseId, "horse");
        await MountAsync(harness, protocol);
        Assert.NotNull(harness.State.Self.Vehicle);

        await harness.ApplyAsync(new ClientboundRemoveEntitiesPacket([HorseId]));

        Assert.Null(harness.State.Self.Vehicle);
        Assert.False(harness.State.EntityMotion.IsLocalMountUnresolved);
    }

    [Theory]
    [InlineData(47)]
    [InlineData(754)]
    [InlineData(779)]
    public async Task ARespawnAndANewJoinEndTheRide(int protocol)
    {
        ApplierHarness harness = await JoinedAsync(protocol);
        await SpawnAsync(harness, HorseId, "horse");
        await MountAsync(harness, protocol);
        Assert.NotNull(harness.State.Self.Vehicle);
        await harness.ApplyAsync(new ClientboundRespawnPacket(Spawn(), 0, null));
        Assert.Null(harness.State.Self.Vehicle);

        await SpawnAsync(harness, HorseId, "horse");
        await MountAsync(harness, protocol);
        Assert.NotNull(harness.State.Self.Vehicle);
        await harness.ApplyAsync(Login());
        Assert.Null(harness.State.Self.Vehicle);
    }

    /// <summary>The position is packed as vanilla packs a block position. Every join and respawn replaces the value, also with none.</summary>
    [Theory]
    [InlineData(759)]
    [InlineData(765)]
    [InlineData(766)]
    [InlineData(776)]
    [InlineData(779)]
    public async Task TheLastDeathLocationFollowsTheSpawnInfo(int protocol)
    {
        ApplierHarness harness = await JoinedAsync(protocol);
        Assert.Null(harness.State.Self.LastDeathLocation);

        await harness.ApplyAsync(new ClientboundRespawnPacket(Died(new BlockPos(-5, -60, 30_000_000), "minecraft:the_nether"), 0, null));
        Assert.Equal(("minecraft:the_nether", new BlockPos(-5, -60, 30_000_000)), harness.State.Self.LastDeathLocation);

        await harness.ApplyAsync(Login() with { SpawnInfo = Died(new BlockPos(7, 70, -8), "minecraft:overworld") });
        Assert.Equal(("minecraft:overworld", new BlockPos(7, 70, -8)), harness.State.Self.LastDeathLocation);

        await harness.ApplyAsync(new ClientboundRespawnPacket(Spawn(), 0, null));
        Assert.Null(harness.State.Self.LastDeathLocation);

        static CommonPlayerSpawnInfo Died(BlockPos position, string dimension) => Spawn() with
        {
            LastDeathDimension = dimension,
            LastDeathDimensionAndPos = (((long)position.X & 0x3FFFFFF) << 38) | (((long)position.Z & 0x3FFFFFF) << 12) | ((long)position.Y & 0xFFF),
        };
    }

    private static Task MountAsync(ApplierHarness harness, int protocol) => harness.ApplyAsync(protocol == 47
        ? new ClientboundSetEntityLinkPacket(SelfId, HorseId, false)
        : new ClientboundSetPassengersPacket(HorseId, [SelfId])).AsTask();

    private static async Task<ApplierHarness> JoinedAsync(int protocol)
    {
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
        var harness = new ApplierHarness(version!, new ClientFeatures { Physics = true, Entities = true });
        harness.State.Registries = JavaGameData.Registries(protocol);
        await harness.ApplyAsync(Login());
        return harness;
    }

    private static ClientboundLoginPacket Login() => new(
        PlayerId: SelfId, Hardcore: false, Dimensions: [], MaxPlayers: 20, ViewDistance: 8, SimulationDistance: 8, ReducedDebugInfo: false, ShowDeathScreen: true,
        DoLimitedCrafting: false, SpawnInfo: Spawn(), OnlineMode: false, EnforcesSecureChat: false, Legacy: null);

    private static CommonPlayerSpawnInfo Spawn() => new(
        DimensionTypeId: 0, Dimension: "minecraft:overworld", Seed: 0, GameType: 0, PreviousGameType: -1, IsDebug: false, IsFlat: false, LastDeathDimensionAndPos: null, PortalCooldown: 0, SeaLevel: 63);

    private static async Task<Entity> SpawnAsync(ApplierHarness harness, int id, string type)
    {
        RegistryAccess registries = harness.State.Registries!;
        Identifier key = Identifier.Minecraft(type);
        var uuid = new Guid(id, 0, 0, new byte[8]);
        bool separate = registries.LegacyObjectTypes is not null;
        if (separate && registries.LegacyObjectTypes!.TryGet(key, out RegistryEntry<EntityTypeDefinition> item))
            await harness.ApplyAsync(new ClientboundAddEntityPacket(id, uuid, item.NetworkId, 1, 70, 1, 0, 0, 0, 0, 0, 0, 0, null));
        else if (separate)
            await harness.ApplyAsync(new ClientboundAddMobPacket(id, registries.EntityTypes[key].NetworkId, 1, 70, 1, 0, 0, 0, 0, 0, 0, new EntityMetadataList([], [])) { Uuid = uuid });
        else
            await harness.ApplyAsync(new ClientboundAddEntityPacket(id, uuid, registries.EntityTypes[key].NetworkId, 1, 70, 1, 0, 0, 0, 0, 0, 0, 0, null));

        Entity entity = harness.State.Entities.Get(id)!;
        Assert.Equal(key, entity.Type.Id);
        return entity;
    }
}
