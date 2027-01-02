using System.Runtime.CompilerServices;
using Umpk.Client.Actions;
using Umpk.Client.Navigation;
using Umpk.Client.State;
using Umpk.Data.Java;
using Umpk.Game.Entities;
using Umpk.Game.Players;
using Umpk.Game.Registries;
using Umpk.Game.World;
using Umpk.Geometry;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Client.Internal;

/// <summary>Instance-owned native motion controllers. Observations and ticks run on the session loop.</summary>
internal sealed partial class EntityMotionState
{
    private readonly ConditionalWeakTable<Entity, RemotePlayerMotion> _remotePlayers = new();
    private readonly ConditionalWeakTable<Entity, object> _immovable = new();
    private readonly ConditionalWeakTable<Entity, FallingBlockMotion> _fallingBlocks = new();
    private static readonly object ImmovableMarker = new();

    public void RegisterRemotePlayer(Entity entity, int protocol)
    {
        RemotePlayerProfile profile = RemotePlayerProfile.ForProtocol(protocol);
        if (!profile.AppliesSpawnVelocity)
            entity.Velocity = Vec3d.Zero;
        var velocity = new VanillaEntityVelocity(profile.VelocitySteps);
        velocity.SetCurrent(entity.Velocity);
        VanillaEntityInterpolation position = VanillaEntityInterpolation.CreateRemotePlayer(protocol, entity.Position, entity.Yaw, entity.Pitch, 0.6F, 1.8F);
        _remotePlayers.Add(entity, new RemotePlayerMotion(protocol, profile, position, velocity));
    }

    public void RegisterImmovable(Entity entity)
    {
        _immovable.Add(entity, ImmovableMarker);
        entity.Velocity = Vec3d.Zero;
    }

    public bool RegisterFallingBlock(Entity entity, int protocol, int? objectData, EntityGeometryState geometry)
    {
        if (!LegacyFallingBlockProfile.Supports(entity, protocol))
            return false;
        geometry.RegisterFallingBlock(entity, protocol);
        entity.Velocity = Vec3d.Zero;
        _fallingBlocks.Add(entity, new FallingBlockMotion(protocol, objectData));
        if (objectData is null)
            geometry.InvalidateFallingBlock(entity);
        return true;
    }

    /// <summary>Reads proven spectator state without initializing the native lazy player-info cache.</summary>
    public bool IsKnownSpectator(Entity entity, TabList players)
    {
        if (!_remotePlayers.TryGetValue(entity, out RemotePlayerMotion? player))
            return false;
        TabListEntry? info = player.PlayerInfo;
        if (!player.Profile.CachesPlayerInfo)
            players.TryGet(entity.Uuid, out info);
        return info?.GameMode == GameMode.Spectator;
    }

    public bool IsSpectator(Entity entity, TabList players)
        => _remotePlayers.TryGetValue(entity, out RemotePlayerMotion? player)
            && ResolvePlayerInfo(entity, player, players)?.GameMode == GameMode.Spectator;

    public bool IsTrackedPlayer(Entity entity) => _remotePlayers.TryGetValue(entity, out _);

    private bool _localMountUnresolved;
    private Entity? _localMountVehicle;
    private int[] _localMountBefore = [];

    /// <summary>The bounded interaction picker cannot reconstruct the local rider's native position or shared-root filtering.</summary>
    public bool IsLocalMountUnresolved => _localMountUnresolved;

    /// <summary>The entity that the local player rides, when it is tracked.</summary>
    public Entity? LocalMount => _localMountVehicle;

    /// <summary>Which vehicles this client moves itself when the local player has the front seat. Unset when it moves none.</summary>
    public Func<Entity, bool>? CanSteer { get; set; }

    /// <summary>The vehicle that the local player steers, whose movement this client owns. The server's movement packets for it have no effect.</summary>
    public Entity? SteeredVehicle => _localMountVehicle is { Vehicle: null } vehicle && _localMountBefore.Length == 0 && CanSteer is { } canSteer && canSteer(vehicle) ? vehicle : null;

    /// <summary>Records the place that a steered vehicle reached in its tick.</summary>
    public void PlaceSteeredVehicle(Entity vehicle, EntityGeometryState geometry)
    {
        if (_boats.TryGetValue(vehicle, out BoatMotion? boat))
        {
            boat.Position.Cancel();
            PullPosition(vehicle, boat.Position);
        }

        geometry.ObservePosition(vehicle, independent: true);
    }

