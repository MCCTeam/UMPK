using Umpk.Client.State;
using Umpk.Game;
using Umpk.Game.Inventory;
using Umpk.Game.Inventory.Menus;
using Umpk.Game.Items;
using Umpk.Game.Players;
using Umpk.Game.Registries;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Client.Internal;

/// <summary>Selects the click rules for the window that the client has open, and gives them the synchronized data that they ask for.</summary>
internal static class ClientMenus
{
    private const int PlayerSlots = 36;

    /// <summary>The menu differences of a release, from the decompiled menu classes.</summary>
    public static MenuEra EraOf(int protocol) => new()
    {
        PlacesUnchecked = protocol < JavaProtocols.V1_11,
        MergesToSlotLimit = protocol >= JavaProtocols.V1_20_5,
        ReturnsFirstMove = protocol < JavaProtocols.V1_11,
        KeepsResultsWhole = protocol >= JavaProtocols.V1_17,
        OneSlotDragIsPickup = protocol >= JavaProtocols.V1_17,
        SwapMakesRoom = protocol < JavaProtocols.V1_9,
        SwapsOffhand = protocol >= JavaProtocols.V1_16,
        ThrowRepeats = protocol >= JavaProtocols.V1_21_2,
        HasOffhand = protocol >= JavaProtocols.V1_9,
        Bundles = protocol switch { < JavaProtocols.V1_17 => BundleClicks.None, < JavaProtocols.V1_21_2 => BundleClicks.Secondary, _ => BundleClicks.Both },
        Equips = protocol switch { < JavaProtocols.V1_9 => QuickEquip.Armor, < JavaProtocols.V1_10 => QuickEquip.Worn, _ => QuickEquip.WornAndOffhand },
        WearsPumpkin = protocol < JavaProtocols.V1_13,
        DropsCraftedRest = protocol >= JavaProtocols.V1_11,
        HidesCraftingResult = protocol < JavaProtocols.V1_12,
        HidesClickChanges = protocol < JavaProtocols.V1_17,
        QuickMovesToGrid = protocol >= JavaProtocols.V1_15,
        BrewingFuel = protocol switch { < JavaProtocols.V1_9 => BrewingFuelSource.None, < JavaProtocols.V1_21_2 => BrewingFuelSource.Item, < JavaProtocols.V26_3 => BrewingFuelSource.Tag, _ => BrewingFuelSource.Component },
        BrewsFuelFirst = protocol >= JavaProtocols.V1_15,
        ReagentNeedsEmptySlot = protocol < JavaProtocols.V1_11,
        BrewsSingleBottles = protocol is >= JavaProtocols.V1_11 and < JavaProtocols.V1_20_5,
        SendsBrewingSets = protocol >= JavaProtocols.V26_3,
        KnowsReagents = protocol >= JavaProtocols.V1_13,
        BrewsTrialPotions = protocol >= JavaProtocols.V1_20_5,
        EnchantsSplitStack = protocol >= JavaProtocols.V1_16,
        TagsBeaconPayment = protocol >= JavaProtocols.V1_16,
        GrindsAnyEnchantedBook = protocol < JavaProtocols.V1_20_5,
        StonecutterKeepsAll = protocol < JavaProtocols.V1_15,
        MapsByComponent = protocol >= JavaProtocols.V1_21_2,
        CartographyTakesPlainly = protocol >= JavaProtocols.V1_16_2,
        TagsLoomItems = protocol >= JavaProtocols.V26_1,
        SmithsWithTemplate = protocol >= JavaProtocols.V1_19_4,
        RenameKeepsAddition = protocol >= JavaProtocols.V1_21_2,
        MountSortsInventory = protocol >= JavaProtocols.V1_15,
        LecternQuickMoves = protocol >= JavaProtocols.V1_19,
    };

    /// <summary>The rules for the active window. A window of an unknown kind, or one without all its slots yet, gets the generic layout.</summary>
    public static MenuRules RulesFor(ClientState state, int protocol)
    {
        InventoryState inventory = state.Inventory;
        MenuFacts facts = FactsOf(state, EraOf(protocol));
        int slots = inventory.ActiveSlotCount;
        MenuRules? rules = !inventory.HasOpenContainer ? new PlayerMenu(facts)
            : inventory.IsMountOpen ? new MountMenu(facts, slots)
            : Create(KindOf(inventory), facts, slots);
        return rules is not null && slots >= rules.PlayerStart + (rules.PlayerStart < 0 ? 0 : PlayerSlots)
            ? rules
            : new LayoutRules(GenericLayouts.For(slots, inventory.HasOpenContainer), facts);
    }

