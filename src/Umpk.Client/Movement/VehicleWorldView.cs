using Umpk.Client.Internal;
using Umpk.Client.State;
using Umpk.Game.Blocks;
using Umpk.Game.Entities;
using Umpk.Geometry;
using Umpk.Physics;

namespace Umpk.Client.Movement;

/// <summary>The world as a steered boat meets it: the blocks of the player's view, and the entities that stop a boat.</summary>
/// <remarks><c>AbstractBoat.canCollideWith</c> takes every entity that is solid or can be pushed, except the riders. The box of an entity without a measured one is its usual size at its reported position.</remarks>
internal sealed class VehicleWorldView(IPhysicsWorldView world, Entity vehicle, ClientState state) : IPhysicsWorldView
{
    // EntityGetter.getEntityCollisions grows its query by this much.
    private const double QueryMargin = 1.0E-7;

    public BlockCollisionQueryEra CollisionQueryEra => world.CollisionQueryEra;

    public BlockState GetBlock(BlockPos pos) => world.GetBlock(pos);

    public ReadOnlySpan<Aabb> GetCollisionShapes(BlockState state) => world.GetCollisionShapes(state);

    public BlockCollisionGrid? GetCollisionGrid(BlockState state) => world.GetCollisionGrid(state);

    public bool IsChunkLoaded(BlockPos pos) => world.IsChunkLoaded(pos);

    public bool CollidesWithBorder(in Aabb box, Vec3d sourcePosition) => world.CollidesWithBorder(box, sourcePosition);

    public void CollectEntityColliders(in Aabb region, ICollection<Aabb> into)
    {
        if (state.EntitiesOrNull is not { } entities)
            return;

        Aabb query = region.Inflate(QueryMargin);
        foreach (Entity other in entities.All)
        {
            if (!StopsBoat(other))
                continue;

            Aabb body = VanillaEntityBodyEstimate.Body(other);
            if (query.Intersects(body))
                into.Add(body);
        }
    }

    private bool StopsBoat(Entity other)
    {
        if (ReferenceEquals(VanillaEntityBodyEstimate.Root(other), vehicle) || other.Type.Id.IsMinecraft && IsIntangible(other.Type.Id.Path))
            return false;

        // A ridden horse cannot be pushed.
        return other.Passengers.Count == 0 || !other.Type.Id.IsMinecraft || !IsHorse(other.Type.Id.Path);
    }

    private static bool IsHorse(string path) => path is "horse" or "donkey" or "mule" or "skeleton_horse" or "zombie_horse" or "llama" or "trader_llama" or "camel" or "camel_husk";

    /// <summary>Whether entities of this type are neither solid nor pushable. Both the current and the pre-1.13 names count.</summary>
    private static bool IsIntangible(string path) => path is
        "armor_stand" or "bat"
        or "item" or "experience_orb" or "xp_orb" or "falling_block" or "tnt" or "end_crystal" or "ender_crystal" or "area_effect_cloud"
        or "item_frame" or "glow_item_frame" or "painting" or "leash_knot" or "cushion"
        or "block_display" or "item_display" or "text_display" or "interaction" or "marker"
        or "arrow" or "spectral_arrow" or "trident" or "snowball" or "ice_ball" or "egg" or "ender_pearl" or "potion" or "splash_potion" or "lingering_potion"
        or "experience_bottle" or "xp_bottle" or "firework_rocket" or "fireworks_rocket" or "fishing_bobber" or "llama_spit" or "shulker_bullet"
        or "fireball" or "small_fireball" or "dragon_fireball" or "wither_skull" or "wind_charge" or "breeze_wind_charge"
        or "eye_of_ender" or "eye_of_ender_signal" or "evoker_fangs" or "evocation_fangs" or "lightning_bolt" or "ominous_item_spawner";
}
