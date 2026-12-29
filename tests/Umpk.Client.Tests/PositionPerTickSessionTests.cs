using Umpk.Client.Tests.Support;
using Umpk.Geometry;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.Client.Tests;

using Session = Support.BlockUseSession;

/// <summary>The 26.3 server disconnects a client that sends a second position before <c>client_tick_end</c> (<c>ServerGamePacketListenerImpl.receivedPositionThisTick</c>). 26.2 has no such rule. These sessions count the positions between two tick-end markers on the wire.</summary>
public sealed class PositionPerTickSessionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RepeatedRequestsShareTheOnePositionOfTheTick(bool physics)
    {
        await using Session session = await Session.Create(777, "stone", physics: physics);
        int start = session.ObservedOutbound.Count;

        for (int i = 0; i < 3; i++)
            await session.Client.Actions.Movement.SendPositionAsync(session.Token);
        await session.Barrier();
        Assert.Empty(Positions(session, start));

        await session.Tick();
        await session.Barrier();
        Vec3d expected = session.Client.State.Self.Position;
        Assert.Equal(expected, Assert.Single(Positions(session, start)) switch
        {
            ServerboundMovePlayerPosPacket sent => new Vec3d(sent.X, sent.Y, sent.Z),
            ServerboundMovePlayerPosRotPacket sent => new Vec3d(sent.X, sent.Y, sent.Z),
            IPacket other => throw new Xunit.Sdk.XunitException($"unexpected {other.Type.Id}"),
        });
        AssertAtMostOnePositionPerTick(session, start);

        await session.Tick();
        await session.Barrier();
        Assert.Single(Positions(session, start));
    }

    [Fact]
    public async Task ARequestJoinsTheMovementThatTheTickReportsAnyway()
    {
        await using Session session = await Session.Create(777, "stone", physics: true);
        int start = session.ObservedOutbound.Count;

        for (int tick = 0; tick < 25; tick++)
        {
            await session.Client.Actions.Movement.SendPositionAsync(session.Token);
            await session.Tick();
            await session.Client.Actions.Movement.SendPositionAsync(session.Token);
        }

        await session.Tick();
        await session.Barrier();
        Assert.Equal(26, Positions(session, start).Length);
        AssertAtMostOnePositionPerTick(session, start);
    }

    [Theory]
    [InlineData(47)]
    [InlineData(107)]
    [InlineData(769)]
    [InlineData(776)]
    public async Task EarlierVersionsStillSendEachRequestAtOnce(int protocol)
    {
        await using Session session = await Session.Create(protocol, "stone");
        int start = session.ObservedOutbound.Count;

        for (int i = 0; i < 3; i++)
            await session.Client.Actions.Movement.SendPositionAsync(session.Token);
        await session.Barrier();

        Assert.Equal(3, Positions(session, start).Length);
    }

    [Fact]
    public async Task ARequestDoesNotSurviveTheSessionAndFailsWithoutOne()
    {
        await using Session session = await Session.Create(777, "stone");
        await session.Client.Actions.Movement.SendPositionAsync(session.Token);
        await session.Client.DisconnectAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => session.Client.Actions.Movement.SendPositionAsync(session.Token));

        // The next session's own setup asserts that its first tick sends nothing.
        await session.Restart("stone");
    }

    [Fact]
    public async Task ACancelledRequestSendsNothing()
    {
        await using Session session = await Session.Create(777, "stone");
        int start = session.ObservedOutbound.Count;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.Client.Actions.Movement.SendPositionAsync(new CancellationToken(canceled: true)));
        await session.Tick();
        await session.Barrier();

        Assert.Empty(Positions(session, start));
    }

    private static bool IsPosition(IPacket packet) => packet is ServerboundMovePlayerPosPacket or ServerboundMovePlayerPosRotPacket;

    private static IPacket[] Positions(Session session, int start) => session.ObservedOutbound.Skip(start).Where(IsPosition).ToArray();

    private static void AssertAtMostOnePositionPerTick(Session session, int start)
    {
        int positions = 0;
        int ticks = 0;
        foreach (IPacket packet in session.ObservedOutbound.Skip(start))
        {
            if (packet is ServerboundClientTickEndPacket)
            {
                ticks++;
                positions = 0;
            }
            else if (IsPosition(packet))
            {
                Assert.True(++positions == 1, $"a second position packet preceded tick end {ticks}");
            }
        }

        Assert.True(ticks > 0, "the session recorded no tick-end marker");
    }
}
