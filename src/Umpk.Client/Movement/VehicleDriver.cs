using Umpk.Client.Internal;
using Umpk.Client.Navigation;
using Umpk.Client.State;
using Umpk.Game.Entities;
using Umpk.Geometry;
using Umpk.Physics;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Client.Movement;

/// <summary>Moves the vehicle that the local player steers. The original game leaves a boat or a saddled animal with a player in its front seat to the client of that player, and its server only checks the reported positions. Runs on the session loop.</summary>
/// <remarks>The tracked entity is the boundary to the rest of the client. Packets and corrections change its position and velocity, and the next tick continues from there.</remarks>
internal sealed class VehicleDriver
{
    private readonly ClientSessionServices _services;
    private readonly PhysicsProfile _physics;
    private readonly BoatRules _rules;
    private readonly MountSteering _mounts;
    private Entity? _steered;
    private IPhysicsWorldView? _world;
    private ISteeredBody? _body;
    private int? _releasedJump;

    public VehicleDriver(ClientSessionServices services)
    {
        _services = services;
        _physics = PhysicsProfileFactory.FromJavaVersion(services.Version);
        _rules = BoatRules.ForProtocol(services.Version.Version.Protocol);
        _mounts = new MountSteering(services);
    }

    /// <summary>The degrees that a boat turned in the last tick and turns its rider with.</summary>
    public float Turn => (_body as BoatPhysics)?.Turn ?? 0F;

    /// <summary>The paddles of the last tick, or null while the player steers no boat.</summary>
    public ServerboundPaddleBoatPacket? Paddles => _body is BoatPhysics boat ? new ServerboundPaddleBoatPacket(boat.LeftPaddle, boat.RightPaddle) : null;

    /// <summary>Whether the steered animal stands on its hind legs, or null while the player steers no animal.</summary>
    public bool? Rears => (_body as MountPhysics)?.Reared;

    /// <summary>The charge of the jump that the player released in the last tick, or null. It is given out once.</summary>
    public int? TakeReleasedJump()
    {
        int? charge = _releasedJump;
        _releasedJump = null;
        return charge;
    }

    /// <summary>The place to report, or null while the player steers nothing.</summary>
    public ServerboundMoveVehiclePacket? Place => _body is not null && _steered is { } vehicle
        ? new ServerboundMoveVehiclePacket(vehicle.Position.X, vehicle.Position.Y, vehicle.Position.Z, vehicle.Yaw, vehicle.Pitch, vehicle.OnGround)
        : null;

    /// <summary>Whether this client moves the animal under the local player.</summary>
    public bool CanSteerMount(Entity mount) => _mounts.CanSteer(mount);

    public void Reset()
    {
        // The original game stops a boat that nobody here controls in every tick.
        if (_body is BoatPhysics && _steered is { } left)
            left.Velocity = Vec3d.Zero;

        _steered = null;
        _body = null;
        _world = null;
        _releasedJump = null;
    }

    /// <summary>Runs one tick of the steered vehicle.</summary>
    /// <param name="physics">The engine of the player, whose world view the vehicle shares.</param>
    /// <param name="keys">The keys of the rider.</param>
    /// <param name="gameTime">The game time of this tick.</param>
    /// <returns>The vehicle when it moved.</returns>
    public Entity? Tick(PhysicsEngineHolder physics, MovementInput keys, long gameTime)
    {
        if (_services.State.EntityMotion.SteeredVehicle is not { } vehicle)
        {
            Reset();
            return null;
        }

        physics.EnsureEngine();
        if (physics.WorldView is not { } world || !world.IsChunkLoaded(BlockPos.Containing(vehicle.Position)))
        {
            Reset();
            return null;
        }

        ISteeredBody body = Board(vehicle, world);
        bool ultraWarm = physics.EngineConditions?.UltraWarmDimension is true;
        Vec3d before = vehicle.Position;
        if (body is BoatPhysics boat)
        {
            boat.SetUltraWarm(ultraWarm);
            boat.Step(keys);
        }
        else if (body is MountPhysics mount)
        {
            SelfState self = _services.State.Self;
            _mounts.Observe(vehicle, mount, ultraWarm, gameTime);
            mount.SetSprinting(self.Sprinting);
            bool turns = !mount.RefusesToMove;
            _releasedJump = mount.Step(keys, self.Yaw, self.Pitch);
            _mounts.KeepPose(vehicle, mount);
            if (turns)
                vehicle.Pitch = self.Pitch * 0.5F;
            vehicle.HeadYaw = mount.Yaw;
        }

        _services.State.EntityTrail.Leave(vehicle, _services.State.SessionTick);
        vehicle.Position = body.Position;
        vehicle.Velocity = body.Velocity;
        vehicle.Yaw = body.Yaw;
        vehicle.OnGround = body.OnGround;
        _services.State.EntityMotion.PlaceSteeredVehicle(vehicle, _services.State.EntityGeometry);
        return vehicle.Position == before ? null : vehicle;
    }

    private ISteeredBody Board(Entity vehicle, IPhysicsWorldView world)
    {
        if (_body is not { } body || !ReferenceEquals(vehicle, _steered) || !ReferenceEquals(world, _world))
        {
            if (RidingProfile.IsBoat(vehicle))
            {
                if (!ReferenceEquals(vehicle, _steered))
                    vehicle.Velocity = Vec3d.Zero;
                body = new BoatPhysics(new VehicleWorldView(world, vehicle, _services.State, _services.Version.Version.Protocol), _physics, _rules);
                body.Reset(vehicle.Position, vehicle.Yaw);
            }
            else
                body = _mounts.Board(vehicle, world, _physics);

            (_steered, _world, _body) = (vehicle, world, body);
        }
        else if (vehicle.Position != body.Position || vehicle.Yaw != body.Yaw)
            body.Correct(vehicle.Position, vehicle.Yaw);

        if (vehicle.Velocity != body.Velocity)
            body.SetVelocity(vehicle.Velocity);

        return body;
    }
}
