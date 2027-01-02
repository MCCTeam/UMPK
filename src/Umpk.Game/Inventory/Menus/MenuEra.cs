namespace Umpk.Game.Inventory.Menus;

/// <summary>How a release reacts to a click on a bundle.</summary>
internal enum BundleClicks
{
    /// <summary>The release has no bundle.</summary>
    None,

    /// <summary>A right click puts into or takes out of the bundle.</summary>
    Secondary,

    /// <summary>A left click puts into the bundle and a right click takes out of it.</summary>
    Both,
}

/// <summary>Where a release looks up the blaze powder of a brewing stand.</summary>
internal enum BrewingFuelSource
{
    /// <summary>The stand has no fuel slot.</summary>
    None,

    /// <summary>The item itself.</summary>
    Item,

    /// <summary>The <c>brewing_fuel</c> item tag.</summary>
    Tag,

    /// <summary>The <c>brewing_fuel</c> component.</summary>
    Component,
}

/// <summary>Which items a release equips with a shift-click.</summary>
internal enum QuickEquip
{
    /// <summary>Armor only.</summary>
    Armor,

    /// <summary>Armor, the carved pumpkin, heads and the elytra.</summary>
    Worn,

    /// <summary>Also the shield, into the offhand.</summary>
    WornAndOffhand,
}

/// <summary>The differences between the vanilla menu classes of the supported releases. Each member names the behavior, and the value for a release is fixed when the client connects.</summary>
internal readonly record struct MenuEra
{
    /// <summary><c>moveItemStackTo</c> puts the whole stack into the first empty slot, without <c>mayPlace</c> and without the slot limit.</summary>
    public bool PlacesUnchecked { get; init; }

    /// <summary><c>moveItemStackTo</c> merges up to the limit of the slot instead of the limit of the stack.</summary>
    public bool MergesToSlotLimit { get; init; }

    /// <summary>A quick-move click returns the stack of the first <c>quickMoveStack</c> call, also when the whole stack moved.</summary>
    public bool ReturnsFirstMove { get; init; }

    /// <summary>A slot that refuses its own stack gives it whole or not at all.</summary>
    public bool KeepsResultsWhole { get; init; }

    /// <summary>A drag over one slot is a pickup click with the drag type as its button.</summary>
    public bool OneSlotDragIsPickup { get; init; }

    /// <summary>A number key moves the hotbar stack to a free slot when it cannot take the place of the clicked stack.</summary>
    public bool SwapMakesRoom { get; init; }

    /// <summary>Button 40 swaps with the offhand.</summary>
    public bool SwapsOffhand { get; init; }

    /// <summary>Throwing a whole stack repeats while the slot refills with the same item.</summary>
    public bool ThrowRepeats { get; init; }

    /// <summary>The offhand is a slot, and a picked-up stack merges into the selected slot and the offhand first.</summary>
    public bool HasOffhand { get; init; }

    public BundleClicks Bundles { get; init; }

    public QuickEquip Equips { get; init; }

    /// <summary>The uncarved pumpkin fits the head.</summary>
    public bool WearsPumpkin { get; init; }

    /// <summary>The player drops the part of a quick-moved crafting result that finds no slot.</summary>
    public bool DropsCraftedRest { get; init; }

    /// <summary>The server never sends a crafting result on its own: the vanilla client finds the recipe itself. The result then reaches this client only with the whole window.</summary>
    public bool HidesCraftingResult { get; init; }

    /// <summary>The server does not send the slots that changed within an accepted click, unless the menu itself sends them during the click. What the menu keeps quiet reaches this client only with the whole window.</summary>
    public bool HidesClickChanges { get; init; }

    /// <summary>A quick-move from the player's slots fills the grid of a crafting table first.</summary>
    public bool QuickMovesToGrid { get; init; }

    public BrewingFuelSource BrewingFuel { get; init; }

    /// <summary>The brewing stand tests the fuel before the reagent.</summary>
    public bool BrewsFuelFirst { get; init; }

    /// <summary>The brewing stand tries the reagent slot only while it is empty.</summary>
    public bool ReagentNeedsEmptySlot { get; init; }

    /// <summary>The brewing stand takes a bottle only from a stack of one.</summary>
    public bool BrewsSingleBottles { get; init; }

    /// <summary>The server sends the reagents and the brewing inputs as item sets.</summary>
    public bool SendsBrewingSets { get; init; }

    /// <summary>The identities of the brewing reagents are known for the release.</summary>
    public bool KnowsReagents { get; init; }

    /// <summary>The breeze rod, the cobweb, the slime block and stone are brewing reagents.</summary>
    public bool BrewsTrialPotions { get; init; }

    /// <summary>The enchanting table keeps the tag of an item that it takes from a larger stack.</summary>
    public bool EnchantsSplitStack { get; init; }

    /// <summary>The beacon payment is an item tag.</summary>
    public bool TagsBeaconPayment { get; init; }

    /// <summary>A grindstone accepts an enchanted book without enchantments.</summary>
    public bool GrindsAnyEnchantedBook { get; init; }

    /// <summary>A stonecutter never gives to a double click.</summary>
    public bool StonecutterKeepsAll { get; init; }

    /// <summary>A cartography table recognizes a map by its <c>map_id</c> component.</summary>
    public bool MapsByComponent { get; init; }

    /// <summary>A cartography table takes the same items from its inputs for a click and for a quick-move.</summary>
    public bool CartographyTakesPlainly { get; init; }

    /// <summary>The loom dyes and patterns are item tags.</summary>
    public bool TagsLoomItems { get; init; }

    /// <summary>The smithing table has a template slot.</summary>
    public bool SmithsWithTemplate { get; init; }

    /// <summary>A rename keeps the second stack of the anvil.</summary>
    public bool RenameKeepsAddition { get; init; }

    /// <summary>A quick-move that the mount refuses goes between the main inventory and the hotbar.</summary>
    public bool MountSortsInventory { get; init; }

    /// <summary>The lectern has its own <c>quickMoveStack</c>; the inherited one never ends the click.</summary>
    public bool LecternQuickMoves { get; init; }
}
