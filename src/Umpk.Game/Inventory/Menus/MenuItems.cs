using System.Collections.Frozen;
using Umpk.Game.Items;
using Umpk.Game.Items.Components;
using Umpk.Nbt;

namespace Umpk.Game.Inventory.Menus;

/// <summary>The equipment slot that an item names.</summary>
internal enum WornSlot
{
    None,
    Offhand,
    Feet,
    Legs,
    Chest,
    Head,
}

/// <summary>The properties that vanilla fixes in its item classes and that a click tests. Names cover the ids before and after the flattening.</summary>
internal static class MenuItems
{
    private const int LegacyBindingCurseId = 10;
    private const int LegacyLapisDamage = 4;

    private static readonly Identifier BindingCurse = Identifier.Minecraft("binding_curse");

    private static readonly FrozenSet<string> Heads = new[] { "skeleton_skull", "wither_skeleton_skull", "player_head", "zombie_head", "creeper_head", "dragon_head", "piglin_head", "skull", "carved_pumpkin" }.ToFrozenSet();

    private static readonly FrozenSet<string> Damageable = new[] { "bow", "crossbow", "trident", "mace", "shield", "elytra", "fishing_rod", "carrot_on_a_stick", "warped_fungus_on_a_stick", "flint_and_steel", "shears", "brush", "wolf_armor" }.ToFrozenSet();

    private static readonly string[] DamageableKinds = ["_sword", "_axe", "_pickaxe", "_shovel", "_hoe", "_spear", "_helmet", "_chestplate", "_leggings", "_boots"];

    private static readonly FrozenSet<string> Reagents = new[] { "nether_wart", "redstone", "glowstone_dust", "fermented_spider_eye", "gunpowder", "dragon_breath", "sugar", "rabbit_foot", "glistering_melon_slice", "spider_eye", "pufferfish", "magma_cream", "golden_carrot", "blaze_powder", "ghast_tear", "turtle_helmet", "phantom_membrane" }.ToFrozenSet();

    private static readonly FrozenSet<string> TrialReagents = new[] { "breeze_rod", "cobweb", "slime_block", "stone" }.ToFrozenSet();

    // The items whose use in a recipe can leave something in the grid: a crafting remainder, or the original that a copy recipe returns.
    private static readonly FrozenSet<string> LeaveRemainder = new[] { "water_bucket", "lava_bucket", "milk_bucket", "honey_bottle", "dragon_breath", "written_book", "banner" }.ToFrozenSet();

    public static string Name(ItemStack stack) => stack.IsEmpty ? "" : stack.Item.Id.Path;

    public static bool Is(ItemStack stack, string name) => !stack.IsEmpty && stack.Item.Id.IsMinecraft && stack.Item.Id.Path == name;

    public static bool IsBundle(ItemStack stack) => Is(stack, "bundle") || Name(stack).EndsWith("_bundle", StringComparison.Ordinal);

    public static bool IsShulkerBox(ItemStack stack) => Is(stack, "shulker_box") || Name(stack).EndsWith("_shulker_box", StringComparison.Ordinal);

    public static bool IsLapis(ItemStack stack) => Is(stack, "lapis_lazuli") || (Is(stack, "dye") && stack.Damage == LegacyLapisDamage);

    public static bool IsBottle(ItemStack stack) => Name(stack) is "potion" or "splash_potion" or "lingering_potion" or "glass_bottle";

    public static bool IsReagent(ItemStack stack, MenuEra era) => Reagents.Contains(Name(stack)) || (era.BrewsTrialPotions && TrialReagents.Contains(Name(stack)));

    public static bool IsMountEquipment(ItemStack stack) => Name(stack) is "saddle" or "carpet" || Name(stack).EndsWith("_horse_armor", StringComparison.Ordinal) || Name(stack).EndsWith("_nautilus_armor", StringComparison.Ordinal) || Name(stack).EndsWith("_carpet", StringComparison.Ordinal) || stack.Components.Has(DataComponents.Equippable);

