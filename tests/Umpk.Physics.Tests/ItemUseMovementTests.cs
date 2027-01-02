using Umpk.Geometry;
using Umpk.Physics.Tests.Fixtures;
using Xunit;

namespace Umpk.Physics.Tests;

/// <summary>How an item in use slows the keys and limits a sprint. The expectations follow <c>LocalPlayer.aiStep</c> of 1.8.9, 1.12.2, 1.13.2, 1.14.4 and 1.21.3, and from 1.21.4 <c>modifyInput</c>, <c>shouldStopSprinting</c> and <c>canStartSprinting</c>.</summary>
public sealed class ItemUseMovementTests
{
    private static readonly MovementInput Walk = new() { Forward = true };
    private static readonly MovementInput Run = new() { Forward = true, Sprint = true };
    private static readonly PhysicsConditions Eating = PhysicsConditions.Default with { ItemUseSpeedFactor = 0.2F };
    private static readonly PhysicsConditions Spear = PhysicsConditions.Default with { ItemUseSpeedFactor = 1F, ItemUseAllowsSprint = true };

    /// <summary>On stone the speed settles at the input times 0.1 / (1 - 0.6 * 0.91), where the input is 0.98, times 0.2 for the item, times 0.3 for a sneak.</summary>
    [Theory]
    [InlineData(47)]
    [InlineData(340)]
    [InlineData(404)]
    [InlineData(477)]
    [InlineData(768)]
    [InlineData(770)]
    [InlineData(774)]
    [InlineData(779)]
    public void TheItemScalesTheInput(int protocol)
    {
        Assert.Equal(0.2158591, Speed(protocol, PhysicsConditions.Default, Walk), 6);
        Assert.Equal(0.0431718, Speed(protocol, Eating, Walk), 6);
        Assert.Equal(0.0129515, Speed(protocol, Eating, Walk with { Sneak = true }), 6);
        Assert.Equal(0.2158591, Speed(protocol, Spear, Walk), 6);
    }

    /// <summary>Two keys give an input of (1, 1), and only a length above 1 is cut. So a slowed player is faster by the square root of 2 on a diagonal, and a free one by 1 / 0.98.</summary>
    [Theory]
    [InlineData(47)]
    [InlineData(404)]
    [InlineData(765)]
    [InlineData(769)]
    [InlineData(770)]
    [InlineData(779)]
    public void ADiagonalKeepsBothKeys(int protocol)
    {
        MovementInput diagonal = Walk with { Left = true };

        Assert.Equal(0.2202643, Speed(protocol, PhysicsConditions.Default, diagonal), 6);
        Assert.Equal(0.0610542, Speed(protocol, Eating, diagonal), 6);
        Assert.Equal(0.0915812, Speed(protocol, PhysicsConditions.Default, diagonal with { Sneak = true }), 6);
    }

    /// <summary>Through 1.14.1 a run needs 0.8 of the forward input, and 1.21.4 tests the item itself. In the other releases a run goes on.</summary>
    [Theory]
    [InlineData(47, false)]
    [InlineData(340, false)]
    [InlineData(404, false)]
    [InlineData(480, false)]
    [InlineData(485, true)]
    [InlineData(768, true)]
    [InlineData(769, false)]
    [InlineData(770, true)]
    [InlineData(773, true)]
    [InlineData(774, true)]
    [InlineData(779, true)]
    public void UsingAnItemWhileRunning(int protocol, bool keepsRunning)
    {
        PlayerPhysics engine = Engine(protocol, Plain(), new Vec3d(.5, 64, .5));
        Assert.True(Hold(engine, Run, 5));

        engine.SetConditions(Eating);
        Assert.Equal(keepsRunning, Hold(engine, Run, 5));
    }

    /// <summary>No release starts a run with an item in use, unless the item allows it.</summary>
    [Theory]
    [InlineData(47)]
    [InlineData(404)]
    [InlineData(477)]
    [InlineData(768)]
    [InlineData(769)]
    [InlineData(770)]
    [InlineData(773)]
    [InlineData(774)]
    [InlineData(779)]
    public void StartingToRun(int protocol)
    {
        PlayerPhysics engine = Engine(protocol, Plain(), new Vec3d(.5, 64, .5));
        engine.SetConditions(Eating);
        Assert.False(Hold(engine, Run, 5));

        engine.SetConditions(PhysicsConditions.Default);
        Assert.True(Hold(engine, Run, 1));

        engine = Engine(protocol, Plain(), new Vec3d(.5, 64, .5));
        engine.SetConditions(Spear);
        Assert.Equal(protocol >= 774, Hold(engine, Run, 5));
    }

    /// <summary>Under water an item keeps a swim from starting, and 1.21.4 lets one go on. Through 1.14.1 the slowed input ends it.</summary>
    [Theory]
    [InlineData(404, false)]
    [InlineData(480, false)]
    [InlineData(485, true)]
    [InlineData(769, true)]
    [InlineData(779, true)]
    public void UsingAnItemWhileSwimming(int protocol, bool keepsSwimming)
    {
        FixtureWorld water = Plain().Fill(-6, 64, -6, 6, 80, 40, BlockKind.Water);
        PlayerPhysics engine = Engine(protocol, water, new Vec3d(.5, 70, .5));
        engine.SetConditions(Eating);
        Assert.False(Hold(engine, Run, 5));

        engine.SetConditions(PhysicsConditions.Default);
        Assert.True(Hold(engine, Run, 5));

        engine.SetConditions(Eating);
        Assert.Equal(keepsSwimming, Hold(engine, Run, 3));
    }

    private static double Speed(int protocol, PhysicsConditions conditions, in MovementInput keys)
    {
        PlayerPhysics engine = Engine(protocol, Plain(), new Vec3d(.5, 64, .5));
        engine.SetConditions(conditions);
        for (int i = 0; i < 59; i++)
            engine.StepKeys(keys, maySprint: false);

        Vec3d before = engine.State.Position;
        Vec3d moved = engine.StepKeys(keys, maySprint: false).State.Position.Subtract(before);
        return Math.Sqrt(moved.X * moved.X + moved.Z * moved.Z);
    }

    private static bool Hold(PlayerPhysics engine, in MovementInput keys, int ticks)
    {
        bool sprinting = false;
        for (int i = 0; i < ticks; i++)
            sprinting = engine.StepKeys(keys, maySprint: true).State.IsSprinting;

        return sprinting;
    }

    private static FixtureWorld Plain() => new FixtureWorld().Floor(-6, 20, -6, 40, 63, BlockKind.Stone);

    private static PlayerPhysics Engine(int protocol, FixtureWorld world, Vec3d start)
    {
        var engine = new PlayerPhysics(world, PhysicsProfile.ForProtocol(protocol));
        engine.Reset(start, 0, 0);
        return engine;
    }
}
