using Umpk.Game.Blocks;
using Umpk.Geometry;

namespace Umpk.Physics;

/// <summary>The surface that still lava gives to a body that stands on lava.</summary>
/// <remarks><c>LiquidBlock.getCollisionShape</c>: the lower half of the cell, for a source without lava above it, and only for a body whose feet are not below that surface.</remarks>
internal static class LavaCollision
{
    /// <summary>The height of the surface in its cell.</summary>
    public const double Surface = 0.5;

    private const double IsAboveEpsilon = 1.0E-5F;

    /// <summary>The surface of one cell, or null when the cell does not carry the body.</summary>
    public static Aabb? SurfaceOf(IPhysicsWorldView world, BlockState state, BlockPos pos, double entityBottom) =>
        PlayerPhysics.IsLava(state) && PlayerPhysics.IsSource(state) && Carries(world, pos, entityBottom)
            ? new Aabb(pos.X, pos.Y, pos.Z, pos.X + 1.0, pos.Y + Surface, pos.Z + 1.0)
            : null;

    /// <summary>Whether a body at this height is above the surface of a lava cell that has no lava above it.</summary>
    public static bool Carries(IPhysicsWorldView world, BlockPos pos, double entityBottom) =>
        entityBottom > pos.Y + Surface - IsAboveEpsilon && !PlayerPhysics.IsLava(world.GetBlock(new BlockPos(pos.X, pos.Y + 1, pos.Z)));
}
