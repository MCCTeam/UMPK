using Umpk.Game.Registries;

namespace Umpk.Data.Java;

/// <summary>The built-in biome ids of protocols 47-736. Chunks of that age carry numeric biome ids and the server never says what they mean, so the table has to ship with the library. From 1.16.2 (751) the server sends its own registry and this one stays empty.</summary>
/// <remarks>
/// <para>Each table was read from the official server jar: the 1.9-1.12.2 registrations are identical, 1.13 renamed most entries, 1.14 added the bamboo jungles, and 1.16 added four nether biomes and renamed the original one. A name is always the one its own version uses, so id 8 is <c>hell</c>, then <c>nether</c>, then <c>nether_wastes</c>.</para>
/// <para>1.8 has the same ids but only display names such as "Extreme Hills+". It gets the 1.9 identifiers, minus <c>void</c> (127), which 1.9 added.</para>
/// </remarks>
internal static class JavaBiomes
{
    private const int FirstVoidProtocol = 107;
    private const int FirstFlattenedProtocol = 393;
    private const int FirstBambooProtocol = 477;
    private const int FirstNetherUpdateProtocol = 735;
    private const int FirstServerRegistryProtocol = 751;

    private const int VoidId = 127;
    private const int NetherId = 8;

    private static readonly (int Id, string Name)[] Numeric =
    [
        (0, "ocean"),
        (1, "plains"),
        (2, "desert"),
        (3, "extreme_hills"),
        (4, "forest"),
        (5, "taiga"),
        (6, "swampland"),
        (7, "river"),
        (8, "hell"),
        (9, "sky"),
        (10, "frozen_ocean"),
        (11, "frozen_river"),
        (12, "ice_flats"),
        (13, "ice_mountains"),
        (14, "mushroom_island"),
        (15, "mushroom_island_shore"),
        (16, "beaches"),
        (17, "desert_hills"),
        (18, "forest_hills"),
        (19, "taiga_hills"),
        (20, "smaller_extreme_hills"),
        (21, "jungle"),
        (22, "jungle_hills"),
        (23, "jungle_edge"),
        (24, "deep_ocean"),
        (25, "stone_beach"),
        (26, "cold_beach"),
        (27, "birch_forest"),
        (28, "birch_forest_hills"),
        (29, "roofed_forest"),
        (30, "taiga_cold"),
        (31, "taiga_cold_hills"),
        (32, "redwood_taiga"),
        (33, "redwood_taiga_hills"),
        (34, "extreme_hills_with_trees"),
        (35, "savanna"),
        (36, "savanna_rock"),
        (37, "mesa"),
        (38, "mesa_rock"),
        (39, "mesa_clear_rock"),
        (127, "void"),
        (129, "mutated_plains"),
        (130, "mutated_desert"),
        (131, "mutated_extreme_hills"),
        (132, "mutated_forest"),
        (133, "mutated_taiga"),
        (134, "mutated_swampland"),
        (140, "mutated_ice_flats"),
        (149, "mutated_jungle"),
        (151, "mutated_jungle_edge"),
        (155, "mutated_birch_forest"),
        (156, "mutated_birch_forest_hills"),
        (157, "mutated_roofed_forest"),
        (158, "mutated_taiga_cold"),
        (160, "mutated_redwood_taiga"),
        (161, "mutated_redwood_taiga_hills"),
        (162, "mutated_extreme_hills_with_trees"),
        (163, "mutated_savanna"),
        (164, "mutated_savanna_rock"),
        (165, "mutated_mesa"),
        (166, "mutated_mesa_rock"),
        (167, "mutated_mesa_clear_rock"),
    ];

