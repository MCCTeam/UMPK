---
title: "Inventory and resource packs"
description: "Read inventory state safely, send container actions, and choose an explicit resource-pack policy."
sidebar:
  order: 4
---

UMPK tracks inventory and containers as packets arrive. It also sends container actions through a local prediction model. Read state through snapshots when code runs outside the session loop. Make a resource-pack decision before a server asks for one.

## Read inventory state

`client.Snapshots` runs the read on the session loop and returns an immutable value. Use it from UI, background work, or an event handler that hands work to another task.

```csharp
using Umpk.Client.Snapshots;

PlayerInventorySnapshot inventory = await client.Snapshots.PlayerInventoryAsync(ct);
Console.WriteLine($"Held slot: {inventory.HeldSlot}");
Console.WriteLine($"Held item: {inventory.HeldItem}");

OpenContainerSnapshot? container = await client.Snapshots.OpenContainerAsync(ct);
if (container is not null)
{
    Console.WriteLine($"Open window: {container.WindowId}");
    Console.WriteLine($"Slots: {container.Slots.Count}");
}
```

`OpenContainerAsync` returns `null` when only the player inventory is open. `PlayerInventoryAsync`, `OpenContainerAsync`, `CursorAsync`, and `HeldItemAsync` need the inventory feature. They throw `FeatureDisabledException` if you disabled it in `ConfigureFeatures`.

Do not enumerate `client.State.Inventory` from another thread when you need a consistent view. Packet application changes that state on the session loop.

## Respond to container changes

Subscribe before the action that can open a container. Keep the handler short because event handlers run on the session loop.

```csharp
using Umpk.Client.Events;

using IDisposable opened = client.Events.Subscribe<ContainerOpened>(opened =>
    Console.WriteLine($"Container {opened.WindowId} opened."));

using IDisposable corrected = client.Events.Subscribe<PredictionCorrected>(corrected =>
    Console.WriteLine($"Server corrected window {corrected.WindowId} at state {corrected.StateId}."));
```

`ContainerContentChanged` reports a slot or full-content update. `ContainerClosed` reports a close. `PredictionCorrected` means an authoritative server update contradicted an optimistic click. Read a new snapshot after that event. Do not keep the old predicted result as your source of truth.

## Select and move items

Hotbar slots use indices 0 through 8. Container-click slots use the active window's menu indices. Those index spaces are different.

```csharp
using Umpk.Game.Inventory;

await client.Actions.Inventory.SelectHeldSlotAsync(2, ct);

// Shift-click slot 13 in the active container.
ClickResult result = await client.Actions.Inventory.QuickMoveAsync(13, ct);
Console.WriteLine($"Changed slots: {result.ChangedSlots.Count}");

// Pick up or place with the primary button.
await client.Actions.Inventory.ClickAsync(
    new ClickAction.Pickup(Slot: 13, Button: MouseButton.Left), ct);
```

`ClickAsync` predicts the cursor and changed slots, then sends them with the action. The server remains the authority. It can accept the prediction, replace it, or reject it. Use a new snapshot after a click when later decisions depend on the result.

The prediction follows the rules of the open vanilla menu and of the connected version: which items a slot accepts, how many it holds, and where a shift-click sends a stack. `result.TouchedServerAuthoritativeSlot` is `true` when the prediction is incomplete because it depends on data that the server does not send. The client then leaves the slots as they are, or changes only the part that it knows, and the server sends the rest. Wait for `ContainerContentChanged` before you read the result of such a click. These clicks are not fully predicted:

| Window | Click |
|---|---|
| Furnace, blast furnace, and smoker | A shift-click on fuel or on any other item that is not a known smelting input. Before 1.21.2 the smelting inputs are not known either. |
| Brewing stand | A shift-click on an ingredient before 1.13. |
| Crafting grid and crafting table | Any click that changes the grid, through 1.11.2. Taking a result that empties a part of the grid or leaves a remainder, such as a bucket. |
| Anvil | Taking a result while the second slot holds a stack of several items. From 1.21.2, taking any result that used a second item. |
| Smithing table | A shift-click before 1.21.2, and a result that leaves all inputs filled. |
| Stonecutter | A shift-click on an input before 26.3. |
| Loom and cartography table | A result that leaves all inputs filled. Before 1.16, any cartography result. |
| Merchant | Any click that changes the payment, through 1.16.5. Taking a result. |
| Horse, donkey, llama, and nautilus | The saddle and armor slots. |
| Lectern | Placing a book through the window. |
| Any window | A bundle that takes or gives items, and an item that only some entities can wear. |

A server with its own recipes, tags, or menus can still correct a complete prediction. A menu type that the client does not know uses a generic layout.

