using Umpk.Client.Tests.Support;
using Umpk.Data.Java;
using Umpk.Game.Registries;
using Umpk.Game.World;
using Umpk.Geometry;
using Umpk.Nbt;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>A block entity lives as long as its block, by the rule of vanilla's <c>LevelChunk.setBlockState</c>.</summary>
public sealed class BlockEntityLifetimeTests
{
    private static readonly BlockPos Position = new(1, 64, 1);

    private static async Task<ApplierHarness> JoinAsync(int protocol)
    {
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
        var harness = new ApplierHarness(version!);
        harness.State.Registries = JavaGameData.Registries(protocol);
        var spawn = new CommonPlayerSpawnInfo(
            DimensionTypeId: 0, Dimension: "minecraft:overworld", Seed: 0, GameType: 0, PreviousGameType: -1,
            IsDebug: false, IsFlat: false, LastDeathDimensionAndPos: null, PortalCooldown: 0, SeaLevel: 63);
        await harness.ApplyAsync(new ClientboundLoginPacket(
            PlayerId: 1, Hardcore: false, Dimensions: ["minecraft:overworld"], MaxPlayers: 20,
            ViewDistance: 8, SimulationDistance: 8, ReducedDebugInfo: false, ShowDeathScreen: true,
            DoLimitedCrafting: false, SpawnInfo: spawn, OnlineMode: false, EnforcesSecureChat: false, Legacy: null));
        harness.State.World.LoadColumn(new ChunkColumn(new ChunkPos(0, 0), harness.State.World.Dimension));
        return harness;
    }

    private static BlockDefinition Block(int protocol, string name) =>
        JavaGameData.Registries(protocol).Blocks[Identifier.Minecraft(name)].Value;

    private static NbtCompound Nbt(string name)
    {
        var nbt = new NbtCompound();
        nbt.PutString("CustomName", name);
        return nbt;
    }

    private static int TypeId(int protocol, string name)
    {
        Assert.True(JavaGameData.Registries(protocol).TryGetRegistry(Identifier.Minecraft("block_entity_type"), out IRegistry types));
        for (int id = 0; id < types.Count; id++)
            if (types.TryGetKey(id, out Identifier key) && key == Identifier.Minecraft(name))
                return id;

        throw new InvalidOperationException($"No block entity type '{name}'.");
    }

    private static ClientboundSectionBlocksUpdatePacket Section(int stateId) =>
        new(4, 0, 0, [new((short)((1 << 8) | (1 << 4)), stateId)], IsLegacy: false);

    [Theory]
    [InlineData(47, "chest")]
    [InlineData(340, "chest")]
    [InlineData(758, "chest")]
    [InlineData(777, "chest")]
    [InlineData(779, "chest")]
    [InlineData(779, "copper_chest")]
    public async Task Another_Block_Drops_The_Block_Entity(int protocol, string block)
    {
        ApplierHarness harness = await JoinAsync(protocol);
        BlockDefinition chest = Block(protocol, block);
        await harness.ApplyAsync(new ClientboundBlockUpdatePacket(Position, chest.MinStateId));
        await harness.ApplyAsync(new ClientboundBlockEntityDataPacket(Position, 1, Nbt("box")));

        // Another state of the same block keeps it.
        await harness.ApplyAsync(new ClientboundBlockUpdatePacket(Position, chest.MaxStateId));
        Assert.NotNull(harness.State.World.GetBlockEntityNbt(Position));

        await harness.ApplyAsync(new ClientboundBlockUpdatePacket(Position, 0));
        Assert.Null(harness.State.World.GetBlockEntityNbt(Position));
        Assert.Null(harness.State.World.GetBlockEntity(Position));

        // A new block at the same position starts without the old data.
        await harness.ApplyAsync(new ClientboundBlockUpdatePacket(Position, chest.MinStateId));
        Assert.Null(harness.State.World.GetBlockEntityNbt(Position));
    }

    [Theory]
    [InlineData(773)]
    [InlineData(777)]
    [InlineData(779)]
    public async Task A_Section_Update_Follows_The_Same_Rule(int protocol)
    {
        ApplierHarness harness = await JoinAsync(protocol);
        await harness.ApplyAsync(Section(Block(protocol, "chest").MinStateId));
        await harness.ApplyAsync(new ClientboundBlockEntityDataPacket(Position, TypeId(protocol, "chest"), Nbt("box")));
        Assert.Equal(Identifier.Minecraft("chest"), harness.State.World.GetBlockEntity(Position)!.Type.Id);

        await harness.ApplyAsync(Section(Block(protocol, "barrel").MinStateId));

        Assert.Null(harness.State.World.GetBlockEntityNbt(Position));
        Assert.Null(harness.State.World.GetBlockEntity(Position));
    }

