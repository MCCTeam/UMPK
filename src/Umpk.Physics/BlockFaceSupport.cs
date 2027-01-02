using Umpk.Game.Blocks;
using Umpk.Geometry;

namespace Umpk.Physics;

/// <summary>Answers whether the side of a block is full, which decides where a falling fluid is pulled down along a wall.</summary>
/// <remarks>The dataset has collision shapes only. The blocks whose support shape differs are named here.</remarks>
internal static class BlockFaceSupport
{
    private const double Epsilon = 1.0E-7;

    /// <summary>Whether the face of <paramref name="state"/> that looks along the horizontal step is full.</summary>
    public static bool IsFull(IPhysicsWorldView world, BlockState state, int stepX, int stepZ, FaceSupportRule rule)
    {
        if (!state.BlocksMotion)
            return false;

        string path = state.Block.Id.Path;
        bool leaves = path.EndsWith("leaves", StringComparison.Ordinal) || path is "leaves2";
        ReadOnlySpan<Aabb> shape = world.GetCollisionShapes(state);
        switch (rule)
        {
            case FaceSupportRule.Collision:
                return HasFullBox(shape, stepX, stepZ);
            case FaceSupportRule.SolidFaces:
                return !leaves && !IsPistonException(path) && HasFullBox(shape, stepX, stepZ);
            case FaceSupportRule.CollisionExceptLeaves:
                return !leaves && Covers(shape, stepX, stepZ, 0, 0.0, 0.0, 1.0, 1.0);
            default:
                if (leaves)
                    return false;

                return path switch
                {
                    "soul_sand" or "mud" => true,
                    "honey_block" => rule == FaceSupportRule.SupportShapeWithHoney,
                    "snow" => state.TryGetProperty("layers", out string layers) && layers == "8",
                    _ => Covers(shape, stepX, stepZ, 0, 0.0, 0.0, 1.0, 1.0),
                };
        }
    }

    private static bool IsPistonException(string path) =>
        path.EndsWith("glass", StringComparison.Ordinal) || path is "glowstone" or "lit_redstone_lamp" or "sea_lantern" or "beacon" or "piston" or "sticky_piston" or "piston_head";

    private static bool HasFullBox(ReadOnlySpan<Aabb> shape, int stepX, int stepZ)
    {
        foreach (Aabb box in shape)
            if (Touches(box, stepX, stepZ) && box.MinY <= 0.0 && box.MaxY >= 1.0
                && (stepX != 0 ? box.MinZ <= 0.0 && box.MaxZ >= 1.0 : box.MinX <= 0.0 && box.MaxX >= 1.0))
                return true;

        return false;
    }

    private static bool Touches(in Aabb box, int stepX, int stepZ) => (stepX, stepZ) switch
    {
        ( > 0, _) => box.MaxX >= 1.0 - Epsilon,
        ( < 0, _) => box.MinX <= Epsilon,
        (_, > 0) => box.MaxZ >= 1.0 - Epsilon,
        _ => box.MinZ <= Epsilon,
    };

    /// <summary>Whether the boxes from <paramref name="index"/> on cover a rectangle of the face together. Each box that overlaps the rectangle leaves at most four strips for the boxes after it.</summary>
    private static bool Covers(ReadOnlySpan<Aabb> shape, int stepX, int stepZ, int index, double u0, double y0, double u1, double y1)
    {
        if (u1 - u0 <= Epsilon || y1 - y0 <= Epsilon)
            return true;

        for (; index < shape.Length; index++)
        {
            Aabb box = shape[index];
            double boxU0 = Math.Max(u0, stepX != 0 ? box.MinZ : box.MinX);
            double boxU1 = Math.Min(u1, stepX != 0 ? box.MaxZ : box.MaxX);
            double boxY0 = Math.Max(y0, box.MinY);
            double boxY1 = Math.Min(y1, box.MaxY);
            if (!Touches(box, stepX, stepZ) || boxU1 - boxU0 <= Epsilon || boxY1 - boxY0 <= Epsilon)
                continue;

            return Covers(shape, stepX, stepZ, index + 1, u0, y0, boxU0, y1)
                && Covers(shape, stepX, stepZ, index + 1, boxU1, y0, u1, y1)
                && Covers(shape, stepX, stepZ, index + 1, boxU0, y0, boxU1, boxY0)
                && Covers(shape, stepX, stepZ, index + 1, boxU0, boxY1, boxU1, y1);
        }

        return false;
    }
}
