using Umpk.Client.Internal;
using Umpk.Client.State;
using Umpk.Data.Java;
using Umpk.Game.Blocks;
using Umpk.Game.Entities;
using Umpk.Game.Registries;
using Umpk.Geometry;
using Umpk.Physics;

namespace Umpk.Client.Movement;

/// <summary>The world as a steered vehicle meets it: the blocks of the player's view, and the entities that stop the vehicle.</summary>
/// <remarks>
/// <para><c>Entity.canCollideWith</c> takes every solid entity: boats, shulkers and a happy ghast that keeps still. <c>AbstractBoat.canCollideWith</c> also takes what can be pushed. The riders of the vehicle never count.</para>
/// <para>The box of an entity without a measured one has the size of its type at its reported position. A young one has half of that, which most types have through 1.21.11.</para>
/// </remarks>
internal sealed class VehicleWorldView(IPhysicsWorldView world, Entity vehicle, ClientState state, int protocol) : IPhysicsWorldView
{
    private const float BoatWidth = 1.375F, BoatHeight = 0.5625F;

    private readonly RidingProfile _profile = RidingProfile.ForProtocol(protocol);
    private readonly IEntityGeometrySource _geometry = JavaGameData.EntityGeometryData(protocol);
    private readonly bool _boat = RidingProfile.IsBoat(vehicle);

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
            if (ReferenceEquals(VanillaEntityBodyEstimate.Root(other), vehicle) || !IsSolid(other) && !(_boat && IsPushable(other)))
                continue;

            Aabb body = Body(other);
            if (query.Intersects(body))
                into.Add(body);
        }
    }

    private bool IsSolid(Entity other) => RidingProfile.IsBoat(other) || other.Type.Id.IsMinecraft && other.Type.Id.Path switch
    {
        "shulker" => true,
        "happy_ghast" => !_profile.IsYoung(other) && (RidingProfile.KeepsStill(other, protocol) || vehicle.Type.Id == other.Type.Id && other.Passengers.Count > 0),
        _ => false,
    };

    private Aabb Body(Entity other)
    {
        EntityGeometryState measured = state.EntityGeometry;
        if (measured.TryGet(other, _geometry, out Aabb box, out _, protocol))
            return box;

        Vec3d at = other.Position;
        if (measured.TryGetDimensions(other, out EntityGeometryDimensions size))
            return Aabb.OfSize(at.X, at.Y, at.Z, size.Width, size.Height);
        if (RidingProfile.IsBoat(other))
            return Aabb.OfSize(at.X, at.Y, at.Z, BoatWidth, BoatHeight);

        Aabb usual = VanillaEntityBodyEstimate.Body(other);
        double share = other.Type.Id.IsMinecraft && other.Type.Id.Path is "slime" or "magma_cube" ? _profile.SlimeSize(other) * _profile.SlimeEdge / VanillaEntityBodyEstimate.NaturalSlime
            : _profile.IsYoung(other) ? YoungShare(other.Type.Id.Path) : 1.0;
        return share == 1.0 ? usual : Aabb.OfSize(at.X, at.Y, at.Z, (float)((usual.MaxX - usual.MinX) * share), (float)((usual.MaxY - usual.MinY) * share));
    }

    private static double YoungShare(string path) => path switch
    {
        "camel" => 0.45,
        "dolphin" => 0.65,
        "turtle" => 0.3,
        "happy_ghast" => 0.2375,
        _ => 0.5,
    };

    private static bool IsPushable(Entity other)
    {
        if (other.Type.Id.IsMinecraft && IsIntangible(other.Type.Id.Path))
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
