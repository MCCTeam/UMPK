using Umpk.Game.Items;

namespace Umpk.Game.Inventory.Menus;

/// <summary><c>AbstractFurnaceMenu</c>: input, fuel, result.</summary>
internal sealed class FurnaceMenu(MenuFacts facts, Identifier inputs) : MenuRules(facts)
{
    private const int Input = 0;
    private const int Fuel = 1;
    private const int Result = 2;

    public override int PlayerStart => 3;

    // The furnace fills the result by itself, in the normal container, so it is no computed slot.
    public override bool? MayPlace(ClickWork work, int slot, ItemStack stack) => slot switch
    {
        Result => false,
        Fuel => MenuItems.Is(stack, "bucket") ? true : IsFuel(stack),
        _ => true,
    };

    public override bool Route(ClickWork work, int slot)
    {
        if (slot < PlayerStart)
            return ToPlayer(work, slot, reverse: slot == Result);
        if (work.Allows(Facts.InRecipeSet(inputs, work.Get(slot))))
            return work.MoveTo(slot, Input, Input + 1);
        if (work.Allows(IsFuel(work.Get(slot))))
            return work.MoveTo(slot, Fuel, Fuel + 1);
        return SortInventory(work, slot);
    }

    // The burn times are a table of the server; from 26.3 a stack can also carry its own.
    private static bool? IsFuel(ItemStack stack) => stack.Components.Has(DataComponents.CookingFuel) ? true : null;
}

/// <summary><c>BrewingStandMenu</c>: three bottles, the reagent and, from 1.9, the fuel.</summary>
internal sealed class BrewingStandMenu(MenuFacts facts) : MenuRules(facts)
{
    private const int Reagent = 3;
    private const int Fuel = 4;

    private static readonly Identifier FuelTag = Identifier.Minecraft("brewing_fuel");
    private static readonly Identifier PotionInputTag = Identifier.Minecraft("brewing_potion_inputs");
    private static readonly Identifier InputSet = Identifier.Minecraft("brewing_input");
    private static readonly Identifier ReagentSet = Identifier.Minecraft("brewing_reagent");

    private bool HasFuelSlot => Era.BrewingFuel != BrewingFuelSource.None;

    public override int PlayerStart => HasFuelSlot ? 5 : 4;

    public override int SlotLimit(int slot) => slot < Reagent ? 1 : base.SlotLimit(slot);

    public override bool? MayPlace(ClickWork work, int slot, ItemStack stack) => slot switch
    {
        < Reagent => IsInput(stack),
        Reagent => IsReagent(stack),
        Fuel when HasFuelSlot => IsFuel(stack),
        _ => true,
    };

    public override bool Route(ClickWork work, int slot)
    {
        if (slot < PlayerStart)
            return ToPlayer(work, slot, reverse: true);

        ItemStack stack = work.Get(slot);
        if (Era.BrewsFuelFirst && work.Allows(IsFuel(stack)))
        {
            if (work.MoveTo(slot, Fuel, Fuel + 1) || (work.Allows(IsReagent(stack)) && !work.MoveTo(slot, Reagent, Reagent + 1)))
                return false;
            return true;
        }
        if ((!Era.ReagentNeedsEmptySlot || work.Get(Reagent).IsEmpty) && work.Allows(IsReagent(stack)))
            return work.MoveTo(slot, Reagent, Reagent + 1);
        if ((!Era.BrewsSingleBottles || stack.Count == 1) && work.Allows(IsInput(stack)))
            return work.MoveTo(slot, 0, Reagent);
        if (HasFuelSlot && !Era.BrewsFuelFirst && work.Allows(IsFuel(stack)))
            return work.MoveTo(slot, Fuel, Fuel + 1);
        return SortInventory(work, slot);
    }

    private bool? IsInput(ItemStack stack)
    {
        if (!Era.SendsBrewingSets)
            return MenuItems.IsBottle(stack);
        bool? set = Facts.InRecipeSet(InputSet, stack);
        return set == true ? true : Facts.InTag(PotionInputTag, stack) switch { true => true, false => set, null => null };
    }

