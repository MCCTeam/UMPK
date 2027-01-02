using Microsoft.Extensions.Logging.Abstractions;
using Umpk.Client.Actions;
using Umpk.Client.Internal;
using Umpk.Client.State;
using Umpk.Data.Java;
using Umpk.Game.Blocks;
using Umpk.Game.Items;
using Umpk.Game.Registries;
using Umpk.Geometry;
using Umpk.Hosting;
using Umpk.Physics;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Packets;
using Umpk.TestKit;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>Placement swings for block items whose result depends on neighbor support. The live placement matrix checks the same rules against vanilla servers.</summary>
public sealed class SupportedPlacementSwingTests
{
    private static readonly int[] ModernProtocols = [498, 578, 754, 765, 774, 776, 777, 778, 779];

    public static IEnumerable<object[]> ItemsOnStone()
    {
        foreach (int protocol in ModernProtocols)
            foreach (string item in new[] { "torch", "redstone_torch", "chest", "furnace", "oak_door", "oak_fence", "oak_fence_gate", "glass_pane", "cobblestone_wall", "white_carpet", "lever", "stone_button", "rail", "white_bed", "oak_trapdoor", "hopper", "piston", "lantern", "flower_pot", "ender_chest", "shulker_box", "repeater", "comparator", "oak_leaves", "iron_bars", "redstone", "stone_pressure_plate", "white_banner", "cake", "skeleton_skull", "anvil", "scaffolding", "bell", "string" })
                yield return [protocol, item];
    }

    [Theory]
    [MemberData(nameof(ItemsOnStone))]
    public async Task ItemOnTopOfStoneSwings(int protocol, string item)
    {
        await using var scene = new Scene(protocol, item);

        Assert.True(await scene.PlaceAsync(scene.Target, Direction.Up));
    }

    public static IEnumerable<object[]> Supports()
    {
        // Item, clicked block, face, swings. Every row follows the canSurvive and getStateForPlacement methods of the matching vanilla client.
        (string Item, string Clicked, Direction Face, bool Swings)[] rows =
        [
            ("torch", "stone", Direction.North, true),
            ("torch", "stone", Direction.Down, false),
            ("torch", "oak_leaves", Direction.Up, false),
            ("torch", "oak_fence", Direction.Up, true),
            ("torch", "torch", Direction.Up, false),
            ("lever", "stone", Direction.Down, true),
            ("lever", "oak_fence", Direction.Up, false),
            ("rail", "stone", Direction.North, false),
            ("rail", "hopper", Direction.Up, true),
            ("repeater", "oak_fence", Direction.Up, false),
            ("oak_door", "stone", Direction.North, false),
            ("lantern", "stone", Direction.Down, true),
            ("lantern", "stone", Direction.North, false),
            ("ladder", "oak_planks", Direction.East, true),
            ("ladder", "stone", Direction.Up, false),
            ("oak_sign", "oak_fence", Direction.Up, true),
            ("white_carpet", "stone", Direction.North, false),
            ("white_carpet", "oak_leaves", Direction.Up, true),
            ("chest", "stone", Direction.Down, true),
            ("oak_sapling", "stone", Direction.Up, false),
            ("oak_sapling", "dirt", Direction.Up, true),
            ("poppy", "grass_block", Direction.Up, true),
            ("dead_bush", "sand", Direction.Up, true),
            ("nether_wart", "soul_sand", Direction.Up, true),
            ("nether_wart", "dirt", Direction.Up, false),
            ("cactus", "sand", Direction.Up, true),
            ("oak_sign", "chest", Direction.Up, true),
            ("oak_sign", "oak_door", Direction.North, true),
            ("torch", "oak_fence_gate", Direction.Up, true),
            ("snow", "stone", Direction.Up, true),
            ("snow", "ice", Direction.Up, false),
            ("snow", "oak_leaves", Direction.Up, true),
            ("sea_lantern", "stone", Direction.North, true),
        ];
        foreach (int protocol in ModernProtocols)
            foreach (var row in rows)
                yield return [protocol, row.Item, row.Clicked, row.Face, row.Swings];
    }

    [Theory]
    [MemberData(nameof(Supports))]
    public async Task NeighborSupportDecidesTheSwing(int protocol, string item, string clicked, Direction face, bool swings)
    {
        await using var scene = new Scene(protocol, item);
        scene.Set(scene.Target, clicked);

        Assert.Equal(swings, await scene.PlaceAsync(scene.Target, face));
    }

