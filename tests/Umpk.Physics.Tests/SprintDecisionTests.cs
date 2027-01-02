using Umpk.Geometry;
using Umpk.Physics.Tests.Fixtures;
using Xunit;

namespace Umpk.Physics.Tests;

/// <summary>When a player who holds the sprint key sprints. The expectations follow <c>LocalPlayer.aiStep</c> of each release: 1.8.9 and 1.12.2 (obfuscated), 1.13.2, 1.14.4, 1.16.5, 1.21.3, and from 1.21.4 <c>shouldStopSprinting</c>, <c>shouldStopRunSprinting</c>, <c>shouldStopSwimSprinting</c> and <c>canStartSprinting</c>.</summary>
public sealed class SprintDecisionTests
{
    private static readonly MovementInput Run = new() { Forward = true, Sprint = true };

    /// <summary>Water up to the waist ends a run from 1.13, when swimming came. From 1.21.9 a flying body keeps it.</summary>
    [Theory]
    [InlineData(47, false, true)]
    [InlineData(340, false, true)]
    [InlineData(393, false, false)]
    [InlineData(404, false, false)]
    [InlineData(477, false, false)]
    [InlineData(768, false, false)]
    [InlineData(769, false, false)]
    [InlineData(770, false, false)]
    [InlineData(779, false, false)]
    [InlineData(772, true, false)]
    [InlineData(773, true, true)]
    [InlineData(774, true, true)]
    [InlineData(779, true, true)]
    public void ShallowWater(int protocol, bool flying, bool sprints)
    {
        PlayerPhysics engine = Engine(protocol, new FixtureWorld().Floor(-3, 3, -3, 30, 63, BlockKind.Stone).Fill(-3, 64, 4, 3, 64, 30, BlockKind.Water), new Vec3d(.5, 64, .5));
        if (flying)
            engine.SetConditions(PhysicsConditions.Default with { CreativeFlying = true, MayFly = true });

        Assert.True(Hold(engine, Run, 5));
        Assert.Equal(sprints, Hold(engine, Run, 25));
        Assert.True(engine.State.InWater);
    }

    /// <summary>A sneak ends a run through 1.14.1, where it scales the input below 0.8, and in 1.21.4. In no release does it let one start.</summary>
    [Theory]
    [InlineData(47, false)]
    [InlineData(404, false)]
    [InlineData(480, false)]
    [InlineData(485, true)]
    [InlineData(768, true)]
    [InlineData(769, false)]
    [InlineData(770, true)]
    [InlineData(779, true)]
    public void Sneaking(int protocol, bool keepsRunning)
    {
        PlayerPhysics engine = Engine(protocol, Plain(), new Vec3d(.5, 64, .5));

        Assert.False(Hold(engine, Run with { Sneak = true }, 5));
        Assert.True(Hold(engine, Run, 5));
        Assert.Equal(keepsRunning, Hold(engine, Run with { Sneak = true }, 5));
    }

    /// <summary>Swift sneak III brings the sneaking input to 0.75, and only the full speed of a command-made level passes the limit.</summary>
    [Theory]
    [InlineData(0.75F, false)]
    [InlineData(1F, true)]
    public void AFastSneakCanStart(float factor, bool starts)
    {
        PlayerPhysics engine = Engine(760, Plain(), new Vec3d(.5, 64, .5));
        engine.SetConditions(PhysicsConditions.Default with { SneakingSpeedFactor = factor });

        Assert.Equal(starts, Hold(engine, Run with { Sneak = true }, 5));
    }

    [Theory]
    [InlineData(47)]
    [InlineData(393)]
    [InlineData(770)]
    [InlineData(779)]
    public void WithoutTheForwardKeyNothingStarts(int protocol)
    {
        Assert.False(Hold(Engine(protocol, Plain(), new Vec3d(.5, 64, .5)), new MovementInput { Sprint = true }, 5));
        Assert.False(Hold(Engine(protocol, DeepWater(), new Vec3d(.5, 70, .5)), new MovementInput { Sprint = true, Jump = true }, 5));
        Assert.False(Hold(Engine(protocol, Plain(), new Vec3d(.5, 64, .5)), new MovementInput { Sprint = true, Left = true }, 5));
    }

