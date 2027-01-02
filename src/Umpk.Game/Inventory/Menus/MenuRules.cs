using Umpk.Game.Items;

namespace Umpk.Game.Inventory.Menus;

/// <summary>What one container menu decides during a click: which stacks a slot takes, and where a shift-click sends them. <see cref="ClickEngine"/> owns the click modes. A nullable answer is null when the client lacks the data, and the engine then gives up the prediction.</summary>
internal abstract class MenuRules(MenuFacts facts)
{
    protected const int PlayerSlots = 36;
    protected const int MainSlots = 27;

    public MenuFacts Facts { get; } = facts;

    protected MenuEra Era => Facts.Era;

    /// <summary>The first of the 36 player slots, or -1 when the window has none.</summary>
    public abstract int PlayerStart { get; }

    /// <summary>The offhand slot, or -1 when the window has none.</summary>
    public virtual int OffhandSlot => -1;

    /// <summary>The slot that the server computes from other slots, or -1.</summary>
    public virtual int ResultSlot => -1;

    /// <summary>The player slot for a hotbar number, or -1.</summary>
    public virtual int HotbarSlot(int index) => PlayerStart < 0 ? -1 : PlayerStart + MainSlots + index;

    /// <summary>The player slot for a main inventory number, or -1.</summary>
    public virtual int MainSlot(int index) => PlayerStart < 0 ? -1 : PlayerStart + index;

    /// <summary>Whether the slot belongs to the player's own inventory.</summary>
    public virtual bool IsPlayerSlot(int slot) => PlayerStart >= 0 && slot >= PlayerStart && slot < PlayerStart + PlayerSlots;

    /// <summary><c>Slot.mayPlace</c>.</summary>
    public virtual bool? MayPlace(ClickWork work, int slot, ItemStack stack) => slot != ResultSlot;

    /// <summary><c>Slot.mayPickup</c>.</summary>
    public virtual bool? MayPickup(ClickWork work, int slot) => true;

    /// <summary><c>Slot.getMaxStackSize</c> without the limit of the stack.</summary>
    public virtual int SlotLimit(int slot) => SlotLayout.DefaultSlotStackLimit;

    /// <summary><c>canTakeItemForPickAll</c>.</summary>
    public virtual bool GivesToDoubleClick(int slot) => slot != ResultSlot;

    /// <summary>Whether the slot is a result container, which gives its whole stack for any amount.</summary>
    public virtual bool GivesWhole(int slot) => slot == ResultSlot;

    /// <summary><c>Slot.onTake</c>: what taking from the slot does to other slots. False when only the server knows.</summary>
    public virtual bool OnTake(ClickWork work, int slot) => true;

    /// <summary>Whether the player drops the part of a quick-moved result that finds no slot.</summary>
    public virtual bool DropsRest(int slot) => false;

    /// <summary>Whether a quick-move whose <see cref="OnTake"/> is unknown keeps its moves.</summary>
    public virtual bool KeepsPartialQuickMove => false;

    /// <summary>Whether the click changed something that the server does not report unless it sends the whole window.</summary>
    public virtual bool HidesChange(ClickWork work) => false;

    /// <summary>The branches of <c>quickMoveStack</c>. False when vanilla returns without finishing the move.</summary>
    public abstract bool Route(ClickWork work, int slot);

    /// <summary>The usual last branches: between the main inventory and the hotbar.</summary>
    protected bool SortInventory(ClickWork work, int slot)
    {
        int hotbar = PlayerStart + MainSlots;
        return slot < hotbar
            ? work.MoveTo(slot, hotbar, hotbar + 9)
            : work.MoveTo(slot, PlayerStart, hotbar);
    }

    protected bool ToPlayer(ClickWork work, int slot, bool reverse = false) => work.MoveTo(slot, PlayerStart, PlayerStart + PlayerSlots, reverse);

    /// <summary>Takes one item from each given slot. True when that empties a slot that the result needs, so that no result is left.</summary>
    protected static bool ConsumeEach(ClickWork work, int start, int end)
    {
        bool emptied = false;
        for (int slot = start; slot < end; slot++)
        {
            if (!work.Get(slot).IsEmpty)
                work.Set(slot, work.Get(slot).Shrink(1));
            emptied |= work.Get(slot).IsEmpty;
        }
        return emptied;
    }
}

/// <summary>Applies a <see cref="SlotLayout"/>: fixed roles, limits and target ranges.</summary>
internal sealed class LayoutRules(SlotLayout layout, MenuFacts facts) : MenuRules(facts)
{
    public override int PlayerStart => -1;

    public override int OffhandSlot => Find(SlotRole.Offhand, 0);

    public override int HotbarSlot(int index) => Find(SlotRole.PlayerHotbar, index);

    public override int MainSlot(int index) => Find(SlotRole.PlayerMain, index);

    public override bool? MayPlace(ClickWork work, int slot, ItemStack stack) => !layout.IsOutputSlot(slot);

    public override int SlotLimit(int slot) => layout.SlotStackLimit(slot);

    public override bool GivesToDoubleClick(int slot) => !layout.IsOutputSlot(slot);

    public override bool GivesWhole(int slot) => false;

    public override bool OnTake(ClickWork work, int slot) => !layout.IsOutputSlot(slot);

    public override bool KeepsPartialQuickMove => true;

    public override bool Route(ClickWork work, int slot)
    {
        bool moved = false;
        foreach (SlotRange range in layout.QuickMoveTargets(slot))
            if (!work.Get(slot).IsEmpty)
                moved |= work.MoveTo(slot, range.Start, range.End, range.Reverse);
        return moved;
    }

    private int Find(SlotRole role, int index)
    {
        for (int slot = 0; slot < layout.SlotCount; slot++)
            if (layout.RoleOf(slot) == role && index-- == 0)
                return slot;
        return -1;
    }
}
