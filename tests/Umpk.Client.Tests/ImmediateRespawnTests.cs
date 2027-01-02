using Umpk.Client.Events;
using Umpk.Client.Tests.Support;
using Umpk.Data.Java;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Packets;
using Umpk.Text;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>A server that turns the death screen off expects the client to respawn without a user. The login packet states it, and game event 11 changes it. With the death screen on, the respawn stays with the host.</summary>
public sealed class ImmediateRespawnTests
{
    private const int SelfId = 1;

    private const byte ImmediateRespawnEvent = 11;

    private static readonly ServerboundClientCommandPacket Request = new(ClientCommandAction.PerformRespawn);

    [Theory]
    [InlineData(573)]
    [InlineData(754)]
    [InlineData(762)]
    [InlineData(776)]
    [InlineData(777)]
    [InlineData(779)]
    public async Task DeathWithoutADeathScreenAsksForOneRespawnPerLife(int protocol)
    {
        ApplierHarness harness = await JoinedAsync(protocol, showDeathScreen: false);
        Assert.True(harness.State.Self.ImmediateRespawn);

        await harness.ApplyAsync(Health(0));
        await harness.ApplyAsync(Health(0));
        Assert.Equal([Request], harness.Recorder.Packets);

        await harness.ApplyAsync(Respawn());
        await harness.ApplyAsync(Health(20));
        Assert.Single(harness.Recorder.Packets);
        await harness.ApplyAsync(Health(0));
        Assert.Equal([Request, Request], harness.Recorder.Packets);
    }

    /// <summary>A server plugin can revive a player without a respawn packet. The next death is a new one.</summary>
    [Theory]
    [InlineData(573)]
    [InlineData(779)]
    public async Task ADeathAfterARevivalAsksAgain(int protocol)
    {
        ApplierHarness harness = await JoinedAsync(protocol, showDeathScreen: false);
        await harness.ApplyAsync(Health(0));
        await harness.ApplyAsync(Health(10));
        await harness.ApplyAsync(Health(0));

        Assert.Equal([Request, Request], harness.Recorder.Packets);
    }

    [Theory]
    [InlineData(573)]
    [InlineData(777)]
    [InlineData(779)]
    public async Task DeathWithADeathScreenLeavesTheRespawnToTheHost(int protocol)
    {
        ApplierHarness harness = await JoinedAsync(protocol, showDeathScreen: true);
        Assert.False(harness.State.Self.ImmediateRespawn);

        await harness.ApplyAsync(new ClientboundPlayerCombatKillPacket(SelfId, Component.Text("You fell")));
        await harness.ApplyAsync(Health(0));

        Assert.Empty(harness.Recorder.Packets);
    }

    [Fact]
    public async Task TheGameEventTurnsTheDeathScreenOffAndOn()
    {
        ApplierHarness harness = await JoinedAsync(778, showDeathScreen: true);

        await harness.ApplyAsync(new ClientboundGameEventPacket(ImmediateRespawnEvent, 1));
        await harness.ApplyAsync(Health(0));
        Assert.Equal([Request], harness.Recorder.Packets);

        await harness.ApplyAsync(Respawn());
        Assert.True(harness.State.Self.ImmediateRespawn);
        await harness.ApplyAsync(Health(20));
        await harness.ApplyAsync(new ClientboundGameEventPacket(ImmediateRespawnEvent, 0));
        await harness.ApplyAsync(Health(0));
        Assert.Single(harness.Recorder.Packets);
    }

    /// <summary>The kill packet arrives before the health update, so it starts the request and the health update does not repeat it.</summary>
    [Fact]
    public async Task TheKillPacketAsksAtOnceForTheLocalPlayerOnly()
    {
        ApplierHarness harness = await JoinedAsync(779, showDeathScreen: false);

        await harness.ApplyAsync(new ClientboundPlayerCombatKillPacket(99, Component.Text("Somebody else")));
        Assert.Empty(harness.Recorder.Packets);

        await harness.ApplyAsync(new ClientboundPlayerCombatKillPacket(SelfId, Component.Text("You fell")));
        await harness.ApplyAsync(Health(0));
        Assert.Equal([Request], harness.Recorder.Packets);
    }

    [Fact]
    public async Task TheRequestIsSentBeforeTheHostHearsOfTheDeath()
    {
        ApplierHarness harness = await JoinedAsync(778, showDeathScreen: false);
        int sentAtDeath = -1;
        using IDisposable subscription = harness.Events.Subscribe<Died>(_ => sentAtDeath = harness.Recorder.Packets.Count);

        await harness.ApplyAsync(Health(0));

        Assert.Equal(1, sentAtDeath);
    }

    [Fact]
    public async Task ANewJoinTakesItsOwnDeathScreenSetting()
    {
        ApplierHarness harness = await JoinedAsync(778, showDeathScreen: false);
        await harness.ApplyAsync(Health(0));
        harness.Recorder.Packets.Clear();

        await harness.ApplyAsync(Login(showDeathScreen: false));
        await harness.ApplyAsync(Health(0));
        Assert.Equal([Request], harness.Recorder.Packets);

        await harness.ApplyAsync(Login(showDeathScreen: true));
        Assert.False(harness.State.Self.ImmediateRespawn);
    }

    private static ClientboundSetHealthPacket Health(float health) => new(health, 20, 5);

    private static ClientboundRespawnPacket Respawn() => new(Spawn(), 0, null);

    private static async Task<ApplierHarness> JoinedAsync(int protocol, bool showDeathScreen)
    {
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
        var harness = new ApplierHarness(version!, new ClientFeatures { Physics = true, Entities = true });
        await harness.ApplyAsync(Login(showDeathScreen));
        harness.Recorder.Packets.Clear();
        return harness;
    }

    private static ClientboundLoginPacket Login(bool showDeathScreen) => new(
        PlayerId: SelfId, Hardcore: false, Dimensions: [], MaxPlayers: 20, ViewDistance: 8, SimulationDistance: 8, ReducedDebugInfo: false, ShowDeathScreen: showDeathScreen,
        DoLimitedCrafting: false, SpawnInfo: Spawn(), OnlineMode: false, EnforcesSecureChat: false, Legacy: null);

    private static CommonPlayerSpawnInfo Spawn() => new(
        DimensionTypeId: 0, Dimension: "minecraft:overworld", Seed: 0, GameType: 0, PreviousGameType: -1, IsDebug: false, IsFlat: false, LastDeathDimensionAndPos: null, PortalCooldown: 0, SeaLevel: 63);
}