    /// <summary>A swim ends when the forward key is released in open water. Sneak, which sinks the swimmer, or the ground keeps it.</summary>
    [Theory]
    [InlineData(393)]
    [InlineData(477)]
    [InlineData(768)]
    [InlineData(769)]
    [InlineData(770)]
    [InlineData(774)]
    [InlineData(779)]
    public void ASwimNeedsForwardSneakOrTheGround(int protocol)
    {
        PlayerPhysics engine = Engine(protocol, DeepWater(), new Vec3d(.5, 70, .5));
        Assert.True(Hold(engine, Run, 5));
        Assert.True(engine.State.IsSwimming);
        Assert.True(Hold(engine, new MovementInput { Sprint = true, Sneak = true }, 3));
        Assert.True(engine.State.IsSwimming);
        Assert.False(Hold(engine, new MovementInput { Sprint = true }, 1));
        Assert.False(Hold(engine, new MovementInput { Sprint = true, Jump = true }, 3));
        Assert.False(engine.State.IsSwimming);

        engine = Engine(protocol, DeepWater(), new Vec3d(.5, 65, .5));
        engine.SetRotation(0, 90);
        Assert.True(Hold(engine, Run, 20));
        Assert.True(engine.State.OnGround);
        Assert.True(Hold(engine, new MovementInput { Sprint = true }, 1));
    }

    [Theory]
    [InlineData(47)]
    [InlineData(404)]
    [InlineData(756)]
    [InlineData(757)]
    [InlineData(779)]
    public void AWallEndsIt(int protocol)
    {
        PlayerPhysics engine = Engine(protocol, Plain().Fill(-3, 64, 6, 3, 66, 6, BlockKind.Stone), new Vec3d(.5, 64, .5));

        Assert.True(Hold(engine, Run, 5));
        bool stopped = false;
        for (int i = 0; i < 30; i++)
            stopped |= !engine.StepKeys(Run, maySprint: true).State.IsSprinting;

        Assert.True(stopped);
    }

    /// <summary>From 1.18 a wall at less than eight degrees beside the way does not end a run (<c>LocalPlayer.isHorizontalCollisionMinor</c>).</summary>
    [Theory]
    [InlineData(756, 5F, false)]
    [InlineData(757, 5F, true)]
    [InlineData(779, 5F, true)]
    [InlineData(779, 12F, false)]
    public void AGrazedWall(int protocol, float yaw, bool keepsRunning)
    {
        PlayerPhysics engine = Engine(protocol, Plain().Fill(-1, 64, -3, -1, 66, 30, BlockKind.Stone), new Vec3d(.4, 64, .5));
        engine.SetRotation(yaw, 0);

        bool stopped = false;
        bool touched = false;
        for (int i = 0; i < 20; i++)
        {
            PhysicsState state = engine.StepKeys(Run, maySprint: true).State;
            stopped |= touched && !state.IsSprinting;
            touched |= state.HorizontalCollision;
        }

        Assert.True(touched);
        Assert.Equal(keepsRunning, !stopped);
    }

    [Theory]
    [InlineData(47)]
    [InlineData(393)]
    [InlineData(779)]
    public void HungerEndsIt(int protocol)
    {
        PlayerPhysics engine = Engine(protocol, Plain(), new Vec3d(.5, 64, .5));

        Assert.True(Hold(engine, Run, 5));
        Assert.False(engine.StepKeys(Run, maySprint: false).State.IsSprinting);
    }

    /// <summary>Blindness prevents a start in every release and ends a run from 1.21.4.</summary>
    [Theory]
    [InlineData(47, true)]
    [InlineData(768, true)]
    [InlineData(769, false)]
    [InlineData(779, false)]
    public void Blindness(int protocol, bool keepsRunning)
    {
        PhysicsConditions blind = PhysicsConditions.Default with { HasBlindness = true };
        PlayerPhysics engine = Engine(protocol, Plain(), new Vec3d(.5, 64, .5));
        engine.SetConditions(blind);
        Assert.False(Hold(engine, Run, 5));

        engine.SetConditions(PhysicsConditions.Default);
        Assert.True(Hold(engine, Run, 5));

        engine.SetConditions(blind);
        Assert.Equal(keepsRunning, Hold(engine, Run, 5));
    }

