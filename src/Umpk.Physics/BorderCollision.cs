using Umpk.Game.World;
using Umpk.Geometry;

namespace Umpk.Physics;

/// <summary>The facts of a body that decide whether the world border stops it.</summary>
/// <param name="Rule">The release's rule.</param>
/// <param name="Box">The body's own box, before any move.</param>
/// <param name="CountsAsOutside">The body's lasting outside state, read by <see cref="BorderRule.StoneCells"/> alone.</param>
internal readonly record struct BorderBody(BorderRule Rule, Aabb Box, bool CountsAsOutside);

/// <summary>The world border as collision shapes.</summary>
/// <remarks>The solid shape is all of space without the box between the rounded edges, endless in both vertical directions. Vanilla stores it as a grid of three by three columns whose centre is empty, and a body inside one solid column is stopped by the next, so the eight columns stay separate here.</remarks>
internal static class BorderCollision
{
    /// <summary>Adds the border's solid columns to the shapes that a move collides with.</summary>
    public static void AppendTo(ColliderBuffer colliders, WorldBorderState border, in BorderBody body, Vec3d source, in Aabb searchBox)
    {
        bool solid = body.Rule switch
        {
            BorderRule.StoneCells => false,
            BorderRule.UnlessTouching => !ReachesOutside(border, body.Box.Deflate(PhysicsConstants.CollisionEpsilon, PhysicsConstants.CollisionEpsilon, PhysicsConstants.CollisionEpsilon)),
            _ => border.IsNear(searchBox, source, EraOf(body.Rule)),
        };
        if (!solid)
            return;

        (double minX, double minZ, double maxX, double maxZ) = Interior(border);
        if (minX >= maxX || minZ >= maxZ)
            return;

        // The searched space never reaches most of the columns, so only those that it overlaps are added.
        for (int column = 0; column < 9; column++)
        {
            if (column == 4)
                continue;

            var solidColumn = new Aabb(
                (column % 3) switch { 0 => double.NegativeInfinity, 1 => minX, _ => maxX },
                double.NegativeInfinity,
                (column / 3) switch { 0 => double.NegativeInfinity, 1 => minZ, _ => maxZ },
                (column % 3) switch { 0 => minX, 1 => maxX, _ => double.PositiveInfinity },
                double.PositiveInfinity,
                (column / 3) switch { 0 => minZ, 1 => maxZ, _ => double.PositiveInfinity });
            if (solidColumn.Intersects(searchBox))
                colliders.Add(solidColumn);
        }
    }

    /// <summary>Whether the border leaves no room for the proposed box.</summary>
    public static bool Blocks(WorldBorderState border, in BorderBody body, Vec3d source, in Aabb proposed)
    {
        const double Epsilon = PhysicsConstants.CollisionEpsilon;
        return body.Rule switch
        {
            // The cells beyond the edge are part of the block scan.
            BorderRule.StoneCells => false,

            // Only a body that stands exactly at the edge meets the shape, and then whatever box it asks for.
            BorderRule.UnlessTouching => !ReachesOutside(border, body.Box.Deflate(Epsilon, Epsilon, Epsilon)) && ReachesOutside(border, body.Box.Inflate(Epsilon)),
            _ => border.CollidesWith(proposed, source, EraOf(body.Rule)),
        };
    }

    /// <summary>Whether the cells beyond the edge are stone for this body.</summary>
    public static bool HasStoneCells(WorldBorderState? border, in BodyCollisionContext body) =>
        border is not null && body.Border is { Rule: BorderRule.StoneCells, CountsAsOutside: false };

    /// <summary>Whether a column of blocks lies beyond the edge.</summary>
    public static bool IsBeyond(WorldBorderState border, int x, int z) => !border.IsWithinBounds(x, z, WorldBorderContainmentEra.Legacy);

    /// <summary>The lasting outside state of a body through 1.13.2: it begins one block beyond the edge and ends one block inside.</summary>
    public static bool CountsAsOutside(WorldBorderState border, Vec3d position, bool wasOutside)
    {
        double slack = wasOutside ? -1.0 : 1.0;
        return !(position.X > border.MinX - slack && position.X < border.MaxX + slack
            && position.Z > border.MinZ - slack && position.Z < border.MaxZ + slack);
    }

    private static bool ReachesOutside(WorldBorderState border, in Aabb box)
    {
        (double minX, double minZ, double maxX, double maxZ) = Interior(border);
        return box.MinX < minX || box.MaxX > maxX || box.MinZ < minZ || box.MaxZ > maxZ;
    }

    private static (double MinX, double MinZ, double MaxX, double MaxZ) Interior(WorldBorderState border) =>
        (Math.Floor(border.MinX), Math.Floor(border.MinZ), Math.Ceiling(border.MaxX), Math.Ceiling(border.MaxZ));

    private static WorldBorderContainmentEra EraOf(BorderRule rule) =>
        rule == BorderRule.WhenNear ? WorldBorderContainmentEra.Legacy : WorldBorderContainmentEra.Modern;
}