    private static string? KindOf(InventoryState inventory) => inventory.OpenContainerLegacyWindowType is { } legacy
        ? legacy.StartsWith("minecraft:", StringComparison.Ordinal) ? legacy["minecraft:".Length..] : legacy
        : inventory.OpenContainerMenuType is { Id.IsMinecraft: true } menu ? menu.Id.Path : null;

    private static MenuRules? Create(string? kind, MenuFacts facts, int slots) => kind switch
    {
        "generic_9x1" or "generic_9x2" or "generic_9x3" or "generic_9x4" or "generic_9x5" or "generic_9x6" or "generic_3x3" or "hopper" or "jukebox"
            or "chest" or "container" or "dispenser" or "dropper" => slots >= PlayerSlots ? new StorageMenu(facts, slots - PlayerSlots) : null,
        "shulker_box" => slots >= PlayerSlots ? new ShulkerBoxMenu(facts, slots - PlayerSlots) : null,
        "EntityHorse" => new MountMenu(facts, slots),
        "crafter_3x3" => new CrafterMenu(facts),
        "crafting" or "crafting_table" => new CraftingTableMenu(facts),
        "furnace" => new FurnaceMenu(facts, Identifier.Minecraft("furnace_input")),
        "blast_furnace" => new FurnaceMenu(facts, Identifier.Minecraft("blast_furnace_input")),
        "smoker" => new FurnaceMenu(facts, Identifier.Minecraft("smoker_input")),
        "brewing_stand" => new BrewingStandMenu(facts),
        "enchantment" or "enchanting_table" => new EnchantingMenu(facts),
        "beacon" => new BeaconMenu(facts),
        "merchant" or "villager" => new TradingMenu(facts),
        "anvil" => new AnvilMenu(facts),
        "smithing" => new SmithingMenu(facts, facts.Era.SmithsWithTemplate),
        "legacy_smithing" => new SmithingMenu(facts, template: false),
        "grindstone" => new GrindstoneMenu(facts),
        "stonecutter" => new StonecutterMenu(facts),
        "loom" => new LoomMenu(facts),
        "cartography" or "cartography_table" => new CartographyMenu(facts),
        "lectern" => new LecternMenu(facts),
        _ => null,
    };

    private static MenuFacts FactsOf(ClientState state, MenuEra era)
    {
        InventoryState inventory = state.Inventory;
        return new MenuFacts
        {
            Era = era,
            Creative = state.Self.GameMode == GameMode.Creative,
            ExperienceLevel = state.Self.ExperienceLevel,
            SelectedHotbarSlot = state.Self.HeldSlot,
            Offhand = era.HasOffhand && inventory.PlayerSlots.Count > PlayerMenu.Offhand ? inventory.PlayerSlots[PlayerMenu.Offhand] : ItemStack.Empty,
            Property = property => inventory.Properties.TryGetValue(property, out int value) ? value : null,
            InTag = (tag, stack) => state.RegistryTags.Contains(RegistryIds.Item, tag, stack.Item.NetworkId),
            InRecipeSet = (set, stack) => state.Recipes.Inputs?.Contains(set, stack.Item.NetworkId),
            Cuts = stack => Cuts(state, stack.Item.NetworkId),
        };
    }

    private static bool? Cuts(ClientState state, int item)
    {
        if (state.Recipes.Inputs?.Cuts is not { } recipes)
            return null;
        bool unknown = false;
        foreach (StonecutterRecipe recipe in recipes)
        {
            bool? accepts = recipe.Input switch
            {
                RecipeIngredient.Items items => items.ItemIds.Contains(item),
                RecipeIngredient.Tag tag => state.RegistryTags.Contains(RegistryIds.Item, Identifier.Parse(tag.Name), item),
                _ => null,
            };
            if (accepts == true)
                return true;
            unknown |= accepts is null;
        }
        return unknown ? null : false;
    }
}
