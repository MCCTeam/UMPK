using Umpk.Client.Tests.Support;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>From 1.21.4 <c>ServerGamePacketListenerImpl</c> ignores block, item and entity actions until it handles <c>player_loaded</c>, so a caller needs to see when that packet has left.</summary>
public sealed class PlayerLoadedStateTests
{
    [Theory]
    [InlineData(47, 0)]
    [InlineData(768, 0)]
    [InlineData(769, 1)]
    [InlineData(774, 1)]
    [InlineData(777, 1)]
    [InlineData(778, 1)]
    [InlineData(779, 1)]
    public async Task ThePlayerIsLoadedOnceTheAnnouncementLeft(int protocol, int announcements)
    {
        await using BlockUseSession session = await BlockUseSession.Create(protocol, "stone", terrain: false);
        await session.Tick();
        bool waitsForTerrain = protocol != 768;
        Assert.Equal(!waitsForTerrain, session.Client.State.Self.IsLoaded);

        await session.Terrain();
        Assert.Equal(!waitsForTerrain, session.Client.State.Self.IsLoaded);
        await session.Barrier();
        Assert.DoesNotContain(session.ObservedOutbound, packet => packet is ServerboundPlayerLoadedPacket);

        await session.Tick();
        Assert.True(session.Client.State.Self.IsLoaded);
        await session.Barrier();
        Assert.Equal(announcements, session.ObservedOutbound.Count(packet => packet is ServerboundPlayerLoadedPacket));
    }

    [Theory]
    [InlineData(765)]
    [InlineData(774)]
    [InlineData(779)]
    public async Task ARespawnStartsANewLoadingPhase(int protocol)
    {
        await using BlockUseSession session = await BlockUseSession.Create(protocol, "stone");
        await session.Tick();
        Assert.True(session.Client.State.Self.IsLoaded);

        await session.Respawn();

        Assert.False(session.Client.State.Self.IsLoaded);
    }
}
