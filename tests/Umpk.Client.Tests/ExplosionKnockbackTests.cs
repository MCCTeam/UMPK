using Umpk.Client.Events;
using Umpk.Client.Internal;
using Umpk.Client.Tests.Support;
using Umpk.Data.Java;
using Umpk.Geometry;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>The knockback in an <c>explode</c> packet. Vanilla <c>handleExplosion</c> adds it to the local player's velocity through 26.3, whatever the game mode: the server already leaves a flying creative player and a spectator out. From 26.4 the packet has no knockback and <c>add_entity_motion</c> replaces it.</summary>
public sealed class ExplosionKnockbackTests
{
    private static readonly Vec3d Before = new(1, 2, 3);

    [Theory]
    [InlineData(47)]
    [InlineData(340)]
    [InlineData(754)]
    [InlineData(755)]
    [InlineData(761)]
    [InlineData(767)]
    public async Task LegacyExplosionAddsItsMotion(int protocol)
    {
        ApplierHarness harness = Harness(protocol);
        int explosions = 0;
        using IDisposable subscription = harness.Events.Subscribe<ExplosionOccurred>(_ => explosions++);

        await harness.ApplyAsync(new ClientboundExplodePacket(Vec3d.Zero, 4, [], 0.5f, 0.25f, -1.5f, null, null, null, 0, 0, []));

        Assert.Equal(new Vec3d(1.5, 2.25, 1.5), harness.State.Self.Velocity);
        Assert.Equal(1, harness.VelocityPushCount);
        Assert.Equal(1, explosions);
    }

    [Theory]
    [InlineData(768)]
    [InlineData(772)]
    [InlineData(773)]
    [InlineData(777)]
    public async Task ModernExplosionAddsItsOptionalKnockback(int protocol)
    {
        ApplierHarness harness = Harness(protocol);

        await harness.ApplyAsync(Modern(new Vec3d(0.5, 0.25, -1.5)));

        Assert.Equal(new Vec3d(1.5, 2.25, 1.5), harness.State.Self.Velocity);
        Assert.Equal(1, harness.VelocityPushCount);
    }

    [Theory]
    [InlineData(777)]
    [InlineData(778)]
    public async Task ExplosionWithoutKnockbackLeavesTheVelocity(int protocol)
    {
        ApplierHarness harness = Harness(protocol);

        await harness.ApplyAsync(Modern(null));

        Assert.Equal(Before, harness.State.Self.Velocity);
        Assert.Equal(0, harness.VelocityPushCount);
    }

    [Theory]
    [InlineData(47)]
    [InlineData(777)]
    public async Task FlyingCreativePlayerStillTakesAKnockbackTheServerSends(int protocol)
    {
        ApplierHarness harness = Harness(protocol);
        harness.State.Self.GameMode = Umpk.Game.Players.GameMode.Creative;
        harness.State.Self.Flying = true;

        await harness.ApplyAsync(protocol == 47
            ? new ClientboundExplodePacket(Vec3d.Zero, 4, [], 1, 0, 0, null, null, null, 0, 0, [])
            : Modern(new Vec3d(1, 0, 0)));

        Assert.Equal(new Vec3d(2, 2, 3), harness.State.Self.Velocity);
    }

    [Fact]
    public async Task NonFiniteKnockbackIsIgnored()
    {
        ApplierHarness harness = Harness(777);

        await harness.ApplyAsync(Modern(new Vec3d(double.NaN, 0, 0)));

        Assert.Equal(Before, harness.State.Self.Velocity);
        Assert.Equal(0, harness.VelocityPushCount);
    }

    private static ClientboundExplodePacket Modern(Vec3d? knockback)
        => new(Vec3d.Zero, 0, [], 0, 0, 0, knockback, null, null, 4, 0, []);

    private static ApplierHarness Harness(int protocol)
    {
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
        var harness = new ApplierHarness(version!, new ClientFeatures { Terrain = true, Entities = true, Physics = true });
        WorldFactory.InstallWorld(harness.State, new CommonWorldSetup("minecraft:overworld", 0), protocol);
        harness.State.Self.EntityId = 1;
        harness.State.Self.Velocity = Before;
        return harness;
    }
}
