using Umpk.Client.Internal;
using Umpk.Game.Blocks;
using Umpk.Game.Registries;

namespace Umpk.Client.Actions;

/// <summary>Native <c>mayPlaceOn</c> predicates of plants. Received tags decide from 1.17, and the listed blocks are accepted in every version that has them.</summary>
internal static class VanillaPlacementSoil
{
    private const int DirtTagIntroduced = 755;
    private const int SandTagIntroduced = 763;
    private const int SupportTagsIntroduced = 775;

    public static bool Accepts(int protocol, PlacementSoil soil, BlockState ground, ClientRegistryTags tags)
    {
        if (!ground.Block.Id.IsMinecraft)
            return false;
        string path = ground.Block.Id.Path;
        if (protocol >= SupportTagsIntroduced && SupportTag(soil) is { } support && IsTagged(support))
            return true;
        return soil switch
        {
            PlacementSoil.Vegetation => IsVegetationGround(),
            // Dead bushes accept grass blocks only from 1.17, when the dirt tag replaced the block list.
            PlacementSoil.DryVegetation => path is "sand" or "red_sand" or "dirt" or "coarse_dirt" or "podzol" or "terracotta" or "hardened_clay" or "stained_hardened_clay"
                || path.EndsWith("_terracotta", StringComparison.Ordinal) && !path.EndsWith("_glazed_terracotta", StringComparison.Ordinal) || protocol >= DirtTagIntroduced && path != "farmland" && IsVegetationGround(),
            PlacementSoil.WitherRose => path is "netherrack" or "soul_sand" or "soul_soil" || IsVegetationGround(),
            PlacementSoil.Fungus => path is "crimson_nylium" or "warped_nylium" or "mycelium" or "soul_soil" || IsVegetationGround(),
            PlacementSoil.NetherVegetation => path is "crimson_nylium" or "warped_nylium" or "soul_soil" || IsVegetationGround(),
            PlacementSoil.ClayVegetation => path == "clay" || IsVegetationGround(),
            PlacementSoil.Mushroom => path is "mycelium" or "podzol" || protocol >= 751 && path is "crimson_nylium" or "warped_nylium",
            PlacementSoil.Farmland => path == "farmland",
            PlacementSoil.SoulSand => path == "soul_sand",
            PlacementSoil.Bamboo => path is "sand" or "red_sand" or "gravel" or "bamboo" or "bamboo_sapling" or "dirt" or "grass_block" or "podzol" or "coarse_dirt" or "mycelium"
                || IsTagged("bamboo_plantable_on"),
            PlacementSoil.SugarCane => path is "sand" or "red_sand" or "grass" or "grass_block" or "dirt" or "coarse_dirt" or "podzol" || protocol >= DirtTagIntroduced && IsTagged("dirt") || protocol >= SandTagIntroduced && IsTagged("sand"),
            PlacementSoil.Cactus => path is "cactus" or "sand" or "red_sand" || protocol >= SandTagIntroduced && IsTagged("sand"),
            PlacementSoil.Chorus => path is "end_stone" or "chorus_plant",
            _ => false,
        };

        bool IsVegetationGround() => path is "grass" or "grass_block" or "dirt" or "coarse_dirt" or "podzol" or "farmland"
            || protocol >= DirtTagIntroduced && IsTagged(protocol >= SupportTagsIntroduced ? "supports_vegetation" : "dirt");

        bool IsTagged(string tag) => tags.Contains(RegistryIds.Block, Identifier.Minecraft(tag), ground.Block.NetworkId) is true;
    }

    private static string? SupportTag(PlacementSoil soil) => soil switch
    {
        PlacementSoil.Vegetation => "supports_vegetation",
        PlacementSoil.DryVegetation => "supports_dry_vegetation",
        PlacementSoil.WitherRose => "supports_wither_rose",
        PlacementSoil.Fungus => "supports_warped_fungus",
        PlacementSoil.NetherVegetation => "supports_warped_roots",
        PlacementSoil.ClayVegetation => "supports_azalea",
        PlacementSoil.Mushroom => "overrides_mushroom_light_requirement",
        PlacementSoil.Farmland => "supports_crops",
        PlacementSoil.SoulSand => "supports_nether_wart",
        PlacementSoil.Bamboo => "supports_bamboo",
        PlacementSoil.SugarCane => "supports_sugar_cane",
        PlacementSoil.Cactus => "supports_cactus",
        PlacementSoil.Chorus => "supports_chorus_flower",
        _ => null,
    };
}
