using Umpk.Data.Java;
using Umpk.Game.Blocks;
using Umpk.Game.Items;
using Umpk.Game.Registries;
using Umpk.Geometry;

namespace Umpk.Client.Actions;

/// <summary>The neighbor condition that native <c>canSurvive</c> and <c>getStateForPlacement</c> apply to a block item. "Any" conditions do not depend on the view direction, because native placement tries every candidate direction.</summary>
internal enum PlacementSupport
{
    None,
    NotAirBelow,
    SolidBelow,
    FullBelow,
    RigidBelow,
    RigidOrCenterBelow,
    CenterBelow,
    FullOrHopperBelow,
    CenterBelowOrFullWall,
    FullBelowOrFullWall,
    SolidBelowOrSolidWall,
    CenterBelowOrAbove,
    FullAnySide,
    FullWall,
    FullWallOrAbove,
    FullAbove,
    FullBelowOrAbove,
    CenterAbove,
    CactusFlower,
    Speleothem,
    DimMushroom,
    FullAtClickedFace,
    SolidAtClickedFace,
    Bell,
    HangingSign,
    Soil,
    LitSoil,
    SugarCane,
    OpenSidesOnSoil,
    Underwater,
    JungleWall,
    NoEqualNeighbor,
    NoSlab,
}

/// <summary>A conservative bound of every collision shape that the placed block can take. An entity outside the bound cannot obstruct placement.</summary>
internal enum PlacementEnvelope
{
    Empty,
    Cell,
    Tall,
}

