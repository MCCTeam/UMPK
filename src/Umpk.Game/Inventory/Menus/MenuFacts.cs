using Umpk.Game.Items;

namespace Umpk.Game.Inventory.Menus;

/// <summary>What a click depends on besides the stacks of the window. Each lookup answers null when the server has not sent the data.</summary>
internal sealed record MenuFacts
{
    public required MenuEra Era { get; init; }

    /// <summary>Whether the player has infinite materials.</summary>
    public bool Creative { get; init; }

    public int ExperienceLevel { get; init; }

    /// <summary>The selected hotbar slot, 0 to 8.</summary>
    public int SelectedHotbarSlot { get; init; }

    /// <summary>The offhand stack for a window without an offhand slot.</summary>
    public ItemStack Offhand { get; init; } = ItemStack.Empty;

    /// <summary>Reads a container data value.</summary>
    public Func<int, int?> Property { get; init; } = static _ => null;

    /// <summary>Tests an item tag.</summary>
    public Func<Identifier, ItemStack, bool?> InTag { get; init; } = static (_, _) => null;

    /// <summary>Tests one of the item sets of the recipes, for example <c>furnace_input</c>.</summary>
    public Func<Identifier, ItemStack, bool?> InRecipeSet { get; init; } = static (_, _) => null;

    /// <summary>Tests whether a stonecutter has a recipe for a stack.</summary>
    public Func<ItemStack, bool?> Cuts { get; init; } = static _ => null;
}
