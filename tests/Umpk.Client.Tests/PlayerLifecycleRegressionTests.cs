using Umpk.Client.Tests.Support;
using Umpk.Data.Java;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>The hermetic form of faults that <c>PlayerLifecycleLiveTests</c> found against vanilla servers.</summary>
public sealed class PlayerLifecycleRegressionTests
{
    /// <summary>A server with the daylight cycle off sends the day time negated, and vanilla <c>ClientLevel.setDayTime</c> takes the absolute value.</summary>
    [Fact]
    public async Task FrozenDayTime_IsReportedAsItsAbsoluteValue()
    {
        var harness = new ApplierHarness(JavaVersions.V1_21_1);
        var spawn = new CommonPlayerSpawnInfo(
            DimensionTypeId: 0, Dimension: "minecraft:overworld", Seed: 0, GameType: 0, PreviousGameType: -1,
            IsDebug: false, IsFlat: false, LastDeathDimensionAndPos: null, PortalCooldown: 0, SeaLevel: 63);
        await harness.ApplyAsync(new ClientboundLoginPacket(
            PlayerId: 1, Hardcore: false, Dimensions: ["minecraft:overworld"], MaxPlayers: 20,
            ViewDistance: 8, SimulationDistance: 8, ReducedDebugInfo: false, ShowDeathScreen: true,
            DoLimitedCrafting: false, SpawnInfo: spawn, OnlineMode: false, EnforcesSecureChat: false, Legacy: null));

        await harness.ApplyAsync(new ClientboundSetTimePacket(1000, -13000, false, []));

        Assert.Equal(13000, harness.State.World.TimeOfDay);
    }

    /// <summary>Protocol 47 decodes the display slot into its own record, which has to reach the scoreboard like the later one.</summary>
    [Fact]
    public async Task LegacyDisplayObjective_SetsTheSidebar()
    {
        var harness = new ApplierHarness(JavaVersions.V1_8);

        await harness.ApplyAsync(new ClientboundLegacyDisplayObjectivePacket(1, "side"));

        Assert.True(harness.State.Scoreboard.TryGetDisplay(Umpk.Game.Scoreboard.DisplaySlot.Sidebar, out string? shown));
        Assert.Equal("side", shown);
    }
}
