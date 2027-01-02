using Umpk.Game.Blocks;
using Umpk.Game.Registries;
using Umpk.Geometry;

namespace Umpk.Client.Actions;

/// <summary>The part of a block face that native support checks require.</summary>
internal enum SupportFace
{
    Full,
    /// <summary>The small square in the middle of the face.</summary>
    Center,
    /// <summary>The border of two pixels around the face.</summary>
    Rigid,
}

/// <summary>Native block support checks on measured collision shapes. A null result means that the shape or the version rule is not known.</summary>
internal static class VanillaSupportShape
{
    private const int FullHoneySupportIntroduced = 778;
    private const int SnowOnPackedIceIntroduced = 778;

    // VoxelShape.getFaceShape slices the grid at these planes, so a fence of one and a half blocks still has an upper face.
    private const double UpperPlane = 0.9999999, LowerPlane = 1.0E-7;

    public static bool? Supports(int protocol, BlockState state, Direction face, SupportFace part, IBlockShapeSource shapes)
    {
        if (!state.IsValid)
            return null;
        if (state.IsAir)
            return false;
        if (!state.Block.Id.IsMinecraft)
            return null;
        string path = state.Block.Id.Path;
        // Before 1.14 support used a face enumeration and exception lists. Only blocks with the same result for every attached block are certain.
        if (protocol < 477)
            return IsLegacySupport(protocol, state, shapes) || face == Direction.Up && path is "hopper" or "redstone_block" or "observer" ? true : null;
        if (IsLeaves(path))
            return false;
        // Soul sand and mud are lower than one block. Their separate support shape starts in 1.16.
        if (path is "soul_sand" or "mud" && protocol >= 735)
            return true;
        if (path == "honey_block" && protocol >= FullHoneySupportIntroduced)
            return true;
        // These blocks override getBlockSupportShape or change shape with a block entity.
        if (path is "snow" or "chorus_flower" or "moving_piston" or "scaffolding" or "powder_snow" || path.EndsWith("shulker_box", StringComparison.Ordinal))
            return null;
        // The upper face of these blocks is the same in the support shape and in the collision shape. The other faces are not.
        if (face != Direction.Up && path.EndsWith("_fence_gate", StringComparison.Ordinal) || path.EndsWith("_hanging_sign", StringComparison.Ordinal) && (face != Direction.Up || !path.EndsWith("_wall_hanging_sign", StringComparison.Ordinal)))
            return null;
        if (shapes is not IBlockCollisionGridSource grids || grids.GetCollisionGrid(state) is not { MaxHorizontalOffset: 0 } grid)
            return null;
        return grid.CanonicalFullBlock || Covers(grid.Boxes, face, part, protocol < 490 ? 6 / 16d : 7 / 16d);
    }

    /// <summary>Native <c>isSolid</c> for blocks that carry a sign, a banner or a cake. It comes from the material before 1.20 and from a retained flag after it, so the collision shape is not sufficient.</summary>
    public static bool? IsSolid(int protocol, BlockState state, IBlockShapeSource shapes)
    {
        if (!state.IsValid)
            return null;
        if (state.IsAir)
            return false;
        if (!state.Block.Id.IsMinecraft)
            return null;
        string path = state.Block.Id.Path;
        if (path is "powder_snow" or "moving_piston" or "chorus_flower")
            return null;
        if (IsSolidShape(path) || protocol < 477 && IsLegacySupport(protocol, state, shapes))
            return true;
        return shapes is IBlockCollisionGridSource grids && grids.GetCollisionGrid(state) is { CanonicalFullBlock: true } ? true : null;
    }

    /// <summary>The full blocks that native code excludes from the ground of a snow layer.</summary>
    public static bool RejectsSnowLayer(int protocol, string path) => path is "ice" or "barrier" || path == "packed_ice" && protocol < SnowOnPackedIceIntroduced;

    public static bool IsFence(string path) => path == "fence" || path.EndsWith("_fence", StringComparison.Ordinal);

