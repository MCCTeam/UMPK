using Umpk.Game.Entities;
using Umpk.Game.Registries;
using Umpk.Geometry;

namespace Umpk.Client.Internal;

/// <summary>Approximate bodies for entities whose exact native box is not tracked. An estimate answers "can this entity be under the crosshair" and "where would a click on it land"; it never replaces measured geometry.</summary>
/// <remarks>Sizes are the largest <c>EntityType.Builder.sized</c> values across the decompiled 1.14 to 26.4 servers. Earlier releases use the same sizes under their older names, apart from the wider 1.8 boat. Babies use the adult size, so an estimate errs towards the larger body.</remarks>
internal static class VanillaEntityBodyEstimate
{
    // The largest naturally spawned slime and magma cube: size 4 times the .52 base.
    internal const float NaturalSlime = 2.08F;
    private const int InteractionWidthIndex = 8, InteractionHeightIndex = 9;
    private static readonly Identifier s_scale = Identifier.Minecraft("scale");

    /// <summary>Whether the original class inherits <c>Entity.isPickable() == false</c> or returns false for this type in every supported era: thrown items, arrows, and effect-only entities.</summary>
    public static bool IsNeverPickable(Identifier type) => type.IsMinecraft && type.Path is
        "arrow" or "spectral_arrow" or "trident" or "snowball" or "ice_ball" or "egg" or "ender_pearl" or "potion" or "splash_potion" or "lingering_potion"
        or "experience_bottle" or "xp_bottle" or "firework_rocket" or "fireworks_rocket" or "fishing_bobber" or "llama_spit"
        or "small_fireball" or "dragon_fireball" or "wither_skull" or "eye_of_ender" or "eye_of_ender_signal"
        or "area_effect_cloud" or "evoker_fangs" or "evocation_fangs" or "lightning_bolt" or "ominous_item_spawner";

    /// <summary>The space this entity can occupy. A passenger's own position goes stale while it rides, so it is placed on top of its root vehicle.</summary>
    public static Aabb Envelope(Entity entity)
    {
        Entity root = entity;
        (float width, float height) = Size(entity);
        while (root.Vehicle is { } vehicle)
        {
            root = vehicle;
            (float vehicleWidth, float vehicleHeight) = Size(vehicle);
            width = Math.Max(width, vehicleWidth);
            height += vehicleHeight;
        }
        if (!ReferenceEquals(root, entity))
            return Aabb.OfSize(root.Position.X, root.Position.Y, root.Position.Z, width, height);
        // An open lid extends the shell by up to one block toward any side.
        return entity.Type.Id.IsMinecraft && entity.Type.Id.Path == "shulker" ? Body(entity).Inflate(1) : Body(entity);
    }

    /// <summary>The bottom of the entity's riding stack: itself when it rides nothing.</summary>
    public static Entity Root(Entity entity)
    {
        while (entity.Vehicle is { } vehicle)
            entity = vehicle;
        return entity;
    }

    /// <summary>The body at the entity's own reported position.</summary>
    public static Aabb Body(Entity entity) => BodyAt(entity, entity.Position);

    /// <summary>The body this entity has when it is at <paramref name="position"/>.</summary>
    public static Aabb BodyAt(Entity entity, Vec3d position)
    {
        (float width, float height) = Size(entity);
        // Frames and paintings report the centre of their box rather than its feet. The box of a knot stands at the same height of its block on every version, and the reported position does not.
        double feet = !entity.Type.Id.IsMinecraft ? position.Y : entity.Type.Id.Path switch
        {
            "item_frame" or "glow_item_frame" or "painting" => position.Y - height / 2,
            "leash_knot" => Math.Floor(position.Y) + .375,
            _ => position.Y,
        };
        return Aabb.OfSize(position.X, feet, position.Z, width, height);
    }

    private static (float Width, float Height) Size(Entity entity)
    {
        if (entity.Type.Id.IsMinecraft && entity.Type.Id.Path == "interaction")
            return (Float(entity, InteractionWidthIndex, 1), Float(entity, InteractionHeightIndex, 1));
        (float width, float height) = entity.Type.Id.IsMinecraft ? VanillaSize(entity.Type.Id.Path) : Fallback;
        double scale = entity.Attributes.GetValueOrDefault(s_scale, 1);
        return double.IsFinite(scale) && scale > 0 ? ((float)(width * scale), (float)(height * scale)) : (width, height);
    }