    /// <summary>The local player's place among the tracked riders of its vehicle, and their number.</summary>
    public (int Index, int Riders) LocalSeat
    {
        get
        {
            if (_localMountVehicle is not { } vehicle)
                return (0, 0);

            int before = 0;
            foreach (Entity rider in vehicle.Passengers)
                if (_localMountBefore.Contains(rider.Id))
                    before++;
            return (before, vehicle.Passengers.Count + 1);
        }
    }

    public void ObserveLocalPassengers(int selfId, int vehicleId, IReadOnlyList<int> passengerIds, Entity? vehicle = null)
    {
        if (passengerIds.Contains(selfId))
        {
            _localMountUnresolved = true;
            _localMountVehicle = vehicle;
            _localMountBefore = [.. passengerIds.TakeWhile(id => id != selfId)];
        }
        else if (vehicle is not null && vehicle.Id == vehicleId && ReferenceEquals(vehicle, _localMountVehicle))
        {
            _localMountUnresolved = false;
            _localMountVehicle = null;
        }
    }

    public void ObserveLocalLegacyMount(int selfId, int sourceId, int destinationId, bool? legacyLeash, Entity? vehicle)
    {
        if (sourceId != selfId || legacyLeash != false)
            return;
        _localMountUnresolved = destinationId != -1;
        _localMountVehicle = vehicle;
        _localMountBefore = [];
    }

    public static bool UsesLegacyMountTraversal(int protocol) => RemotePlayerProfile.ForProtocol(protocol).LegacyMounts;

    /// <summary>Leashes the source of a link packet, or unleashes it. A link that mounts an entity (1.8) and a source that can hold no leash have no effect.</summary>
    public void ObserveLeash(EntityStore entities, int protocol, int selfId, ClientboundSetEntityLinkPacket link)
    {
        if (link.LegacyLeash == false || !entities.TryGet(link.SourceId, out Entity? source) || IsTrackedPlayer(source) || !LeashProfile.CanBeLeashed(source, protocol))
            return;

        entities.SetLeashHolder(source, LeashProfile.ForProtocol(protocol).WaitsForHolder
            ? link.DestId == 0 ? null : link.DestId
            : link.DestId == selfId || entities.TryGet(link.DestId, out _) ? link.DestId : null);
    }

    /// <summary>Routes the measured legacy remote mount graph. Unsupported or contradictory edges do not weaken EntityStore invariants.</summary>
    public void ObserveLegacyLink(EntityStore entities, EntityGeometryState geometry, int protocol, int selfId, ClientboundSetEntityLinkPacket link)
    {
        // The motion of a leashed boat is not measured. Exclude this context until original replacement.
        if (BoatMotionProfile.Supports(protocol) && entities.TryGet(link.SourceId, out Entity? boatSource))
            _ = InvalidateBoatContext(boatSource);
        if (!UsesLegacyMountTraversal(protocol) || link.SourceId == selfId || !entities.TryGet(link.SourceId, out Entity? source))
            return;
        entities.TryGet(link.DestId, out Entity? destination);
        if (link.LegacyLeash != false)
            return;
        bool unsupported = link.DestId == selfId || destination is not null && destination.Passengers.Count != 0
            && (destination.Passengers.Count != 1 || !ReferenceEquals(destination.Passengers[0], source));
        for (Entity? ancestor = destination; ancestor is not null && !unsupported; ancestor = ancestor.Vehicle)
            unsupported = ReferenceEquals(ancestor, source);
        if (unsupported)
        {
            InvalidateRelation(source);
            if (destination is not null)
                InvalidateRelation(destination);
            return;
        }
        if (_remotePlayers.TryGetValue(source, out RemotePlayerMotion? motion))
            motion.LegacyMountKnown = true;
        else if (destination is null && source.Vehicle is not null)
            geometry.InvalidatePosition(source);
        entities.SetVehicle(source, destination);
        return;

        void InvalidateRelation(Entity actor)
        {
            geometry.InvalidatePosition(actor);
            if (_remotePlayers.TryGetValue(actor, out RemotePlayerMotion? motion))
                motion.LegacyMountKnown = false;
        }
    }

    public bool IsRiderGeometrySupported(Entity entity)
        => entity.Vehicle is null || _remotePlayers.TryGetValue(entity, out RemotePlayerMotion? rider) && rider.Profile.LegacyMounts && rider.LegacyMountKnown
            && _remotePlayers.TryGetValue(entity.Vehicle, out RemotePlayerMotion? vehicle) && vehicle.Profile.LegacyMounts && vehicle.LegacyMountKnown
            && entity.Vehicle.Passengers.Count == 1 && ReferenceEquals(entity.Vehicle.Passengers[0], entity);