    private static bool IsLegacySupport(int protocol, BlockState state, IBlockShapeSource shapes)
    {
        string path = state.Block.Id.Path;
        if (protocol < 393)
            return IsOrdinaryCube(path);
        return !IsLeaves(path) && !path.EndsWith("shulker_box", StringComparison.Ordinal) && !path.EndsWith("glass", StringComparison.Ordinal)
            && path is not ("beacon" or "ice" or "frosted_ice" or "glowstone" or "sea_lantern" or "redstone_block" or "observer" or "piston" or "sticky_piston" or "tnt" or "moving_piston" or "chorus_flower")
            && (path == "soul_sand" || shapes is IBlockCollisionGridSource grids && grids.GetCollisionGrid(state) is { CanonicalFullBlock: true });
    }

    private static readonly string[] s_solidSuffixes = ["_fence", "_fence_gate", "_wall", "_slab", "_stairs", "_sign", "_banner", "_bed", "_candle_cake", "_pressure_plate", "_pane", "_trapdoor", "_door", "_shulker_box", "_shelf", "_bars", "_chain",
        "_chest", "_lantern", "_lightning_rod", "_cauldron", "_leaves", "_amethyst_bud", "_glass", "_mushroom_block"];

    private static bool IsSolidShape(string path)
    {
        // Redstone lanterns and sea lanterns are full blocks, so the suffix has the same result for them.
        foreach (string suffix in s_solidSuffixes)
            if (path.EndsWith(suffix, StringComparison.Ordinal))
                return true;
        if (path.StartsWith("dead_", StringComparison.Ordinal) && path.Contains("_coral", StringComparison.Ordinal))
            return true;
        return path is "amethyst_cluster" or "anvil" or "chipped_anvil" or "damaged_anvil" or "barrier" or "beacon" or "bell" or "brewing_stand" or "cake" or "calibrated_sculk_sensor" or "campfire" or "soul_campfire" or "candle_cake"
            or "cauldron" or "chain" or "chest" or "cobweb" or "web" or "composter" or "conduit" or "daylight_detector" or "daylight_detector_inverted" or "decorated_pot" or "dirt_path" or "grass_path" or "dragon_egg" or "dried_ghast"
            or "enchanting_table" or "end_portal_frame" or "farmland" or "fence" or "fence_gate" or "glass" or "glowstone" or "grindstone" or "honey_block" or "hopper" or "ice" or "frosted_ice" or "lantern" or "leaves" or "leaves2" or "lectern"
            or "lightning_rod" or "mud" or "observer" or "piston" or "sticky_piston" or "piston_head" or "purpur_slab" or "redstone_block" or "sculk_sensor" or "sculk_shrieker" or "sign" or "sniffer_egg" or "soul_sand" or "stone_slab" or "stone_slab2"
            or "stonecutter" or "tnt" or "trapdoor" or "turtle_egg" or "lit_pumpkin";
    }

    public static bool IsLeaves(string path) => path is "leaves" or "leaves2" || path.EndsWith("_leaves", StringComparison.Ordinal);

    // The middle square has a width of four pixels before 1.14.3 and two pixels after it.
    private static bool Covers(ReadOnlySpan<Aabb> boxes, Direction face, SupportFace part, double centerStart)
    {
        Span<Rect> slices = boxes.Length <= 32 ? stackalloc Rect[boxes.Length] : new Rect[boxes.Length];
        int count = 0;
        Axis axis = face.GetAxis();
        double plane = face is Direction.Up or Direction.South or Direction.East ? UpperPlane : LowerPlane;
        foreach (Aabb box in boxes)
        {
            (double min, double max) = axis switch { Axis.X => (box.MinX, box.MaxX), Axis.Y => (box.MinY, box.MaxY), _ => (box.MinZ, box.MaxZ) };
            if (min > plane || max < plane)
                continue;
            slices[count++] = axis switch
            {
                Axis.X => new Rect(box.MinY, box.MinZ, box.MaxY, box.MaxZ),
                Axis.Y => new Rect(box.MinX, box.MinZ, box.MaxX, box.MaxZ),
                _ => new Rect(box.MinX, box.MinY, box.MaxX, box.MaxY),
            };
        }
        slices = slices[..count];
        return part switch
        {
            SupportFace.Center => Covers(slices, new Rect(centerStart, centerStart, 1 - centerStart, 1 - centerStart)),
            SupportFace.Rigid => Covers(slices, new Rect(0, 0, 1, 2 / 16d)) && Covers(slices, new Rect(0, 14 / 16d, 1, 1))
                && Covers(slices, new Rect(0, 0, 2 / 16d, 1)) && Covers(slices, new Rect(14 / 16d, 0, 1, 1)),
            _ => Covers(slices, new Rect(0, 0, 1, 1)),
        };
    }

