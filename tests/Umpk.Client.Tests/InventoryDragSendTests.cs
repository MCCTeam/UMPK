using Microsoft.Extensions.Logging.Abstractions;
using Umpk.Client;
using Umpk.Client.Actions;
using Umpk.Client.Internal;
using Umpk.Client.Tests.Support;
using Umpk.Data.Java;
using Umpk.Game.Inventory;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>A drag travels as QUICK_CRAFT clicks whose button packs the stage and the drag type, <c>stage | type &lt;&lt; 2</c> (vanilla <c>AbstractContainerMenu.getQuickcraftMask</c>). The server resets a drag whose stage does not advance, so a button that carries only the mouse button distributes nothing.</summary>
public sealed class InventoryDragSendTests
{
    [Theory]
    [InlineData(MouseButton.Left, 0, 1, 2)]
    [InlineData(MouseButton.Right, 4, 5, 6)]
    [InlineData(MouseButton.Middle, 8, 9, 10)]
    public async Task DragStages_EncodeTheQuickCraftMask(MouseButton button, int start, int add, int end)
    {
        var recorder = new RecordingSink();
        var state = new ClientState(new ClientFeatures().Normalized());
        state.Inventory.OpenContainer(windowId: 1, slotCount: 63);
        var services = new ClientSessionServices
        {
            Version = JavaVersions.V26_2,
            Options = new ClientOptions(),
            Policies = new ClientPolicies(),
            State = state,
            Wire = new WireIndex(JavaVersions.V26_2),
            Logger = NullLogger.Instance,
            Scheduler = new Umpk.Hosting.ChannelSessionScheduler(),
        };
        var actions = new InventoryActions(recorder, services);

        await actions.ClickAsync(new ClickAction.Drag(DragStage.Start, button));
        await actions.ClickAsync(new ClickAction.Drag(DragStage.Add, button, Slot: 1));
        await actions.ClickAsync(new ClickAction.Drag(DragStage.End, button, Slots: [1]));

        Assert.Equal(
            [start, add, end],
            recorder.Packets.Select(packet => (int)Assert.IsType<ServerboundContainerClickPacket>(packet).Button));
    }
}
