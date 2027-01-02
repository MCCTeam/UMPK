using Umpk.Geometry;
using Umpk.Physics.Tests.Fixtures.Movement;
using Xunit;

namespace Umpk.Physics.Tests;

/// <summary>Movement rules on both sides of the releases that changed them. The expected numbers are vanilla's formulas, written out per test.</summary>
/// <remarks>The 26.x rules are also covered tick by tick in <see cref="VanillaMovementTests"/>.</remarks>
public sealed class MovementRulesTests
{
    private const string Cube = "0 0 0 1 1 1";
    private const string Stone = "minecraft:stone";
    private const string Water = "minecraft:water[level=0]";
    private const string FallingWater = "minecraft:water[level=8]";
    private const string Lava = "minecraft:lava[level=0]";
    private const string SoulSand = "minecraft:soul_sand";
    private const string Ice = "minecraft:ice";
    private const string PackedIce = "minecraft:packed_ice";
    private const string BrittleIce = "minecraft:brittle_ice";
    private const string Honey = "minecraft:honey_block";
    private const string Leaves = "minecraft:oak_leaves";
    private const string Snow = "minecraft:snow[layers=8]";
    private const string TwoSlabs = "minecraft:test_slabs";
    private const string Bed = "minecraft:white_bed[part=foot]";
    private const string StrawBed = "minecraft:straw_bed[part=foot]";
    private const string Mushroom = "minecraft:shelf_mushroom[age=1]";
    private const string Berries = "minecraft:sweet_berry_bush[age=1]";
    private const string PowderSnow = "minecraft:powder_snow";
    private const string Web = "minecraft:cobweb";

    private static readonly RecordedWorld.Table Blocks = RecordedWorld.ReadTable(
    [
        Solid(Stone), Solid(Ice, friction: "0.98"), Solid(PackedIce, friction: "0.98"), Solid(BrittleIce, friction: "0.98"), Solid(Leaves),
        Solid(SoulSand, "0 0 0 1 0.875 1", speed: "0.4"), Solid(Honey, "0.0625 0 0.0625 0.9375 0.9375 0.9375", speed: "0.4"),
        Solid(Snow, "0 0 0 1 0.875 1"), Solid(TwoSlabs, "0 0 0 1 0.5 1;0 0.5 0 1 1 1"),
        Solid(Bed, "0 0 0 1 0.5625 1"), Solid(StrawBed, "0 0 0 1 0.5625 1"), Solid(Mushroom, "0 0 0 1 0.5 1"),
        Open(Water, "fluid"), Open(FallingWater, "fluid"), Open(Lava, "fluid"), Open(Berries, ""), Open(PowderSnow, ""), Open(Web, ""),
    ]);

    [Theory]
    [InlineData(Ice, 404, false)]
    [InlineData(Ice, 779, false)]
    [InlineData(BrittleIce, 779, false)]
    [InlineData(PackedIce, 404, true)]
    [InlineData(PackedIce, 779, true)]
    [InlineData(Leaves, 340, false)]
    [InlineData(Leaves, 779, false)]
    [InlineData(SoulSand, 498, false)]
    [InlineData(SoulSand, 735, true)]
    [InlineData(Snow, 498, false)]
    [InlineData(Snow, 735, true)]
    [InlineData(Honey, 777, false)]
    [InlineData(Honey, 778, true)]
    [InlineData(TwoSlabs, 404, false)]
    [InlineData(TwoSlabs, 477, true)]
    public void AFallingFluid_IsPulledDownAlongAFullFace(string wall, int protocol, bool pulled)
    {
        RecordedWorld world = RecordedWorld.Create(Blocks);
        world.Fill(new BlockPos(0, 64, 0), new BlockPos(0, 65, 0), FallingWater);
        world.Fill(new BlockPos(1, 64, 0), new BlockPos(1, 64, 0), wall);

        Vec3d flow = PlayerPhysics.GetWaterFlow(world, new BlockPos(0, 64, 0), PhysicsProfile.ForProtocol(protocol));

        Assert.Equal(pulled, flow.Y < -0.9);
    }

