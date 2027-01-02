using Umpk.Client.Actions;
using Umpk.Game.Items;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>Releasing a used item, dropping the held stack and swapping the hands, sent through a framed session. The action numbers are the ordinals of the vanilla enum of each release.</summary>
public sealed partial class ImmediateCarriedItemSynchronizationSessionTests
{
    [Theory]
    [InlineData(47, 5)]
    [InlineData(404, 5)]
    [InlineData(776, 5)]
    [InlineData(777, 6)]
    [InlineData(778, 6)]
    [InlineData(779, 6)]
    public Task ReleasingTheUsedItemSendsTheReleaseAction(int protocol, int action)
        => WithEntityInteraction(protocol, spawnCow: false, async session =>
        {
            int start = session.ObservedOutbound.Count;
            await session.Client.Actions.Interaction.ReleaseUseItemAsync(session.Token);
            await session.Barrier();
            Assert.Equal(action, HandAction(Packets(session, start)));
        });

    [Theory]
    [InlineData(107, 6)]
    [InlineData(404, 6)]
    [InlineData(776, 6)]
    [InlineData(777, 7)]
    [InlineData(778, 8)]
    [InlineData(779, 8)]
    public Task SwappingTheHandsSendsTheSwapAction(int protocol, int action)
        => WithEntityInteraction(protocol, spawnCow: false, async session =>
        {
            Assert.True(session.Client.Capabilities.CanSwapHands);
            int start = session.ObservedOutbound.Count;
            await session.Client.Actions.Interaction.SwapHandsAsync(session.Token);
            await session.Barrier();
            Assert.Equal(action, HandAction(Packets(session, start)));
        });

    [Fact]
    public Task SwappingTheHandsIsNotSupportedOnOneEight()
        => WithEntityInteraction(47, spawnCow: false, async session =>
        {
            Assert.False(session.Client.Capabilities.CanSwapHands);
            await Assert.ThrowsAsync<ActionNotSupportedException>(() => session.Client.Actions.Interaction.SwapHandsAsync(session.Token));
        });

    /// <summary>The client of 1.14 and later removes the dropped items itself, and the one of 1.15 to 26.2 also sends a swing.</summary>
    [Theory]
    [InlineData(47, false, 4, false, false)]
    [InlineData(404, true, 3, false, false)]
    [InlineData(498, false, 4, true, false)]
    [InlineData(578, true, 3, true, true)]
    [InlineData(776, false, 4, true, true)]
    [InlineData(777, false, 5, true, false)]
    [InlineData(777, true, 4, true, false)]
    [InlineData(778, false, 5, true, false)]
    [InlineData(779, true, 4, true, false)]
    public Task DroppingTheHeldStackFollowsTheVanillaClient(int protocol, bool wholeStack, int action, bool predicts, bool swings)
        => WithEntityInteraction(protocol, spawnCow: false, async session =>
        {
            ItemStack before = Held(session);
            Assert.False(before.IsEmpty);
            int start = session.ObservedOutbound.Count;
            await session.Client.Actions.Interaction.DropHeldItemAsync(wholeStack, session.Token);
            await session.Barrier();
            IPacket[] sent = Packets(session, start);
            Assert.Equal(action, HandAction(sent));
            Assert.Equal(swings, sent.OfType<ServerboundSwingPacket>().Any());
            Assert.Empty(sent.OfType<ServerboundPunchPacket>());
            Assert.Equal(predicts ? wholeStack ? 0 : before.Count - 1 : before.Count, Held(session).Count);
        });

    private static ItemStack Held(Support.BlockUseSession session) =>
        session.Client.State.Inventory.PlayerSlots[36 + session.Client.State.Self.HeldSlot];

    private static int HandAction(IPacket[] sent)
    {
        Assert.Equal(Selected, Assert.Single(sent.OfType<ServerboundSetCarriedItemPacket>()).Slot);
        ServerboundPlayerActionPacket packet = Assert.Single(sent.OfType<ServerboundPlayerActionPacket>());
        Assert.Equal((default, (byte)0), (packet.Position, packet.Direction));
        return packet.Action;
    }
}