    /// <summary>The original player tick and size callback finish before its vehicle reapplies rider position; pending interpolation fields survive that setter.</summary>
    public void PositionLegacyRider(Entity entity, EntityGeometryState geometry, List<int> moved)
    {
        if (entity.Vehicle is not { } vehicle || !_remotePlayers.TryGetValue(entity, out RemotePlayerMotion? rider) || !rider.Profile.LegacyMounts)
            return;
        if (!IsRiderGeometrySupported(entity) || !geometry.IsPositionKnown(vehicle) || !geometry.TryGetDimensions(vehicle, out EntityGeometryDimensions dimensions))
        {
            geometry.InvalidatePosition(entity);
            return;
        }
        Vec3d before = entity.Position;
        // 1.8.9 pk.an widens the native float height before multiplying by double .75; wn.am is double -.35.
        entity.Position = new(vehicle.Position.X, vehicle.Position.Y + dimensions.Height * .75 - .35, vehicle.Position.Z);
        rider.Position?.SetPosition(entity.Position);
        geometry.ObservePosition(entity);
        if (before != entity.Position)
            moved.Add(entity.Id);
    }

    internal bool TryGetRemotePlayerInterpolation(Entity entity, out (Vec3d Target, int RemainingSteps) pending)
    {
        pending = default;
        if (!_remotePlayers.TryGetValue(entity, out RemotePlayerMotion? motion) || motion.Position is not { } position)
            return false;
        pending = position.LegacyPending;
        return true;
    }

    private static TabListEntry? ResolvePlayerInfo(Entity entity, RemotePlayerMotion player, TabList players)
    {
        if (player.Profile.CachesPlayerInfo && player.PlayerInfo is { } cached)
            return cached;
        players.TryGet(entity.Uuid, out TabListEntry? info);
        if (player.Profile.CachesPlayerInfo)
            player.PlayerInfo = info;
        return info;
    }

    /// <summary>Applies setDeltaMovement without replacing an existing lerpMotion target.</summary>
    public void SetCurrentVelocity(Entity entity, Vec3d value)
    {
        if (!_immovable.TryGetValue(entity, out _) && !TryObserveLegacyAmbientVelocity(entity, value))
            entity.Velocity = value;
    }

    public void ObserveVelocity(Entity entity, Vec3d value)
    {
        if (_cows.TryGetValue(entity, out CowMotion? cow))
            BeginCowMotion(entity, cow);
        if (_immovable.TryGetValue(entity, out _))
            return;
        if (TryObserveLegacyAmbientVelocity(entity, value))
            return;
        if (_remotePlayers.TryGetValue(entity, out RemotePlayerMotion? motion))
        {
            VanillaEntityVelocity velocity = motion.Velocity;
            velocity.SetCurrent(entity.Velocity);
            velocity.Observe(value);
            entity.Velocity = velocity.Value;
        }
        else
            entity.Velocity = value;
    }

    public bool TryObserveInterpolation(Entity entity, Vec3d? target, float? yaw, float? pitch)
    {
        if (TryObserveLegacyAmbientInterpolation(entity, target, yaw, pitch))
            return true;
        if (TryObserveBoatInterpolation(entity, target, yaw, pitch))
            return true;
        if (TryObserveCowInterpolation(entity, target, yaw, pitch))
            return true;
        if (!_remotePlayers.TryGetValue(entity, out RemotePlayerMotion? motion) || motion.Position is not { } position)
            return false;
        PullPosition(entity, position);
        bool pending = motion.Profile.UsesPendingComponents;
        position.SetTarget(target ?? (pending ? position.TargetPosition : position.Position),
            yaw ?? (pending ? position.TargetYaw : position.Yaw), pitch ?? (pending ? position.TargetPitch : position.Pitch));
        return true;
    }

    public bool TryObservePath(Entity entity, ReadOnlySpan<VanillaPositionStep> path, float? yaw, float? pitch, bool startImmediately = false)
    {
        if (!_remotePlayers.TryGetValue(entity, out RemotePlayerMotion? motion) || motion.Protocol < 777 || motion.Position is not { } position || path.IsEmpty)
            return false;
        PullPosition(entity, position);
        position.SetPath(path, yaw, pitch, startImmediately);
        return true;
    }