    private bool? IsReagent(ItemStack stack)
    {
        if (Era.SendsBrewingSets)
            return Facts.InRecipeSet(ReagentSet, stack);
        return Era.KnowsReagents ? MenuItems.IsReagent(stack, Era) : MenuItems.IsBottle(stack) ? false : null;
    }

    private bool? IsFuel(ItemStack stack) => Era.BrewingFuel switch
    {
        BrewingFuelSource.Tag => Facts.InTag(FuelTag, stack),
        BrewingFuelSource.Component => MenuItems.Is(stack, "blaze_powder") || stack.Components.Has(DataComponents.BrewingFuel),
        _ => MenuItems.Is(stack, "blaze_powder"),
    };
}

/// <summary><c>EnchantmentMenu</c>: one item and lapis lazuli.</summary>
internal sealed class EnchantingMenu(MenuFacts facts) : MenuRules(facts)
{
    private const int Item = 0;
    private const int Lapis = 1;

    public override int PlayerStart => 2;

    public override int SlotLimit(int slot) => slot == Item ? 1 : base.SlotLimit(slot);

    public override bool? MayPlace(ClickWork work, int slot, ItemStack stack) => slot != Lapis || MenuItems.IsLapis(stack);

    public override bool Route(ClickWork work, int slot)
    {
        if (slot < PlayerStart)
            return ToPlayer(work, slot, reverse: true);

        ItemStack stack = work.Get(slot);
        if (MenuItems.IsLapis(stack))
            return work.MoveTo(slot, Lapis, Lapis + 1);
        if (!work.Get(Item).IsEmpty)
            return false;

        ItemStack one = stack.WithCount(1);
        work.Set(Item, stack.Count == 1 || Era.EnchantsSplitStack ? one : one.WithComponents(one.Components.Without(DataComponents.LegacyNbt)));
        work.Set(slot, stack.Shrink(1));
        return true;
    }
}

/// <summary><c>BeaconMenu</c>: one payment item.</summary>
internal sealed class BeaconMenu(MenuFacts facts) : MenuRules(facts)
{
    private const int Payment = 0;

    private static readonly Identifier PaymentTag = Identifier.Minecraft("beacon_payment_items");

    public override int PlayerStart => 1;

    public override int SlotLimit(int slot) => slot == Payment ? 1 : base.SlotLimit(slot);

    public override bool? MayPlace(ClickWork work, int slot, ItemStack stack) => slot != Payment ? true
        : Era.TagsBeaconPayment ? Facts.InTag(PaymentTag, stack)
        : MenuItems.Name(stack) is "emerald" or "diamond" or "gold_ingot" or "iron_ingot";

    public override bool Route(ClickWork work, int slot)
    {
        if (slot == Payment)
            return ToPlayer(work, slot, reverse: true);
        if (work.Get(Payment).IsEmpty && work.Get(slot).Count == 1 && work.Allows(MayPlace(work, Payment, work.Get(slot))))
            return work.MoveTo(slot, Payment, Payment + 1);
        return SortInventory(work, slot);
    }
}

/// <summary><c>MerchantMenu</c>: two payments and the result of the selected offer.</summary>
internal sealed class TradingMenu(MenuFacts facts) : MenuRules(facts)
{
    private const int Result = 2;

    public override int PlayerStart => 3;

    public override int ResultSlot => Result;

    public override bool GivesToDoubleClick(int slot) => false;

    // The payment depends on the offer that the server selected.
    public override bool OnTake(ClickWork work, int slot) => slot != Result;

    public override bool HidesChange(ClickWork work) => Era.HidesClickChanges && (work.Changed(0) || work.Changed(1));

    public override bool Route(ClickWork work, int slot) => slot < PlayerStart
        ? ToPlayer(work, slot, reverse: slot == Result)
        : SortInventory(work, slot);
}
