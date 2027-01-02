using Umpk.Client.Internal;
using Umpk.Data.Java;
using Umpk.Game.Blocks;
using Umpk.Game.Registries;
using Umpk.Geometry;
using Umpk.Pathfinding.Core;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>Facts that the planner and the movement engine read for every block of the native catalog.</summary>
public sealed class NativeBlockCatalogTests
{
    /// <summary>The reference table, the block flags and the measured collision grids describe one geometry, so a planner that reads flags and a body that reads grids agree on every state.</summary>
    [Theory]
    [InlineData(776)]
    [InlineData(777)]
    [InlineData(778)]
    [InlineData(779)]
    public void Shapes_and_flags_agree_with_the_measured_grids(int protocol)
    {
        IBlockShapeSource shapes = JavaGameData.BlockShapes(protocol);
        var grids = (IBlockCollisionGridSource)shapes;
        List<string> differences = [];
        Registry<BlockDefinition> blocks = JavaGameData.Registries(protocol).Blocks;
        var source = new RegistryBlockDataSource(blocks, isLegacy: false);
        foreach (RegistryEntry<BlockDefinition> entry in blocks)
            for (int stateId = entry.Value.MinStateId; stateId <= entry.Value.MaxStateId; stateId++)
            {
                var state = new BlockState(source, stateId);
                if (grids.GetCollisionGrid(state) is not { } grid)
                    continue;
                ReadOnlySpan<Aabb> boxes = shapes.GetCollisionShapes(state);
                double gridTop = 0, top = 0;
                foreach (Aabb box in grid.Boxes)
                    gridTop = Math.Max(gridTop, box.MaxY);
                foreach (Aabb box in boxes)
                    top = Math.Max(top, box.MaxY);
                if (boxes.IsEmpty != (grid.Boxes.IsEmpty) || top != gridTop || state.BlocksMotion == grid.Boxes.IsEmpty || state.IsSolid != grid.CanonicalFullBlock)
                    differences.Add($"{entry.Id}/{stateId}");
            }
        Assert.Empty(differences);
    }

    /// <summary>The 26.4 icicle shares the landing damage of pointed dripstone, and the sulfur spike of the same block family does not.</summary>
    [Theory]
    [InlineData(777, "sulfur_spike", "up", "tip", 0.0, 1.0)]
    [InlineData(778, "sulfur_spike", "up", "tip", 0.0, 1.0)]
    [InlineData(778, "pointed_dripstone", "up", "tip", 2.5, 2.0)]
    [InlineData(778, "icicle", "up", "tip", 2.5, 2.0)]
    [InlineData(778, "icicle", "down", "tip", 0.0, 1.0)]
    [InlineData(778, "icicle", "up", "base", 0.0, 1.0)]
    [InlineData(779, "icicle", "up", "tip", 2.5, 2.0)]
    public void ImpactFor_FollowsTheSpeleothemsOfTheNativeCatalog(int protocol, string block, string direction, string thickness, double bonus, double multiplier)
    {
        var source = new RegistryBlockDataSource(JavaGameData.Registries(protocol).Blocks, isLegacy: false);
        BlockDefinition definition = JavaGameData.Registries(protocol).Blocks[Identifier.Minecraft(block)].Value;
        int states = 0;
        for (int id = definition.MinStateId; id <= definition.MaxStateId; id++)
        {
            var state = new BlockState(source, id);
            if (!state.TryGetProperty("vertical_direction", out string stateDirection) || stateDirection != direction || !state.TryGetProperty("thickness", out string stateThickness) || stateThickness != thickness)
                continue;
            states++;
            Assert.Equal(new FallDamageModel.LandingImpact(bonus, multiplier), FallDamageModel.ImpactFor(state));
        }
        Assert.NotEqual(0, states);
    }
}