    private static float Float(Entity entity, int index, float fallback)
        => entity.Metadata.TryGet(index, out MetadataValue value) && value.Kind == MetadataValueKind.Float && value.AsFloat() is >= 0 and var size && float.IsFinite(size) ? size : fallback;

    // An unlisted or modded type gets an ordinary humanoid body.
    private static (float Width, float Height) Fallback => (.6F, 1.95F);

    private static (float Width, float Height) VanillaSize(string path) => path switch
    {
        "allay" => (.35F, .6F),
        "armadillo" => (.7F, .65F),
        "armor_stand" => (.5F, 1.975F),
        "axolotl" => (.75F, .42F),
        "bat" => (.5F, .9F),
        "bee" => (.7F, .6F),
        "blaze" or "player" or "mannequin" => (.6F, 1.8F),
        "breeze" => (.6F, 1.77F),
        "breeze_wind_charge" or "wind_charge" or "shulker_bullet" => (.3125F, .3125F),
        "camel" or "camel_husk" => (1.7F, 2.375F),
        "cat" or "ocelot" or "fox" => (.6F, .7F),
        "cave_spider" => (.7F, .5F),
        "chicken" => (.4F, .7F),
        "cod" => (.5F, .3F),
        "copper_golem" => (.49F, .98F),
        "cow" or "mooshroom" => (.9F, 1.4F),
        "creaking" or "creaking_transient" => (.9F, 2.7F),
        "creeper" => (.6F, 1.7F),
        "cushion" => (1, .25F),
        "dolphin" => (.9F, .6F),
        "horse" or "donkey" or "mule" or "skeleton_horse" or "zombie_horse" => (1.3964844F, 1.6F),
        "elder_guardian" => (1.9975F, 1.9975F),
        "end_crystal" or "ender_crystal" => (2, 2),
        "ender_dragon" => (16, 8),
        "enderman" => (.6F, 2.9F),
        "endermite" or "silverfish" or "tadpole" => (.4F, .3F),
        "falling_block" or "tnt" => (.98F, .98F),
        "fireball" or "shulker" => (1, 1),
        "frog" => (.5F, .5F),
        "ghast" or "happy_ghast" => (4, 4),
        "giant" => (3.6F, 12),
        "glow_squid" or "squid" => (.8F, .8F),
        "goat" or "sheep" => (.9F, 1.3F),
        "guardian" => (.85F, .85F),
        "hoglin" or "zoglin" => (1.3964844F, 1.4F),
        "ice_ball" => (.25F, .25F),
        "iron_golem" or "villager_golem" => (1.4F, 2.7F),
        "item_frame" or "glow_item_frame" => (.75F, .75F),
        "leash_knot" => (.5F, .5F),
        "llama" or "trader_llama" => (.9F, 1.87F),
        "magma_cube" or "slime" => (NaturalSlime, NaturalSlime),
        "nautilus" or "zombie_nautilus" => (.875F, .95F),
        // A painting's variant decides its size. One block keeps an estimate on the wall it hangs from.
        "painting" => (1, 1),
        "panda" => (1.3F, 1.25F),
        "parrot" => (.5F, .9F),
        "phantom" => (.9F, .5F),
        "pig" => (.9F, .9F),
        "polar_bear" => (1.4F, 1.4F),
        "pufferfish" => (.7F, .7F),
        "rabbit" => (.49F, .6F),
        "ravager" => (1.95F, 2.2F),
        "salmon" => (.7F, .4F),
        "skeleton" or "stray" or "bogged" or "parched" => (.6F, 1.99F),
        "sniffer" => (1.9F, 1.75F),
        "snow_golem" or "snowman" => (.7F, 1.9F),
        "spider" => (1.4F, .9F),
        "strider" => (.9F, 1.7F),
        "sulfur_cube" => (.98F, .98F),
        "tropical_fish" => (.5F, .4F),
        "turtle" => (1.2F, .4F),
        "vex" => (.4F, .8F),
        "warden" => (.9F, 2.9F),
        "wither" => (.9F, 3.5F),
        "wither_skeleton" => (.7F, 2.4F),
        "wolf" => (.6F, .85F),
        _ when path.EndsWith("minecart", StringComparison.Ordinal) => (.98F, .7F),
        _ when path.EndsWith("boat", StringComparison.Ordinal) || path.EndsWith("raft", StringComparison.Ordinal) => (1.5F, .6F),
        _ => Fallback,
    };
}
