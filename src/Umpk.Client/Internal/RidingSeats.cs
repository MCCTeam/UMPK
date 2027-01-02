using System.Collections.Frozen;

namespace Umpk.Client.Internal;

/// <summary>Where a player sits on each vehicle: the offset from the vehicle's position to the player's feet, with the vehicle looking south.</summary>
/// <remarks>Measured by mounting a player on every entity type of the original clients from 1.14.4 to 26.4.1; earlier values come from the offsets and heights in the decompiled 1.8.9 to 1.13.2 clients. Through 1.20.1 vanilla adds a riding height of the vehicle and one of the player, and from 1.20.2 it joins two attachment points. <see cref="SeatMotion"/> adds what the pose of the vehicle changes.</remarks>
internal static class RidingSeats
{
    private static readonly FrozenDictionary<string, Seat[]> s_seats = Create();

    /// <summary>Finds the seat of an entity type under its current name or one that a release before 1.13 used.</summary>
    public static bool TryGet(string path, int protocol, out Seat seat)
    {
        seat = default;
        if (!s_seats.TryGetValue(CurrentName(path), out Seat[]? steps))
            return false;

        foreach (Seat step in steps)
            if (step.Since <= protocol)
                seat = step;
        return true;
    }

    private static string CurrentName(string path) => path switch
    {
        "commandblock_minecart" => "command_block_minecart",
        "ender_crystal" => "end_crystal",
        "evocation_fangs" => "evoker_fangs",
        "evocation_illager" => "evoker",
        "eye_of_ender_signal" => "eye_of_ender",
        "fireworks_rocket" => "firework_rocket",
        "illusion_illager" => "illusioner",
        "snowman" => "snow_golem",
        "villager_golem" => "iron_golem",
        "vindication_illager" => "vindicator",
        "xp_bottle" => "experience_bottle",
        "xp_orb" => "experience_orb",
        _ => path,
    };