    /// <summary>Copper chests and copper golem statues keep their block entity when they weather, get waxed or get scraped (<c>shouldChangedStateKeepBlockEntity</c>).</summary>
    [Theory]
    [InlineData(773, "copper_chest", "exposed_copper_chest", true)]
    [InlineData(779, "copper_chest", "waxed_oxidized_copper_chest", true)]
    [InlineData(779, "copper_golem_statue", "waxed_copper_golem_statue", true)]
    [InlineData(779, "copper_chest", "copper_golem_statue", false)]
    [InlineData(779, "chest", "copper_chest", false)]
    public async Task Copper_Stages_Keep_The_Block_Entity(int protocol, string from, string to, bool kept)
    {
        ApplierHarness harness = await JoinAsync(protocol);
        await harness.ApplyAsync(new ClientboundBlockUpdatePacket(Position, Block(protocol, from).MinStateId));
        await harness.ApplyAsync(new ClientboundBlockEntityDataPacket(Position, TypeId(protocol, "chest"), Nbt("box")));

        await harness.ApplyAsync(new ClientboundBlockUpdatePacket(Position, Block(protocol, to).MinStateId));

        Assert.Equal(kept, harness.State.World.GetBlockEntityNbt(Position) is not null);
        Assert.Equal(kept, harness.State.World.GetBlockEntity(Position) is not null);
    }

    [Theory]
    [InlineData(770)]
    [InlineData(777)]
    [InlineData(779)]
    public async Task A_Block_Entity_Packet_Fills_The_Typed_Store(int protocol)
    {
        ApplierHarness harness = await JoinAsync(protocol);
        NbtCompound nbt = Nbt("box");
        await harness.ApplyAsync(new ClientboundBlockEntityDataPacket(Position, TypeId(protocol, "barrel"), nbt));

        BlockEntityData? data = harness.State.World.GetBlockEntity(Position);

        Assert.NotNull(data);
        Assert.Equal(Identifier.Minecraft("barrel"), data.Type.Id);
        Assert.Equal(TypeId(protocol, "barrel"), data.Type.NetworkId);
        Assert.Equal(nbt, data.Nbt);
        Assert.Equal(nbt, harness.State.World.GetBlockEntityNbt(Position));
    }

    [Fact]
    public async Task A_Chunk_Fills_The_Typed_Store_And_Drops_The_Old_Entries()
    {
        ApplierHarness harness = await JoinAsync(779);
        var stale = new BlockPos(3, 64, 3);
        await harness.ApplyAsync(new ClientboundBlockEntityDataPacket(stale, TypeId(779, "barrel"), Nbt("old")));
        var column = new ChunkColumn(new ChunkPos(0, 0), harness.State.World.Dimension);
        var bell = new BlockPos(2, 64, 2);

        await harness.ApplyAsync(new ClientboundLevelChunkPacket(0, 0, column)
        {
            BlockEntities =
            [
                new ChunkBlockEntity(Position, Nbt("box")) { BlockEntityType = TypeId(779, "chest") },
                new ChunkBlockEntity(bell, new NbtCompound()) { BlockEntityType = TypeId(779, "bell") },
            ],
        });

        World world = harness.State.World;
        Assert.Equal(Identifier.Minecraft("chest"), world.GetBlockEntity(Position)!.Type.Id);
        Assert.Equal(Nbt("box"), world.GetBlockEntityNbt(Position));

        // A bell has nothing to synchronize, so it has a type but no payload.
        Assert.Equal(Identifier.Minecraft("bell"), world.GetBlockEntity(bell)!.Type.Id);
        Assert.Null(world.GetBlockEntityNbt(bell));
        Assert.Null(world.GetBlockEntity(stale));
        Assert.Null(world.GetBlockEntityNbt(stale));
    }

    /// <summary>A type id that the registry does not have keeps the raw payload and gets no typed entry, and a chunk that is not loaded stays not loaded.</summary>
    [Fact]
    public async Task An_Unknown_Type_Or_Chunk_Gets_No_Typed_Entry()
    {
        ApplierHarness harness = await JoinAsync(779);
        await harness.ApplyAsync(new ClientboundBlockEntityDataPacket(Position, 9999, Nbt("box")));
        Assert.NotNull(harness.State.World.GetBlockEntityNbt(Position));
        Assert.Null(harness.State.World.GetBlockEntity(Position));

        var far = new BlockPos(500, 64, 500);
        await harness.ApplyAsync(new ClientboundBlockEntityDataPacket(far, TypeId(779, "chest"), Nbt("box")));
        Assert.Null(harness.State.World.GetColumn(far));
        Assert.Null(harness.State.World.GetBlockEntity(far));
    }

    /// <summary>A partial chunk frame (through 1.16.5) replaces the block entities of the sections that it carries.</summary>
    [Fact]
    public async Task A_Partial_Chunk_Drops_The_Entries_Of_Its_Sections()
    {
        ApplierHarness harness = await JoinAsync(340);
        var other = new BlockPos(1, 80, 1);
        await harness.ApplyAsync(new ClientboundBlockEntityDataPacket(Position, 1, Nbt("box")));
        await harness.ApplyAsync(new ClientboundBlockEntityDataPacket(other, 1, Nbt("other")));
        var column = new ChunkColumn(new ChunkPos(0, 0), harness.State.World.Dimension);
        column.GetOrCreateSection((64 - column.MinY) >> 4);

        await harness.ApplyAsync(new ClientboundLevelChunkPacket(0, 0, column) { FullChunk = false });

        Assert.Null(harness.State.World.GetBlockEntityNbt(Position));
        Assert.NotNull(harness.State.World.GetBlockEntityNbt(other));
    }
}