    public bool TryObserveLegacyTeleport(Entity entity, Vec3d target, float yaw, float pitch)
        => TryObserveLegacyTeleport(entity, target, yaw, pitch, null);

    public bool TryObserveLegacyTeleport(Entity entity, Vec3d target, float yaw, float pitch, EntityGeometryState? geometry)
    {
        if (_fallingBlocks.TryGetValue(entity, out FallingBlockMotion? falling) && LegacyFallingBlockProfile.UsesVoxelCollisionQuery(falling.Protocol))
        {
            // Original ClientPacketListener suppresses a near target, then still reapplies the current position through the base setter.
            if (Math.Abs(entity.Position.X - target.X) >= 0.03125 || Math.Abs(entity.Position.Y - target.Y) >= 0.015625 || Math.Abs(entity.Position.Z - target.Z) >= 0.03125)
                entity.Position = target;
            entity.Yaw = yaw;
            entity.Pitch = pitch;
            geometry?.ObservePosition(entity);
            return true;
        }
        if (TryObserveLegacyAmbientTeleport(entity, target, yaw, pitch))
            return true;
        if (InvalidateBoatContext(entity) || InvalidateCowContext(entity))
            return false;
        if (!_remotePlayers.TryGetValue(entity, out RemotePlayerMotion? motion) || motion.Position is not { } position)
            return false;
        PullPosition(entity, position);
        bool near = motion.Profile.SuppressesNearTeleportPosition
            && !(Math.Abs(position.Position.X - target.X) >= 0.03125)
            && !(Math.Abs(position.Position.Y - target.Y) >= 0.015625)
            && !(Math.Abs(position.Position.Z - target.Z) >= 0.03125);
        if (near && motion.Profile.CancelsNearTeleport)
            position.Cancel();
        else
            position.SetTarget(near ? position.Position : target, yaw, pitch);
        return true;
    }

    public bool TryObserveTeleport(Entity entity, PositionMoveRotation change, int flags)
    {
        if (InvalidateBoatContext(entity) || InvalidateCowContext(entity))
            return false;
        if (!_remotePlayers.TryGetValue(entity, out RemotePlayerMotion? motion) || motion.Position is not { } position)
            return false;
        PullPosition(entity, position);
        motion.Velocity.SetCurrent(entity.Velocity);
        EntityTeleportProfile.ForProtocol(motion.Protocol).Apply(position, motion.Velocity, entity.Velocity, change, flags, interpolate: true);
        PushPosition(entity, position);
        entity.Velocity = motion.Velocity.Value;
        return true;
    }

    public bool TryObservePositionSync(Entity entity, PositionMoveRotation values, ReadOnlySpan<VanillaPositionStep> path = default, bool startImmediately = false)
    {
        if (TryObserveBoatSync(entity, values))
            return true;
        if (TryObserveCowSync(entity, values))
            return true;
        if (!_remotePlayers.TryGetValue(entity, out RemotePlayerMotion? motion) || motion.Position is not { } position)
            return false;
        PullPosition(entity, position);
        if (position.Position.Subtract(values.Position).LengthSqr() > 4096.0)
        {
            // Native moveTo changes current pose without canceling a pending interpolation target.
            position.SetPosition(values.Position);
            position.SetCurrentRotation(values.YRot, values.XRot);
            PushPosition(entity, position);
        }
        else if (!path.IsEmpty && motion.Protocol >= 777)
            position.SetPath(path, values.YRot, values.XRot, startImmediately);
        else
            position.SetTarget(values.Position, values.YRot, values.XRot);
        return true;
    }

    public void Tick(EntityStore? entities, List<int>? moved = null, EntityGeometryState? geometry = null, TabList? players = null)
    {
        if (entities is null)
            return;
        foreach (Entity entity in entities.All)
            TickEntity(entity, moved, geometry, players);
    }

