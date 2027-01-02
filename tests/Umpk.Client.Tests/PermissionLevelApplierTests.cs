using Umpk.Client.Events;
using Umpk.Client.Tests.Support;
using Umpk.Data.Java;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>The server states the player's permission level with entity events 24 to 28. The level belongs to the player object, which the client replaces on a respawn.</summary>
public sealed class PermissionLevelApplierTests
{
    private const int PlayerId = 42;

    private static readonly CommonPlayerSpawnInfo Spawn = new(0, "minecraft:overworld", 0, 0, -1, false, false, null, 0, 63);

    [Theory]
    [InlineData(107, true)]
    [InlineData(340, true)]
    [InlineData(767, true)]
    [InlineData(774, true)]
    [InlineData(779, true)]
    [InlineData(779, false)]
    public async Task TheOwnEntityEvent_SetsTheLevel(int protocol, bool tracksEntities)
    {
        ApplierHarness harness = Harness(protocol, tracksEntities);
        harness.State.Self.EntityId = PlayerId;
        Assert.Equal(0, harness.State.Self.PermissionLevel);

        foreach (int level in (int[])[1, 2, 3, 4, 0, 4])
        {
            await harness.ApplyAsync(new ClientboundEntityEventPacket(PlayerId, (sbyte)(24 + level)));
            Assert.Equal(level, harness.State.Self.PermissionLevel);
        }

        await harness.ApplyAsync(new ClientboundEntityEventPacket(PlayerId, 23));
        await harness.ApplyAsync(new ClientboundEntityEventPacket(PlayerId, 29));
        await harness.ApplyAsync(new ClientboundEntityEventPacket(PlayerId + 1, 24));
        Assert.Equal(4, harness.State.Self.PermissionLevel);
    }

    [Fact]
    public async Task TheEvent_IsStillPublished()
    {
        ApplierHarness harness = Harness(779, tracksEntities: true);
        harness.State.Self.EntityId = PlayerId;
        var published = new List<EntityStatusChanged>();
        using IDisposable subscription = harness.Events.Subscribe<EntityStatusChanged>(published.Add);

        await harness.ApplyAsync(new ClientboundEntityEventPacket(PlayerId, 26));

        Assert.Equal([new EntityStatusChanged(PlayerId, 26)], published);
    }

    [Fact]
    public async Task ANewPlayer_StartsWithoutPermissions_AndARepeatedJoinKeepsThePlayer()
    {
        ApplierHarness harness = Harness(779, tracksEntities: true);
        await harness.ApplyAsync(Join());
        await harness.ApplyAsync(new ClientboundEntityEventPacket(PlayerId, 28));

        await harness.ApplyAsync(Join());
        Assert.Equal(4, harness.State.Self.PermissionLevel);

        await harness.ApplyAsync(new ClientboundRespawnPacket(Spawn, DataToKeep: 3, Legacy: null));
        Assert.Equal(0, harness.State.Self.PermissionLevel);

        await harness.ApplyAsync(new ClientboundEntityEventPacket(PlayerId, 28));
        harness.State.ResetForConfigurationReentry();
        await harness.ApplyAsync(Join());
        Assert.Equal(0, harness.State.Self.PermissionLevel);
    }

    private static ClientboundLoginPacket Join() =>
        new(PlayerId, false, ["minecraft:overworld"], 20, 8, 8, false, true, false, Spawn, false, false, null);

    private static ApplierHarness Harness(int protocol, bool tracksEntities)
    {
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
        var harness = new ApplierHarness(version!, new ClientFeatures { Entities = tracksEntities });
        harness.State.Registries = JavaGameData.Registries(protocol);
        return harness;
    }
}
