using Umpk.Game.Blocks;
using Umpk.Game.World;
using Umpk.Geometry;

namespace Umpk.Physics;

/// <summary>The entire world dependency of the physics engine. The engine reads blocks, their collision shapes, and (optionally) nearby hard entity colliders through this seam and nothing else. <c>Umpk.Client</c> implements it over the live <c>World</c>; the pathfinder implements it over planning snapshots; tests implement it over hand-built voxel fixtures.</summary>
public interface IPhysicsWorldView
{
    /// <summary>The block state at an integer position. Out-of-world positions return an air-like state.</summary>
    BlockState GetBlock(BlockPos pos);

    /// <summary>The collision AABBs for a block state, in local (0..1) block coordinates.</summary>
    ReadOnlySpan<Aabb> GetCollisionShapes(BlockState state);

    /// <summary>The block iterator's native voxel-query behavior. Views without exact grid data keep their bounding-box behavior.</summary>
    BlockCollisionQueryEra CollisionQueryEra => BlockCollisionQueryEra.BoundingBoxes;

    /// <summary>An exact block-local collision grid, or null when this view has only bounding boxes or requires a separate contextual shape.</summary>
    BlockCollisionGrid? GetCollisionGrid(BlockState state) => null;

    /// <summary>Whether the chunk containing the given position is loaded (vanilla off-world fall behavior).</summary>
    bool IsChunkLoaded(BlockPos pos);

    /// <summary>The world border that stops the player, or null when this view has none. The engine reads the edges again for each move, so a moving border takes effect at once.</summary>
    WorldBorderState? Border => null;

    /// <summary>Whether the proposed box collides with the world border for the source's current position. The view owns the border's era and settings. Views without a border return false. The player engine asks this only when <see cref="Border"/> is null.</summary>
    bool CollidesWithBorder(in Aabb box, Vec3d sourcePosition) => false;

    /// <summary>Appends the hard hitboxes of nearby entities (boats, shulkers) that overlap <paramref name="region"/> into <paramref name="into"/>. The default implementation adds nothing; hosts with entity tracking override it. Colliders are in world coordinates.</summary>
    void CollectEntityColliders(in Aabb region, ICollection<Aabb> into)
    {
        // Default: no entity colliders. Hosts with an entity tracker override this.
    }
}
