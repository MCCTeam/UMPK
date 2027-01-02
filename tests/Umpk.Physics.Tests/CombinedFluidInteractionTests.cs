using Umpk.Geometry;
using Umpk.Physics.Tests.Fixtures;
using Xunit;

namespace Umpk.Physics.Tests;

/// <summary>The fluid rules of 26.4 (protocol 778) next to those of 26.3: the ledge hop needs a jump or a swim, and the minimum push tests the speed with the current added.</summary>
public sealed class CombinedFluidInteractionTests
{
    private const double HopVelocity = 0.3f;

    private static readonly MovementInput Forward = new() { Forward = true };

    /// <summary>A pool with its surface at y=65 and a solid bank on the +Z side, with the player pressed against the bank.</summary>
    private static PlayerPhysics AtTheBank(int protocol, BlockKind fluid)
    {
        FixtureWorld world = new FixtureWorld().Fill(-2, 60, -2, 2, 64, 0, fluid).Fill(-2, 60, 1, 2, 64, 2, BlockKind.Stone);
        return Engine(world, protocol, new Vec3d(0.5, 64.5, 0.69));
    }

    private static PlayerPhysics Engine(FixtureWorld world, int protocol, Vec3d position)
    {
        var engine = new PlayerPhysics(world, PhysicsProfile.ForProtocol(protocol));
        engine.SetConditions(PhysicsConditions.Default);
        engine.Reset(position, 0f, 0f);
        return engine;
    }

    [Theory]
    [InlineData(777, BlockKind.Water, true)]
    [InlineData(777, BlockKind.Lava, true)]
    [InlineData(778, BlockKind.Water, false)]
    [InlineData(778, BlockKind.Lava, false)]
    [InlineData(779, BlockKind.Water, false)]
    public void WalkingIntoTheBankHopsOnlyBefore26Point4(int protocol, BlockKind fluid, bool hops)
    {
        PlayerPhysics engine = AtTheBank(protocol, fluid);

        engine.Step(Forward);

        Assert.True(engine.State.HorizontalCollision);
        if (hops)
            Assert.Equal(HopVelocity, engine.State.Velocity.Y);
        else
            Assert.True(engine.State.Velocity.Y < 0.1, $"hopped with {engine.State.Velocity.Y}");
    }

    [Theory]
    [InlineData(777, BlockKind.Water)]
    [InlineData(778, BlockKind.Water)]
    [InlineData(778, BlockKind.Lava)]
    [InlineData(779, BlockKind.Lava)]
    public void JumpingAtTheBankHops(int protocol, BlockKind fluid)
    {
        PlayerPhysics engine = AtTheBank(protocol, fluid);

        engine.Step(new MovementInput { Forward = true, Jump = true });

        Assert.True(engine.State.HorizontalCollision);
        Assert.Equal(HopVelocity, engine.State.Velocity.Y);
    }

    [Fact]
    public void TheMinimumPushTestsTheSpeedThatWouldResult()
    {
        // At rest both eras raise the weak current to the minimum push.
        Assert.Equal(VelocityAfterOneTick(777, 0), VelocityAfterOneTick(778, 0), 12);

        // Already drifting with the current at 0.0029, which is under the threshold on its own but over it once the current is added: 26.3 still raises the push, 26.4 does not.
        double before = VelocityAfterOneTick(777, 0.0029), after = VelocityAfterOneTick(778, 0.0029);
        Assert.True(after > 0 && after < before, $"26.3 gave {before}, 26.4 gave {after}");

        static double VelocityAfterOneTick(int protocol, double speed)
        {
            FixtureWorld world = new FixtureWorld().Fill(-2, 63, -2, 3, 63, 2, BlockKind.Stone);
            world.Fill(-1, 64, -1, -1, 64, 1, BlockKind.WaterLevel5);
            world.Fill(0, 64, -1, 0, 64, 1, BlockKind.WaterLevel7);
            PlayerPhysics engine = Engine(world, protocol, new Vec3d(0.5, 64, 0.5));
            engine.SetVelocity(new Vec3d(speed, 0, 0));
            engine.Step(MovementInput.None);
            return engine.State.Velocity.X;
        }
    }

    [Theory]
    [InlineData(777)]
    [InlineData(778)]
    public void GroundedJumpInShallowWaterLeavesTheGround(int protocol)
    {
        FixtureWorld world = new FixtureWorld().Fill(-2, 63, -2, 2, 63, 2, BlockKind.Stone).Fill(-2, 64, -2, 2, 64, 2, BlockKind.WaterLevel7);
        PlayerPhysics engine = Engine(world, protocol, new Vec3d(0.5, 64, 0.5));
        engine.Step(MovementInput.None);
        engine.Step(MovementInput.None);
        Assert.True(engine.State.OnGround);

        engine.Step(new MovementInput { Jump = true });

        Assert.True(engine.State.Velocity.Y > 0.2, $"the jump was spent on the fluid: {engine.State.Velocity.Y}");
    }
}