    /// <summary>A bed returns two thirds of the speed from 1.12, and from 26.2 three quarters, corrected for the part of the tick after the contact.</summary>
    [Theory]
    [InlineData(Bed, 316, 0.0)]
    [InlineData(Bed, 335, 0.66)]
    [InlineData(Bed, 775, 0.66)]
    [InlineData(Bed, 776, 0.75)]
    [InlineData(StrawBed, 779, 0.0)]
    [InlineData(Mushroom, 777, 0.75)]
    [InlineData(Stone, 779, 0.0)]
    public void ALanding_BouncesByTheBlocksRestitution(string block, int protocol, double restitution)
    {
        PlayerPhysics engine = Over(block, protocol, feet: 66.0);
        double floor = block == Mushroom ? 64.5 : block == Stone ? 65.0 : 64.5625;
        PhysicsState before = engine.State;
        StepResult step = engine.Step(MovementInput.None);
        for (int i = 0; i < 60 && !step.State.VerticalCollision; i++)
        {
            before = engine.State;
            step = engine.Step(MovementInput.None);
        }

        double rebound;
        if (protocol >= 776 && restitution > 0.0)
        {
            double portion = (floor - before.Position.Y) / before.Velocity.Y;
            rebound = ((portion * 0.08) - before.Velocity.Y) * (1.0 + (portion * (0.98F - 1.0))) * restitution;
        }
        else
            rebound = -before.Velocity.Y * (restitution == 0.66 ? 0.66F : restitution);

        Assert.Equal(floor, step.State.Position.Y, 9);
        Assert.Equal((rebound - 0.08) * 0.98F, step.State.Velocity.Y, 7);
    }

    /// <summary>Through 1.21.4 the move that lands does not count its own descent. Later it does.</summary>
    [Theory]
    [InlineData(47, false)]
    [InlineData(769, false)]
    [InlineData(770, true)]
    [InlineData(777, true)]
    [InlineData(778, true)]
    public void TheLandingMove_CountsItsOwnDescentFrom770(int protocol, bool counted)
    {
        PlayerPhysics engine = Over(Stone, protocol, feet: 68.0);
        double beforeLanding = 68.0;
        while (true)
        {
            double y = engine.State.Position.Y;
            StepResult step = engine.Step(MovementInput.None);
            if (!step.Events.Landed)
                continue;

            beforeLanding = y;
            Assert.Equal(counted ? 3.0 : 68.0 - beforeLanding, step.Events.LandingFallDistance, 6);
            Assert.Equal(0.0, step.State.FallDistance);
            return;
        }
    }

    /// <summary>Water clears the fall distance each tick. Through 1.21.4 the move that follows still adds its own descent.</summary>
    [Theory]
    [InlineData(47)]
    [InlineData(404)]
    [InlineData(769)]
    [InlineData(770)]
    [InlineData(777)]
    [InlineData(778)]
    public void Water_ClearsTheFallDistance(int protocol)
    {
        RecordedWorld world = RecordedWorld.Create(Blocks);
        world.Fill(new BlockPos(-2, 60, -2), new BlockPos(2, 65, 2), Water);
        PlayerPhysics engine = At(world, protocol, 70.0);

        double before = 0.0;
        for (int tick = 0; tick < 20; tick++)
        {
            before = engine.State.Position.Y;
            engine.Step(MovementInput.None);
        }

        Assert.True(engine.State.InWater);
        Assert.True(before > engine.State.Position.Y);
        Assert.Equal(protocol < 770 ? before - engine.State.Position.Y : 0.0, engine.State.FallDistance, 9);
    }

    [Theory]
    [InlineData(47)]
    [InlineData(770)]
    [InlineData(777)]
    [InlineData(778)]
    public void Lava_HalvesTheFallDistanceEveryTick(int protocol)
    {
        RecordedWorld world = RecordedWorld.Create(Blocks);
        world.Fill(new BlockPos(-2, 50, -2), new BlockPos(2, 65, 2), Lava);
        PlayerPhysics engine = At(world, protocol, 70.0);

        for (int tick = 0; tick < 60; tick++)
            engine.Step(MovementInput.None);

        // Sinking at 0.04 a tick, the halving settles at no more than twice that.
        Assert.InRange(engine.State.FallDistance, 0.0, 0.0801);
    }

    /// <summary>From 1.15 the block under the feet scales every move, a jump included. Before, only soul sand that the body overlaps slowed it.</summary>
    [Theory]
    [InlineData(498, 1.0)]
    [InlineData(573, 0.4)]
    [InlineData(779, 0.4)]
    public void TheSpeedFactor_AppliesInTheAir(int protocol, double factor)
    {
        RecordedWorld world = RecordedWorld.Create(Blocks);
        world.Fill(new BlockPos(-3, 64, -3), new BlockPos(3, 64, 3), SoulSand);
        PlayerPhysics engine = At(world, protocol, 65.2);
        engine.SetVelocity(new Vec3d(0.1, 0.1, 0.0));

        PhysicsState state = engine.Step(MovementInput.None).State;

        Assert.False(state.OnGround);
        Assert.Equal(0.1 * (float)factor * 0.91F, state.Velocity.X, 7);
    }

