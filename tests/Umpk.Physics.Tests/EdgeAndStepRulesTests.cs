using Umpk.Geometry;
using Umpk.Physics.Tests.Fixtures;
using Umpk.Physics.Tests.Fixtures.Movement;
using Xunit;

namespace Umpk.Physics.Tests;

/// <summary>The edge guard of a sneaking body, the step onto a low block, lava and the sine table on both sides of the releases that changed them. The expected numbers are vanilla's formulas.</summary>
/// <remarks>The 26.x rules are also covered tick by tick in <see cref="VanillaMovementTests"/>.</remarks>
public sealed class EdgeAndStepRulesTests
{
    private const string Stone = "minecraft:stone";
    private const string Snow = "minecraft:snow[layers=3]";
    private const string ThinWall = "minecraft:test_wall";

    private static readonly RecordedWorld.Table Blocks = RecordedWorld.ReadTable(
    [
        $"block\t{Stone}\t0.6\t1\t1\tblocks\t0 0 0 1 1 1",
        $"block\t{Snow}\t0.6\t1\t1\tblocks\t0 0 0 1 0.25 1",
        $"block\t{ThinWall}\t0.6\t1\t1\tblocks\t0 0 0.6125 1 1 1",
    ]);

    /// <summary>The distance that the keys move a sneaking body in its first tick on stone.</summary>
    private const double SneakTick = 0.98 * 0.3 * 0.1;

    /// <summary>Through 1.10.2 the guard looks one block down, so a sneak walks down three quarters of a block. Later it looks as far as a step goes up.</summary>
    [Theory]
    [InlineData(47, true)]
    [InlineData(110, true)]
    [InlineData(210, true)]
    [InlineData(315, false)]
    [InlineData(404, false)]
    [InlineData(779, false)]
    public void ASneakWalksDownADropOfThreeQuarters(int protocol, bool walksDown)
    {
        RecordedWorld world = Platform();
        world.Fill(new BlockPos(-2, 63, 3), new BlockPos(2, 63, 6), Snow);
        PlayerPhysics engine = At(world, protocol, 64, 2.5);
        for (int i = 0; i < 60; i++)
            engine.Step(new MovementInput { Forward = true, Sneak = true });

        Assert.Equal(walksDown ? 63.25 : 64.0, engine.State.Position.Y, 6);
        Assert.Equal(walksDown, engine.State.Position.Z > 3.3);
    }

    /// <summary>Through 1.18.2 the guard also holds the tick that jumps.</summary>
    [Theory]
    [InlineData(47, true)]
    [InlineData(498, true)]
    [InlineData(754, true)]
    [InlineData(758, true)]
    [InlineData(759, false)]
    [InlineData(779, false)]
    public void ASneakingJumpOffAnEdge(int protocol, bool held)
    {
        PlayerPhysics engine = At(Platform(), protocol, 64, 3.29);
        Settle(engine);
        engine.Step(new MovementInput { Forward = true, Sneak = true, Jump = true });

        Assert.Equal(64.42, engine.State.Position.Y, 6);
        Assert.Equal(held ? 3.29 : 3.29 + SneakTick, engine.State.Position.Z, 6);
    }

    /// <summary>From 1.16.2 the guard holds a body in the air too while the ground is less than a step below the height that it fell from.</summary>
    [Theory]
    [InlineData(47, 64.3, false)]
    [InlineData(736, 64.3, false)]
    [InlineData(751, 64.3, true)]
    [InlineData(765, 64.3, true)]
    [InlineData(766, 64.3, true)]
    [InlineData(779, 64.3, true)]
    [InlineData(779, 64.7, false)]
    public void ASneakJustAboveAnEdge(int protocol, double y, bool held)
    {
        PlayerPhysics engine = At(Platform(), protocol, y, 3.297);
        engine.Step(new MovementInput { Forward = true, Sneak = true });

        Assert.Equal(held ? 3.297 : 3.297 + 0.98 * 0.3 * 0.02, engine.State.Position.Z, 6);
    }

    /// <summary>Through 1.20.4 the guard tests the whole body a step lower, so a wall behind the gap counts as ground. Later it tests only the space below the feet.</summary>
    [Theory]
    [InlineData(47, true)]
    [InlineData(765, true)]
    [InlineData(766, false)]
    [InlineData(779, false)]
    public void AWallBehindTheGap(int protocol, bool countsAsGround)
    {
        RecordedWorld world = Platform();
        world.Fill(new BlockPos(0, 64, 3), new BlockPos(0, 64, 3), ThinWall);
        PlayerPhysics engine = At(world, protocol, 64, 3.29);
        Settle(engine);
        engine.Step(new MovementInput { Forward = true, Sneak = true });

        Assert.Equal(countsAsGround ? 3.3125 : 3.29, engine.State.Position.Z, 6);
    }

