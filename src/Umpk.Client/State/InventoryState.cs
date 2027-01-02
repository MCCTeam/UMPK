using Umpk.Game.Inventory;
using Umpk.Game.Items;
using Umpk.Game.Registries;
using Umpk.Text;

namespace Umpk.Client.State;

/// <summary>The tracked inventory state: the player inventory (window 0), the currently open container (if any), the cursor item, and the state-id bookkeeping the click pipeline uses for prediction and reconciliation. Mutated on the session loop by inventory appliers and the click pipeline.</summary>
public sealed class InventoryState
{
    /// <summary>The default player-inventory window id.</summary>
    public const int PlayerWindowId = 0;

    // AbstractContainerMenu revisions are incremented in a 15-bit ring. Comparing ordinary integers breaks at 32767 -> 0, so causal comparisons use the same ring and its unambiguous half-range.
    private const int StateIdMask = 0x7FFF;
    private const int StateIdHalfRange = 0x4000;

    private static readonly Identifier CrafterMenuId = Identifier.Minecraft("crafter_3x3");

    private ItemStack[] _playerSlots = CreateEmpty(46);
    private ItemStack[]? _containerSlots;
    private PendingClickPrediction? _pending;
    private PendingResync? _resync;
    private readonly Dictionary<int, int> _properties = [];
    private HashSet<int>? _unavailablePlayerSlots;
    private HashSet<int>? _unavailableContainerSlots;
    private bool _unavailableCursor;
    private bool _containerShapeObserved;
    private bool _unavailableContainerShape;

    /// <summary>The id of the currently open container, or 0 for the player inventory.</summary>
    public int OpenWindowId { get; internal set; }

    /// <summary>The open container's menu-type network registry id (the id-numbered <c>minecraft:menu</c> entry), or -1 when no non-player container is open OR when the version predates the menu registry: 1.8-1.13.2 name the window with a string instead, carried by <see cref="OpenContainerLegacyWindowType"/>. Prefer <see cref="OpenContainerMenuType"/>, which resolves both eras to a single handle.</summary>
    public int OpenContainerMenuTypeId { get; internal set; } = -1;

    /// <summary>The open container's raw pre-1.14 window-type string ("minecraft:chest", "EntityHorse", ...), or null on 1.14+ and when no container is open. It is the authoritative wire key on that era and stays available even when <see cref="OpenContainerMenuType"/> could not name the window.</summary>
    public string? OpenContainerLegacyWindowType { get; internal set; }

    /// <summary>The open container's resolved <c>minecraft:menu</c> entry, or null when no container is open or the kind could not be named. This is the semantic container type: its <see cref="Umpk.Game.Registries.RegistryEntry{T}.Id"/> is a stable identifier (<c>minecraft:furnace</c>, <c>minecraft:generic_9x3</c>, ...) meaning the same thing on every supported version, so a consumer can switch on the kind instead of inferring it from the slot count and the presence of properties. Resolved from the numeric menu id on 1.14+ and from the window-type string before that.</summary>
    public RegistryEntry<MenuTypeDefinition>? OpenContainerMenuType { get; internal set; }

    /// <summary>Whether the open container is the inventory of a mount, which no menu type names.</summary>
    internal bool IsMountOpen { get; private set; }

    /// <summary>The open container's title component, or null when no non-player container is open.</summary>
    public Component? OpenContainerTitle { get; internal set; }

    /// <summary>Whether a non-player container is currently open.</summary>
    public bool HasOpenContainer => OpenWindowId != PlayerWindowId && _containerSlots is not null;

    /// <summary>The last authoritative state id for the open window (or player inventory).</summary>
    public int StateId { get; internal set; }

    /// <summary>The cursor (carried) item.</summary>
    public ItemStack Cursor { get; internal set; } = ItemStack.Empty;

    /// <summary>The number of slots in the currently active window.</summary>
    public int ActiveSlotCount => HasOpenContainer ? _containerSlots!.Length : _playerSlots.Length;

