using Umpk.Game.Items;

namespace Umpk.Game.Inventory.Menus;

/// <summary>Inputs, a result that the server computes from them, then the player's slots.</summary>
/// <remarks>Most of these menus send every change of the result during the click. The cartography table and the stonecutter send a result that they compute, but clear one without a word.</remarks>
internal abstract class CombinerMenu(MenuFacts facts, int inputs) : MenuRules(facts)
{
    public override int ResultSlot => inputs;

    public override int PlayerStart => inputs + 1;

    public override bool GivesToDoubleClick(int slot) => true;

    // One item from each input. A result can only stay away when an input runs out.
    public override bool OnTake(ClickWork work, int slot)
    {
        if (slot != ResultSlot)
            return true;
        bool emptied = ConsumeEach(work, 0, inputs);
        work.Set(ResultSlot, ItemStack.Empty);
        return emptied;
    }

    public override bool Route(ClickWork work, int slot) => slot < PlayerStart
        ? ToPlayer(work, slot, reverse: slot == ResultSlot)
        : RouteIn(work, slot);

    protected abstract bool RouteIn(ClickWork work, int slot);
}

/// <summary><c>AnvilMenu</c>: takes every item and never sorts the player's slots.</summary>
internal sealed class AnvilMenu(MenuFacts facts) : CombinerMenu(facts, 2)
{
    private const int Addition = 1;
    private const int CostProperty = 0;

    public override bool? MayPickup(ClickWork work, int slot) => slot != ResultSlot ? true
        : Facts.Property(CostProperty) is { } cost ? cost > 0 && (Facts.Creative || Facts.ExperienceLevel >= cost)
        : null;

    public override bool OnTake(ClickWork work, int slot)
    {
        if (slot != ResultSlot)
            return true;

        // A repair with materials uses a part of the second stack, and the server does not send how many.
        ItemStack addition = work.Get(Addition);
        work.Set(0, ItemStack.Empty);
        work.Set(ResultSlot, ItemStack.Empty);
        if (addition.IsEmpty)
            return true;
        if (addition.Count > 1 || Era.RenameKeepsAddition)
            return false;
        work.Set(Addition, ItemStack.Empty);
        return true;
    }

    protected override bool RouteIn(ClickWork work, int slot) => work.MoveTo(slot, 0, ResultSlot);
}

/// <summary><c>SmithingMenu</c>, and <c>LegacySmithingMenu</c> of 1.19.4: without a template the two inputs take every item.</summary>
internal sealed class SmithingMenu(MenuFacts facts, bool template) : CombinerMenu(facts, template ? 3 : 2)
{
    private static readonly Identifier[] Sets = [Identifier.Minecraft("smithing_template"), Identifier.Minecraft("smithing_base"), Identifier.Minecraft("smithing_addition")];

    public override bool? MayPlace(ClickWork work, int slot, ItemStack stack) => slot >= ResultSlot || !template
        ? slot != ResultSlot
        : Facts.InRecipeSet(Sets[slot], stack);

    protected override bool RouteIn(ClickWork work, int slot)
    {
        if (!template)
            return work.GiveUp();
        for (int input = 0; input < ResultSlot; input++)
            if (work.Allows(MayPlace(work, input, work.Get(slot))) && work.Get(input).IsEmpty)
                return work.MoveTo(slot, 0, ResultSlot);
        return SortInventory(work, slot);
    }
}

/// <summary><c>GrindstoneMenu</c>: the result clears both inputs.</summary>
internal sealed class GrindstoneMenu(MenuFacts facts) : CombinerMenu(facts, 2)
{
    public override bool? MayPlace(ClickWork work, int slot, ItemStack stack) => slot >= ResultSlot ? slot != ResultSlot : MenuItems.Grinds(stack, Era);

    public override bool OnTake(ClickWork work, int slot)
    {
        if (slot != ResultSlot)
            return true;
        for (int cleared = 0; cleared <= ResultSlot; cleared++)
            work.Set(cleared, ItemStack.Empty);
        return true;
    }

    protected override bool RouteIn(ClickWork work, int slot) => work.Get(0).IsEmpty || work.Get(1).IsEmpty
        ? work.MoveTo(slot, 0, ResultSlot)
        : SortInventory(work, slot);
}