/// <summary>Placement of block items whose result depends on neighbor support, on a second cell or on the collision envelope. The rules follow the original block classes from 1.8 through 26.4. An item outside this table keeps the unknown result.</summary>
internal readonly record struct VanillaSupportedPlacement(PlacementSupport Support, PlacementEnvelope Envelope)
{
    private const int MushroomCenterSupportIntroduced = 778;
    private const int JukeboxPlaylistModeIntroduced = 778;

    /// <summary>The placed block also needs a replaceable cell above.</summary>
    public bool NeedsCellAbove { get; init; }
    /// <summary>The placed block also needs a replaceable cell in the horizontal view direction.</summary>
    public bool NeedsCellAhead { get; init; }
    /// <summary>The item is used only on the upper face of a block.</summary>
    public bool UpperFaceOnly { get; init; }
    /// <summary>The item is not used on the lower face and does not replace the clicked block.</summary>
    public bool ClickedBlockIsSupport { get; init; }
    /// <summary>The block state property that a second use of the same item increases, or null.</summary>
    public string? StackProperty { get; init; }
    /// <summary>The item is used only on a horizontal face, and the clicked block is the support.</summary>
    public bool HorizontalFaceOnly { get; init; }
    /// <summary>Accepted blocks for the soil conditions.</summary>
    public PlacementSoil Soil { get; init; }

    public static bool TryGet(int protocol, Identifier item, out VanillaSupportedPlacement rule)
    {
        rule = default;
        if (!item.IsMinecraft || protocol is < 47 or > 779)
            return false;
        VanillaSupportedPlacement? found = protocol < 393 ? Legacy(protocol, item.Path) : Modern(protocol, item.Path);
        rule = found.GetValueOrDefault();
        return found is not null;
    }

    /// <summary>A custom item definition can have another use method, so only the native catalog entry supplies a rule.</summary>
    public static bool IsNativeItem(int protocol, ItemStack stack)
        => !stack.IsEmpty && !stack.Item.IsDefault && JavaGameData.Registries(protocol).Items.TryGet(stack.Item.NetworkId, out RegistryEntry<ItemDefinition> native)
            && native.Id.Equals(stack.Item.Id) && ReferenceEquals(native.Value, stack.Item.Value);

    private static VanillaSupportedPlacement On(PlacementSupport support, PlacementEnvelope envelope = PlacementEnvelope.Empty) => new(support, envelope);
    private static VanillaSupportedPlacement Plant(PlacementSoil soil) => new(PlacementSupport.Soil, PlacementEnvelope.Empty) { Soil = soil };

    private static VanillaSupportedPlacement? Modern(int protocol, string path)
    {
        switch (path)
        {
            case "torch" or "soul_torch" or "copper_torch" or "redstone_torch":
                return On(PlacementSupport.CenterBelowOrFullWall);
            case "lever":
                return On(PlacementSupport.FullAnySide);
            case "glow_lichen" or "sculk_vein" or "resin_clump":
                return On(PlacementSupport.FullAnySide);
            case "rail" or "powered_rail" or "detector_rail" or "activator_rail":
                return On(PlacementSupport.RigidBelow);
            case "repeater" or "comparator":
                return On(PlacementSupport.RigidBelow, PlacementEnvelope.Cell);
            case "redstone":
                return On(PlacementSupport.FullOrHopperBelow);
            case "string" or "cobweb" or "light" or "structure_void":
                return On(PlacementSupport.None);
            case "cake":
                return On(PlacementSupport.SolidBelow, PlacementEnvelope.Cell);
            case "ladder":
                return On(PlacementSupport.FullWall, PlacementEnvelope.Cell);
            case "tripwire_hook" or "shelf_mushroom":
                return On(PlacementSupport.FullWall);
            case "vine":
                return On(PlacementSupport.FullWallOrAbove);
            case "lantern" or "soul_lantern":
                return On(PlacementSupport.CenterBelowOrAbove, PlacementEnvelope.Cell);
            case "bell":
                return On(PlacementSupport.Bell, PlacementEnvelope.Cell);
            case "candle":
                return On(PlacementSupport.CenterBelow, PlacementEnvelope.Cell) with { StackProperty = "candles" };
            case "sea_pickle":
                return On(PlacementSupport.FullBelow, PlacementEnvelope.Cell) with { StackProperty = "pickles" };
            case "turtle_egg":
                return On(PlacementSupport.None, PlacementEnvelope.Cell) with { StackProperty = "eggs" };
            case "snow":
                return On(PlacementSupport.FullBelow, PlacementEnvelope.Cell) with { StackProperty = "layers" };
            case "leaf_litter":
                return On(PlacementSupport.FullBelow) with { StackProperty = "segment_amount" };
            case "pink_petals" or "wildflowers":
                return Plant(PlacementSoil.Vegetation) with { StackProperty = "flower_amount" };
            case "hanging_roots" or "weeping_vines" or "glow_berries" or "pale_hanging_moss":
                return On(PlacementSupport.FullAbove);
            case "twisting_vines":
                return On(PlacementSupport.FullBelow);
            case "pointed_dripstone" or "sulfur_spike" or "icicle":
                // The tip points away from the first valid support, and both vertical directions are tried.
                return On(PlacementSupport.Speleothem, PlacementEnvelope.Cell);
            case "spore_blossom":
                return On(PlacementSupport.CenterAbove);
            case "small_amethyst_bud" or "medium_amethyst_bud" or "large_amethyst_bud" or "amethyst_cluster" or "ice_crystal":
                return On(PlacementSupport.FullAtClickedFace, PlacementEnvelope.Cell);
            case "scaffolding":
                return On(PlacementSupport.FullBelow, PlacementEnvelope.Cell);
            case "kelp" or "seagrass":
                return On(PlacementSupport.Underwater);
            case "sugar_cane":
                return On(PlacementSupport.SugarCane) with { Soil = PlacementSoil.SugarCane };
            case "cactus":
                return On(PlacementSupport.OpenSidesOnSoil, PlacementEnvelope.Cell) with { Soil = PlacementSoil.Cactus };
            case "cactus_flower":
                return On(PlacementSupport.CactusFlower);
            case "jukebox" when protocol >= JukeboxPlaylistModeIntroduced:
                // The placement state reads only the redstone signal at the destination, which changes no collision shape.
                return On(PlacementSupport.None, PlacementEnvelope.Cell);
            case "chorus_flower":
                return On(PlacementSupport.OpenSidesOnSoil, PlacementEnvelope.Cell) with { Soil = PlacementSoil.Chorus };
            case "chorus_plant":
                return On(PlacementSupport.OpenSidesOnSoil, PlacementEnvelope.Cell) with { Soil = PlacementSoil.Chorus };
            case "cocoa_beans":
                return On(PlacementSupport.JungleWall, PlacementEnvelope.Cell);
            case "wheat_seeds" or "beetroot_seeds" or "carrot" or "potato" or "torchflower_seeds":
                return On(PlacementSupport.LitSoil) with { Soil = PlacementSoil.Farmland };
            case "pitcher_pod":
                return On(PlacementSupport.LitSoil, PlacementEnvelope.Cell) with { Soil = PlacementSoil.Farmland };
            case "pumpkin_seeds" or "melon_seeds":
                return Plant(PlacementSoil.Farmland);
            case "nether_wart":
                return Plant(PlacementSoil.SoulSand);
            case "dead_bush" or "short_dry_grass" or "tall_dry_grass":
                return Plant(PlacementSoil.DryVegetation);
            case "wither_rose":
                return Plant(PlacementSoil.WitherRose);
            case "crimson_fungus" or "warped_fungus":
                return Plant(PlacementSoil.Fungus);
            case "crimson_roots" or "warped_roots" or "nether_sprouts":
                return Plant(PlacementSoil.NetherVegetation);
            case "azalea" or "flowering_azalea":
                return Plant(PlacementSoil.ClayVegetation) with { Envelope = PlacementEnvelope.Cell };
            case "mangrove_propagule":
                return Plant(PlacementSoil.ClayVegetation);
            case "brown_mushroom" or "red_mushroom":
                return protocol >= MushroomCenterSupportIntroduced ? On(PlacementSupport.CenterBelow) : On(PlacementSupport.DimMushroom) with { Soil = PlacementSoil.Mushroom };
            case "bamboo":
                return Plant(PlacementSoil.Bamboo) with { Envelope = PlacementEnvelope.Cell };
            case "grass" or "short_grass" or "fern" or "sweet_berry_bush" or "sweet_berries" or "dandelion" or "golden_dandelion" or "poppy" or "blue_orchid" or "allium" or "azure_bluet"
                or "red_tulip" or "orange_tulip" or "white_tulip" or "pink_tulip" or "oxeye_daisy" or "cornflower" or "lily_of_the_valley" or "torchflower"
                or "open_eyeblossom" or "closed_eyeblossom" or "bush" or "firefly_bush" or "red_shrub":
                return Plant(PlacementSoil.Vegetation);
            case "tall_grass" or "large_fern" or "sunflower" or "lilac" or "rose_bush" or "peony" or "pitcher_plant":
                return Plant(PlacementSoil.Vegetation) with { NeedsCellAbove = true };
            case "anvil" or "chipped_anvil" or "damaged_anvil" or "barrel" or "bee_nest" or "beehive" or "blast_furnace" or "brewing_stand" or "calibrated_sculk_sensor" or "campfire" or "soul_campfire"
                or "carved_pumpkin" or "cauldron" or "chest" or "trapped_chest" or "ender_chest" or "chiseled_bookshelf" or "composter" or "conduit" or "crafter" or "daylight_detector" or "decorated_pot"
                or "dirt_path" or "grass_path" or "dispenser" or "dragon_egg" or "dried_ghast" or "dropper" or "enchanting_table" or "end_portal_frame" or "end_rod" or "farmland" or "flower_pot" or "furnace"
                or "grass_block" or "grindstone" or "heavy_core" or "honey_block" or "hopper" or "jack_o_lantern" or "lectern" or "loom" or "mangrove_roots" or "mud" or "mycelium" or "note_block" or "observer" or "piston"
                or "podzol" or "potent_sulfur" or "red_mushroom_block" or "brown_mushroom_block" or "mushroom_stem" or "redstone_lamp" or "sculk_sensor" or "sculk_shrieker" or "smoker" or "sniffer_egg"
                or "soul_sand" or "sticky_piston" or "stonecutter" or "vault" or "barrier" or "shulker_box" or "skeleton_skull" or "wither_skeleton_skull" or "glass_pane" or "iron_bars" or "copper_bars" or "lightning_rod" or "copper_grate":
                return On(PlacementSupport.None, PlacementEnvelope.Cell);
        }

        // A sea lantern is an ordinary cube.
        if (path == "sea_lantern" || path.EndsWith("_wall_hanging_sign", StringComparison.Ordinal) || path.EndsWith("_wall_sign", StringComparison.Ordinal))
            return null;
        if (path.EndsWith("_hanging_sign", StringComparison.Ordinal))
            return On(PlacementSupport.HangingSign, PlacementEnvelope.Cell);
        if (path.EndsWith("_sign", StringComparison.Ordinal) || path == "sign" || path.EndsWith("_banner", StringComparison.Ordinal))
            return On(PlacementSupport.SolidBelowOrSolidWall);
        if (path.EndsWith("_door", StringComparison.Ordinal))
            return On(PlacementSupport.FullBelow, PlacementEnvelope.Cell) with { NeedsCellAbove = true };
        if (path.EndsWith("_bed", StringComparison.Ordinal))
            return On(PlacementSupport.None, PlacementEnvelope.Cell) with { NeedsCellAhead = true };
        if (path.EndsWith("_button", StringComparison.Ordinal))
            return On(PlacementSupport.FullAnySide);
        if (path.EndsWith("_pressure_plate", StringComparison.Ordinal))
            return On(PlacementSupport.RigidOrCenterBelow);
        if (path is "moss_carpet" or "pale_moss_carpet" || path.EndsWith("_carpet", StringComparison.Ordinal))
            return On(PlacementSupport.NotAirBelow, PlacementEnvelope.Cell);
        if (path.EndsWith("_candle", StringComparison.Ordinal))
            return On(PlacementSupport.CenterBelow, PlacementEnvelope.Cell) with { StackProperty = "candles" };
        if (path.EndsWith("_lantern", StringComparison.Ordinal))
            return On(PlacementSupport.CenterBelowOrAbove, PlacementEnvelope.Cell);
        if (path.EndsWith("_coral_fan", StringComparison.Ordinal))
            return On(PlacementSupport.FullBelowOrFullWall);
        if (path.EndsWith("_coral", StringComparison.Ordinal))
            return On(PlacementSupport.FullBelow);
        if (path.EndsWith("_sapling", StringComparison.Ordinal))
            return Plant(PlacementSoil.Vegetation);
        if (path.EndsWith("_fence", StringComparison.Ordinal) || path.EndsWith("_fence_gate", StringComparison.Ordinal) || path.EndsWith("_wall", StringComparison.Ordinal))
            return On(PlacementSupport.None, PlacementEnvelope.Tall);
        string[] unconditional = ["_trapdoor", "_shulker_box", "_glazed_terracotta", "_concrete_powder", "_leaves", "_shelf", "_stained_glass_pane", "_copper_bars", "_lightning_rod", "_copper_grate", "_copper_chest", "copper_chest", "copper_golem_statue", "_head", "_coral_block"];
        foreach (string suffix in unconditional)
            if (path.EndsWith(suffix, StringComparison.Ordinal))
                return On(PlacementSupport.None, PlacementEnvelope.Cell);
        return null;
    }

    // Before 1.13 the block item tests canPlaceBlockOnSide with the clicked face, and other items apply their own conditions first.
    private static VanillaSupportedPlacement? Legacy(int protocol, string path)
    {
        switch (path)
        {
            case "torch" or "redstone_torch":
                return On(PlacementSupport.CenterBelowOrFullWall);
            case "lever" or "stone_button" or "wooden_button":
                return On(PlacementSupport.FullAtClickedFace);
            case "tripwire_hook":
                return On(PlacementSupport.FullAtClickedFace) with { HorizontalFaceOnly = true };
            case "ladder":
                return On(PlacementSupport.FullWall, PlacementEnvelope.Cell);
            case "rail" or "golden_rail" or "detector_rail" or "activator_rail" or "stone_pressure_plate" or "wooden_pressure_plate" or "light_weighted_pressure_plate" or "heavy_weighted_pressure_plate" or "redstone":
                return On(PlacementSupport.FullBelow);
            case "repeater" or "comparator" or "cake" or "flower_pot":
                return On(PlacementSupport.FullBelow, PlacementEnvelope.Cell);
            case "snow_layer":
                return On(PlacementSupport.FullBelow, PlacementEnvelope.Cell);
            case "carpet":
                return On(PlacementSupport.NotAirBelow, PlacementEnvelope.Cell);
            case "sapling" or "yellow_flower" or "red_flower" or "tallgrass":
                return Plant(PlacementSoil.Vegetation);
            case "double_plant":
                return Plant(PlacementSoil.Vegetation) with { NeedsCellAbove = true };
            case "deadbush":
                return Plant(PlacementSoil.DryVegetation);
            case "brown_mushroom" or "red_mushroom":
                return On(PlacementSupport.DimMushroom) with { Soil = PlacementSoil.Mushroom };
            case "cactus":
                return On(PlacementSupport.OpenSidesOnSoil, PlacementEnvelope.Cell) with { Soil = PlacementSoil.Cactus };
            case "chorus_flower":
                return On(PlacementSupport.OpenSidesOnSoil, PlacementEnvelope.Cell) with { Soil = PlacementSoil.Chorus };
            case "reeds":
                return On(PlacementSupport.SugarCane) with { Soil = PlacementSoil.SugarCane };
            case "wheat_seeds" or "beetroot_seeds" or "melon_seeds" or "pumpkin_seeds" or "carrot" or "potato":
                return Plant(PlacementSoil.Farmland) with { UpperFaceOnly = true };
            case "nether_wart":
                return Plant(PlacementSoil.SoulSand) with { UpperFaceOnly = true };
            case "string" or "web":
                return On(PlacementSupport.None);
            case "sign" or "banner":
                return On(PlacementSupport.SolidAtClickedFace) with { ClickedBlockIsSupport = true };
            case "skull":
                return On(PlacementSupport.SolidAtClickedFace, PlacementEnvelope.Cell) with { ClickedBlockIsSupport = true };
            case "bed":
                return On(PlacementSupport.FullBelow, PlacementEnvelope.Cell) with { NeedsCellAhead = true, UpperFaceOnly = true };
            case "chest" or "trapped_chest":
                return On(PlacementSupport.NoEqualNeighbor, PlacementEnvelope.Cell);
            case "trapdoor" or "iron_trapdoor":
                // 1.8 trapdoors attach to the clicked horizontal face. 1.9 removes that condition.
                return protocol < 107 ? On(PlacementSupport.FullAtClickedFace, PlacementEnvelope.Cell) with { HorizontalFaceOnly = true } : On(PlacementSupport.None, PlacementEnvelope.Cell);
            case "enchanting_table" or "end_portal_frame" or "ender_chest" or "furnace" or "dispenser" or "dropper" or "piston" or "sticky_piston" or "hopper" or "anvil" or "daylight_detector" or "beacon" or "dragon_egg"
                or "glass_pane" or "stained_glass_pane" or "iron_bars" or "leaves" or "leaves2" or "brewing_stand" or "cauldron" or "end_rod" or "observer" or "noteblock" or "redstone_lamp" or "mob_spawner"
                or "brown_mushroom_block" or "red_mushroom_block" or "soul_sand" or "farmland" or "grass_path" or "lit_furnace" or "structure_void":
                return On(PlacementSupport.None, PlacementEnvelope.Cell);
            case "pumpkin" or "lit_pumpkin":
                return On(PlacementSupport.FullBelow, PlacementEnvelope.Cell);
            case "stone_slab" or "stone_slab2" or "wooden_slab" or "purpur_slab":
                return On(PlacementSupport.NoSlab, PlacementEnvelope.Cell);
            case "vine":
                return On(PlacementSupport.FullAtClickedFace) with { HorizontalFaceOnly = true };
            case "fence" or "nether_brick_fence" or "cobblestone_wall":
                return On(PlacementSupport.None, PlacementEnvelope.Tall);
        }
        if (path.EndsWith("_door", StringComparison.Ordinal))
            return On(PlacementSupport.FullBelow, PlacementEnvelope.Cell) with { NeedsCellAbove = true, UpperFaceOnly = true };
        if (path == "fence_gate" || path.EndsWith("_fence_gate", StringComparison.Ordinal))
            return On(PlacementSupport.FullBelow, PlacementEnvelope.Tall);
        if (path.EndsWith("_fence", StringComparison.Ordinal))
            return On(PlacementSupport.None, PlacementEnvelope.Tall);
        if (path.EndsWith("_stairs", StringComparison.Ordinal) || path.EndsWith("_shulker_box", StringComparison.Ordinal) || path.EndsWith("_glazed_terracotta", StringComparison.Ordinal))
            return On(PlacementSupport.None, PlacementEnvelope.Cell);
        return null;
    }

    public static ReadOnlySpan<Aabb> Shapes(PlacementEnvelope envelope) => envelope switch
    {
        PlacementEnvelope.Empty => [],
        PlacementEnvelope.Tall => s_tall,
        _ => s_cell,
    };

    private static readonly Aabb[] s_cell = [new(0, 0, 0, 1, 1, 1)];
    private static readonly Aabb[] s_tall = [new(0, 0, 0, 1, 1.5, 1)];
}

/// <summary>Native ground predicates of plants.</summary>
internal enum PlacementSoil
{
    None,
    Vegetation,
    DryVegetation,
    WitherRose,
    Fungus,
    NetherVegetation,
    ClayVegetation,
    Mushroom,
    Farmland,
    SoulSand,
    Bamboo,
    SugarCane,
    Cactus,
    Chorus,
}