Through 1.16.5 a server that accepts a click does not send the slots that the click changed. A result slot that the server fills after you change an input can therefore stay empty in the client until the next full window update. The result is there on the server, and a shift-click on the slot still takes it. The result of a crafting grid always arrives: later versions send it on their own, and through 1.11.2 the client asks for the whole window after a click that changes the grid. The result of a trade arrives too, because through 1.16.5 the client asks for the whole window after a click that changes the payment.

To ask for the whole window the client lets the server reject the click. Through 1.16.5 the server ignores every click between the rejection and its acknowledgement, so after an incomplete prediction the next `ClickAsync`, `ClickContainerButtonAsync`, or recipe placement waits for the window first. The wait ends after `ClientOptions.ActionTimeout` at the latest. A call from the session loop cannot wait.

`ClickAsync` throws `InvalidOperationException` for a shift-click on a filled slot of a lectern window from 1.14 to 1.18.2, because that click makes the vanilla server loop forever.

For the player window, slots 36 through 44 are the hotbar and slot 45 is the offhand. Do not pass a hotbar index to `CreativeSetSlotAsync`. That method takes player-window indices, not hotbar indices.

## Drop, swap, and release the held item

These actions need no open window. They follow the drop key, the swap key, and the release of the use button.

```csharp
await client.Actions.Interaction.DropHeldItemAsync(ct: ct);                   // one item
await client.Actions.Interaction.DropHeldItemAsync(wholeStack: true, ct);     // the whole stack

if (client.Capabilities.CanSwapHands)                                         // false on 1.8
    await client.Actions.Interaction.SwapHandsAsync(ct);

// Draw a bow for a second, then shoot.
await client.Actions.Interaction.UseItemAsync(ct: ct);
await Task.Delay(TimeSpan.FromSeconds(1), ct);
await client.Actions.Interaction.ReleaseUseItemAsync(ct);
```

## Choose version-dependent actions

Some actions use different packet forms on different Java versions. Check `client.Capabilities` before you send an optional action.

```csharp
if (client.Capabilities.CanRenameItem)
{
    await client.Actions.Inventory.RenameItemAsync("Survey kit", ct);
}

if (client.Capabilities.CanPlaceRecipeByName)
{
    await client.Actions.Inventory.PlaceRecipeByNameAsync(
        Umpk.Identifier.Minecraft("stick"), ct: ct);
}
```

`CanRenameItem` covers both the legacy plugin-channel route and the modern packet route. Recipe placement has two separate capability properties because the server takes the recipe as an identifier on 1.13 through 1.21.1, and as a number on 1.12.1, 1.12.2 and from 1.21.2. `PlaceRecipeAsync` sends the number: the crafting-manager id from `State.Recipes.UnlockedRecipeIds` on 1.12.1 and 1.12.2, and the recipe display id from 1.21.2. Use the matching action. Do not branch on a protocol number in application code.

`EditBookAsync`, `SelectTradeAsync`, and `UpdateSignAsync` work on every version. Before 1.16.4 the server edits the book in the player's hand, so select the book's hotbar slot first. Through 1.16.5 `EditBookAsync` sends the tracked book, and it throws `InvalidOperationException` when the slot holds no writable book.

## Close the container

Call `CloseAsync` after you finish with an open container. The method sends the close packet and clears the local open-container state.

```csharp
await client.Actions.Inventory.CloseAsync(ct);
```

This does not disconnect the client. Use `DisconnectAsync(CancellationToken.None)` for a clean session shutdown.

## Handle resource packs deliberately

The default policy is `ResourcePackPolicy.Decline`. It declines every server resource pack and avoids downloading network content without a host decision.

You can construct `ResourcePackPolicy` with a request callback when your application processes packs itself. The callback runs on the session loop. It must return promptly. Return a response only when your host can meet the claim it reports.

To download and retain verified bytes, opt in to the built-in bounded downloader:

```csharp
.ConfigurePolicies(p => p.ResourcePack = ResourcePackPolicy.Configure(new()
{
    Accept = true,
    Download = true,
    Cache = true,
    CacheDirectory = "/var/lib/my-bot/resource-packs",
    MaxDownloadBytes = 64L * 1024 * 1024,
}))
```

The downloader accepts only HTTP or HTTPS URLs. It enforces `MaxDownloadBytes`, checks a supplied SHA-1 hash, and writes a verified cache file atomically. It reports `Downloaded`. It never reports `SuccessfullyLoaded` because UMPK does not render textures, sounds, or other visual assets.

`ResourcePackPolicy.Accept` reports `SuccessfullyLoaded` without downloading or applying a pack. Use it only when your application itself loads the pack and can make that claim truthfully.

## Next

- [A minimal bot](../getting-started/minimal-bot.md) shows the connection lifecycle around these APIs.
- [Movement and pathfinding](movement-and-pathfinding.md) covers navigation after the player has spawned.
- [Limitations](../reference/limitations.md#resource-packs-are-downloaded-not-rendered) states the headless-client boundary in full.
