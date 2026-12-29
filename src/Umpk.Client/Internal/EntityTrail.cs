using System.Runtime.CompilerServices;
using Umpk.Game.Entities;
using Umpk.Geometry;

namespace Umpk.Client.Internal;

/// <summary>Where each entity was during the last few ticks. A vanilla client glides an entity from its old place to the packet's position, so for that time its body can be anywhere in between.</summary>
internal sealed class EntityTrail
{
    // LivingEntity and InterpolationHandler glide for 3 ticks, AbstractMinecart for 3 + 2, and Boat for 10 before 1.21.5.
    private const int DefaultGlide = 3, MinecartGlide = 5, BoatGlide = 10;
    private readonly ConditionalWeakTable<Entity, List<(Vec3d Position, long Tick)>> _places = new();

    /// <summary>Records where the entity is now. Call this before a packet moves, mounts or dismounts it.</summary>
    public void Leave(Entity entity, long tick)
    {
        List<(Vec3d Position, long Tick)> places = _places.GetOrCreateValue(entity);
        places.RemoveAll(place => Expired(entity, place.Tick, tick));
        Vec3d position = VanillaEntityBodyEstimate.Root(entity).Position;
        if (places.Count == 0 || places[^1] != (position, tick))
            places.Add((position, tick));
    }

    /// <summary>Whether the entity's estimated body can overlap the area now or on its way to <paramref name="packetBase"/>, the last position the server sent. Vanilla ignores every entity that does not. <paramref name="margin"/> adds space for a body whose box is known to sit off its reported position.</summary>
    public bool CanReach(Entity entity, Vec3d packetBase, in Aabb area, long tick, double margin = 0)
    {
        Aabb reach = VanillaEntityBodyEstimate.Envelope(entity);
        if (entity.Vehicle is null)
            reach = Union(reach, VanillaEntityBodyEstimate.BodyAt(entity, packetBase));
        if (_places.TryGetValue(entity, out List<(Vec3d Position, long Tick)>? places))
            foreach ((Vec3d position, long left) in places)
                if (!Expired(entity, left, tick))
                    reach = Union(reach, VanillaEntityBodyEstimate.BodyAt(entity, position));
        return reach.Inflate(margin).Intersects(area);
    }

    private static bool Expired(Entity entity, long left, long tick)
    {
        string path = entity.Type.Id.Path;
        int glide = path.EndsWith("minecart", StringComparison.Ordinal) ? MinecartGlide
            : path.EndsWith("boat", StringComparison.Ordinal) || path.EndsWith("raft", StringComparison.Ordinal) ? BoatGlide
            : DefaultGlide;
        return tick - left >= glide;
    }

    private static Aabb Union(in Aabb a, in Aabb b)
        => new(Math.Min(a.MinX, b.MinX), Math.Min(a.MinY, b.MinY), Math.Min(a.MinZ, b.MinZ), Math.Max(a.MaxX, b.MaxX), Math.Max(a.MaxY, b.MaxY), Math.Max(a.MaxZ, b.MaxZ));
}