    /// <summary>A crouching body that leaves the water still starts a run when its eyes were under water in the previous tick. From 26.4 the eyes of the tick itself count.</summary>
    [Theory]
    [InlineData(770, true)]
    [InlineData(777, true)]
    [InlineData(778, false)]
    [InlineData(779, false)]
    public void ACrouchThatLeavesTheWater(int protocol, bool starts)
    {
        PlayerPhysics engine = Engine(protocol, Plain().Fill(-6, 64, -6, 6, 65, 40, BlockKind.Water), new Vec3d(.5, 64, .5));
        engine.SetVelocity(new Vec3d(0, .8, 0));
        engine.StepKeys(new MovementInput { Forward = true, Sneak = true }, maySprint: true);
        Assert.True(engine.State.IsUnderWater);

        PhysicsState state = engine.StepKeys(Run with { Sneak = true }, maySprint: true).State;

        Assert.True(state.InWater);
        Assert.False(state.IsUnderWater);
        Assert.Equal(starts, state.IsSprinting);
    }

    /// <summary>From 1.19.4 a run does not start during a glide.</summary>
    [Theory]
    [InlineData(107, true)]
    [InlineData(761, true)]
    [InlineData(762, false)]
    [InlineData(768, false)]
    [InlineData(769, false)]
    [InlineData(770, false)]
    [InlineData(779, false)]
    public void AGlide(int protocol, bool starts)
    {
        PlayerPhysics engine = Engine(protocol, Plain(), new Vec3d(.5, 90, .5));
        engine.SetConditions(PhysicsConditions.Default with { ElytraFlying = true });

        Assert.Equal(starts, Hold(engine, Run, 3));
    }

    /// <summary>A body whose eyes are in water and whose feet are in a dry cell starts to swim through 1.17. From 1.17.1 the feet need water as well.</summary>
    [Theory]
    [InlineData(404, true)]
    [InlineData(736, true)]
    [InlineData(755, true)]
    [InlineData(756, false)]
    [InlineData(779, false)]
    public void DryFeet(int protocol, bool swims)
    {
        PlayerPhysics engine = Engine(protocol, Plain().Fill(-6, 65, -6, 6, 67, 40, BlockKind.Water), new Vec3d(.5, 64, .5));
        bool swam = false;
        for (int i = 0; i < 10; i++)
            swam |= engine.StepKeys(Run, maySprint: true).State.IsSwimming;

        Assert.Equal(swims, swam);
    }

    /// <summary>A forward simulation states the sprint itself, so <see cref="PlayerPhysics.Step"/> takes it as given.</summary>
    [Fact]
    public void APlainStepTakesTheSprintAsGiven()
    {
        PlayerPhysics engine = Engine(779, Plain(), new Vec3d(.5, 64, .5));

        Assert.True(engine.Step(new MovementInput { Sprint = true, Sneak = true }).State.IsSprinting);
    }

    private static bool Hold(PlayerPhysics engine, in MovementInput keys, int ticks)
    {
        bool sprinting = false;
        for (int i = 0; i < ticks; i++)
            sprinting = engine.StepKeys(keys, maySprint: true).State.IsSprinting;

        return sprinting;
    }

    private static FixtureWorld Plain() => new FixtureWorld().Floor(-6, 6, -6, 40, 63, BlockKind.Stone);

    private static FixtureWorld DeepWater() => Plain().Fill(-6, 64, -6, 6, 80, 40, BlockKind.Water);

    private static PlayerPhysics Engine(int protocol, FixtureWorld world, Vec3d start)
    {
        var engine = new PlayerPhysics(world, PhysicsProfile.ForProtocol(protocol));
        engine.Reset(start, 0, 0);
        return engine;
    }
}
