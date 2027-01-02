using Umpk.Geometry;
using Umpk.Pathfinding.Core;
using Umpk.Pathfinding.Execution;
using Umpk.Pathfinding.Goals;
using Umpk.Pathfinding.Tests.Fixtures;
using Umpk.Physics;
using Xunit;

namespace Umpk.Pathfinding.Tests;

/// <summary>A player whose jump or step is lower than vanilla's, or whose gravity is stronger, gets no route that needs the full arc, and a player that an item slows still walks a route to its end.</summary>
public sealed class LoweredMovementTests
{
    private const int FloorY = 64;
    private static readonly PhysicsProfile Profile = PhysicsProfile.ForProtocol(779);
    private static readonly BlockPos Start = new(0, FloorY + 1, 0);

    /// <summary>A wall across a corridor with a floor on top of it, so that the only way leads over the block.</summary>
    private static FixtureWorld Ledge(int state)
    {
        var world = new FixtureWorld();
        world.Floor(-3, 10, -1, 1, FloorY);
        for (int x = 4; x <= 10; x++)
            for (int z = -1; z <= 1; z++)
                world.Set(x, FloorY + 1, z, state);
        return world;
    }

    private static (PathResult Result, PlanningWorldView View) Plan(FixtureWorld world, BlockPos goal, double jump, double step)
    {
        PlanningWorldView view = world.Capture(Start, goal, margin: 8);
        PathfinderCapabilities capabilities = PathfinderCapabilities.None with { JumpHeight = jump, StepHeight = step };
        return (PathPlanner.FindPath(view, PathfinderOptions.Default, Start, new GoalBlock(goal), capabilities: capabilities), view);
    }

    [Theory]
    [InlineData(PathfinderCapabilities.VanillaJumpHeight, PathStatus.Success)]
    [InlineData(1.05, PathStatus.Success)]
    [InlineData(0.95, PathStatus.Failed)]
    [InlineData(0.0, PathStatus.Failed)]
    public void ABlock_IsClimbedOnlyByAJumpThatReachesIt(double jump, PathStatus expected)
        => Assert.Equal(expected, Plan(Ledge(FixtureWorld.Stone), new BlockPos(7, FloorY + 2, 0), jump, 0.6).Result.Status);

    /// <summary>A gap of two blocks is measured for the full arc.</summary>
    [Theory]
    [InlineData(PathfinderCapabilities.VanillaJumpHeight, PathStatus.Success)]
    [InlineData(1.05, PathStatus.Failed)]
    public void AGap_IsJumpedOnlyWithTheFullArc(double jump, PathStatus expected)
    {
        var world = new FixtureWorld();
        world.Floor(-3, 3, -1, 1, FloorY);
        world.Floor(6, 10, -1, 1, FloorY);
        Assert.Equal(expected, Plan(world, new BlockPos(8, FloorY + 1, 0), jump, 0.6).Result.Status);
    }

    /// <summary>A slab is half a block high: a lower step turns it into a jump, and without a jump it is a wall.</summary>
    [Theory]
    [InlineData(PathfinderCapabilities.VanillaJumpHeight, 0.6, PathStatus.Success, false)]
    [InlineData(PathfinderCapabilities.VanillaJumpHeight, 0.25, PathStatus.Success, true)]
    [InlineData(0.0, 0.6, PathStatus.Success, false)]
    [InlineData(0.0, 0.25, PathStatus.Failed, false)]
    public void ASlab_NeedsTheStepOrAJump(double jump, double step, PathStatus expected, bool jumps)
    {
        (PathResult result, PlanningWorldView view) = Plan(Ledge(FixtureWorld.BottomSlab), new BlockPos(7, FloorY + 2, 0), jump, step);
        Assert.Equal(expected, result.Status);
        if (expected == PathStatus.Success)
            Assert.Equal(jumps, PathSegmentBuilder.FromPath(result.Path, view, PathfinderOptions.Default).Any(segment => segment.MoveType == MoveType.Ascend));
    }

    /// <summary>The jump that replaces the step works on the engine, whose body has the same low step.</summary>
    [Fact]
    public void TheJumpOntoASlab_IsCarriedOutWithALowStep()
    {
        (PathResult result, PlanningWorldView view) = Plan(Ledge(FixtureWorld.BottomSlab), new BlockPos(7, FloorY + 2, 0), PathfinderCapabilities.VanillaJumpHeight, 0.25);
        var conditions = PhysicsConditions.Default with { StepHeight = 0.25F };

        var driver = new ExecutionDriver(new PathExecutionContext(view, Profile, conditions), PathSegmentBuilder.FromPath(result.Path, view, PathfinderOptions.Default), new Vec3d(0.5, FloorY + 1, 0.5));

        Assert.Equal(PathExecutorState.Complete, driver.Run());
    }

    /// <summary>A fifth of the walking speed on soul sand takes longer for a diagonal than the limit of a segment allows. The limits stretch with the factor that the driver reports.</summary>
    [Theory]
    [InlineData(1F, 1F, PathExecutorState.Complete)]
    [InlineData(0.2F, 1F, PathExecutorState.Failed)]
    [InlineData(0.2F, 0.2F, PathExecutorState.Complete)]
    public void ASlowedBody_IsNotTakenForAStuckOne(float factor, float reported, PathExecutorState expected)
    {
        var world = new FixtureWorld();
        for (int x = -3; x <= 9; x++)
            for (int z = -3; z <= 9; z++)
                world.Set(x, FloorY, z, FixtureWorld.SoulSand);
        (PathResult result, PlanningWorldView view) = Plan(world, new BlockPos(6, FloorY + 1, 6), PathfinderCapabilities.VanillaJumpHeight, 0.6);
        Assert.Equal(expected, Walk(view, result, factor, reported, blocked: false).State);
    }