    public static IEnumerable<object[]> LegacySupports()
    {
        // The results come from the 1.8.9, 1.12.2 and 1.13.2 servers through PlacementSwingsMatchTheBlocksThatTheServerPlaces.
        (string Item, string Clicked, Direction Face, bool Swings)[] rows =
        [
            ("torch", "stone", Direction.Up, true),
            ("torch", "glass", Direction.Up, true),
            ("torch", "glass", Direction.North, false),
            ("lever", "stone", Direction.Down, true),
            ("rail", "furnace", Direction.Up, true),
            ("rail", "glass", Direction.Up, false),
            ("chest", "stone", Direction.Up, true),
            ("sign", "chest", Direction.Up, true),
            ("ladder", "stone", Direction.North, true),
            ("redstone", "glowstone", Direction.Up, true),
            ("cobblestone_wall", "stone", Direction.Up, true),
        ];
        foreach (int protocol in new[] { 47, 340, 404 })
            foreach (var row in rows)
                yield return [protocol, row.Item, row.Clicked, row.Face, row.Swings];
        foreach (int protocol in new[] { 47, 340 })
        {
            yield return [protocol, "pumpkin", "stone", Direction.Up, true];
            yield return [protocol, "pumpkin", "stone", Direction.North, false];
            yield return [protocol, "wooden_door", "stone", Direction.Up, true];
            yield return [protocol, "stone_slab", "stone", Direction.Up, true];
        }
    }

    [Theory]
    [MemberData(nameof(LegacySupports))]
    public async Task OldVersionsUseTheirOwnSupportRules(int protocol, string item, string clicked, Direction face, bool swings)
    {
        await using var scene = new Scene(protocol, item);
        scene.Set(scene.Target, clicked);

        Assert.Equal(swings, await scene.PlaceAsync(scene.Target, face));
    }

    [Theory]
    [InlineData(485, "torch", "glass_pane", Direction.Up, false)]
    [InlineData(490, "torch", "glass_pane", Direction.Up, true)]
    [InlineData(578, "rail", "soul_sand", Direction.Up, false)]
    [InlineData(735, "rail", "soul_sand", Direction.Up, true)]
    [InlineData(578, "bell", "oak_fence", Direction.Down, false)]
    [InlineData(735, "bell", "oak_fence", Direction.Down, true)]
    [InlineData(736, "brown_mushroom", "crimson_nylium", Direction.Up, false)]
    [InlineData(751, "brown_mushroom", "crimson_nylium", Direction.Up, true)]
    [InlineData(777, "brown_mushroom", "stone", Direction.Up, false)]
    [InlineData(778, "brown_mushroom", "stone", Direction.Up, true)]
    [InlineData(778, "red_mushroom", "oak_fence", Direction.Up, true)]
    [InlineData(778, "red_mushroom", "oak_leaves", Direction.Up, false)]
    [InlineData(777, "snow", "packed_ice", Direction.Up, false)]
    [InlineData(778, "snow", "packed_ice", Direction.Up, true)]
    [InlineData(777, "lever", "honey_block", Direction.North, false)]
    [InlineData(778, "lever", "honey_block", Direction.North, true)]
    [InlineData(778, "ice_crystal", "stone", Direction.North, true)]
    [InlineData(778, "ice_crystal", "oak_fence", Direction.North, false)]
    [InlineData(777, "jukebox", "stone", Direction.North, true)]
    [InlineData(778, "jukebox", "stone", Direction.North, true)]
    [InlineData(776, "cactus_flower", "farmland", Direction.Up, true)]
    [InlineData(778, "cactus_flower", "cactus", Direction.Up, true)]
    [InlineData(776, "warped_fungus", "mycelium", Direction.Up, true)]
    public async Task SupportRulesChangeAtTheirNativeVersion(int protocol, string item, string clicked, Direction face, bool swings)
    {
        await using var scene = new Scene(protocol, item);
        scene.Set(scene.Target, clicked);

        Assert.Equal(swings, await scene.PlaceAsync(scene.Target, face));
    }

    [Theory]
    [InlineData(393, "conduit", "air", false)]
    [InlineData(393, "conduit", "water", true)]
    [InlineData(393, "tube_coral", "air", false)]
    [InlineData(393, "tube_coral", "seagrass", true)]
    [InlineData(393, "tube_coral_fan", "air", true)]
    [InlineData(401, "conduit", "air", true)]
    [InlineData(401, "tube_coral", "air", true)]
    public async Task CoralsAndConduitsNeedAWaterSourceOnlyIn1_13(int protocol, string item, string destination, bool swings)
    {
        await using var scene = new Scene(protocol, item);
        scene.Set(scene.Target.Above(), destination);

        Assert.Equal(swings, await scene.PlaceAsync(scene.Target, Direction.Up));
    }