    /// <summary>The player inventory slot contents (46 slots on modern versions).</summary>
    public IReadOnlyList<ItemStack> PlayerSlots => _playerSlots;

    /// <summary>The open container's slot contents, when a container is open.</summary>
    public IReadOnlyList<ItemStack>? ContainerSlots => _containerSlots;

    /// <summary>Merchant/villager trade offers attached to the open window, when it is a merchant.</summary>
    public MerchantOffers? Trades { get; internal set; }

    /// <summary>The open window's typed properties (furnace progress, enchant levels, ...) keyed by id.</summary>
    public IReadOnlyDictionary<int, int> Properties => _properties;

    /// <summary>Whether an optimistic click prediction is awaiting authoritative reconciliation.</summary>
    internal bool HasPendingPrediction => _pending is not null;

    // These masks record a known decode loss. They do not change the existing initial empty-inventory or cached-read contracts.
    internal bool IsPlayerSlotAvailable(int index) => IsSlotAvailable(PlayerWindowId, index);

    internal bool IsCursorAvailable => !_unavailableCursor;

    internal bool IsActiveSnapshotAvailable => !_unavailableCursor &&
        (!HasOpenContainer || !_unavailableContainerShape) &&
        (HasOpenContainer ? _unavailableContainerSlots : _unavailablePlayerSlots) is not { Count: > 0 };

    internal bool IsSlotAvailable(int windowId, int index)
    {
        ItemStack[]? slots = SlotsFor(windowId);
        return slots is not null && index >= 0 && index < slots.Length &&
            (windowId == PlayerWindowId ? _unavailablePlayerSlots : _unavailableContainerSlots)?.Contains(index) is not true;
    }

    /// <summary>Reads a slot from the active window.</summary>
    public ItemStack GetSlot(int index)
    {
        ItemStack[] target = HasOpenContainer ? _containerSlots! : _playerSlots;
        return index >= 0 && index < target.Length ? target[index] : ItemStack.Empty;
    }

    /// <summary>The backing array a window id addresses, or null when that window is not tracked.</summary>
    private ItemStack[]? SlotsFor(int windowId)
    {
        if (windowId == PlayerWindowId)
            return _playerSlots;

        return windowId == OpenWindowId && _containerSlots is not null ? _containerSlots : null;
    }

    /// <summary>Writes one slot addressed by window id (the id-routed model). A player-window update always targets the player array, even while a container is open, so item pickups and off-screen inventory changes never clobber the open container view.</summary>
    internal void SetSlot(int windowId, int index, ItemStack item)
    {
        ItemStack[]? target = SlotsFor(windowId);
        if (target is not null && index >= 0 && index < target.Length)
        {
            target[index] = item;
            if (windowId == PlayerWindowId)
                SyncOpenContainerSlotsFromPlayer(index);
            else if (windowId == OpenWindowId)
                SyncPlayerSlotsFromOpenContainer(index);

        }
    }

    internal void SetAuthoritativeSlot(int windowId, int index, ItemStack item)
    {
        if (SlotsFor(windowId) is not { } slots || index < 0 || index >= slots.Length)
            return;
        SetSlot(windowId, index, item);
        RebaseAuthoritativePlayerAlias(windowId, index, item);
        MarkSlotAvailable(windowId, index);
    }

    internal void MarkSlotUnavailable(int windowId, int index)
    {
        if (SlotsFor(windowId) is not { } slots)
            return;
        if (windowId == OpenWindowId && windowId != PlayerWindowId &&
            (!_containerShapeObserved || index < 0 || index >= slots.Length))
        {
            // OpenScreen has provisional storage until a content snapshot arrives. An unresolved menu slot can belong to any of its player-tail aliases.
            _unavailableContainerShape = true;
            MarkPlayerTailUnavailable();
            _pending = null;
        }
        if (index < 0 || index >= slots.Length)
            return;
        bool affectsActive = windowId == OpenWindowId;
        if (windowId == PlayerWindowId)
        {
            (_unavailablePlayerSlots ??= []).Add(index);
            if (TryContainerAlias(index, out int containerSlot))
            {
                (_unavailableContainerSlots ??= []).Add(containerSlot);
                affectsActive = true;
            }
            else if (HasOpenContainer && !_containerShapeObserved && index is >= 9 and <= 44)
            {
                _unavailableContainerShape = true;
                affectsActive = true;
            }
        }
        else
        {
            (_unavailableContainerSlots ??= []).Add(index);
            if (TryPlayerAlias(index, out int playerSlot))
                (_unavailablePlayerSlots ??= []).Add(playerSlot);
        }
        if (affectsActive)
            _pending = null;
    }

