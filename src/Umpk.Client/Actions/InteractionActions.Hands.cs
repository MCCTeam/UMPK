using Umpk.Client.Internal;
using Umpk.Client.State;
using Umpk.Game.Items;
using Umpk.Game.Players;
using Umpk.Geometry;
using Umpk.Hosting;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Client.Actions;

public sealed partial class InteractionActions
{
    /// <summary>Releases the item that <see cref="UseItemAsync"/> started to use. This shoots a drawn bow, throws a trident and stops eating or blocking. The server ignores it while no item is in use.</summary>
    /// <exception cref="InvalidOperationException">The client is not connected.</exception>
    public Task ReleaseUseItemAsync(CancellationToken ct = default) =>
        RunHandActionAsync((sink, session) =>
        {
            _services.Self.ItemUse.Stop();
            return SendHandActionAsync(sink, _blockProfile.ReleaseUseAction, session);
        }, ct);

    /// <summary>Drops one item of the selected hotbar stack, or the whole stack. A spectator drops nothing.</summary>
    /// <param name="wholeStack">Whether to drop the whole stack.</param>
    /// <param name="ct">A token that cancels the action before the packet is written.</param>
    /// <exception cref="InvalidOperationException">The client is not connected.</exception>
    public Task DropHeldItemAsync(bool wholeStack = false, CancellationToken ct = default) =>
        RunHandActionAsync(async (sink, session) =>
        {
            if (_services.Self.GameMode == GameMode.Spectator)
                return;
            ItemStack held = HeldItem();
            // From 1.17 the server treats the drop as predicted and never sends the changed slot.
            if (_blockProfile.PredictsDrop && !held.IsEmpty)
                _services.State.Inventory.SetSlot(InventoryState.PlayerWindowId, 36 + _services.Self.HeldSlot, wholeStack || held.Count == 1 ? ItemStack.Empty : held.Grow(-1));
            await SendHandActionAsync(sink, wholeStack ? _blockProfile.DropStackAction : _blockProfile.DropOneAction, session).ConfigureAwait(false);
            if (_blockProfile.DropSendsSwing && !held.IsEmpty)
                await SendSwingAsync(sink, Hand.Main, session).ConfigureAwait(false);
        }, ct);

    /// <summary>Swaps the stacks of the main hand and the offhand. The server answers with both slots. A spectator swaps nothing.</summary>
    /// <exception cref="ActionNotSupportedException">The negotiated version is 1.8, which has no offhand; ask <see cref="ClientActionCapabilities.CanSwapHands"/> to branch instead of catching.</exception>
    /// <exception cref="InvalidOperationException">The client is not connected.</exception>
    public Task SwapHandsAsync(CancellationToken ct = default)
    {
        Require(_services.Capabilities.CanSwapHands, nameof(SwapHandsAsync), EntityPackets.Serverbound.PlayerAction.Id, "1.8 has no offhand.");
        return RunHandActionAsync(async (sink, session) =>
        {
            if (_services.Self.GameMode != GameMode.Spectator)
                await SendHandActionAsync(sink, _blockProfile.SwapHandsAction, session).ConfigureAwait(false);
        }, ct);
    }

    private async Task RunHandActionAsync(Func<IPacketSink, CancellationToken, ValueTask> action, CancellationToken ct)
    {
        CancellationToken session = _services.CurrentSessionCancellation()
            ?? throw new InvalidOperationException("The client is not connected.");
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct, session);
        if (_services.Scheduler.IsCurrent)
            await RunOnLoopAsync().ConfigureAwait(false);
        else
            await _services.Scheduler.InvokeAsync(RunOnLoopAsync, lifetime.Token).ConfigureAwait(false);

        async ValueTask RunOnLoopAsync()
        {
            lifetime.Token.ThrowIfCancellationRequested();
            IPacketSink sink = await PrepareInteractionPacketSinkAsync(session).ConfigureAwait(false);
            await action(sink, session).ConfigureAwait(false);
        }
    }

    private static ValueTask SendHandActionAsync(IPacketSink sink, int action, CancellationToken session) =>
        sink.SendAsync(new ServerboundPlayerActionPacket(action, default, (byte)Direction.Down, 0), session);
}