    /// <summary>A jump right before a tunnel two blocks high. Through 1.20.6 the step search lifts the body as far as the tunnel allows, 0.2, and from 1.14 it keeps the jump on top of that. From 1.21 it tries the floor height itself.</summary>
    [Theory]
    [InlineData(47, 64.0)]
    [InlineData(404, 64.0)]
    [InlineData(477, 64.2)]
    [InlineData(766, 64.2)]
    [InlineData(767, 64.0)]
    [InlineData(779, 64.0)]
    public void AJumpIntoALowTunnel(int protocol, double y)
    {
        RecordedWorld world = Floor();
        world.Fill(new BlockPos(-2, 66, 4), new BlockPos(2, 66, 8), Stone);
        PlayerPhysics engine = At(world, protocol, 64, 3.69);
        Settle(engine);
        engine.Step(new MovementInput { Forward = true, Jump = true });

        Assert.Equal(y, engine.State.Position.Y, 6);
        Assert.Equal(3.69 + 0.098, engine.State.Position.Z, 6);
        Assert.Equal(-0.08 * 0.98, engine.State.Velocity.Y, 6);
    }

    /// <summary>A step onto a block of a quarter gives the same place in every release.</summary>
    [Theory]
    [InlineData(47)]
    [InlineData(404)]
    [InlineData(477)]
    [InlineData(766)]
    [InlineData(767)]
    public void AStepUp(int protocol)
    {
        RecordedWorld world = Floor();
        world.Fill(new BlockPos(-2, 64, 4), new BlockPos(2, 64, 8), Snow);
        PlayerPhysics engine = At(world, protocol, 64, 3.69);
        Settle(engine);
        engine.Step(new MovementInput { Forward = true });

        Assert.Equal(64.25, engine.State.Position.Y, 6);
        Assert.Equal(3.69 + 0.098, engine.State.Position.Z, 6);
        Assert.True(engine.State.OnGround);
    }

    /// <summary>Before 1.16 lava halves every axis and pulls by 0.02. From 1.16 knee-deep lava keeps 0.8 of the vertical speed and also pulls by a sixteenth of the gravity.</summary>
    [Theory]
    [InlineData(498, 0.1 * 0.5 - 0.02)]
    [InlineData(578, 0.1 * 0.5 - 0.02)]
    [InlineData(735, 0.1 * 0.8 - 0.005 - 0.02)]
    [InlineData(779, 0.1 * 0.8 - 0.005 - 0.02)]
    public void KneeDeepLava(int protocol, double speed)
    {
        FixtureWorld world = new FixtureWorld().Floor(-3, 3, -3, 3, 63, BlockKind.Stone).Fill(-3, 64, -3, 3, 64, 3, BlockKind.FlowingLava);
        var engine = new PlayerPhysics(world, PhysicsProfile.ForProtocol(protocol));
        engine.Reset(new Vec3d(0.5, 64.05, 0.5), 0F, 0F);
        engine.SetVelocity(new Vec3d(0.0, 0.1, 0.0));
        engine.Step(MovementInput.None);

        Assert.Equal(64.15, engine.State.Position.Y, 6);
        Assert.Equal(speed, engine.State.Velocity.Y, 6);
    }

    /// <summary>Vanilla reads sines from a table of 65536 angles. The index is a float through 1.21.10 and a double from 1.21.11, both cut, and from 26.4 it is rounded.</summary>
    [Theory]
    [InlineData(47, 112.5F, -2.414309472)]
    [InlineData(773, 112.5F, -2.414309472)]
    [InlineData(774, 112.5F, -2.414868396)]
    [InlineData(777, 112.5F, -2.414868396)]
    [InlineData(778, 112.5F, -2.414213528)]
    [InlineData(773, 701.9F, -0.326945772)]
    [InlineData(777, 701.9F, -0.326956024)]
    [InlineData(779, 701.9F, -0.326849924)]
    public void TheHeadingComesFromTheSineTable(int protocol, float yaw, double tangent)
    {
        PlayerPhysics engine = At(Floor(), protocol, 64, 0.5);
        engine.SetRotation(yaw, 0F);
        Settle(engine);
        engine.Step(new MovementInput { Forward = true });
        Vec3d moved = engine.State.Position.Subtract(new Vec3d(0.5, 64, 0.5));

        Assert.Equal(tangent, -moved.X / moved.Z, 7);
    }

    /// <summary>The first tick pulls a resting body down, and the second one puts it on the ground.</summary>
    private static void Settle(PlayerPhysics engine)
    {
        engine.Step(MovementInput.None);
        engine.Step(MovementInput.None);
        Assert.True(engine.State.OnGround);
    }

    private static RecordedWorld Platform()
    {
        RecordedWorld world = RecordedWorld.Create(Blocks);
        world.Fill(new BlockPos(-2, 63, -2), new BlockPos(2, 63, 2), Stone);
        return world;
    }

    private static RecordedWorld Floor()
    {
        RecordedWorld world = RecordedWorld.Create(Blocks);
        world.Fill(new BlockPos(-2, 63, -2), new BlockPos(2, 63, 8), Stone);
        return world;
    }

    private static PlayerPhysics At(RecordedWorld world, int protocol, double y, double z)
    {
        var engine = new PlayerPhysics(world, PhysicsProfile.ForProtocol(protocol));
        engine.Reset(new Vec3d(0.5, y, z), 0F, 0F);
        return engine;
    }
}
