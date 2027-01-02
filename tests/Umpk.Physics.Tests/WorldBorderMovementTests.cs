using Umpk.Game.Entities;
using Umpk.Game.World;
using Umpk.Geometry;
using Umpk.Physics.Tests.Fixtures;
using Xunit;

namespace Umpk.Physics.Tests;

/// <summary>The world border as a wall for the player. Every release stops a body inside it at the whole-block edge; they differ for a body that already stands in the edge or beyond it.</summary>
public sealed class WorldBorderMovementTests
{
    private const float East = -90F;
    private const float West = 90F;
    private const float South = 0F;

    public static TheoryData<int> Protocols => [47, 107, 340, 393, 404, 477, 498, 578, 754, 756, 757, 766, 767, 770, 773, 779];

    [Theory]
    [MemberData(nameof(Protocols))]
    public void ABodyInsideStopsAtTheEdge(int protocol)
    {
        StepResult result = Walk(protocol, new Vec3d(8, 64, .5), East, 40);

        Assert.Equal(9.7, result.State.Position.X, 1e-5);
        Assert.True(result.State.HorizontalCollision);
    }

    /// <summary>The shape is cut out between <c>floor(min)</c> and <c>ceil(max)</c>, so a border at 9.5 still stops the body at 10.</summary>
    [Theory]
    [MemberData(nameof(Protocols))]
    public void AFractionalEdgeReachesToTheWholeBlock(int protocol)
    {
        WorldBorderState border = WorldBorderState.Default.WithSize(19);

        Assert.Equal(9.7, Walk(protocol, new Vec3d(8, 64, .5), East, 40, border).State.Position.X, 1e-5);
        Assert.Equal(-9.7, Walk(protocol, new Vec3d(-8, 64, .5), West, 40, border).State.Position.X, 1e-5);
    }

    /// <summary>Through 1.13.2 each cell outside is a stone block, so a body in the first one walks to the second. From 1.14 a body that touches the outside has no wall ahead of it.</summary>
    [Theory]
    [InlineData(47, 10.7)]
    [InlineData(340, 10.7)]
    [InlineData(404, 10.7)]
    [InlineData(477, null)]
    [InlineData(756, null)]
    [InlineData(757, null)]
    [InlineData(767, null)]
    [InlineData(779, null)]
    public void ABodyInTheEdgeWalksOn(int protocol, double? stop)
    {
        double x = Walk(protocol, new Vec3d(9.9, 64, .5), East, 40).State.Position.X;

        if (stop is { } expected)
            Assert.Equal(expected, x, 1e-5);
        else
            Assert.True(x > 13, $"stopped at {x}");
    }

    [Theory]
    [MemberData(nameof(Protocols))]
    public void ABodyOutsideWalksBackIn(int protocol)
    {
        double x = Walk(protocol, new Vec3d(13, 64, .5), West, 40).State.Position.X;

        Assert.True(x < 8, $"stopped at {x}");
    }

    /// <summary>The border shape is a grid of three by three cells without the centre. From 1.18 a body up to one block outside still has that shape around it and stops at the corner cell.</summary>
    [Theory]
    [InlineData(498, null)]
    [InlineData(756, null)]
    [InlineData(757, 9.7)]
    [InlineData(767, 9.7)]
    [InlineData(779, 9.7)]
    public void ABodyJustOutsideStopsAtTheCornerCell(int protocol, double? stop)
    {
        double z = Walk(protocol, new Vec3d(10.5, 64, 8), South, 40).State.Position.Z;

        if (stop is { } expected)
            Assert.Equal(expected, z, 1e-5);
        else
            Assert.True(z > 11, $"stopped at {z}");
    }

    /// <summary>Through 1.13.2 a body counts as outside from one block beyond the edge until it is one block inside again.</summary>
    [Theory]
    [InlineData(47)]
    [InlineData(404)]
    public void TheOldOutsideStateEndsOneBlockInside(int protocol)
    {
        PlayerPhysics engine = Engine(protocol, new Vec3d(11.5, 64, .5), West, WorldBorderState.Default.WithSize(20));
        while (engine.State.Position.X > 9.5)
            engine.Step(Forward);

        engine.SetRotation(East, 0);
        for (int i = 0; i < 40; i++)
            engine.Step(Forward);

        Assert.True(engine.State.Position.X > 12, $"stopped at {engine.State.Position.X}");

        engine.Reset(new Vec3d(11.5, 64, .5), West, 0);
        while (engine.State.Position.X > 8.5)
            engine.Step(Forward);

        engine.SetRotation(East, 0);
        for (int i = 0; i < 40; i++)
            engine.Step(Forward);

        Assert.Equal(9.7, engine.State.Position.X, 1e-5);
    }

