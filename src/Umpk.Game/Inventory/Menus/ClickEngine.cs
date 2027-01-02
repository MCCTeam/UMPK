using Umpk.Game.Items;

namespace Umpk.Game.Inventory.Menus;

/// <summary><c>AbstractContainerMenu.doClick</c>: the click modes, over the decisions of one menu.</summary>
internal static class ClickEngine
{
    private const int OutsideWindow = -999;
    private const int OffhandKey = 40;

    /// <summary>Applies a click. <paramref name="partial"/> marks a prediction that is incomplete from the start.</summary>
    public static ClickResult Apply(ContainerSnapshot state, ClickAction action, MenuRules rules, bool partial = false)
    {
        var work = new ClickWork(state, rules) { Partial = partial };
        switch (action)
        {
            case ClickAction.Pickup pickup:
                Pickup(work, rules, pickup.Slot, pickup.Button);
                break;
            case ClickAction.QuickMove quickMove:
                QuickMove(work, rules, quickMove.Slot);
                break;
            case ClickAction.Swap swap:
                Swap(work, rules, swap.Slot, swap.HotbarButton);
                break;
            case ClickAction.CloneSlot clone:
                Clone(work, rules, clone.Slot);
                break;
            case ClickAction.Throw thrown:
                Throw(work, rules, thrown.Slot, thrown.WholeStack);
                break;
            case ClickAction.PickupAll pickupAll:
                PickupAll(work, rules, pickupAll.Slot, pickupAll.Button);
                break;
            case ClickAction.Drag drag:
                Drag(work, rules, drag);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action), action, "Unhandled click action.");
        }
        work.Partial |= rules.HidesChange(work);
        return work.Build();
    }

    private static void Pickup(ClickWork work, MenuRules rules, int slot, MouseButton button)
    {
        if (button is not (MouseButton.Left or MouseButton.Right))
            return;
        bool primary = button == MouseButton.Left;
        ItemStack carried = work.Cursor;
        if (slot == OutsideWindow)
        {
            ItemStack thrown = primary || carried.IsEmpty ? carried : carried.WithCount(1);
            work.Drop(thrown);
            work.SetCursor(carried.IsEmpty ? carried : carried.Shrink(thrown.Count));
            return;
        }
        if (!work.Has(slot))
            return;

        ItemStack clicked = work.Get(slot);
        work.Returned = clicked;
        if (ActsOnBundle(rules.Facts.Era.Bundles, primary, clicked, carried))
        {
            work.GiveUp();
            return;
        }

        if (clicked.IsEmpty)
        {
            if (!carried.IsEmpty && work.Allows(rules.MayPlace(work, slot, carried)))
                Insert(work, slot, primary ? carried.Count : 1);
            return;
        }
        if (!work.Allows(rules.MayPickup(work, slot)))
            return;
        if (carried.IsEmpty)
            work.SetCursor(Take(work, rules, slot, primary ? clicked.Count : (clicked.Count + 1) / 2));
        else if (work.Allows(rules.MayPlace(work, slot, carried)))
        {
            if (clicked.IsSameItemSameComponents(carried))
                Insert(work, slot, primary ? carried.Count : 1);
            else if (carried.Count <= work.Limit(slot, carried))
            {
                work.Set(slot, carried);
                work.SetCursor(clicked);
            }
        }
        else if (clicked.IsSameItemSameComponents(carried) && clicked.Count + carried.Count <= carried.MaxStackSize)
            work.SetCursor(carried.Grow(Take(work, rules, slot, clicked.Count).Count));
    }

    private static bool ActsOnBundle(BundleClicks bundles, bool primary, ItemStack clicked, ItemStack carried)
    {
        if (bundles == BundleClicks.None || !(MenuItems.IsBundle(clicked) || MenuItems.IsBundle(carried)))
            return false;
        if (bundles == BundleClicks.Secondary)
            return !primary;
        return primary ? !clicked.IsEmpty && !carried.IsEmpty : clicked.IsEmpty || carried.IsEmpty;
    }

    private static void QuickMove(ClickWork work, MenuRules rules, int slot)
    {
        if (!work.Has(slot) || !work.Allows(rules.MayPickup(work, slot)))
            return;

        MenuEra era = rules.Facts.Era;
        for (bool first = true; !work.Get(slot).IsEmpty; first = false)
        {
            ItemStack stack = work.Get(slot);
            work.Taken = stack;
            if (!rules.Route(work, slot) || work.Unknown)
                return;
            ItemStack rest = work.Get(slot);
            if (rest.Count == stack.Count)
                return;
            if (rules.DropsRest(slot))
                work.Drop(rest);
            if (!rules.OnTake(work, slot))
            {
                if (rules.KeepsPartialQuickMove)
                    work.Partial = true;
                else
                    work.GiveUp();
                return;
            }

            bool again = work.Get(slot).IsSameItem(stack);
            if (again || (first && era.ReturnsFirstMove))
                work.Returned = work.Returned.IsEmpty || !era.ReturnsFirstMove ? stack : work.Returned;
            if (!again)
                return;
        }
    }

    private static void Swap(ClickWork work, MenuRules rules, int slot, int key)
    {
        MenuEra era = rules.Facts.Era;
        if (!work.Has(slot) || key is not ((>= 0 and <= 8) or OffhandKey) || (key == OffhandKey && !era.SwapsOffhand))
            return;
        if (!work.TryGetInventory(key, out ItemStack source))
        {
            work.GiveUp();
            return;
        }

        ItemStack target = work.Get(slot);
        if (era.SwapMakesRoom)
        {
            SwapOrMakeRoom(work, rules, slot, key, source, target);
            return;
        }
        if (source.IsEmpty && target.IsEmpty)
            return;
        if (source.IsEmpty)
        {
            if (work.Allows(rules.MayPickup(work, slot)))
            {
                work.SetInventory(key, target);
                Replace(work, rules, slot, target, ItemStack.Empty);
            }
            return;
        }
        if ((!target.IsEmpty && !work.Allows(rules.MayPickup(work, slot))) || !work.Allows(rules.MayPlace(work, slot, source)))
            return;

        int limit = work.Limit(slot, source);
        bool splits = source.Count > limit;
        work.SetInventory(key, splits ? source.Shrink(limit) : target);
        if (target.IsEmpty)
        {
            work.Set(slot, splits ? source.WithCount(limit) : source);
            return;
        }
        Replace(work, rules, slot, target, splits ? source.WithCount(limit) : source);
        if (splits)
            work.AddToInventory(target);
    }

    // 1.8: the hotbar stack that cannot take the place of the clicked stack goes to a free slot.
    private static void SwapOrMakeRoom(ClickWork work, MenuRules rules, int slot, int key, ItemStack source, ItemStack target)
    {
        if (!work.Allows(rules.MayPickup(work, slot)))
            return;
        if (target.IsEmpty)
        {
            if (!source.IsEmpty && work.Allows(rules.MayPlace(work, slot, source)))
            {
                work.SetInventory(key, ItemStack.Empty);
                work.Set(slot, source);
            }
            return;
        }

        bool trades = source.IsEmpty || (rules.IsPlayerSlot(slot) && work.Allows(rules.MayPlace(work, slot, source)));
        if (!trades && work.FreeInventorySlot() < 0)
            return;
        work.SetInventory(key, target);
        if (!trades)
            work.AddToInventory(source);
        Replace(work, rules, slot, target, trades ? source : ItemStack.Empty);
    }

    private static void Clone(ClickWork work, MenuRules rules, int slot)
    {
        ItemStack stack = work.Get(slot);
        if (rules.Facts.Creative && work.Cursor.IsEmpty && !stack.IsEmpty)
            work.SetCursor(stack.WithCount(stack.MaxStackSize));
    }

    private static void Throw(ClickWork work, MenuRules rules, int slot, bool whole)
    {
        ItemStack stack = work.Get(slot);
        if (!work.Cursor.IsEmpty || stack.IsEmpty)
            return;

        int amount = whole ? stack.Count : 1;
        ItemStack thrown;
        do
        {
            if (!work.Allows(rules.MayPickup(work, slot)))
                return;
            thrown = Take(work, rules, slot, amount);
            work.Drop(thrown);
        }
        while (whole && rules.Facts.Era.ThrowRepeats && !work.Partial && !thrown.IsEmpty && work.Get(slot).IsSameItem(thrown));
    }

    private static void PickupAll(ClickWork work, MenuRules rules, int slot, MouseButton button)
    {
        if (!work.Has(slot) || work.Cursor.IsEmpty || (!work.Get(slot).IsEmpty && work.Allows(rules.MayPickup(work, slot))))
            return;

        int start = button == MouseButton.Left ? 0 : work.SlotCount - 1;
        int step = button == MouseButton.Left ? 1 : -1;
        for (int pass = 0; pass < 2; pass++)
            for (int from = start; work.Has(from) && work.Cursor.Count < work.Cursor.MaxStackSize; from += step)
            {
                ItemStack carried = work.Cursor;
                ItemStack stack = work.Get(from);
                if (stack.IsEmpty || !stack.IsSameItemSameComponents(carried) || !rules.GivesToDoubleClick(from)
                    || (pass == 0 && stack.Count == stack.MaxStackSize) || !work.Allows(rules.MayPickup(work, from)))
                    continue;

                int amount = Math.Min(stack.Count, carried.MaxStackSize - carried.Count);
                if (amount < stack.Count && rules.Facts.Era.KeepsResultsWhole && !work.Allows(rules.MayPlace(work, from, stack)))
                    continue;
                Take(work, rules, from, amount);
                work.SetCursor(carried.Grow(amount));
            }
    }

    // Vanilla collects the slots during the gesture and changes the window at its end.
    private static void Drag(ClickWork work, MenuRules rules, ClickAction.Drag drag)
    {
        bool fills = drag.Button == MouseButton.Middle;
        ItemStack carried = work.Cursor;
        if (drag.Stage != DragStage.End || carried.IsEmpty || (fills && !rules.Facts.Creative))
            return;

        var slots = new List<int>();
        foreach (int slot in drag.Slots ?? [])
            if (work.Has(slot) && !slots.Contains(slot) && (fills || carried.Count > slots.Count)
                && (work.Get(slot).IsEmpty || (work.Get(slot).IsSameItemSameComponents(carried) && work.Get(slot).Count <= carried.MaxStackSize))
                && work.Allows(rules.MayPlace(work, slot, carried)))
                slots.Add(slot);

        if (slots.Count == 1 && rules.Facts.Era.OneSlotDragIsPickup)
        {
            Pickup(work, rules, slots[0], drag.Button);
            return;
        }

        int remaining = carried.Count;
        foreach (int slot in slots)
        {
            int share = drag.Button switch { MouseButton.Left => carried.Count / slots.Count, MouseButton.Right => 1, _ => carried.MaxStackSize };
            int held = work.Get(slot).Count;
            int placed = Math.Min(share + held, work.Limit(slot, carried));
            remaining -= placed - held;
            work.Set(slot, carried.WithCount(placed));
        }
        work.SetCursor(remaining > 0 ? carried.WithCount(remaining) : ItemStack.Empty);
    }

    private static void Insert(ClickWork work, int slot, int amount)
    {
        ItemStack carried = work.Cursor;
        int held = work.Get(slot).Count;
        int placed = Math.Min(amount, work.Limit(slot, carried) - held);
        if (placed <= 0)
            return;
        work.Set(slot, carried.WithCount(held + placed));
        work.SetCursor(carried.Shrink(placed));
    }

    private static ItemStack Take(ClickWork work, MenuRules rules, int slot, int amount)
    {
        ItemStack stack = work.Get(slot);
        ItemStack taken = rules.GivesWhole(slot) ? stack : stack.WithCount(amount);
        Replace(work, rules, slot, taken, stack.Shrink(taken.Count));
        return taken;
    }

    private static void Replace(ClickWork work, MenuRules rules, int slot, ItemStack taken, ItemStack next)
    {
        work.Taken = taken;
        work.Set(slot, next);
        work.Partial |= !rules.OnTake(work, slot);
    }
}
