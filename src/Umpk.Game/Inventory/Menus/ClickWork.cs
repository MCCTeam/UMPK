using Umpk.Game.Items;

namespace Umpk.Game.Inventory.Menus;

/// <summary>The scratch state of one click: the slots, the cursor and the offhand. It also holds the moves that the menus share.</summary>
internal sealed class ClickWork
{
    private const int HotbarSlots = 9;
    private const int InventorySlots = 36;
    private const int OffhandKey = 40;

    private readonly ContainerSnapshot _before;
    private readonly ItemStack[] _slots;
    private readonly MenuRules _rules;
    private readonly List<ItemStack> _dropped = [];

    public ClickWork(ContainerSnapshot snapshot, MenuRules rules)
    {
        _before = snapshot;
        _slots = snapshot.CopySlots();
        _rules = rules;
        Cursor = snapshot.Cursor;
        Offhand = rules.Facts.Offhand;
    }

    public int SlotCount => _slots.Length;

    public ItemStack Cursor { get; private set; }

    /// <summary>The offhand stack of a window without an offhand slot.</summary>
    public ItemStack Offhand { get; private set; }

    /// <summary>The stack that the running click takes out of its slot, for <see cref="MenuRules.OnTake"/>.</summary>
    public ItemStack Taken { get; set; } = ItemStack.Empty;

    /// <summary>The click needs data that the client lacks.</summary>
    public bool Unknown { get; private set; }

    /// <summary>The click also changes slots in a way that only the server knows.</summary>
    public bool Partial { get; set; }

    /// <summary>The stack that <c>doClick</c> returns through 1.16.5.</summary>
    public ItemStack Returned { get; set; } = ItemStack.Empty;

    public bool Has(int slot) => slot >= 0 && slot < _slots.Length;

    public ItemStack Get(int slot) => Has(slot) ? _slots[slot] : ItemStack.Empty;

    /// <summary>Whether the click left another stack in the slot.</summary>
    public bool Changed(int slot) => Has(slot) && !_slots[slot].Equals(_before.GetSlot(slot));

    /// <summary>Whether the click changed which item the slot holds, and not only how many.</summary>
    public bool ChangedItem(int slot) => !_slots[slot].IsSameItem(_before.GetSlot(slot));

    public void Set(int slot, ItemStack stack)
    {
        if (Has(slot))
            _slots[slot] = Normalize(stack);
    }

    public void SetCursor(ItemStack stack) => Cursor = Normalize(stack);

    public void Drop(ItemStack stack)
    {
        if (!stack.IsEmpty)
            _dropped.Add(stack);
    }

    /// <summary>Reads an answer of the rules. A missing answer ends the prediction.</summary>
    public bool Allows(bool? answer)
    {
        if (answer is null)
            Unknown = true;
        return answer == true;
    }

    /// <summary>Ends the prediction.</summary>
    public bool GiveUp() => Allows(null);

    public int Limit(int slot, ItemStack stack) => Math.Min(_rules.SlotLimit(slot), stack.MaxStackSize);

    /// <summary><c>moveItemStackTo</c> for the stack in a slot. True when something moved.</summary>
    public bool MoveTo(int source, int start, int end, bool reverse = false)
    {
        MenuEra era = _rules.Facts.Era;
        ItemStack moving = Get(source);
        int count = moving.Count;
        int first = reverse ? end - 1 : start;
        int step = reverse ? -1 : 1;

        if (moving.MaxStackSize > 1)
            for (int slot = first; !moving.IsEmpty && slot >= start && slot < end; slot += step)
            {
                ItemStack target = Get(slot);
                if (slot == source || target.IsEmpty || !target.IsSameItemSameComponents(moving))
                    continue;
                int max = era.MergesToSlotLimit ? Limit(slot, target) : target.MaxStackSize;
                int moved = Math.Min(moving.Count, max - target.Count);
                if (moved <= 0)
                    continue;
                Set(slot, target.Grow(moved));
                moving = moving.Shrink(moved);
            }

        for (int slot = first; !moving.IsEmpty && slot >= start && slot < end; slot += step)
        {
            if (!Has(slot) || !Get(slot).IsEmpty || !(era.PlacesUnchecked || Allows(_rules.MayPlace(this, slot, moving))))
                continue;
            int placed = era.PlacesUnchecked ? moving.Count : Math.Min(moving.Count, Limit(slot, moving));
            Set(slot, moving.WithCount(placed));
            moving = moving.Shrink(placed);
            break;
        }

        Set(source, moving);
        return moving.Count != count;
    }

    /// <summary>Resolves the button of a swap: 0 to 8 for the hotbar, 40 for the offhand.</summary>
    public bool TryGetInventory(int key, out ItemStack stack)
    {
        int slot = InventorySlot(key);
        stack = slot >= 0 ? Get(slot) : Offhand;
        return Has(slot) || (key == OffhandKey && _rules is not LayoutRules);
    }

    public void SetInventory(int key, ItemStack stack)
    {
        int slot = InventorySlot(key);
        if (slot >= 0)
            Set(slot, stack);
        else if (key == OffhandKey)
            Offhand = Normalize(stack);
    }

    /// <summary>The first empty slot of the player inventory, hotbar first, or -1.</summary>
    public int FreeInventorySlot()
    {
        for (int key = 0; key < InventorySlots; key++)
            if (Has(InventorySlot(key)) && Get(InventorySlot(key)).IsEmpty)
                return key;
        return -1;
    }

    /// <summary><c>Inventory.add</c>; the player drops what does not fit.</summary>
    public void AddToInventory(ItemStack stack)
    {
        if (stack.MaxStackSize > 1)
        {
            if (_rules.Facts.Era.HasOffhand)
            {
                stack = MergeInto(_rules.Facts.SelectedHotbarSlot, stack);
                stack = MergeInto(OffhandKey, stack);
            }
            for (int key = 0; key < InventorySlots; key++)
                stack = MergeInto(key, stack);
        }
        if (!stack.IsEmpty && FreeInventorySlot() is >= 0 and var free)
            SetInventory(free, stack);
        else
            Drop(stack);
    }

    public ClickResult Build()
    {
        if (Unknown)
            return new ClickResult(_before, [], touchedServerAuthoritativeSlot: true, []);

        var changed = new List<SlotChange>();
        for (int slot = 0; slot < _slots.Length; slot++)
            if (Changed(slot))
                changed.Add(new SlotChange(slot, _slots[slot]));
        return new ClickResult(new ContainerSnapshot(_slots, Cursor, _before.StateId), changed, Partial, _dropped)
        {
            Returned = Returned,
            Offhand = Offhand.Equals(_rules.Facts.Offhand) ? null : Offhand,
        };
    }

    private static ItemStack Normalize(ItemStack stack) => stack.IsEmpty ? ItemStack.Empty : stack;

    private int InventorySlot(int key) => key switch
    {
        >= 0 and < HotbarSlots => _rules.HotbarSlot(key),
        >= HotbarSlots and < InventorySlots => _rules.MainSlot(key - HotbarSlots),
        OffhandKey => _rules.OffhandSlot,
        _ => -1,
    };

    private ItemStack MergeInto(int key, ItemStack stack)
    {
        if (stack.IsEmpty || !TryGetInventory(key, out ItemStack target) || target.IsEmpty || !target.IsSameItemSameComponents(stack))
            return stack;
        int moved = Math.Min(stack.Count, target.MaxStackSize - target.Count);
        if (moved <= 0)
            return stack;
        SetInventory(key, target.Grow(moved));
        return stack.Shrink(moved);
    }
}
