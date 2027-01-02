using Microsoft.Extensions.Logging.Abstractions;
using Umpk.Client;
using Umpk.Client.Actions;
using Umpk.Client.Internal;
using Umpk.Client.Tests.Support;
using Umpk.Data.Java;
using Umpk.Game.Inventory;
using Umpk.Game.Items;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>Up to 1.16.5 a click carries the stack vanilla's <c>AbstractContainerMenu.doClick</c> returns, and the server rejects the transaction when it differs. Only PICKUP returns the clicked stack; QUICK_MOVE returns empty once the whole source stack has moved, and SWAP, CLONE, THROW and PICKUP_ALL always return empty. Until the client answers a rejection the server ignores further clicks and buttons.</summary>
public sealed class InventoryLegacyClickedItemTests
{
    public static TheoryData<ClickAction> ClicksThatCarryNoStack() => new()
    {
        new ClickAction.QuickMove(0, MouseButton.Left),
        new ClickAction.Swap(0, 0),
        new ClickAction.CloneSlot(0),
        new ClickAction.Throw(0, true),
        new ClickAction.PickupAll(0),
    };

    [Theory]
    [MemberData(nameof(ClicksThatCarryNoStack))]
    public async Task ClickCarriesTheStackVanillaReturns(ClickAction action)
    {
        var recorder = new RecordingSink();
        var state = new ClientState(new ClientFeatures().Normalized());
        state.Inventory.OpenContainer(windowId: 1, slotCount: 63);
        state.Inventory.SetSlot(1, 0, TestItems.Stone(10));
        var services = new ClientSessionServices
        {
            Version = JavaVersions.V1_16_5,
            Options = new ClientOptions(),
            Policies = new ClientPolicies(),
            State = state,
            Wire = new WireIndex(JavaVersions.V1_16_5),
            Logger = NullLogger.Instance,
            Scheduler = new Umpk.Hosting.ChannelSessionScheduler(),
        };

        await new InventoryActions(recorder, services).ClickAsync(action);

        ServerboundContainerClickPacket sent = Assert.IsType<ServerboundContainerClickPacket>(Assert.Single(recorder.Packets));
        Assert.Equal(ItemStack.Empty, sent.LegacyClickedItem);
    }
}