    public void TickEntity(Entity entity, List<int>? moved = null, EntityGeometryState? geometry = null, TabList? players = null, World? world = null, IBlockShapeSource? shapes = null, EntityMembershipState? membership = null, EntityStore? entities = null, float tickRate = 20F, SelfState? self = null, Aabb? localBody = null)
    {
        if (_legacyAmbient.TryGetValue(entity, out LegacyAmbientMotion? ambient))
        {
            TickLegacyAmbient(entity, ambient, moved, world, shapes, membership, entities, localBody);
            return;
        }
        if (_boats.TryGetValue(entity, out BoatMotion? boat))
        {
            TickBoat(entity, boat, moved, world, shapes, entities, self, localBody);
            return;
        }
        if (_cows.TryGetValue(entity, out CowMotion? cow))
        {
            TickCow(entity, cow, moved, world, shapes, entities, self, localBody);
            return;
        }
        if (_fallingBlocks.TryGetValue(entity, out FallingBlockMotion? falling))
        {
            TickFallingBlock(entity, falling, moved, geometry, world, shapes, membership, entities);
            return;
        }
        if (!_remotePlayers.TryGetValue(entity, out RemotePlayerMotion? motion))
            return;
        if (players is not null)
            ResolvePlayerInfo(entity, motion, players);
        if (motion.Position is { } position)
        {
            Vec3d before = entity.Position;
            PullPosition(entity, position);
            bool reappliesPosition = position.HasActiveInterpolation;
            bool positionKnown = geometry?.IsPositionKnown(entity) != false;
            if (motion.Profile.UsesWorldCollision && reappliesPosition)
            {
                if (world is null || shapes is null || membership is null || entities is null || geometry is null || !positionKnown
                    || entity.Pose is not (EntityPose.Standing or EntityPose.Crouching) || entity.Vehicle is not null || entity.Passengers.Count != 0 || IsLocalMountUnresolved
                    || !geometry.TryGetDimensions(entity, out EntityGeometryDimensions dimensions))
                    positionKnown = false;
                else
                {
                    position.RefreshDimensions(dimensions.Width, dimensions.Height, recenter: true);
                    motion.Collision ??= new ModernPlayerCollision(entity, entities, membership, this, geometry, JavaGameData.EntityGeometryData(motion.Protocol), motion.Protocol, world, shapes);
                    try
                    {
                        position.Tick(motion.Collision.NoCollision, tickRate > 20F ? tickRate / 20F : 1F);
                    }
                    catch (UnknownEntityCollisionContextException)
                    {
                        positionKnown = false;
                    }
                }
                if (!positionKnown)
                    geometry?.InvalidatePosition(entity);
            }
            else
                position.Tick(static _ => throw new InvalidOperationException("Legacy interpolation must not request world collisions."));
            if (positionKnown)
                PushPosition(entity, position);
            else
            {
                // A completed arithmetic interpolation cannot prove a position whose starting value was unknown. Rotation remains independent of that uncertainty.
                entity.Yaw = position.Yaw;
                entity.Pitch = position.Pitch;
            }
            if (reappliesPosition && positionKnown)
                geometry?.ObservePosition(entity);
            if (before != entity.Position)
                moved?.Add(entity.Id);
        }
        // Native rideTick zeros current movement before invoking the player's tick; the pending lerpMotion target survives.
        VanillaEntityVelocity velocity = motion.Velocity;
        velocity.SetCurrent(entity.Vehicle is null ? entity.Velocity : Vec3d.Zero);
        velocity.Tick();
        entity.Velocity = velocity.Value;
    }

    private void TickFallingBlock(Entity entity, FallingBlockMotion motion, List<int>? moved, EntityGeometryState? geometry, World? world, IBlockShapeSource? shapes, EntityMembershipState? membership, EntityStore? entities)
    {
        if (geometry is null)
            return;
        if (world is null || shapes is null || membership is null || entities is null || entity.Vehicle is not null || entity.Passengers.Count != 0
            || !geometry.TryGetFallingBlock(entity, out Aabb box) || motion.ObjectData is not { } data || !LegacyFallingBlockProfile.TryGetCarriedBlock(world.BlockData, motion.Protocol, data, out int blockId)
            || !LegacyFallingBlockProfile.TryGetNoGravity(entity, motion.Protocol, out bool noGravity))
        {
            InvalidateFallingMotion(entity, motion, geometry, membership);
            return;
        }
        motion.Collision ??= new LegacyFallingBlockCollision(world, new WorldPhysicsView(world, shapes, WorldBorderContainmentEra.Legacy,
            entityContext: new EntityCollisionContext(entity, entities, membership, this, motion.Protocol)), motion.Protocol);
        if (!motion.HasTicked)
        {
            motion.HasTicked = true;
            var cell = new BlockPos((int)Math.Floor(entity.Position.X), (int)Math.Floor(entity.Position.Y), (int)Math.Floor(entity.Position.Z));
            var original = motion.Collision.ReadBlock(cell);
            if (!original.IsValid)
            {
                InvalidateFallingMotion(entity, motion, geometry, membership);
                return;
            }
            if (original.Block.NetworkId == blockId)
            {
                if (!LegacyFallingBlockProfile.HasSimpleSourceRemoval(blockId, motion.Protocol))
                {
                    InvalidateFallingMotion(entity, motion, geometry, membership);
                    return;
                }
                world.SetBlockStateId(cell, 0);
            }
        }
        Vec3d requested = noGravity ? entity.Velocity : entity.Velocity.Subtract(0, .04F, 0);
        if (!motion.Collision.TryCollide(box, requested, out Vec3d displacement))
        {
            InvalidateFallingMotion(entity, motion, geometry, membership);
            return;
        }
        Vec3d before = entity.Position;
        geometry.MoveFallingBlock(entity, displacement);
        entity.OnGround = requested.Y != displacement.Y && requested.Y < 0;
        entity.Velocity = new Vec3d(requested.X == displacement.X ? requested.X : 0, requested.Y == displacement.Y ? requested.Y : 0, requested.Z == displacement.Z ? requested.Z : 0).Scale(.98F);
        if (before != entity.Position)
            moved?.Add(entity.Id);
    }

