using Umpk.Geometry;
using Umpk.Physics.Tests.Fixtures;
using Xunit;

namespace Umpk.Physics.Tests;

/// <summary>Which poses cut the movement keys to 0.3, from <c>LocalPlayer.aiStep</c>: the sneak key itself through 1.14.4, and <c>isMovingSlowly</c> (a crouch or a crawl) from 1.14.</summary>
public sealed class SlowedInputTests
{
    private static readonly MovementInput Walk = new() { Forward = true };

    /// <summary>A crawl is as slow as a sneak. Sneaking at the same time does not slow it again.</summary>
    [Theory]
    [InlineData(477)]
    [InlineData(498)]
    [InlineData(573)]
    [InlineData(754)]
    [InlineData(765)]
    [InlineData(779)]
    public void ACrawl(int protocol)
    {
        FixtureWorld tunnel = Plain().Fill(-3, 65, -3, 3, 65, 30, BlockKind.Stone);

        Assert.Equal(0.0647577, Speed(protocol, tunnel, 64, Walk), 6);
        Assert.Equal(0.0647577, Speed(protocol, tunnel, 64, Walk with { Sneak = true }), 6);
        Assert.Equal(0.0647577, Speed(protocol, Plain(), 64, Walk with { Sneak = true }), 6);
        Assert.Equal(0.2158591, Speed(protocol, Plain(), 64, Walk), 6);
    }

    /// <summary>A swimmer does not crouch, so only the releases that read the sneak key slow it: 1.13 and 1.14.</summary>
    [Theory]
    [InlineData(393, true)]
    [InlineData(404, true)]
    [InlineData(477, true)]
    [InlineData(498, true)]
    [InlineData(573, false)]
    [InlineData(754, false)]
    [InlineData(779, false)]
    public void ASneakingSwimmer(int protocol, bool slowed)
    {
        FixtureWorld lake = Plain().Fill(-3, 64, -3, 3, 90, 60, BlockKind.Water);
        MovementInput swim = Walk with { Sprint = true };

        double free = Speed(protocol, lake, 75, swim);
        double sneaking = Speed(protocol, lake, 75, swim with { Sneak = true }, swim);

        Assert.Equal(slowed ? 0.3 : 1.0, sneaking / free, 2);
    }

    /// <summary>The blocks that the body covers in the last of 60 ticks.</summary>
    private static double Speed(int protocol, FixtureWorld world, double y, in MovementInput keys, MovementInput? first = null)
    {
        var engine = new PlayerPhysics(world, PhysicsProfile.ForProtocol(protocol));
        engine.Reset(new Vec3d(0.5, y, 0.5), 0, 0);
        for (int i = 0; i < 5; i++)
            engine.StepKeys(first ?? keys, maySprint: true);

        for (int i = 0; i < 59; i++)
            engine.StepKeys(keys, maySprint: true);

        double before = engine.State.Position.Z;
        return engine.StepKeys(keys, maySprint: true).State.Position.Z - before;
    }

    private static FixtureWorld Plain() => new FixtureWorld().Floor(-3, 3, -3, 60, 63, BlockKind.Stone);
}