    internal void MarkContentsUnavailable(int windowId, int? itemCount = null)
    {
        if (SlotsFor(windowId) is not { } slots)
            return;
        if (windowId == OpenWindowId && windowId != PlayerWindowId &&
            (!_containerShapeObserved || itemCount is int count && count != slots.Length))
        {
            _unavailableContainerShape = true;
            MarkPlayerTailUnavailable();
            _pending = null;
        }
        for (int index = 0; index < slots.Length; index++)
            MarkSlotUnavailable(windowId, index);
        if (windowId == OpenWindowId)
            MarkCursorUnavailable();
    }

    private void MarkPlayerTailUnavailable()
    {
        for (int index = 9; index < 45 && index < _playerSlots.Length; index++)
            (_unavailablePlayerSlots ??= []).Add(index);
    }

    internal void MarkCursorUnavailable()
    {
        _unavailableCursor = true;
        _pending = null;
    }

    private void MarkSlotAvailable(int windowId, int index)
    {
        if (SlotsFor(windowId) is not { } slots || index < 0 || index >= slots.Length)
            return;
        if (windowId == PlayerWindowId)
        {
            _unavailablePlayerSlots?.Remove(index);
            if (TryContainerAlias(index, out int containerSlot))
                _unavailableContainerSlots?.Remove(containerSlot);
        }
        else
        {
            _unavailableContainerSlots?.Remove(index);
            if (TryPlayerAlias(index, out int playerSlot))
                _unavailablePlayerSlots?.Remove(playerSlot);
        }
    }

    private void MarkContentsAvailable(int windowId, int count)
    {
        if (windowId == PlayerWindowId)
            _unavailablePlayerSlots?.Clear();
        else if (windowId == OpenWindowId)
        {
            _unavailableContainerSlots?.Clear();
            _containerShapeObserved = true;
            _unavailableContainerShape = false;
        }
        for (int index = 0; index < count; index++)
            MarkSlotAvailable(windowId, index);
    }

    /// <summary>Replaces a window's full contents addressed by window id (the id-routed model).</summary>
    internal void ReplaceContents(int windowId, IReadOnlyList<ItemStack> items)
    {
        var next = new ItemStack[items.Count];
        for (int i = 0; i < items.Count; i++)
            next[i] = items[i];

        if (windowId == PlayerWindowId)
        {
            _playerSlots = next;
            SyncOpenContainerSlotsFromPlayer();
        }
        else if (windowId == OpenWindowId && _containerSlots is not null)
        {
            _containerSlots = next;
            SyncPlayerSlotsFromOpenContainer();
        }
    }

    /// <summary>Records or updates a container property. Properties reset when a window opens/closes.</summary>
    internal void SetProperty(int propertyId, int value) => _properties[propertyId] = value;

    /// <summary>The end of the exchange that a click with an incomplete prediction started, or a completed task. Through 1.16.5 the server ignores clicks, buttons and recipe placements from its rejection of a click until the acknowledgement, so the next one has to wait for this.</summary>
    internal Task Resync => _resync?.Done.Task ?? Task.CompletedTask;

    /// <summary>Notes a click that the server will reject and answer with the whole window.</summary>
    internal void ExpectResync(int windowId, short actionNumber)
    {
        EndResync();
        _resync = new PendingResync(windowId, actionNumber);
    }

    /// <summary>Notes the server's rejection of a click. The window follows, and then the cursor, which ends the exchange.</summary>
    internal void ObserveRejection(int windowId, short actionNumber)
    {
        if (_resync is { } resync && resync.WindowId == windowId && resync.ActionNumber == actionNumber)
            resync.Rejected = true;
    }