    private static void InvalidateFallingMotion(Entity entity, FallingBlockMotion motion, EntityGeometryState geometry, EntityMembershipState? membership)
    {
        geometry.InvalidateFallingBlock(entity);
        if (LegacyFallingBlockProfile.UsesVoxelCollisionQuery(motion.Protocol))
            membership?.InvalidateFallingRegistration(entity);
    }

    public void Remove(Entity entity)
    {
        _remotePlayers.Remove(entity);
        _shulkerPushPlayers.Remove(entity);
        _cows.Remove(entity);
        _boats.Remove(entity);
        _immovable.Remove(entity);
        _fallingBlocks.Remove(entity);
        _legacyAmbient.Remove(entity);

        // A vehicle that leaves the world drops its riders, and the server sends no passenger list for it.
        if (ReferenceEquals(entity, _localMountVehicle))
        {
            _localMountUnresolved = false;
            _localMountVehicle = null;
        }
    }

    public void Clear()
    {
        _remotePlayers.Clear();
        _shulkerPushPlayers.Clear();
        _cows.Clear();
        _boats.Clear();
        _immovable.Clear();
        _fallingBlocks.Clear();
        _legacyAmbient.Clear();
        ResetLocalMount();
    }

    public void ResetLocalMount()
    {
        _localMountUnresolved = false;
        _localMountVehicle = null;
        HasUnknownShulkerSelfDisplacement = false;
        _localPushPositionKnown = false;
        _localPushPoseUnsupported = false;
        _localPushBedUnsupported = false;
    }

    private static void PullPosition(Entity entity, VanillaEntityInterpolation position)
    {
        position.SetPosition(entity.Position);
        position.SetCurrentRotation(entity.Yaw, entity.Pitch);
    }

    private static void PushPosition(Entity entity, VanillaEntityInterpolation position)
    {
        entity.Position = position.Position;
        entity.Yaw = position.Yaw;
        entity.Pitch = position.Pitch;
    }

    private sealed record RemotePlayerMotion(int Protocol, RemotePlayerProfile Profile, VanillaEntityInterpolation? Position, VanillaEntityVelocity Velocity)
    {
        public bool LegacyMountKnown { get; set; } = true;
        public TabListEntry? PlayerInfo { get; set; }
        public ModernPlayerCollision? Collision { get; set; }
    }

    private sealed class FallingBlockMotion(int protocol, int? objectData)
    {
        public int Protocol { get; } = protocol;
        public int? ObjectData { get; } = objectData;
        public bool HasTicked { get; set; }
        public LegacyFallingBlockCollision? Collision { get; set; }
    }

    private readonly record struct RemotePlayerProfile(int VelocitySteps, bool AppliesSpawnVelocity, bool UsesPendingComponents, bool SuppressesNearTeleportPosition, bool CancelsNearTeleport, bool CachesPlayerInfo, bool UsesWorldCollision, bool LegacyMounts)
    {
        // Actual RemotePlayer traces cover all 77 releases; generic spawn starts carrying players in 1.20.2, before Entity.recreateFromPacket applies their velocity in 1.21.5.
        public static RemotePlayerProfile ForProtocol(int protocol)
            => new(protocol >= 762 ? 3 : 0, protocol >= 770, protocol is >= 764 and <= 769 or >= 773, protocol < 751, protocol is >= 107 and <= 498, protocol >= 761, ModernHardCollisionProfile.Supports(protocol), protocol == 47);
    }
}
