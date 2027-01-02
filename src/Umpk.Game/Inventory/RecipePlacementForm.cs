namespace Umpk.Game.Inventory;

/// <summary>Which wire form a version uses to ask the recipe book to fill a crafting menu. The wire-form taxonomy is a game fact, not a client-runtime detail: both forms travel under the one <c>minecraft:place_recipe</c> identifier and a version binds exactly one of the two records, so this is usable wherever that fact matters, including a future server role.</summary>
public enum RecipePlacementForm
{
    /// <summary>The version has no place-recipe packet. True below 1.12.1.</summary>
    None,

    /// <summary>The 1.13 through 1.21.1 form: the recipe travels as a resource location.</summary>
    ResourceName,

    /// <summary>The numeric form: a network recipe-display id on 1.21.2+, a crafting-manager recipe id on 1.12.1 and 1.12.2.</summary>
    NetworkId,
}