    /// <summary>A body that cannot move at all still gives up, also while an item slows it.</summary>
    [Theory]
    [InlineData(0.2F)]
    [InlineData(0F)]
    public void ABlockedSlowedBody_StillFails(float factor)
    {
        (PathResult result, PlanningWorldView view) = Plan(Ledge(FixtureWorld.Stone), new BlockPos(7, FloorY + 2, 0), PathfinderCapabilities.VanillaJumpHeight, 0.6);
        (PathExecutorState state, int ticks) = Walk(view, result, factor, factor, blocked: true);
        Assert.Equal(PathExecutorState.Failed, state);
        Assert.InRange(ticks, 1, 400);
    }

    /// <summary>A floor that ends at the start and goes on two blocks away and <paramref name="drop"/> blocks lower.</summary>
    private static FixtureWorld LowerFloor(int drop)
    {
        var world = new FixtureWorld();
        world.Floor(-5, 0, -1, 1, FloorY);
        world.Floor(2, 8, -1, 1, FloorY - drop);
        return world;
    }

    /// <summary>Strong gravity pulls a sprinting body down before it crosses the gap. The limits are those of a body that starts to sprint at the ledge.</summary>
    [Theory]
    [InlineData(1, 0.08, true)]
    [InlineData(1, 0.34, true)]
    [InlineData(1, 0.35, false)]
    [InlineData(2, 0.49, true)]
    [InlineData(2, 0.5, false)]
    [InlineData(3, 0.6, true)]
    [InlineData(3, 0.61, false)]
    public void ATwoBlockDescent_IsPlannedOnlyWhereTheBodyCrossesTheGap(int drop, double gravity, bool crosses)
    {
        var goal = new BlockPos(5, FloorY + 1 - drop, 0);
        PlanningWorldView view = LowerFloor(drop).Capture(Start, goal, margin: 8);
        // Gravity this strong also lowers the jump to less than a block, so no jump replaces the descent.
        PathResult Plan(double planned) => PathPlanner.FindPath(
            view, PathfinderOptions.Default, Start, new GoalBlock(goal), capabilities: PathfinderCapabilities.None with { Gravity = planned, JumpHeight = 0.5 });
        PathResult route = Plan(0.08);
        var context = new PathExecutionContext(view, Profile, PhysicsConditions.Default with { Gravity = gravity });
        var driver = new ExecutionDriver(context, PathSegmentBuilder.FromPath(route.Path, view, PathfinderOptions.Default), new Vec3d(0.5, FloorY + 1, 0.5));

        Assert.Equal(crosses ? PathExecutorState.Complete : PathExecutorState.Failed, driver.Run());
        Assert.Equal(crosses ? PathStatus.Success : PathStatus.Failed, Plan(gravity).Status);
    }

    /// <summary>A body that uses an item steers its fall with a fifth of its strength. The landing prediction knows that, and the body comes down in the middle of the block.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void AnItemInUse_IsPartOfTheLandingPrediction(int drop)
    {
        var world = new FixtureWorld();
        world.Floor(-5, 0, -1, 1, FloorY);
        world.Floor(1, 1, 0, 0, FloorY - drop);
        (PathResult result, PlanningWorldView view) = Plan(world, new BlockPos(1, FloorY + 1 - drop, 0), PathfinderCapabilities.VanillaJumpHeight, 0.6);
        IReadOnlyList<PathSegment> segments = PathSegmentBuilder.FromPath(result.Path, view, PathfinderOptions.Default);
        var executor = new PathExecutor(new PathExecutionContext(view, Profile, PhysicsConditions.Default), segments);
        var engine = new PlayerPhysics(view, Profile);
        engine.SetConditions(PhysicsConditions.Default with { ItemUseSpeedFactor = 0.2F });
        engine.Reset(segments[0].Start, 0F, 0F);
        engine.Step(MovementInput.None);

        for (int tick = 0; tick < 400 && !(engine.State.OnGround && engine.State.Position.Y < FloorY + 1); tick++)
        {
            TemplateOutput output = executor.Tick(engine.State, 0.2F).Output;
            engine.SetRotation(output.TargetYaw, output.TargetPitch);
            engine.Step(output.Input);
        }

        Assert.Equal(FloorY + 1 - drop, engine.State.Position.Y);
        Assert.InRange(engine.State.Position.X, 1.49, 1.51);
    }

    private static (PathExecutorState State, int Ticks) Walk(PlanningWorldView view, PathResult result, float factor, float reported, bool blocked)
    {
        var context = new PathExecutionContext(view, Profile, PhysicsConditions.Default);
        IReadOnlyList<PathSegment> segments = PathSegmentBuilder.FromPath(result.Path, view, PathfinderOptions.Default);
        var executor = new PathExecutor(context, segments);
        var engine = new PlayerPhysics(view, Profile);
        engine.SetConditions(PhysicsConditions.Default with { ItemUseSpeedFactor = factor < 1F ? factor : null });
        engine.Reset(segments[0].Start, 0F, 0F);
        engine.Step(MovementInput.None);
        for (int tick = 1; tick <= 2000; tick++)
        {
            PathExecutorTick step = executor.Tick(engine.State, reported);
            if (step.State != PathExecutorState.InProgress)
                return (step.State, tick);

            engine.SetRotation(step.Output.TargetYaw, step.Output.TargetPitch);
            // An item in use also keeps a sprint from starting.
            engine.Step(blocked ? MovementInput.None : step.Output.Input with { Sprint = step.Output.Input.Sprint && factor == 1F });
        }

        return (PathExecutorState.InProgress, 2000);
    }
}