    /// <summary>The block that drives the speed lies 0.5000001 below the feet, and from 1.20 0.500001 below them.</summary>
    [Theory]
    [InlineData(573, 1.0)]
    [InlineData(762, 1.0)]
    [InlineData(763, 0.4)]
    [InlineData(779, 0.4)]
    public void TheGroundProbe_ReachesItsReleasesDepth(int protocol, double factor)
    {
        RecordedWorld world = RecordedWorld.Create(Blocks);
        world.Fill(new BlockPos(-3, 63, -3), new BlockPos(3, 63, 3), SoulSand);
        PlayerPhysics engine = At(world, protocol, 64.5000005);
        engine.SetVelocity(new Vec3d(0.1, 0.0, 0.0));

        PhysicsState state = engine.Step(MovementInput.None).State;

        Assert.Equal(0.1 * (float)factor * 0.91F, state.Velocity.X, 7);
    }

    /// <summary>A sprinting body starts to swim with its eye under water, and keeps swimming with its eye above it.</summary>
    [Theory]
    [InlineData(393)]
    [InlineData(770)]
    [InlineData(777)]
    [InlineData(778)]
    public void ASwim_ContinuesAtTheSurface(int protocol)
    {
        RecordedWorld world = RecordedWorld.Create(Blocks);
        world.Fill(new BlockPos(-2, 60, -2), new BlockPos(2, 65, 60), Water);
        PlayerPhysics engine = At(world, protocol, 63.0);
        var swim = new MovementInput { Forward = true, Sprint = true };
        for (int tick = 0; tick < 5; tick++)
            engine.Step(swim);

        Assert.True(engine.State.IsSwimming);
        int surfaced = 0;
        for (int tick = 0; tick < 80; tick++)
        {
            engine.SetRotation(0F, engine.State.IsUnderWater ? -30F : 0F);
            PhysicsState state = engine.Step(swim).State;
            Assert.True(state.IsSwimming || !state.InWater, $"tick {tick} at {state.Position}");
            surfaced += state.IsSwimming && !state.IsUnderWater ? 1 : 0;
        }

        Assert.True(surfaced > 0, "the swimmer never reached the surface");
    }

    /// <summary>Honey slows a slide to 0.05 a tick from 1.15: a body that falls faster than 0.13 along its side is caught.</summary>
    [Theory]
    [InlineData(573)]
    [InlineData(767)]
    [InlineData(768)]
    [InlineData(779)]
    public void AHoneyWall_CatchesASlide(int protocol)
    {
        RecordedWorld world = RecordedWorld.Create(Blocks);
        world.Fill(new BlockPos(0, 40, 1), new BlockPos(0, 80, 1), Honey);
        PlayerPhysics engine = At(world, protocol, 78.0, z: 0.7);
        for (int tick = 0; tick < 40; tick++)
            engine.Step(new MovementInput { Forward = true });

        // The slide sets the speed to -0.05 before or after gravity and drag, so the next move descends by 0.05 or by 0.1274.
        double from = engine.State.Position.Y;
        engine.Step(new MovementInput { Forward = true });
        Assert.InRange(from - engine.State.Position.Y, 0.04, 0.13);
        Assert.InRange(engine.State.FallDistance, 0.0, 0.13);
    }

    [Theory]
    [InlineData(Berries, 477, 0.8F, 0.75)]
    [InlineData(Berries, 779, 0.8F, 0.75)]
    [InlineData(PowderSnow, 755, 0.9F, 1.5)]
    [InlineData(PowderSnow, 779, 0.9F, 1.5)]
    public void ASlowingBlock_ScalesTheNextMove(string block, int protocol, float horizontal, double vertical)
    {
        RecordedWorld world = RecordedWorld.Create(Blocks);
        world.Fill(new BlockPos(-3, 55, -3), new BlockPos(3, 75, 3), block);
        PlayerPhysics engine = At(world, protocol, 65.0);
        engine.Step(MovementInput.None);
        PhysicsState before = engine.State;
        engine.SetVelocity(new Vec3d(0.1, -0.1, 0.0));

        PhysicsState after = engine.Step(MovementInput.None).State;

        Assert.Equal(0.1 * horizontal, after.Position.X - before.Position.X, 7);
        Assert.Equal(-0.1 * vertical, after.Position.Y - before.Position.Y, 7);
    }