/// <summary><c>StonecutterMenu</c>: the selected recipe stays while the input lasts.</summary>
internal sealed class StonecutterMenu(MenuFacts facts) : CombinerMenu(facts, 1)
{
    public override bool GivesToDoubleClick(int slot) => !Era.StonecutterKeepsAll && slot != ResultSlot;

    public override bool OnTake(ClickWork work, int slot)
    {
        if (slot != ResultSlot)
            return true;
        ItemStack cut = work.Taken;
        work.Set(ResultSlot, ConsumeEach(work, 0, 1) ? ItemStack.Empty : cut);
        return true;
    }

    // Another input item clears the result.
    public override bool HidesChange(ClickWork work) => Era.HidesClickChanges && work.ChangedItem(0) && !work.Get(ResultSlot).IsEmpty;

    protected override bool RouteIn(ClickWork work, int slot) => work.Allows(Facts.Cuts(work.Get(slot)))
        ? work.MoveTo(slot, 0, 1)
        : SortInventory(work, slot);
}

/// <summary><c>LoomMenu</c>: banner, dye and pattern. The pattern item stays.</summary>
internal sealed class LoomMenu(MenuFacts facts) : CombinerMenu(facts, 3)
{
    private const int Pattern = 2;

    private static readonly Identifier DyeTag = Identifier.Minecraft("loom_dyes");
    private static readonly Identifier PatternTag = Identifier.Minecraft("loom_patterns");

    public override bool? MayPlace(ClickWork work, int slot, ItemStack stack)
    {
        string name = MenuItems.Name(stack);
        return slot switch
        {
            0 => name.EndsWith("_banner", StringComparison.Ordinal),
            1 => Tagged(name.EndsWith("_dye", StringComparison.Ordinal) || stack.Components.Has(DataComponents.Dye), DyeTag, stack),
            Pattern => Tagged(name.EndsWith("_banner_pattern", StringComparison.Ordinal) || stack.Components.Has(DataComponents.ProvidesBannerPatterns), PatternTag, stack),
            _ => slot != ResultSlot,
        };
    }

    public override bool OnTake(ClickWork work, int slot)
    {
        if (slot != ResultSlot)
            return true;
        bool emptied = ConsumeEach(work, 0, Pattern);
        work.Set(ResultSlot, ItemStack.Empty);
        return emptied;
    }

    protected override bool RouteIn(ClickWork work, int slot)
    {
        for (int input = 0; input < ResultSlot; input++)
            if (work.Allows(MayPlace(work, input, work.Get(slot))))
                return work.MoveTo(slot, input, input + 1);
        return SortInventory(work, slot);
    }

    private bool? Tagged(bool matches, Identifier tag, ItemStack stack) => matches && Era.TagsLoomItems ? Facts.InTag(tag, stack) : matches;
}

/// <summary><c>CartographyTableMenu</c>: a map, and the paper, map or glass pane for it.</summary>
internal sealed class CartographyMenu(MenuFacts facts) : CombinerMenu(facts, 2)
{
    public override bool? MayPlace(ClickWork work, int slot, ItemStack stack) => slot switch
    {
        0 => Era.MapsByComponent ? stack.Components.Has(DataComponents.MapId) : MenuItems.Is(stack, "filled_map"),
        1 => MenuItems.Name(stack) is "paper" or "map" or "glass_pane",
        _ => slot != ResultSlot,
    };

    public override bool GivesToDoubleClick(int slot) => slot != ResultSlot;

    public override bool OnTake(ClickWork work, int slot) => base.OnTake(work, slot) && (slot != ResultSlot || Era.CartographyTakesPlainly);

    // A missing input clears the result.
    public override bool HidesChange(ClickWork work) => Era.HidesClickChanges && !work.Get(ResultSlot).IsEmpty && (work.Get(0).IsEmpty || work.Get(1).IsEmpty);

    protected override bool RouteIn(ClickWork work, int slot)
    {
        for (int input = 0; input < ResultSlot; input++)
            if (work.Allows(MayPlace(work, input, work.Get(slot))))
                return work.MoveTo(slot, input, input + 1);
        return SortInventory(work, slot);
    }
}
