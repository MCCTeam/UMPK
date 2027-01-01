using Umpk.Client.Snapshots;
using Umpk.Client.Tests.Support;
using Umpk.Data.Java;
using Umpk.Game.Entities;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>Villager type, profession and level from the metadata wire to the entity snapshot. The frames are literal bytes decoded through each protocol's own codec, because both the field index and the serializer id move between versions.</summary>
public sealed class VillagerDataApplierTests
{
    private const int EntityId = 77;

    /// <summary>One protocol per serializer id, with the villager field at its vanilla index for that version.</summary>
    [Theory]
    [InlineData(477, 15, 16)]
    [InlineData(578, 17, 16)]
    [InlineData(754, 17, 16)]
    [InlineData(758, 18, 16)]
    [InlineData(761, 18, 17)]
    [InlineData(765, 18, 18)]
    [InlineData(770, 18, 19)]
    [InlineData(777, 19, 18)]
    public async Task AMetadataFrame_DescribesTheVillager(int protocol, byte index, byte serializer)
    {
        ApplierHarness harness = await SpawnAsync(protocol, "villager");

        await ApplyAsync(harness, protocol, [EntityId, index, serializer, 6, 9, 5, 0xFF]);

        Assert.Equal(
            new VillagerSnapshot(Identifier.Minecraft("taiga"), Identifier.Minecraft("librarian"), 5), Snapshot(harness));
    }

    /// <summary>From 1.19.3 the server leaves out a value that equals the default, so silence means an unemployed plains villager. Earlier servers always send it, and the default only covers the gap between the two packets.</summary>
    [Theory]
    [InlineData(477, "villager")]
    [InlineData(761, "villager")]
    [InlineData(777, "villager")]
    [InlineData(761, "zombie_villager")]
    [InlineData(772, "zombie_villager")]
    public async Task AVillagerWithoutTheField_HasTheVanillaDefault(int protocol, string type) =>
        Assert.Equal(
            new VillagerSnapshot(Identifier.Minecraft("plains"), Identifier.Minecraft("none"), 1),
            Snapshot(await SpawnAsync(protocol, type)));

    /// <summary>From 1.21.9 each side picks a random default for a zombie villager, so an omitted value is unknowable. 1.13 has no such field, and no other entity is a villager.</summary>
    [Theory]
    [InlineData(773, "zombie_villager")]
    [InlineData(777, "zombie_villager")]
    [InlineData(404, "villager")]
    [InlineData(777, "wandering_trader")]
    [InlineData(777, "zombie")]
    public async Task AnythingElse_HasNone(int protocol, string type) =>
        Assert.Null(Snapshot(await SpawnAsync(protocol, type)));

    [Fact]
    public async Task AZombieVillagerThatStatesItsData_IsDescribedOnNewVersionsToo()
    {
        ApplierHarness harness = await SpawnAsync(777, "zombie_villager");

        await ApplyAsync(harness, 777, [EntityId, 20, 18, 0, 14, 2, 0xFF]);

        Assert.Equal(
            new VillagerSnapshot(Identifier.Minecraft("desert"), Identifier.Minecraft("weaponsmith"), 2), Snapshot(harness));
    }

    /// <summary>Later frames carry only what changed. One about another field must leave the profession alone.</summary>
    [Fact]
    public async Task AnUnrelatedFrame_KeepsTheLastData()
    {
        ApplierHarness harness = await SpawnAsync(765, "villager");
        await ApplyAsync(harness, 765, [EntityId, 18, 18, 1, 5, 3, 0xFF]);
        await ApplyAsync(harness, 765, [EntityId, 0, 0, 0x20, 0xFF]);

        Assert.Equal(
            new VillagerSnapshot(Identifier.Minecraft("jungle"), Identifier.Minecraft("farmer"), 3), Snapshot(harness));
    }

    /// <summary>Vanilla raises a level below 1. An id from a mod has no vanilla name and must not borrow one.</summary>
    [Fact]
    public async Task OutOfRangeValues_AreNotInvented()
    {
        ApplierHarness harness = await SpawnAsync(765, "villager");

        await ApplyAsync(harness, 765, [EntityId, 18, 18, 7, 15, 0, 0xFF]);

        Assert.Equal(new VillagerSnapshot(null, null, 1), Snapshot(harness));
    }

    private static VillagerSnapshot? Snapshot(ApplierHarness harness) =>
        EntitySnapshot.Project(harness.State.Entities.Get(EntityId)!).Villager;

    private static async Task<ApplierHarness> SpawnAsync(int protocol, string type)
    {
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
        var harness = new ApplierHarness(version!) { State = { Registries = JavaGameData.Registries(protocol) } };
        int typeId = harness.State.Registries!.EntityTypes[Identifier.Minecraft(type)].NetworkId;

        await harness.ApplyAsync(new ClientboundAddMobPacket(
            EntityId, typeId, 8.5, 64.0, -12.25, 0f, 0f, 0f, 0, 0, 0, new EntityMetadataList([], [])));

        Assert.Equal(Identifier.Minecraft(type), harness.State.Entities.Get(EntityId)!.Type.Id);
        return harness;
    }

    private static async Task ApplyAsync(ApplierHarness harness, int protocol, byte[] frame)
    {
        object packet = BoundDescriptorCodec.Clientbound(protocol, "set_entity_data").Decode(frame, PacketCodecContext.Registryless);
        await harness.ApplyAsync(Assert.IsType<ClientboundSetEntityDataPacket>(packet));
    }
}