    private static FrozenDictionary<string, Seat[]> Create()
    {
        var seats = new Dictionary<string, Seat[]>(StringComparer.Ordinal);
        Add("acacia_boat birch_boat cherry_boat dark_oak_boat jungle_boat mangrove_boat oak_boat pale_oak_boat poplar_boat spruce_boat", At(0, -0.4125));
        Add("acacia_chest_boat birch_chest_boat cherry_chest_boat dark_oak_chest_boat jungle_chest_boat mangrove_chest_boat oak_chest_boat pale_oak_chest_boat poplar_chest_boat spruce_chest_boat", At(0, -0.4125, 0.15));
        Add("allay", At(0, 0.1), At(764, 0));
        Add("area_effect_cloud arrow experience_orb spectral_arrow trident", At(0, 0.025), At(764, -0.1));
        Add("armadillo", At(0, 0.05, 0, -0.21, 0));
        Add("axolotl", At(0, -0.035, 0, -0.1925, 0), At(764, -0.18, 0, -0.39, 0), At(775, -0.18, 0, -0.35, 0), At(776, -0.18, 0, -0.4125, 0));
        Add("bamboo_chest_raft", At(0, -0.1, 0.15));
        Add("bamboo_raft cave_spider", At(0, -0.1));
        Add("bat", At(0, 0.325), At(764, 0.3));
        Add("bee", At(0, 0.1, 0, -0.125, 0), At(764, 0, 0, -0.3, 0), At(776, -0.1, 0, -0.35, 0));
        Add("blaze player", At(0, 1), At(764, 1.2));
        Add("block_display interaction item_display lightning_bolt marker text_display", At(0, -0.35), At(764, -0.6));
        Add("boat", At(0, -0.65), At(107, -0.45), At(764, -0.4125));
        Add("bogged parched", At(0, 1.39));
        Add("breeze", At(0, 1.1), At(766, 1.17));
        Add("breeze_wind_charge wind_charge", At(0, -0.2875));
        Add("camel", At(0, 1.425, 0.5, 0.4875, 0.5), At(762, 1.425, 0.5, 0.426, 0.5), At(764, 1.4, 0.5, 0.3, 0.225), At(775, 1.4, 0.5, 0.6, 0.3), At(776, 1.4, 0.5, 0.70625, 0.3));
        Add("camel_husk", At(0, 1.4, 0.5, 0.3, 0.225), At(775, 1.4, 0.5));
        Add("cat", At(0, 0.175, 0, -0.0875, 0), At(764, -0.0875, 0, -0.34375, 0), At(776, -0.0875, 0, -0.2875, 0));
        Add("chest_boat", At(0, -0.45, 0.15), At(764, -0.4125, 0.15));
        Add("chest_minecart command_block_minecart furnace_minecart hopper_minecart minecart spawner_minecart tnt_minecart", At(0, -0.35), At(764, -0.4125));
        Add("chicken", At(0, 0, -0.1, -0.175, -0.1), At(764, 0.1, -0.1, -0.25, -0.05), At(775, 0.1, -0.1, -0.2, 0), At(776, 0.1, -0.1, -0.225, 0));
        Add("cod tadpole", At(0, -0.125), At(764, -0.3));
        Add("copper_golem", At(0, 0.38));
        Add("cow mooshroom", At(0, 0.625, 0, 0.1375, 0), At(107, 0.7, 0, 0.175, 0), At(764, 0.76875, 0, 0.084375, 0), At(776, 0.76875, 0, 0.15, 0));
        Add("creaking", At(0, 2.1));
        Add("creeper", At(0, 0.925), At(764, 1.1));
        Add("cushion ice_ball lingering_potion ominous_item_spawner splash_potion", At(0, -0.35));
        Add("dolphin", At(0, 0.1), At(764, 0), At(768, 0, 0, -0.21, 0), At(776, 0, 0, -0.2875, 0));
        Add("donkey", At(0, 0.6, 0, 0, 0), At(477, 0.525, 0, -0.0375, 0), At(764, 0.5125, 0, 0.071875, 0), At(775, 0.5125, 0, 0.165625, -0.15625));
        Add("dragon_fireball fireball shulker", At(0, 0.4));
        Add("drowned zombie", At(0, 1.1125, 0, 0.38125, 0), At(764, 1.4125, 0, 0.40625, 0), At(775, 1.4125, 0, 0.39, 0), At(776, 1.4125, 0, 0.38, 0));
        Add("egg ender_pearl experience_bottle eye_of_ender firework_rocket fishing_bobber item llama_spit potion snowball", At(0, -0.1625), At(764, -0.35));
        Add("elder_guardian", At(0, 1.148125), At(764, 1.750625));
        Add("end_crystal", At(0, 1.15), At(764, 1.4));
        Add("ender_dragon", At(0, 5.65), At(762, 2.65), At(764, 2.4));
        Add("enderman", At(0, 1.825), At(764, 2.20625));
        Add("endermite silverfish", At(0, -0.125), At(764, -0.3625));
        Add("evoker illusioner pillager vindicator", At(0, 1.1125), At(764, 1.4));
        Add("evoker_fangs", At(0, 0.25), At(764, 0.2));
        Add("falling_block tnt", At(0, 0.385), At(764, 0.38));
        Add("fox", At(0, 0.175, 0, -0.0875, 0), At(764, 0.0375, -0.25, -0.28125, -0.125), At(775, 0.0375, -0.25, -0.2175, -0.15), At(776, 0.0375, -0.25, -0.225, 0));
        Add("frog", At(0, 0.025), At(764, -0.225, -0.25));
        Add("frostbite", At(0, 1.4125, 0, 0.38, 0));
        Add("ghast", At(0, 2.65), At(764, 3.4625));
        Add("giant", At(0, 8.65), At(764, 11.4));
        Add("glow_squid squid", At(0, 0.3625), At(107, 0.25), At(764, 0.2), At(768, 0.2, 0, -0.2, 0), At(775, 0.2, 0, 0.03, 0), At(776, 0.2, 0, -0.1, 0));
        Add("goat", At(0, 0.625, 0, 0.1375, 0), At(764, 0.5125, 0, -0.04375, 0), At(775, 0.5125, 0, 0.011875, 0), At(776, 0.5125, 0, -0.06875, 0));
        Add("guardian", At(0, 0.2875), At(764, 0.375));
        Add("happy_ghast", At(0, 3.4, 1.7, 0.35, 0.40375));
        Add("hoglin", At(0, 0.9, 0, 0.15, 0), At(764, 0.89375, 0, 0.146875, 0), At(776, 0.89375, 0, 0.275, 0));
        Add("horse", At(0, 0.85, 0, 0.25, 0), At(764, 0.84375, 0, 0.2625, 0), At(775, 0.84375, 0, 0.4325, 0));
        Add("husk", At(0, 1.1125, 0, 0.38125, 0), At(764, 1.475, 0, 0.4375, 0), At(766, 1.475, 0, 0.40625, 0), At(775, 1.475, 0, 0.39, 0), At(776, 1.475, 0, 0.38, 0));
        Add("iron_golem", At(0, 1.825), At(107, 1.675), At(764, 2.1));
        Add("llama trader_llama", At(0, 0.9029, -0.3, 0.27645, -0.3), At(757, 0.772, -0.3, 0.211, -0.3), At(764, 0.77, -0.3, -0.07125, -0.15), At(775, 0.77, -0.3, 0.21, -0.15));
        Add("mannequin", At(0, 1.2));
        Add("mule", At(0, 0.6, 0, 0, 0), At(764, 0.6125, 0, 0.121875, 0), At(775, 0.6125, 0, 0.215625, -0.15625));
        Add("nautilus", At(0, 0.5375, 0, -0.03125, 0), At(776, 0.5375, 0, -0.1, 0));
        Add("ocelot", At(0, 0.175, 0, -0.0875, 0), At(764, 0.0375, 0, -0.28125, 0), At(776, 0.0375, 0, -0.2875, 0));
        Add("panda", At(0, 0.5875, 0, 0.11875, 0), At(764, 0.65, 0, -0.19375, 0), At(776, 0.65, 0, -0.0375, 0));
        Add("parrot", At(0, 0.325, 0, -0.0125, 0), At(735, 0.325), At(764, -0.1375));
        Add("phantom", At(0, 0.025), At(762, -0.175), At(764, -0.2625));
        Add("pig", At(0, 0.325, 0, -0.0125, 0), At(764, 0.26875, 0, -0.165625, 0), At(776, 0.26875, 0, -0.1, 0));
        Add("piglin", At(0, 1.444, 0, 0.547, 0), At(764, 1.4125, 0, 0.40625, 0), At(775, 1.4125, 0, 0.39, 0), At(776, 1.4125, 0, 0.38, 0));
        Add("piglin_brute", At(0, 1.1125), At(764, 1.4125));
        Add("polar_bear", At(0, 0.7, 0, 0.175, 0), At(764, 0.8, 0, 0.1, 0), At(776, 0.8, 0, 0.025, 0));
        Add("pufferfish", At(0, 0.175), At(755, -0.0875), At(764, -0.25));
        Add("rabbit", At(0, 0.175, 0, -0.0875, 0), At(107, 0.025, 0, -0.1625, 0), At(764, -0.1, 0, -0.35, 0), At(775, 0, 0, -0.2, 0));
        Add("ravager", At(0, 1.75), At(764, 1.6625, -0.0625));
        Add("salmon tropical_fish", At(0, -0.05), At(764, -0.2));
        Add("sheep", At(0, 0.625, 0, 0.1375, 0), At(764, 0.6375, 0, 0.01875, 0), At(776, 0.6375, 0, -0.0375, 0));
        Add("shulker_bullet small_fireball wither_skull", At(0, -0.115625), At(764, -0.2875));
        Add("skeleton stray", At(0, 1.1125), At(107, 1.1425), At(764, 1.39));
        Add("skeleton_horse", At(0, 0.6625, 0, 0.0625, 0), At(764, 0.71875, 0, 0.184375, 0), At(775, 0.71875, 0, 0.345, 0));
        Add("sniffer", At(0, 0.9625, 0, 0.30625, 0), At(763, 1.45, 0, 1.45, 0), At(764, 1.49375, 0, 0.446875, 0));
        Add("snow_golem", At(0, 1.075), At(764, 1.3));
        Add("spider", At(0, 0.1), At(764, 0.165));
        Add("strider", At(0, 1.15, 0, 0.3, 0), At(751, 1.16, 0, 0.31, 0), At(764, 1.1, 0, 0.25, 0), At(776, 1.1, 0, 0.05625, 0));
        Add("sulfur_cube", At(0, -0.125625, 0, -0.117812, 0));
        Add("turtle", At(0, -0.05, 0, -0.26, 0), At(764, -0.04375, -0.25, -0.48, -0.075));
        Add("vex", At(0, 0.25), At(764, 0.1375));
        Add("villager", At(0, 1, 0, 0.325, 0), At(107, 1.1125, 0, 0.38125, 0), At(764, 1.35, 0, 0.375, 0), At(775, 1.35, 0, 0.39, 0), At(776, 1.35, 0, 0.38, 0));
        Add("warden", At(0, 1.825), At(764, 2.55), At(766, 2.3));
        Add("wandering_trader", At(0, 1.1125, 0, 0.38125, 0), At(764, 1.35, 0, 0.375, 0));
        Add("witch", At(0, 1.1125), At(764, 1.6625));
        Add("wither", At(0, 2.275), At(764, 2.9));
        Add("wither_skeleton", At(0, 1.45), At(764, 1.8));
        Add("wolf", At(0, 0.25, 0, -0.05, 0), At(107, 0.2875, 0, -0.03125, 0), At(764, 0.21875, -0.0625, -0.190625, -0.03125), At(776, 0.21875, -0.0625, -0.1625, 0));
        Add("zoglin", At(0, 0.7, 0, 0.175, 0), At(751, 0.9, 0, 0.15, 0), At(764, 0.89375, 0, 0.146875, 0), At(776, 0.89375, 0, 0.275, 0));
        Add("zombie_horse", At(0, 0.85, 0, 0.25, 0), At(764, 0.71875, 0, 0.184375, 0), At(775, 0.71875, 0, 0.345, 0));
        Add("zombie_nautilus", At(0, 0.5375));
        Add("zombie_pigman", At(0, 1.1125, 0, 0.38125, 0));
        Add("zombie_villager", At(0, 1.1125, 0, 0.38125, 0), At(764, 1.525, 0, 0.4625, 0), At(766, 1.525, 0, 0.40625, 0), At(775, 1.525, 0, 0.39, 0), At(776, 1.525, 0, 0.38, 0));
        Add("zombified_piglin", At(0, 1.1125, 0, 0.38125, 0), At(764, 1.4, 0, 0.4, 0), At(775, 1.4, 0, 0.39, 0), At(776, 1.4, 0, 0.38, 0));
        Add("glow_item_frame item_frame leash_knot painting", At(0, 0.025), At(764, -0.1));
        return seats.ToFrozenDictionary(StringComparer.Ordinal);

        static Seat At(int since, double y, double z = 0, double? babyY = null, double babyZ = 0) => new(since, y, z, babyY, babyZ);

        void Add(string names, params Seat[] steps)
        {
            foreach (string name in names.Split(' '))
                seats.Add(name, steps);
        }
    }

    /// <summary>A seat from one protocol on.</summary>
    /// <param name="Since">The first protocol with this seat. The first step of a type is 0.</param>
    /// <param name="Y">The height of the player's feet over the vehicle's position.</param>
    /// <param name="Z">The distance towards the vehicle's front.</param>
    /// <param name="BabyY">The height on a baby, or null for a type without babies.</param>
    /// <param name="BabyZ">The distance towards a baby's front.</param>
    internal readonly record struct Seat(int Since, double Y, double Z = 0, double? BabyY = null, double BabyZ = 0);
}
