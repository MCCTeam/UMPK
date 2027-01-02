using Umpk.Game.World;
using Umpk.Geometry;
using Umpk.Pathfinding.Core;
using Umpk.Pathfinding.Goals;
using Umpk.Pathfinding.Tests.Fixtures;
using Umpk.Physics;
using Xunit;

namespace Umpk.Pathfinding.Tests;

/// <summary>The world border holds a player inside, so no planned step leaves it.</summary>
public sealed class WorldBorderPlanningTests
{
    private const int FloorY = 64;

    /// <summary>A wall with its only opening beyond the edge: the way round exists in the blocks and not for a player.</summary>
    private static FixtureWorld PlainWithAnOpeningAt(int openingZ, double borderSize)
    {
        var world = new FixtureWorld();
        world.Floor(-20, 20, -20, 20, FloorY);
        world.Fill(3, FloorY + 1, -20, 3, FloorY + 4, 20, FixtureWorld.Stone);
        world.Fill(3, FloorY + 1, openingZ, 3, FloorY + 3, openingZ, FixtureWorld.Air);
        world.SetBorder(WorldBorderState.Default.WithSize(borderSize));
        return world;
    }

    private static PathResult Plan(FixtureWorld world, BlockPos start, BlockPos goal) =>
        PathPlanner.FindPath(world.Capture(start, goal, margin: 16), PathfinderOptions.Default, start, new GoalBlock(goal));

    [Theory]
    [InlineData(9, true)]
    [InlineData(-10, true)]
    [InlineData(10, false)]
    [InlineData(-11, false)]
    public void ARouteStaysInsideTheEdge(int openingZ, bool reachable)
    {
        PathResult result = Plan(PlainWithAnOpeningAt(openingZ, 20), new BlockPos(0, FloorY + 1, 0), new BlockPos(6, FloorY + 1, 0));

        Assert.Equal(reachable, result.Status == PathStatus.Success);
        Assert.All(result.Path, node => Assert.InRange(node.Z, -10, 9));
    }

    /// <summary>The edge lies at the next whole block: a border at 9.5 leaves the column at 9 open.</summary>
    [Theory]
    [InlineData(9, true)]
    [InlineData(10, false)]
    public void AFractionalEdgeLeavesItsBlockOpen(int openingZ, bool reachable)
    {
        PathResult result = Plan(PlainWithAnOpeningAt(openingZ, 19), new BlockPos(0, FloorY + 1, 0), new BlockPos(6, FloorY + 1, 0));

        Assert.Equal(reachable, result.Status == PathStatus.Success);
    }

    [Fact]
    public void AGoalBeyondTheEdgeIsRefusedAtOnce()
    {
        PathResult result = Plan(PlainWithAnOpeningAt(0, 20), new BlockPos(0, FloorY + 1, 0), new BlockPos(0, FloorY + 1, 14));

        Assert.NotEqual(PathStatus.Success, result.Status);
        Assert.Equal(0, result.Diagnostics.NodesExplored);
    }

    /// <summary>A player that the border left outside walks back in, and may use the ground outside on the way.</summary>
    [Fact]
    public void AStartBeyondTheEdgeLeadsBackIn()
    {
        PathResult result = Plan(PlainWithAnOpeningAt(0, 20), new BlockPos(0, FloorY + 1, 14), new BlockPos(0, FloorY + 1, 0));

        Assert.Equal(PathStatus.Success, result.Status);
    }

    /// <summary>A plan keeps the edges of its capture: the search runs off the session loop, where a moving border would change under it.</summary>
    [Fact]
    public void ACaptureKeepsTheEdgesOfItsMoment()
    {
        FixtureWorld world = PlainWithAnOpeningAt(0, 20);
        IPhysicsWorldView view = world.Capture(new BlockPos(0, FloorY + 1, 0), new BlockPos(6, FloorY + 1, 0)).WithCollisionQueryEra(BlockCollisionQueryEra.BoundingBoxes);
        world.SetBorder(WorldBorderState.Default.WithSize(4));

        Assert.NotNull(view.Border);
        Assert.Equal(10, view.Border.MaxX);
        Assert.False(view.Border.IsLerping);
    }
}
