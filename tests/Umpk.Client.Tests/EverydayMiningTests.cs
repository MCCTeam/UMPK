using Umpk.Client.Actions;
using Umpk.Game.Players;
using Umpk.Geometry;
using Umpk.Protocol.Java.Packets;
using Xunit;
using Harness = Umpk.Client.Tests.ViewMiningEntityInterventionTests.Harness;

namespace Umpk.Client.Tests;

/// <summary>Mining in an ordinary populated world. Vanilla only lets an entity take the crosshair when its box crosses the view ray, so everything else that happens to be loaded must leave the dig alone.</summary>
public sealed class EverydayMiningTests
{
    private static readonly Vec3d s_onRay = new(.5, 65, 2);

    public static IEnumerable<object[]> Mobs()
    {
        foreach (int protocol in new[] { 47, 340, 404, 765, 769, 773, 774, 775, 777, 778, 779 })
            foreach (string kind in new[] { "zombie", "creeper", "skeleton", "spider" })
                yield return [protocol, kind];
    }

    [Theory]
    [MemberData(nameof(Mobs))]
    public async Task AMobAwayFromTheViewRayDoesNotStopMining(int protocol, string kind)
    {
        await using var harness = new Harness(protocol);
        await harness.Spawn(kind, new Vec3d(30, 64, 30), id: 42);
        await harness.Spawn(kind, new Vec3d(2.5, 64, 2), id: 43);
        await AssertMiningContinues(harness);
    }

    [Theory]
    [MemberData(nameof(Mobs))]
    public async Task AMobOnTheViewRayStillStopsMining(int protocol, string kind)
    {
        await using var harness = new Harness(protocol);
        await harness.Spawn(kind, s_onRay);
        Task mining = harness.Actions.DigBlockInViewAsync(Harness.Target);
        await harness.Tick();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => mining.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Empty(harness.Packets);
    }

    [Theory]
    [InlineData(765, "arrow")]
    [InlineData(765, "snowball")]
    [InlineData(768, "arrow")]
    [InlineData(777, "arrow")]
    [InlineData(778, "arrow")]
    [InlineData(779, "arrow")]
    [InlineData(777, "trident")]
    [InlineData(778, "trident")]
    [InlineData(779, "trident")]
    [InlineData(777, "firework_rocket")]
    [InlineData(778, "firework_rocket")]
    [InlineData(779, "firework_rocket")]
    public async Task AProjectileThatVanillaCannotPickDoesNotStopMining(int protocol, string kind)
    {
        await using var harness = new Harness(protocol);
        await harness.Spawn(kind, new Vec3d(.5, 65.5, 3.9));
        await AssertMiningContinues(harness);
    }

    [Theory]
    [InlineData(107)]
    [InlineData(765)]
    [InlineData(777)]
    [InlineData(778)]
    [InlineData(779)]
    public async Task ADistantRiderDoesNotStopMining(int protocol)
    {
        await using var harness = new Harness(protocol);
        await harness.Spawn("spider", new Vec3d(30, 64, 30), id: 42);
        await harness.Spawn("skeleton", new Vec3d(30, 64, 30), id: 43);
        await harness.Apply(new ClientboundSetPassengersPacket(42, [43]));
        await AssertMiningContinues(harness);
    }

    [Theory]
    [InlineData(765)]
    [InlineData(777)]
    [InlineData(778)]
    [InlineData(779)]
    public async Task ARiderOnTheViewRayStillStopsMining(int protocol)
    {
        await using var harness = new Harness(protocol);
        await harness.Spawn("spider", new Vec3d(.5, 64, 2), id: 42);
        // The server stops sending positions for a passenger, so the last one can be anywhere.
        await harness.Spawn("skeleton", new Vec3d(30, 64, 30), id: 43);
        await harness.Apply(new ClientboundSetPassengersPacket(42, [43]));
        Task mining = harness.Actions.DigBlockInViewAsync(Harness.Target);
        await harness.Tick();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => mining.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Theory]
    [InlineData(47)]
    [InlineData(765)]
    [InlineData(777)]
    [InlineData(778)]
    [InlineData(779)]
    public async Task ViewMiningWorksWithoutEntityTracking(int protocol)
    {
        await using var harness = new Harness(protocol, new ClientFeatures { Entities = false });
        await AssertMiningContinues(harness);
    }

    [Theory]
    [InlineData(774)]
    [InlineData(777)]
    [InlineData(778)]
    [InlineData(779)]
    public async Task ViewMiningWorksWithoutInventoryTracking(int protocol)
    {
        await using var harness = new Harness(protocol, new ClientFeatures { Inventory = false });
        await AssertMiningContinues(harness);
    }