    internal void EndResync()
    {
        PendingResync? resync = _resync;
        _resync = null;
        resync?.Done.TrySetResult();
    }

    internal void OpenContainer(
        int windowId,
        int slotCount,
        int menuTypeId = -1,
        Component? title = null,
        string? legacyWindowType = null,
        RegistryEntry<MenuTypeDefinition>? menuType = null,
        bool isMount = false)
    {
        EndResync();
        OpenWindowId = windowId;
        IsMountOpen = isMount;
        OpenContainerMenuTypeId = menuTypeId;
        OpenContainerLegacyWindowType = legacyWindowType;
        OpenContainerMenuType = menuType;
        OpenContainerTitle = title;
        _containerSlots = CreateEmpty(slotCount);
        _unavailableContainerSlots = null;
        _containerShapeObserved = false;
        _unavailableContainerShape = false;
        SyncOpenContainerSlotsFromPlayer();
        if (_unavailablePlayerSlots is { } unavailable)
        {
            foreach (int playerSlot in unavailable)
            {
                if (TryContainerAlias(playerSlot, out int containerSlot))
                    (_unavailableContainerSlots ??= []).Add(containerSlot);
                else if (playerSlot is >= 9 and <= 44)
                    _unavailableContainerShape = true;
            }
        }
        _pending = null;
        _properties.Clear();
        Trades = null;
    }

    internal void CloseContainer()
    {
        EndResync();
        OpenWindowId = PlayerWindowId;
        IsMountOpen = false;
        OpenContainerMenuTypeId = -1;
        OpenContainerLegacyWindowType = null;
        OpenContainerMenuType = null;
        OpenContainerTitle = null;
        _containerSlots = null;
        _unavailableContainerSlots = null;
        _containerShapeObserved = false;
        _unavailableContainerShape = false;
        Cursor = ItemStack.Empty;
        _pending = null;
        _properties.Clear();
        Trades = null;
    }

    /// <summary>Closes any open container and empties the player inventory, cursor, and state id. Login creates a fresh player inventory, which the server then refills. Keeping the old slots would leave items the player no longer holds visible until each slot happened to be overwritten.</summary>
    internal void Clear()
    {
        CloseContainer();
        _playerSlots = CreateEmpty(46);
        _unavailablePlayerSlots = null;
        _unavailableCursor = false;
        StateId = 0;
    }

    /// <summary>Builds a snapshot of the active window for the click simulator.</summary>
    internal ContainerSnapshot CaptureActiveSnapshot()
    {
        if (!IsActiveSnapshotAvailable)
            throw new InvalidOperationException("The active inventory contains an undecodable update. Wait for authoritative slot and cursor data before clicking.");
        ItemStack[] target = HasOpenContainer ? _containerSlots! : _playerSlots;
        return new ContainerSnapshot([.. target], Cursor, StateId);
    }

    internal void ApplyPredictedSnapshot(ContainerSnapshot snapshot)
    {
        var next = new ItemStack[snapshot.SlotCount];
        for (int i = 0; i < snapshot.SlotCount; i++)
            next[i] = snapshot.GetSlot(i);

        if (HasOpenContainer)
        {
            _containerSlots = next;
            SyncPlayerSlotsFromOpenContainer();
        }
        else
            _playerSlots = next;

        Cursor = snapshot.Cursor;
    }

    /// <summary>Records the pre-click and predicted snapshots of the active window and the state id the click was sent with. Rapid clicks sent at the same revision compose into the same bounded prediction: the original baseline is retained and the expected snapshot advances, so a later pre-click update cannot erase an earlier optimistic click.</summary>
    internal void RecordPrediction(
        int windowId,
        int sentStateId,
        ContainerSnapshot before,
        bool usesStateIds = true)
    {
        ContainerSnapshot predicted = CaptureActiveSnapshot();
        if (_pending is { } pending &&
            pending.WindowId == windowId &&
            pending.SentStateId == sentStateId &&
            pending.UsesStateIds == usesStateIds)
        {
            _pending = pending with { Predicted = predicted };
            return;
        }

        _pending = new PendingClickPrediction(windowId, sentStateId, before, predicted, usesStateIds);
    }