    private static bool Covers(ReadOnlySpan<Rect> slices, Rect target)
    {
        // Each rectangle removes its own part of the target. The remaining parts go to the next rectangles.
        if (target.MaxA - target.MinA <= LowerPlane || target.MaxB - target.MinB <= LowerPlane)
            return true;
        if (slices.IsEmpty)
            return false;
        Rect first = slices[0];
        ReadOnlySpan<Rect> rest = slices[1..];
        if (first.MinA >= target.MaxA || first.MaxA <= target.MinA || first.MinB >= target.MaxB || first.MaxB <= target.MinB)
            return Covers(rest, target);
        double minA = Math.Max(first.MinA, target.MinA), maxA = Math.Min(first.MaxA, target.MaxA);
        return Covers(rest, target with { MaxA = minA }) && Covers(rest, target with { MinA = maxA })
            && Covers(rest, new Rect(minA, target.MinB, maxA, Math.Max(first.MinB, target.MinB)))
            && Covers(rest, new Rect(minA, Math.Min(first.MaxB, target.MaxB), maxA, target.MaxB));
    }

    private readonly record struct Rect(double MinA, double MinB, double MaxA, double MaxB);

    private static bool IsOrdinaryCube(string path) => path is "stone" or "granite" or "diorite" or "andesite" or "grass" or "grass_block" or "dirt" or "coarse_dirt" or "podzol" or "mycelium" or "cobblestone" or "mossy_cobblestone"
        or "planks" or "bedrock" or "sand" or "red_sand" or "gravel" or "log" or "log2" or "sponge" or "lapis_block" or "gold_block" or "iron_block" or "diamond_block" or "emerald_block" or "coal_block"
        or "sandstone" or "red_sandstone" or "wool" or "brick_block" or "bricks" or "bookshelf" or "obsidian" or "crafting_table" or "clay" or "netherrack" or "stonebrick" or "stone_bricks" or "melon_block"
        or "nether_brick" or "nether_bricks" or "red_nether_brick" or "red_nether_bricks" or "end_stone" or "end_bricks" or "end_stone_bricks" or "quartz_block" or "stained_hardened_clay" or "hardened_clay" or "terracotta"
        or "hay_block" or "prismarine" or "prismarine_bricks" or "dark_prismarine" or "purpur_block" or "purpur_pillar" or "bone_block" or "nether_wart_block" or "concrete" or "concrete_powder"
        or "command_block" or "chain_command_block" or "repeating_command_block" or "dispenser" or "dropper" or "double_stone_slab" or "double_stone_slab2" or "double_wooden_slab" or "purpur_double_slab" or "furnace" or "lit_furnace" or "jukebox"
        or "magma" or "mob_spawner" or "monster_egg" or "noteblock" or "packed_ice" or "pumpkin" or "redstone_lamp" or "lit_redstone_lamp" or "slime" or "snow" or "soul_sand" or "brown_mushroom_block" or "red_mushroom_block" or "barrier" or "structure_block"
        || path.EndsWith("_ore", StringComparison.Ordinal) || path.EndsWith("_planks", StringComparison.Ordinal) || path.EndsWith("_log", StringComparison.Ordinal) || path.EndsWith("_wood", StringComparison.Ordinal)
        || path.EndsWith("_wool", StringComparison.Ordinal) || path.EndsWith("_concrete", StringComparison.Ordinal) || path.EndsWith("_terracotta", StringComparison.Ordinal);
}
