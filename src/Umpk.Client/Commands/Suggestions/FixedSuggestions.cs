namespace Umpk.Client.Commands.Suggestions;

/// <summary>The argument values that are the same for every session.</summary>
internal static class FixedSuggestions
{
    private static readonly string[] Colors =
    [
        "black", "dark_blue", "dark_green", "dark_aqua", "dark_red", "dark_purple", "gold", "gray",
        "dark_gray", "blue", "green", "aqua", "red", "light_purple", "yellow", "white",
    ];

    private static readonly string[] DisplaySlots = ["list", "sidebar", .. Colors.Select(static color => $"sidebar.team.{color}")];

    public static IReadOnlyList<string> GameModes { get; } = ["survival", "creative", "adventure", "spectator"];

    public static IReadOnlyList<string> TimeUnits { get; } = ["d", "s", "t"];

    /// <summary>The values of an argument type, or null for a type whose values are not fixed.</summary>
    public static IEnumerable<string>? For(string? parser, SuggestionRules rules) => parser switch
    {
        "minecraft:color" => [.. Colors, "reset"],
        "minecraft:team_color" => Colors,
        "minecraft:hex_color" => ["F00", "FF0000"],
        "minecraft:operation" => ["=", "+=", "-=", "*=", "/=", "%=", "<", ">", "><"],
        "minecraft:entity_anchor" => ["feet", "eyes"],
        "minecraft:gamemode" => GameModes,
        "minecraft:swing_animation" => ["none", "whack", "stab"],
        "minecraft:template_mirror" => ["none", "left_right", "front_back"],
        "minecraft:template_rotation" => ["none", "clockwise_90", "180", "counterclockwise_90"],
        "minecraft:heightmap" => ["world_surface", "ocean_floor", "motion_blocking", "motion_blocking_no_leaves"],
        "minecraft:scoreboard_slot" => [.. DisplaySlots, rules.SnakeCaseBelowName ? "below_name" : "belowName"],
        "minecraft:item_slot" => rules.Slots.Single,
        "minecraft:item_slots" => rules.Slots.All,
        _ => null,
    };
}