    public static bool CanLeaveRemainder(ItemStack stack) => LeaveRemainder.Contains(Name(stack)) || Name(stack).EndsWith("_banner", StringComparison.Ordinal);

    /// <summary>The slot in which the player wears the item, or null when the component limits who can wear it.</summary>
    public static WornSlot? Worn(ItemStack stack, MenuEra era)
    {
        if (stack.Components.TryGet(DataComponents.Equippable, out EquippableComponent? equippable))
        {
            WornSlot slot = equippable.Slot switch { 1 => WornSlot.Feet, 2 => WornSlot.Legs, 3 => WornSlot.Chest, 4 => WornSlot.Head, 5 => WornSlot.Offhand, _ => WornSlot.None };
            return slot != WornSlot.None && equippable.AllowedEntities is not null ? null : slot;
        }

        string name = Name(stack);
        if (IsArmor(name))
            return name[name.LastIndexOf('_')..] switch { "_helmet" => WornSlot.Head, "_chestplate" => WornSlot.Chest, "_leggings" => WornSlot.Legs, _ => WornSlot.Feet };

        return name switch
        {
            "elytra" => WornSlot.Chest,
            "shield" => WornSlot.Offhand,
            "pumpkin" when era.WearsPumpkin => WornSlot.Head,
            _ => Heads.Contains(name) ? WornSlot.Head : WornSlot.None,
        };
    }

    public static bool IsArmor(string name) => name.EndsWith("_helmet", StringComparison.Ordinal) || name.EndsWith("_chestplate", StringComparison.Ordinal) || name.EndsWith("_leggings", StringComparison.Ordinal) || name.EndsWith("_boots", StringComparison.Ordinal);

    /// <summary>Whether an enchantment keeps the worn item in its slot, or null when the client cannot name one of the enchantments.</summary>
    public static bool? IsBound(ItemStack stack)
    {
        if (stack.Components.TryGet(DataComponents.Enchantments, out EnchantmentsComponent? enchantments))
        {
            if (enchantments.Enchantments.Any(static instance => !instance.Enchantment.IsDefault && instance.Enchantment.Id == BindingCurse))
                return true;
            return enchantments.Enchantments.Any(static instance => instance.Enchantment.IsDefault) ? null : false;
        }

        return stack.Components.TryGet(DataComponents.LegacyNbt, out LegacyNbtComponent? legacy)
            && (Any(legacy.Nbt.GetList("ench"), static entry => entry.GetShort("id") == LegacyBindingCurseId)
                || Any(legacy.Nbt.GetList("Enchantments"), static entry => Identifier.TryParse(entry.GetString("id"), out Identifier id) && id == BindingCurse));
    }

    /// <summary>Whether a grindstone accepts the stack.</summary>
    public static bool Grinds(ItemStack stack, MenuEra era)
    {
        if (era.GrindsAnyEnchantedBook && Is(stack, "enchanted_book"))
            return true;
        if (stack.Enchantments.Count > 0
            || (stack.Components.TryGet(DataComponents.StoredEnchantments, out StoredEnchantmentsComponent? stored) && stored.Enchantments.Count > 0))
            return true;
        if (stack.Components.TryGet(DataComponents.LegacyNbt, out LegacyNbtComponent? legacy))
        {
            if (legacy.Nbt.GetList("Enchantments") is { Count: > 0 })
                return true;
            if (legacy.Nbt.GetBool("Unbreakable"))
                return false;
        }

        return !stack.Components.Has(DataComponents.Unbreakable)
            && (stack.MaxDamage > 0 || Damageable.Contains(Name(stack)) || DamageableKinds.Any(kind => Name(stack).EndsWith(kind, StringComparison.Ordinal)));
    }

    private static bool Any(NbtList? list, Func<NbtCompound, bool> matches) => list is not null && list.OfType<NbtCompound>().Any(matches);
}