    /// <summary>Discards the pending prediction without rolling back (the prediction was confirmed).</summary>
    internal void ClearPrediction() => _pending = null;

    /// <summary>Atomically applies an authoritative per-slot update and reconciles it with a pending prediction. Same/older modern revisions predate the click: unchanged fields are rebased, while predicted fields and the pending record are preserved. A newer revision acknowledges the click and corrects only the addressed slot; rolling back the whole window for one delta would discard accepted changes for which the server has no reason to send another packet.</summary>
    internal bool ApplyAuthoritativeSlot(int windowId, int slotIndex, ItemStack item, int authoritativeStateId)
    {
        if (_pending is not { } pending || pending.WindowId != windowId)
        {
            SetAuthoritativeSlot(windowId, slotIndex, item);
            if (windowId == OpenWindowId)
                StateId = authoritativeStateId;
            return false;
        }

        if (pending.UsesStateIds && !IsCausallyNewer(authoritativeStateId, pending.SentStateId))
        {
            // Apply a pre-click field only when the click did not change it. The packet remains useful as a rebase, but it cannot reject the later local action or move the click-facing revision back.
            if (!SlotChangedByPrediction(pending, slotIndex))
            {
                SetAuthoritativeSlot(windowId, slotIndex, item);
                _pending = RebaseSlot(pending, slotIndex, item);
            }
            return false;
        }

        ItemStack predicted = pending.Predicted.GetSlot(slotIndex);
        bool contentMismatch = !predicted.Equals(item);

        _pending = null;
        SetAuthoritativeSlot(windowId, slotIndex, item);
        if (windowId == OpenWindowId)
            StateId = authoritativeStateId;
        return contentMismatch;
    }

    /// <summary>Atomically applies an authoritative full-content sync. Same/older modern revisions are rebased under the prediction and keep it pending. A causally newer full snapshot is authoritative, consumes the prediction and reports whether either slots or cursor corrected the expected result.</summary>
    internal bool ApplyAuthoritativeContent(
        int windowId,
        IReadOnlyList<ItemStack> items,
        ItemStack carriedItem,
        int authoritativeStateId)
    {
        if (_pending is not { } pending || pending.WindowId != windowId)
        {
            ReplaceContents(windowId, items);
            RebaseAuthoritativePlayerContents(windowId);
            MarkContentsAvailable(windowId, items.Count);
            if (windowId == OpenWindowId)
            {
                Cursor = carriedItem;
                _unavailableCursor = false;
                StateId = authoritativeStateId;
            }
            return false;
        }

        if (pending.UsesStateIds && !IsCausallyNewer(authoritativeStateId, pending.SentStateId))
        {
            var rebased = new ItemStack[items.Count];
            for (int i = 0; i < items.Count; i++)
                rebased[i] = SlotChangedByPrediction(pending, i)
                    ? pending.Predicted.GetSlot(i)
                    : items[i];

            ReplaceContents(windowId, rebased);
            if (windowId != PlayerWindowId)
            {
                _containerShapeObserved = true;
                _unavailableContainerShape = false;
            }
            for (int index = 0; index < items.Count; index++)
                if (!SlotChangedByPrediction(pending, index))
                    MarkSlotAvailable(windowId, index);
            ItemStack rebasedCursor = pending.Before.Cursor.Equals(pending.Predicted.Cursor)
                ? carriedItem
                : pending.Predicted.Cursor;
            if (windowId == OpenWindowId)
            {
                Cursor = rebasedCursor;
                if (pending.Before.Cursor.Equals(pending.Predicted.Cursor))
                    _unavailableCursor = false;
            }

            _pending = pending with
            {
                Before = new ContainerSnapshot(items, carriedItem, pending.Before.StateId),
                Predicted = new ContainerSnapshot(rebased, rebasedCursor, pending.Predicted.StateId),
            };
            return false;
        }

        _pending = null;
        bool contradiction = !SnapshotMatches(pending.Predicted, items, carriedItem);

        ReplaceContents(windowId, items);
        MarkContentsAvailable(windowId, items.Count);
        if (windowId == OpenWindowId)
        {
            Cursor = carriedItem;
            _unavailableCursor = false;
            StateId = authoritativeStateId;
        }
        return contradiction;
    }

