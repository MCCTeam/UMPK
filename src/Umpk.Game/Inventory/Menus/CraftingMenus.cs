using Umpk.Game.Items;

namespace Umpk.Game.Inventory.Menus;

/// <summary>A result slot that pays with one item from each slot of a crafting grid.</summary>
internal abstract class GridMenu(MenuFacts facts, int gridSlots) : MenuRules(facts)
{
    protected const int Result = 0;
    protected int GridEnd { get; } = 1 + gridSlots;

    public override int ResultSlot => Result;

    public override bool DropsRest(int slot) => slot == Result && Era.DropsCraftedRest;

    public override bool HidesChange(ClickWork work)
    {
        for (int grid = Result + 1; Era.HidesCraftingResult && grid < GridEnd; grid++)
            if (work.Changed(grid))
                return true;
        return false;
    }

    public override bool OnTake(ClickWork work, int slot)
    {
        if (slot != Result)
            return true;

        ItemStack crafted = work.Taken;
        bool left = false;
        bool emptied = false;
        for (int grid = Result + 1; grid < GridEnd; grid++)
        {
            ItemStack ingredient = work.Get(grid);
            if (ingredient.IsEmpty)
                continue;
            if (MenuItems.CanLeaveRemainder(ingredient))
                return false;
            work.Set(grid, ingredient.Shrink(1));
            if (ingredient.Count > 1)
                left = true;
            else
                emptied = true;
        }

        // The same grid crafts the same item. What is left of a smaller grid can match another recipe.
        work.Set(Result, left && !emptied ? crafted : ItemStack.Empty);
        return !(left && emptied);
    }
}

/// <summary><c>InventoryMenu</c>: result, 2x2 grid, armor from head to feet, main inventory, hotbar and offhand.</summary>
internal sealed class PlayerMenu(MenuFacts facts) : GridMenu(facts, 4)
{
    private const int Head = 5;
    private const int Main = 9;
    public const int Offhand = 45;

    public override int PlayerStart => Main;

    public override int OffhandSlot => Era.HasOffhand ? Offhand : -1;

    public override bool IsPlayerSlot(int slot) => slot is >= Head and <= Offhand;

    public override int SlotLimit(int slot) => slot is >= Head and < Main ? 1 : base.SlotLimit(slot);

    public override bool? MayPlace(ClickWork work, int slot, ItemStack stack) => slot switch
    {
        Result => false,
        >= Head and < Main => MenuItems.Worn(stack, Era) is { } worn ? ArmorSlot(worn) == slot && (Era.Equips != QuickEquip.Armor || !MenuItems.Is(stack, "elytra")) : null,
        Offhand => Era.HasOffhand,
        _ => true,
    };

    public override bool? MayPickup(ClickWork work, int slot) => slot is < Head or >= Main || Facts.Creative
        ? true
        : !MenuItems.IsBound(work.Get(slot));

    public override bool Route(ClickWork work, int slot)
    {
        if (slot == Result)
            return ToPlayer(work, slot, reverse: true);
        if (slot < Main)
            return ToPlayer(work, slot);

        if (Equips(work.Get(slot)) is not { } worn)
            return work.GiveUp();
        if (ArmorSlot(worn) is > 0 and var armor && work.Get(armor).IsEmpty)
            return work.MoveTo(slot, armor, armor + 1);
        if (worn == WornSlot.Offhand && work.Get(Offhand).IsEmpty)
            return work.MoveTo(slot, Offhand, Offhand + 1);
        return slot == Offhand ? ToPlayer(work, slot) : SortInventory(work, slot);
    }

    private WornSlot? Equips(ItemStack stack) => Era.Equips switch
    {
        QuickEquip.Armor when !MenuItems.IsArmor(MenuItems.Name(stack)) => WornSlot.None,
        QuickEquip.Worn when MenuItems.Is(stack, "shield") => WornSlot.None,
        _ => MenuItems.Worn(stack, Era),
    };

    private static int ArmorSlot(WornSlot worn) => worn is >= WornSlot.Feet ? Main - 1 - (worn - WornSlot.Feet) : -1;
}

/// <summary><c>CraftingMenu</c>: result, 3x3 grid, then the player's slots.</summary>
internal sealed class CraftingTableMenu(MenuFacts facts) : GridMenu(facts, 9)
{
    public override int PlayerStart => GridEnd;

    public override bool Route(ClickWork work, int slot)
    {
        if (slot == Result)
            return ToPlayer(work, slot, reverse: true);
        if (slot < GridEnd)
            return ToPlayer(work, slot);
        return (Era.QuickMovesToGrid && work.MoveTo(slot, Result + 1, GridEnd)) || SortInventory(work, slot);
    }
}