    [Theory]
    [InlineData(47, "stone", GameMode.Adventure, false)]
    [InlineData(47, "stone", GameMode.Adventure, true)]
    [InlineData(777, "stone", GameMode.Adventure, false)]
    [InlineData(778, "stone", GameMode.Adventure, false)]
    [InlineData(779, "stone", GameMode.Adventure, false)]
    [InlineData(777, "stone", GameMode.Adventure, true)]
    [InlineData(778, "stone", GameMode.Adventure, true)]
    [InlineData(779, "stone", GameMode.Adventure, true)]
    [InlineData(47, "bedrock", GameMode.Survival, false)]
    [InlineData(47, "bedrock", GameMode.Survival, true)]
    [InlineData(777, "bedrock", GameMode.Survival, false)]
    [InlineData(778, "bedrock", GameMode.Survival, false)]
    [InlineData(779, "bedrock", GameMode.Survival, false)]
    [InlineData(777, "bedrock", GameMode.Survival, true)]
    [InlineData(778, "bedrock", GameMode.Survival, true)]
    [InlineData(779, "bedrock", GameMode.Survival, true)]
    public async Task AVerifiedDigThatCanNeverFinishReportsNotBroken(int protocol, string block, GameMode mode, bool view)
    {
        await using var harness = new Harness(protocol);
        harness.SetTarget(block);
        harness.State.Self.GameMode = mode;
        Task<DigOutcome> dig = view
            ? harness.Actions.DigBlockInViewVerifiedAsync(Harness.Target, confirmationWindow: TimeSpan.FromMilliseconds(100))
            : harness.Actions.DigBlockVerifiedAsync(Harness.Target, Direction.North, TimeSpan.FromMilliseconds(100));
        for (int tick = 0; tick < 3; tick++)
            await harness.Tick();
        Assert.Equal(DigOutcome.NotBroken, await dig.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Theory]
    [InlineData(47)]
    [InlineData(404)]
    [InlineData(758)]
    [InlineData(777)]
    [InlineData(778)]
    [InlineData(779)]
    public async Task ACoordinateDigWithoutLocalTerrainLetsTheServerOwnProgress(int protocol)
    {
        await using var harness = new Harness(protocol, new ClientFeatures { Terrain = false, Physics = false, Pathfinding = false });
        Task dig = harness.Actions.DigBlockAsync(Harness.Target, Direction.North);
        await harness.Tick();
        AssertServerOwnedDig(harness, protocol);
        if (protocol < 759)
            await dig.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData(47)]
    [InlineData(777)]
    [InlineData(778)]
    [InlineData(779)]
    public async Task ACoordinateDigOutsideLoadedTerrainLetsTheServerOwnProgress(int protocol)
    {
        await using var harness = new Harness(protocol);
        harness.State.World.UnloadColumn(new ChunkPos(0, 0));
        _ = harness.Actions.DigBlockAsync(Harness.Target, Direction.North);
        await harness.Tick();
        AssertServerOwnedDig(harness, protocol);
    }

    private static void AssertServerOwnedDig(Harness harness, int protocol)
    {
        ServerboundPlayerActionPacket[] sent = [.. harness.Packets.OfType<ServerboundPlayerActionPacket>()];
        Assert.Equal([0, protocol >= 777 ? 3 : 2], sent.Select(packet => packet.Action));
        Assert.All(sent, packet => Assert.Equal(Harness.Target, packet.Position));
        Assert.Equal(3, harness.Packets.Count);
    }

    /// <summary>Vanilla's share of a dig in one tick for dirt (hardness 0.5) with the bare hand is 1 / 0.5 / 30. Haste adds a fifth for each level and mining fatigue I leaves 0.3 of it. The sum of fifty float steps of 0.02 stays just under 1.</summary>
    [Theory]
    [InlineData(340, 3, 1, 11)]
    [InlineData(404, 3, 1, 11)]
    [InlineData(765, 2, 1, 11)]
    [InlineData(340, 4, 0, 51)]
    [InlineData(404, 4, 0, 51)]
    public async Task TheEffectsChangeTheMiningTime(int protocol, int effect, int amplifier, int expected)
    {
        await using var harness = new Harness(protocol);
        harness.SetTarget("dirt");
        harness.State.Self.OnGround = true;
        await harness.Apply(new ClientboundUpdateMobEffectPacket(1, effect, amplifier, 2000, 0));
        using var caller = new CancellationTokenSource();
        Task mining = harness.Actions.DigBlockInViewAsync(Harness.Target, ct: caller.Token);
        int ticks = 0;
        while (harness.Packets.OfType<ServerboundPlayerActionPacket>().All(packet => packet.Action != 2) && ticks < 400)
        {
            await harness.Tick();
            ticks++;
        }

        caller.Cancel();
        await Record.ExceptionAsync(() => mining.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(expected, ticks);
    }

    private static async Task AssertMiningContinues(Harness harness)
    {
        using var caller = new CancellationTokenSource();
        Task mining = harness.Actions.DigBlockInViewAsync(Harness.Target, ct: caller.Token);
        await harness.Tick();
        await harness.Tick();
        Assert.False(mining.IsCompleted);
        Assert.Equal([0], harness.Packets.OfType<ServerboundPlayerActionPacket>().Select(packet => packet.Action));
        caller.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => mining.WaitAsync(TimeSpan.FromSeconds(5)));
    }
}