    /// <summary>A web stops the body when the release's contact test reaches its cell on a diagonal move. Through 1.21.1 only the cells at the end count. 1.21.2 through 1.21.4 follow the diagonal, and later releases go down first and then along.</summary>
    [Theory]
    [InlineData(767, 2.0, 2.0, 1, 70, false)]
    [InlineData(768, 2.0, 2.0, 1, 70, true)]
    [InlineData(769, 2.0, 2.0, 1, 70, true)]
    [InlineData(770, 2.0, 2.0, 1, 70, false)]
    [InlineData(773, 2.0, 2.0, 1, 70, false)]
    [InlineData(767, 2.0, 2.0, 0, 68, false)]
    [InlineData(768, 2.0, 2.0, 0, 68, false)]
    [InlineData(769, 2.0, 2.0, 0, 68, false)]
    [InlineData(770, 2.0, 2.0, 0, 68, true)]
    [InlineData(773, 2.0, 2.0, 0, 68, true)]
    [InlineData(767, 0.5, 0.9, 0, 71, false)]
    [InlineData(768, 0.5, 0.9, 0, 71, true)]
    [InlineData(769, 0.5, 0.9, 0, 71, true)]
    [InlineData(770, 0.5, 0.9, 0, 71, false)]
    [InlineData(773, 0.5, 0.9, 0, 71, true)]
    [InlineData(768, 0.1, 0.9, 0, 71, false)]
    [InlineData(769, 0.1, 0.9, 0, 71, false)]
    [InlineData(773, 0.1, 0.9, 0, 71, true)]
    public void ADiagonalMove_TouchesTheCellsOfItsRelease(int protocol, double along, double down, int x, int y, bool touched)
    {
        RecordedWorld world = RecordedWorld.Create(Blocks);
        world.Fill(new BlockPos(x, y, 0), new BlockPos(x, y, 0), Web);
        PlayerPhysics engine = At(world, protocol, 75.0);
        engine.Reset(new Vec3d(0.5, 70.0, 0.5), 0F, 0F);
        engine.SetVelocity(new Vec3d(along, -down, 0.0));

        Vec3d end = engine.Step(MovementInput.None).State.Position;
        Assert.Equal(0.5 + along, end.X, 9);
        Assert.Equal(70.0 - down, end.Y, 9);

        engine.SetVelocity(new Vec3d(0.4, 0.0, 0.0));
        Assert.Equal(touched ? 0.1 : 0.4, engine.Step(MovementInput.None).State.Position.X - end.X, 7);
    }

    /// <summary>Sneaking pulls a body down in water by 0.04 a tick from 1.13.</summary>
    [Theory]
    [InlineData(340, 0.0)]
    [InlineData(393, -0.04F)]
    [InlineData(779, -0.04F)]
    public void Sneaking_SinksInWater(int protocol, double pull)
    {
        PlayerPhysics idle = Submerged(protocol);
        PlayerPhysics sneaking = Submerged(protocol);

        idle.Step(MovementInput.None);
        sneaking.Step(new MovementInput { Sneak = true });

        Assert.Equal(pull, sneaking.State.Position.Y - idle.State.Position.Y, 9);

        static PlayerPhysics Submerged(int protocol)
        {
            RecordedWorld world = RecordedWorld.Create(Blocks);
            world.Fill(new BlockPos(-2, 50, -2), new BlockPos(2, 75, 2), Water);
            PlayerPhysics engine = At(world, protocol, 65.0);
            engine.Step(MovementInput.None);
            return engine;
        }
    }

    private static PlayerPhysics Over(string block, int protocol, double feet)
    {
        RecordedWorld world = RecordedWorld.Create(Blocks);
        world.Fill(new BlockPos(-3, 64, -3), new BlockPos(3, 64, 3), block);
        return At(world, protocol, feet);
    }

    private static PlayerPhysics At(RecordedWorld world, int protocol, double y, double z = 0.5)
    {
        var engine = new PlayerPhysics(world, PhysicsProfile.ForProtocol(protocol));
        engine.SetConditions(PhysicsConditions.Default);
        engine.Reset(new Vec3d(0.5, y, z), 0F, 0F);
        return engine;
    }

    private static string Solid(string state, string shape = Cube, string friction = "0.6", string speed = "1") => $"block\t{state}\t{friction}\t{speed}\t1\tblocks\t{shape}";

    private static string Open(string state, string flags) => $"block\t{state}\t0.6\t1\t1\t{flags}\t";
}