    private static readonly (int Id, string Name)[] Flattened =
    [
        (0, "ocean"),
        (1, "plains"),
        (2, "desert"),
        (3, "mountains"),
        (4, "forest"),
        (5, "taiga"),
        (6, "swamp"),
        (7, "river"),
        (8, "nether"),
        (9, "the_end"),
        (10, "frozen_ocean"),
        (11, "frozen_river"),
        (12, "snowy_tundra"),
        (13, "snowy_mountains"),
        (14, "mushroom_fields"),
        (15, "mushroom_field_shore"),
        (16, "beach"),
        (17, "desert_hills"),
        (18, "wooded_hills"),
        (19, "taiga_hills"),
        (20, "mountain_edge"),
        (21, "jungle"),
        (22, "jungle_hills"),
        (23, "jungle_edge"),
        (24, "deep_ocean"),
        (25, "stone_shore"),
        (26, "snowy_beach"),
        (27, "birch_forest"),
        (28, "birch_forest_hills"),
        (29, "dark_forest"),
        (30, "snowy_taiga"),
        (31, "snowy_taiga_hills"),
        (32, "giant_tree_taiga"),
        (33, "giant_tree_taiga_hills"),
        (34, "wooded_mountains"),
        (35, "savanna"),
        (36, "savanna_plateau"),
        (37, "badlands"),
        (38, "wooded_badlands_plateau"),
        (39, "badlands_plateau"),
        (40, "small_end_islands"),
        (41, "end_midlands"),
        (42, "end_highlands"),
        (43, "end_barrens"),
        (44, "warm_ocean"),
        (45, "lukewarm_ocean"),
        (46, "cold_ocean"),
        (47, "deep_warm_ocean"),
        (48, "deep_lukewarm_ocean"),
        (49, "deep_cold_ocean"),
        (50, "deep_frozen_ocean"),
        (127, "the_void"),
        (129, "sunflower_plains"),
        (130, "desert_lakes"),
        (131, "gravelly_mountains"),
        (132, "flower_forest"),
        (133, "taiga_mountains"),
        (134, "swamp_hills"),
        (140, "ice_spikes"),
        (149, "modified_jungle"),
        (151, "modified_jungle_edge"),
        (155, "tall_birch_forest"),
        (156, "tall_birch_hills"),
        (157, "dark_forest_hills"),
        (158, "snowy_taiga_mountains"),
        (160, "giant_spruce_taiga"),
        (161, "giant_spruce_taiga_hills"),
        (162, "modified_gravelly_mountains"),
        (163, "shattered_savanna"),
        (164, "shattered_savanna_plateau"),
        (165, "eroded_badlands"),
        (166, "modified_wooded_badlands_plateau"),
        (167, "modified_badlands_plateau"),
    ];

    private static readonly (int Id, string Name)[] BambooAdditions =
    [
        (168, "bamboo_jungle"),
        (169, "bamboo_jungle_hills"),
    ];

    private static readonly (int Id, string Name)[] NetherAdditions =
    [
        (170, "soul_sand_valley"),
        (171, "crimson_forest"),
        (172, "warped_forest"),
        (173, "basalt_deltas"),
    ];

    /// <summary>Builds the biome registry a protocol starts a session with. Empty from 751, where the server supplies it.</summary>
    internal static Registry<BiomeDefinition> Build(int protocol)
    {
        var builder = new RegistryBuilder<BiomeDefinition>(RegistryIds.Biome);
        if (protocol >= FirstServerRegistryProtocol)
            return builder.Build();

        var definition = new BiomeDefinition();
        foreach ((int id, string name) in protocol >= FirstFlattenedProtocol ? Flattened : Numeric)
        {
            if (id == VoidId && protocol < FirstVoidProtocol)
                continue;

            string current = id == NetherId && protocol >= FirstNetherUpdateProtocol ? "nether_wastes" : name;
            builder.Add(id, Identifier.Minecraft(current), definition);
        }

        if (protocol >= FirstBambooProtocol)
            foreach ((int id, string name) in BambooAdditions)
                builder.Add(id, Identifier.Minecraft(name), definition);

        if (protocol >= FirstNetherUpdateProtocol)
            foreach ((int id, string name) in NetherAdditions)
                builder.Add(id, Identifier.Minecraft(name), definition);

        return builder.Build();
    }
}