    /// <summary>Applies a cursor update. It has no revision of its own, and the server sends none for a click that the client predicted correctly, so like vanilla the client always takes the value, also into a pending prediction.</summary>
    internal void ApplyAuthoritativeCursor(ItemStack item)
    {
        Cursor = item;
        _unavailableCursor = false;
        if (_pending is { } pending)
            _pending = pending with
            {
                Before = SnapshotWithCursor(pending.Before, item),
                Predicted = SnapshotWithCursor(pending.Predicted, item),
            };
        if (_resync is { Rejected: true })
            EndResync();
    }

    private sealed class PendingResync(int windowId, short actionNumber)
    {
        public int WindowId { get; } = windowId;

        public short ActionNumber { get; } = actionNumber;

        public bool Rejected { get; set; }

        public TaskCompletionSource Done { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private static bool SnapshotMatches(
        ContainerSnapshot predicted,
        IReadOnlyList<ItemStack> items,
        ItemStack carriedItem)
    {
        if (predicted.SlotCount != items.Count || !predicted.Cursor.Equals(carriedItem))
            return false;

        for (int i = 0; i < items.Count; i++)
            if (!predicted.GetSlot(i).Equals(items[i]))
                return false;

        return true;
    }

    private static bool SlotChangedByPrediction(PendingClickPrediction pending, int slotIndex)
    {
        if (slotIndex < 0 ||
            slotIndex >= pending.Before.SlotCount ||
            slotIndex >= pending.Predicted.SlotCount)
            return false;

        return !pending.Before.GetSlot(slotIndex).Equals(pending.Predicted.GetSlot(slotIndex));
    }

    private static PendingClickPrediction RebaseSlot(
        PendingClickPrediction pending,
        int slotIndex,
        ItemStack item)
    {
        if (slotIndex < 0 ||
            slotIndex >= pending.Before.SlotCount ||
            slotIndex >= pending.Predicted.SlotCount)
            return pending;

        return pending with
        {
            Before = SnapshotWithSlot(pending.Before, slotIndex, item),
            Predicted = SnapshotWithSlot(pending.Predicted, slotIndex, item),
        };
    }

    private void RebaseAuthoritativePlayerAlias(int windowId, int playerSlot, ItemStack item)
    {
        if (windowId == PlayerWindowId && _pending is { } pending && pending.WindowId == OpenWindowId &&
            pending.WindowId != PlayerWindowId && TryContainerAlias(playerSlot, out int containerSlot))
            _pending = RebaseSlot(pending, containerSlot, item);
    }

    private void RebaseAuthoritativePlayerContents(int windowId)
    {
        if (windowId != PlayerWindowId || _pending is not { } pending || pending.WindowId != OpenWindowId ||
            pending.WindowId == PlayerWindowId || !HasOpenContainer || _containerSlots is not { Length: >= 36 })
            return;
        ItemStack[] before = CopySlots(pending.Before);
        ItemStack[] predicted = CopySlots(pending.Predicted);
        for (int playerSlot = 9; playerSlot < 45 && playerSlot < _playerSlots.Length; playerSlot++)
        {
            if (!TryContainerAlias(playerSlot, out int containerSlot))
                continue;
            if (containerSlot < before.Length)
                before[containerSlot] = _playerSlots[playerSlot];
            if (containerSlot < predicted.Length)
                predicted[containerSlot] = _playerSlots[playerSlot];
        }
        _pending = pending with
        {
            Before = new ContainerSnapshot(before, pending.Before.Cursor, pending.Before.StateId),
            Predicted = new ContainerSnapshot(predicted, pending.Predicted.Cursor, pending.Predicted.StateId),
        };
    }

    private static ItemStack[] CopySlots(ContainerSnapshot snapshot)
    {
        var items = new ItemStack[snapshot.SlotCount];
        for (int index = 0; index < items.Length; index++)
            items[index] = snapshot.GetSlot(index);
        return items;
    }

    private static ContainerSnapshot SnapshotWithCursor(ContainerSnapshot source, ItemStack cursor) =>
        new(CopySlots(source), cursor, source.StateId);

    private static ContainerSnapshot SnapshotWithSlot(ContainerSnapshot source, int slotIndex, ItemStack item)
    {
        var slots = new ItemStack[source.SlotCount];
        for (int i = 0; i < slots.Length; i++)
            slots[i] = i == slotIndex ? item : source.GetSlot(i);
        return new ContainerSnapshot(slots, source.Cursor, source.StateId);
    }

    private static bool IsCausallyNewer(int candidate, int reference)
    {
        int distance = (candidate - reference) & StateIdMask;
        return distance is > 0 and < StateIdHalfRange;
    }

    /// <summary>The first of the 36 player slots. They end every menu except the crafter's, which adds its result slot behind them.</summary>
    private int PlayerStart(ItemStack[] container) =>
        container.Length - 36 - (container.Length > 36 && OpenContainerMenuType?.Id == CrafterMenuId ? 1 : 0);

    /// <summary>Mirrors the 36 player-inventory slots of an open-container snapshot into the player window. The server sends those slots in the container's content and slot updates while a chest is open; without this mirror, consumers observe a stale player inventory until the container closes and can incorrectly treat a successful quick-move as a rejected one.</summary>
    private void SyncPlayerSlotsFromOpenContainer(int? updatedSlot = null)
    {
        if (!HasOpenContainer || _containerSlots is not { Length: >= 36 } container)
            return;

        int playerStart = PlayerStart(container);
        int first = updatedSlot is int slot ? slot - playerStart : 0;
        if ((uint)first >= 36)
            return;
        int end = updatedSlot.HasValue ? first + 1 : 36;
        for (int i = first; i < end; i++)
            _playerSlots[9 + i] = container[playerStart + i];

    }

    private bool TryContainerAlias(int playerSlot, out int containerSlot)
    {
        containerSlot = 0;
        if (!HasOpenContainer || _containerSlots is not { Length: >= 36 } container || playerSlot is < 9 or > 44)
            return false;
        containerSlot = PlayerStart(container) + playerSlot - 9;
        return true;
    }

    private bool TryPlayerAlias(int containerSlot, out int playerSlot)
    {
        playerSlot = 0;
        if (!HasOpenContainer || _containerSlots is not { Length: >= 36 } container)
            return false;
        int offset = containerSlot - PlayerStart(container);
        if ((uint)offset >= 36)
            return false;
        playerSlot = 9 + offset;
        return playerSlot < _playerSlots.Length;
    }

    private void SyncOpenContainerSlotsFromPlayer(int? updatedSlot = null)
    {
        if (!HasOpenContainer || _containerSlots is not { Length: >= 36 } container)
            return;
        int first = updatedSlot is int slot ? slot - 9 : 0;
        if ((uint)first >= 36)
            return;
        int end = updatedSlot.HasValue ? first + 1 : 36;
        for (int offset = first; offset < end && 9 + offset < _playerSlots.Length; offset++)
            container[PlayerStart(container) + offset] = _playerSlots[9 + offset];
    }

    private static ItemStack[] CreateEmpty(int count)
    {
        var slots = new ItemStack[count];
        Array.Fill(slots, ItemStack.Empty);
        return slots;
    }

    /// <summary>An in-flight optimistic click prediction awaiting authoritative reconciliation.</summary>
    private readonly record struct PendingClickPrediction(
        int WindowId,
        int SentStateId,
        ContainerSnapshot Before,
        ContainerSnapshot Predicted,
        bool UsesStateIds);
}