    [Theory]
    [InlineData(755)]
    [InlineData(774)]
    [InlineData(776)]
    [InlineData(778, "icicle")]
    [InlineData(779, "icicle")]
    public async Task DripstonePlacesOnTheFloorAndOnTheCeiling(int protocol, string item = "pointed_dripstone")
    {
        foreach ((Direction face, bool swings) in new[] { (Direction.Up, true), (Direction.Down, true), (Direction.North, false) })
        {
            await using var scene = new Scene(protocol, item);
            Assert.Equal(swings, await scene.PlaceAsync(scene.Target, face));
        }
    }

    [Theory]
    [InlineData(755, "pointed_dripstone", "up", true)]
    [InlineData(755, "pointed_dripstone", "down", false)]
    [InlineData(778, "icicle", "up", true)]
    [InlineData(778, "icicle", "down", false)]
    public async Task ASpeleothemExtendsAColumnThatPointsTheSameWay(int protocol, string item, string tip, bool swings)
    {
        await using var scene = new Scene(protocol, item);
        scene.Set(scene.Target, item, state => state.TryGetProperty("vertical_direction", out string direction) && direction == tip && state.TryGetProperty("thickness", out string thickness) && thickness == "tip");

        Assert.Equal(swings, await scene.PlaceAsync(scene.Target, Direction.Up));
    }

    [Theory]
    [InlineData(776)]
    [InlineData(777)]
    public async Task AMushroomOnOrdinaryGroundKeepsAnUnknownResultBeforeTheLightRuleEnds(int protocol)
    {
        await using var scene = new Scene(protocol, "red_mushroom");

        Assert.Equal(BlockUseResult.Unknown, (await scene.PredictAsync(scene.Target, Direction.Up)).Result);
    }

    [Theory]
    [InlineData(498)]
    [InlineData(776)]
    public async Task DoorNeedsAFreeUpperCellAndBedNeedsAFreeHeadCell(int protocol)
    {
        await using var door = new Scene(protocol, "oak_door");
        door.Set(door.Target.Above().Above(), "stone");
        Assert.False(await door.PlaceAsync(door.Target, Direction.Up));

        // Yaw 0 faces south, so the head of the bed goes to the south cell.
        await using var bed = new Scene(protocol, "white_bed");
        bed.Set(bed.Target.Above().Offset(Direction.South), "stone");
        Assert.False(await bed.PlaceAsync(bed.Target, Direction.Up));
    }

    [Theory]
    [InlineData(498)]
    [InlineData(776)]
    public async Task OnlyAPlacedCollisionShapeIsObstructedByThePlayer(int protocol)
    {
        await using var chest = new Scene(protocol, "chest") { Player = new Vec3d(1.5, 65, 1.5) };
        Assert.False(await chest.PlaceAsync(chest.Target, Direction.Up));

        await using var torch = new Scene(protocol, "torch") { Player = new Vec3d(1.5, 65, 1.5) };
        Assert.True(await torch.PlaceAsync(torch.Target, Direction.Up));

        // A fence collides up to one and a half blocks.
        await using var fence = new Scene(protocol, "oak_fence") { Player = new Vec3d(1.5, 66.2, 1.5) };
        Assert.False(await fence.PlaceAsync(fence.Target, Direction.Up));
    }

    [Theory]
    [InlineData(498)]
    [InlineData(776)]
    public async Task MissingNeighborTerrainKeepsTheResultUnknown(int protocol)
    {
        await using var scene = new Scene(protocol, "torch") { Target = new BlockPos(15, 64, 1), Player = new Vec3d(12.5, 64, 1.5) };
        scene.Set(scene.Target, "stone");

        Assert.False(await scene.PlaceAsync(scene.Target, Direction.East));
    }

    [Theory]
    [InlineData(498)]
    [InlineData(776)]
    public async Task CropNeedsLightAndFarmland(int protocol)
    {
        await using var open = new Scene(protocol, "wheat_seeds");
        open.Set(open.Target, "farmland");
        Assert.True(await open.PlaceAsync(open.Target, Direction.Up));

        await using var dark = new Scene(protocol, "wheat_seeds");
        dark.Set(dark.Target, "farmland");
        dark.Set(new BlockPos(1, 80, 1), "stone");
        Assert.False(await dark.PlaceAsync(dark.Target, Direction.Up));
    }