    [Theory]
    [MemberData(nameof(Protocols))]
    public void AMovingEdgeIsReadAgainEachTick(int protocol)
    {
        WorldBorderState border = new(0, 0, 20, 20, 0, 5, 15, 29_999_984, WorldBorderInterpolationClock.WorldTicks, TimeProvider.System);
        FixtureWorld world = World(border);
        var engine = new PlayerPhysics(world, PhysicsProfile.ForProtocol(protocol));
        engine.Reset(new Vec3d(9, 64, .5), East, 0);
        for (int i = 0; i < 20; i++)
            engine.Step(Forward);

        Assert.Equal(9.7, engine.State.Position.X, 1e-5);

        world.Border = border.WithLerp(20, 24, 40);
        for (int i = 0; i < 60; i++)
        {
            engine.Step(Forward);
            world.Border = world.Border.AdvanceTick();
        }

        Assert.Equal(11.7, engine.State.Position.X, 1e-5);
    }

    /// <summary>The border stops a falling body nowhere: its shape has no top and no bottom.</summary>
    [Theory]
    [InlineData(498)]
    [InlineData(757)]
    [InlineData(779)]
    public void TheEdgeIsNoFloor(int protocol)
    {
        var engine = new PlayerPhysics(new FixtureWorld { Border = WorldBorderState.Default.WithSize(20) }, PhysicsProfile.ForProtocol(protocol));
        engine.Reset(new Vec3d(9.7, 64, .5), East, 0);
        for (int i = 0; i < 30; i++)
            engine.Step(Forward);

        Assert.True(engine.State.Position.Y < 50);
        Assert.False(engine.State.OnGround);
    }

    /// <summary>1.14 through 1.17.1 compare the body itself with the border: only one that stands exactly at the edge cannot change its pose. 1.16.5 <c>CollisionSpliterator.worldBorderCheck</c> reads the source box and not the proposed one.</summary>
    [Theory]
    [InlineData(498, 8.0, EntityPose.Crouching)]
    [InlineData(498, 9.7, EntityPose.Standing)]
    [InlineData(498, 9.9, EntityPose.Crouching)]
    [InlineData(498, 12.0, EntityPose.Crouching)]
    [InlineData(756, 9.7, EntityPose.Standing)]
    [InlineData(756, 9.9, EntityPose.Crouching)]
    [InlineData(757, 9.7, EntityPose.Crouching)]
    [InlineData(757, 9.9, EntityPose.Standing)]
    [InlineData(779, 9.9, EntityPose.Standing)]
    public void PoseClearanceFollowsTheEra(int protocol, double x, EntityPose expected)
    {
        PlayerPhysics engine = Engine(protocol, new Vec3d(x, 64, .5), East, WorldBorderState.Default.WithSize(20));

        Assert.Equal(expected, engine.Step(new MovementInput { Sneak = true }).State.Pose);
    }

    private static MovementInput Forward => new() { Forward = true };

    private static StepResult Walk(int protocol, Vec3d from, float yaw, int ticks, WorldBorderState? border = null)
    {
        PlayerPhysics engine = Engine(protocol, from, yaw, border ?? WorldBorderState.Default.WithSize(20));
        StepResult result = default;
        for (int i = 0; i < ticks; i++)
            result = engine.Step(Forward);

        return result;
    }

    private static PlayerPhysics Engine(int protocol, Vec3d from, float yaw, WorldBorderState border)
    {
        var engine = new PlayerPhysics(World(border), PhysicsProfile.ForProtocol(protocol));
        engine.Reset(from, yaw, 0);
        return engine;
    }

    private static FixtureWorld World(WorldBorderState border) =>
        new FixtureWorld { Border = border }.Floor(-24, 24, -24, 24, 63, BlockKind.Stone);
}
