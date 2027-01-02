using System.Collections.Frozen;

namespace Umpk.Data.Java;

public static partial class JavaGameData
{
    private static readonly FrozenSet<string> LegacySingleItems = new[]
    {
        "bed", "bow", "cake", "carrot_on_a_stick", "elytra", "enchanted_book", "fishing_rod", "flint_and_steel", "knowledge_book", "saddle", "shears", "shield", "totem", "totem_of_undying", "writable_book",
        "lava_bucket", "milk_bucket", "water_bucket", "beetroot_soup", "mushroom_stew", "rabbit_stew", "potion", "splash_potion", "lingering_potion",
    }.ToFrozenSet();

    private static readonly string[] LegacySingleKinds =
    [
        "_sword", "_axe", "_pickaxe", "_shovel", "_hoe", "_helmet", "_chestplate", "_leggings", "_boots", "_horse_armor", "_shulker_box", "boat", "minecart",
    ];

    private static readonly FrozenSet<string> LegacySixteenItems = new[] { "armor_stand", "banner", "bucket", "egg", "ender_pearl", "sign", "snowball", "written_book" }.ToFrozenSet();

    /// <summary>The stack size that the 1.8 to 1.12.2 item registration gives an item. These releases have no measured table, and the sizes never changed between them.</summary>
    private static int LegacyStackSize(Identifier item)
    {
        string name = item.Path;
        if (LegacySixteenItems.Contains(name))
            return 16;
        return LegacySingleItems.Contains(name) || name.StartsWith("record_", StringComparison.Ordinal) || LegacySingleKinds.Any(kind => name.EndsWith(kind, StringComparison.Ordinal)) ? 1 : 64;
    }
}