    /// <summary>Every block item that reaches the unknown result in an ordinary placement on stone. A new release must add its items to the rules or to this list.</summary>
    [Theory]
    [InlineData(776)]
    [InlineData(777)]
    [InlineData(778)]
    [InlineData(779)]
    public async Task OnlyListedBlockItemsKeepAnUnknownResultOnStone(int protocol)
    {
        // Operator blocks need the player's permission level. The other items depend on fluid, on light or on tags that the scene does not have.
        List<string> listed = ["big_dripleaf", "chain_command_block", "command_block", "creaking_heart", "frogspawn", "jigsaw", "lily_pad", "powder_snow_bucket", "repeating_command_block", "small_dripleaf", "structure_block", "test_block", "test_instance_block"];
        if (protocol < 778)
            listed.AddRange(["brown_mushroom", "red_mushroom"]);
        List<string> unknown = [];
        IBlockInteractionSource data = JavaGameData.BlockInteractionData(protocol);
        foreach (RegistryEntry<ItemDefinition> entry in JavaGameData.Registries(protocol).Items)
        {
            if (!data.TryGetItem(entry.Id, out ItemUseOnInfo use) || use.PlacedBlock is null)
                continue;
            await using var scene = new Scene(protocol, entry.Id.Path);
            if ((await scene.PredictAsync(scene.Target, Direction.Up)).Result == BlockUseResult.Unknown)
                unknown.Add(entry.Id.Path);
        }
        Assert.Equal(listed.Order(StringComparer.Ordinal), unknown.Order(StringComparer.Ordinal));
    }

    private sealed class Scene : IAsyncDisposable
    {
        private readonly ClientState _state;
        private readonly ChannelSessionScheduler _scheduler = new();
        private readonly CancellationTokenSource _lifetime = new(TimeSpan.FromSeconds(10));
        private readonly InteractionActions _actions;

        public Scene(int protocol, string item)
        {
            Assert.True(JavaVersions.TryGetByProtocol(protocol, out var version));
            var applier = new Support.ApplierHarness(version, new ClientFeatures().Normalized());
            _state = applier.State;
            RegistryAccess registries = JavaGameData.Registries(protocol);
            var world = new Umpk.Game.World.World(WorldFactory.CreateDimension(new CommonWorldSetup("minecraft:overworld", 0), null, protocol), new RegistryBlockDataSource(registries.Blocks, isLegacy: protocol < 393), WorldFactory.EmptyBiomes());
            _state.Registries = registries;
            _state.InstallWorld(world);
            Set(Target, "stone");
            _state.EntityMembership.LoadColumn(ChunkPos.Containing(Target));
            Assert.True(registries.Items.TryGet(Identifier.Minecraft(item), out RegistryEntry<ItemDefinition> held), item);
            _state.Inventory.SetSlot(0, 36, new ItemStack(held, 1));
            var services = new ClientSessionServices { Version = version!, Options = new(), Policies = new(), State = _state, Wire = new(version!), Logger = NullLogger.Instance, Scheduler = _scheduler, ReadPhysicsState = () => new PhysicsState { BoundingBox = Aabb.OfSize(Player.X, Player.Y, Player.Z, .6, 1.8) }, CurrentSessionCancellation = () => _lifetime.Token };
            _actions = new InteractionActions(new DiscardingSink(), services, new SequenceTracker());
        }

        public BlockPos Target { get; init; } = new(1, 64, 1);
        public Vec3d Player { get; init; } = new(.5, 64, -1.5);

        public void Set(BlockPos position, string block)
        {
            Assert.True(_state.Registries!.Blocks.TryGetValue(Identifier.Minecraft(block), out BlockDefinition? definition), block);
            _state.World.SetBlockStateId(position, definition.DefaultStateId);
        }

        public void Set(BlockPos position, string block, Func<BlockState, bool> matches)
        {
            Assert.True(_state.Registries!.Blocks.TryGetValue(Identifier.Minecraft(block), out BlockDefinition? definition), block);
            for (int state = definition.MinStateId; state <= definition.MaxStateId; state++)
            {
                _state.World.SetBlockStateId(position, state);
                if (matches(_state.World.GetBlock(position)))
                    return;
            }
            Assert.Fail("No state of " + block + " matches.");
        }

        public async Task<bool> PlaceAsync(BlockPos clicked, Direction face) => (await PredictAsync(clicked, face)).Swing != BlockUseSwing.None;

        public Task<BlockUsePrediction> PredictAsync(BlockPos clicked, Direction face)
            => _scheduler.InvokeAsync(() => _actions.PredictBlockUse(clicked, face, new Vec3d(.5 + face.StepX() * .5, .5 + face.StepY() * .5, .5 + face.StepZ() * .5), Hand.Main), _lifetime.Token);

        public async ValueTask DisposeAsync()
        {
            await _scheduler.DisposeAsync();
            _lifetime.Dispose();
        }
    }

    private sealed class DiscardingSink : IPacketSink
    {
        public ValueTask SendAsync(object packet, CancellationToken ct) => ValueTask.CompletedTask;
        public ValueTask SendFrameAsync(int wireId, ReadOnlyMemory<byte> payload, CancellationToken ct) => ValueTask.CompletedTask;
    }
}
