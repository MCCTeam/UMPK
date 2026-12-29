using Umpk.Client.Internal;
using Umpk.Game.Blocks;
using Umpk.Game.Registries;

namespace Umpk.Client.Actions;

/// <summary>Native <c>mayPlaceOn</c> predicates of plants. Received tags decide from 1.17, and the listed blocks are accepted in every version that has them.</summary>
internal static class VanillaPlacementSoil
{
    public static bool Accepts(int protocol, PlacementSoil soil, BlockState ground, ClientRegistryTags tags)
    {
        if (!ground.Block.Id.IsMinecraft)
            return false;
        string path = ground.Block.Id.Path;
        return soil switch
        {
            PlacementSoil.Vegetation => IsVegetationGround(),
            // Dead bushes accept grass blocks only from 1.17, when the dirt tag replaced the block list.
            PlacementSoil.DryVegetation => path is "sand" or "red_sand" or "dirt" or "coarse_dirt" or "podzol" or "terracotta" or "hardened_clay" or "stained_hardened_clay"
                || path.EndsWith("_terracotta", StringComparison.Ordinal) && !path.EndsWith("_glazed_terracotta", StringComparison.Ordinal) || protocol >= 755 && path != "farmland" && IsVegetationGround(),
            PlacementSoil.WitherRose => path is "netherrack" or "soul_sand" or "soul_soil" || IsVegetationGround(),
            PlacementSoil.NetherVegetation => path is "crimson_nylium" or "warped_nylium" or "soul_soil" || IsVegetationGround(),
            PlacementSoil.ClayVegetation => path == "clay" || IsVegetationGround(),
            PlacementSoil.Mushroom => path is "mycelium" or "podzol" || protocol >= 751 && path is "crimson_nylium" or "warped_nylium",
            PlacementSoil.Farmland => path == "farmland",
            PlacementSoil.SoulSand => path == "soul_sand",
            PlacementSoil.Bamboo => path is "sand" or "red_sand" or "gravel" or "bamboo" or "bamboo_sapling" or "dirt" or "grass_block" or "podzol" or "coarse_dirt" or "mycelium"
                || tags.Contains(RegistryIds.Block, Identifier.Minecraft(protocol >= 775 ? "supports_bamboo" : "bamboo_plantable_on"), ground.Block.NetworkId) is true,
            PlacementSoil.SugarCane => path is "sand" or "red_sand" or "grass" or "grass_block" or "dirt" or "coarse_dirt" or "podzol",
            PlacementSoil.Cactus => path is "cactus" or "sand" or "red_sand",
            PlacementSoil.Chorus => path is "end_stone" or "chorus_plant",
            _ => false,
        };

        bool IsVegetationGround() => path is "grass" or "grass_block" or "dirt" or "coarse_dirt" or "podzol" or "farmland"
            || protocol >= 755 && tags.Contains(RegistryIds.Block, Identifier.Minecraft(protocol >= 775 ? "supports_vegetation" : "dirt"), ground.Block.NetworkId) is true;
    }
}
