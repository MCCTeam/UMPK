using Umpk.Client.Internal;
using Umpk.Client.Navigation;
using Umpk.Client.State;
using Umpk.Game.Entities;
using Umpk.Geometry;
using Umpk.Physics;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Client.Movement;

/// <summary>The local player as a passenger: it keeps the player in the seat, holds the keys of the ride and ends a requested dismount. Runs on the session loop.</summary>
internal sealed class VehicleRider(ClientSessionServices services)
{
    // LivingEntity.aiStep scales the input before LocalPlayer reports it.
    private const float InputScale = 0.98F;
    private const float DefaultSneakingSpeed = 0.3F;
    private const byte JumpFlag = 0x01, SneakFlag = 0x02;

    private static readonly Identifier s_scale = Identifier.Minecraft("scale"), s_blindness = Identifier.Minecraft("blindness");

    private readonly RidingProfile _profile = RidingProfile.ForProtocol(services.Version.Version.Protocol);
    private readonly VehicleDriver _driver = new(services);
    private readonly SeatMotion _motion = new(services.Version.Version.Protocol);
    private Entity? _seated;
    private Entity? _steered;
    private MovementInput _held;
    private bool _sneakedLastTick;
    private TaskCompletionSource? _onFoot;
    private int _dismounts;
    private bool _sneakedBeforeDismount;
    private long _gameTime;
    private long? _serverTime;

    private SelfState Self => services.State.Self;

    /// <summary>The yaw that this tick reports.</summary>
    public float ReportedYaw { get; private set; }

    /// <summary>The paddles of a steered boat, or null.</summary>
    public ServerboundPaddleBoatPacket? Paddles => _driver.Paddles;

    /// <summary>The charge of the jump that the player released in this tick, or null.</summary>
    public int? TakeReleasedJump() => _driver.TakeReleasedJump();

    /// <summary>Whether this client moves the vehicle when the local player has its front seat.</summary>
    public bool CanSteer(Entity vehicle) => _profile.CanSteer(vehicle) || _driver.CanSteerMount(vehicle);

    /// <summary>Where the steered vehicle is, or null.</summary>
    public ServerboundMoveVehiclePacket? VehiclePlace => _driver.Place;

    /// <summary>Whether the local player rides a tracked vehicle.</summary>
    public bool IsRiding => Self.Vehicle is not null;

    /// <summary>The keys of this ride together with the sneak and sprint states of the movement actions.</summary>
    public MovementInput Input
    {
        get
        {
            MovementInput held = Self.Vehicle is { } vehicle && ReferenceEquals(vehicle, _steered) ? _held : MovementInput.None;
            return held with { Sneak = held.Sneak || Self.Sneaking, Sprint = held.Sprint || Self.SprintRequested };
        }
    }

    /// <summary>Whether the player sprints on the vehicle that it steers, or null when the client does not say. Only a camel can sprint. As on foot, the sprint lasts until the forward key goes up, but hunger does not end it.</summary>
    public bool? Sprints
    {
        get
        {
            if (!_profile.ReportsSprint || VehiclePlace is null || Self.Vehicle is not { } vehicle)
                return null;

            MovementInput input = Input;
            if (!input.Forward || input.Back)
                return false;

            bool willing = _profile.SprintsOnEveryVehicle || vehicle.Type.Id.IsMinecraft && vehicle.Type.Id.Path is "camel" or "camel_husk";
            return Self.Sprinting
                ? !_profile.SprintNeedsWillingVehicle || willing && !IsBlind()
                : willing && input.Sprint && !IsBlind();
        }
    }

    private bool IsBlind() => Self.ActiveEffects.Count > 0 && services.State.Registries is { } registries && registries.MobEffects.TryGetNetworkId(s_blindness, out int id) && Self.ActiveEffects.ContainsKey(id);

    /// <summary>Holds keys for the current vehicle only.</summary>
    public void Hold(MovementInput input)
    {
        _steered = Self.Vehicle ?? throw NoVehicle();
        _held = input;
    }

    /// <summary>Presses sneak for a dismount. The task completes at the end of the first tick on foot, so that the server sees the key there before its release. Each call needs one <see cref="ReleaseDismount"/>.</summary>
    public Task PressDismount()
    {
        if (!IsRiding)
            throw NoVehicle();
        if (_dismounts++ == 0)
        {
            _sneakedBeforeDismount = Self.Sneaking;
            Self.Sneaking = true;
        }

        _onFoot ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        return _onFoot.Task;
    }

    /// <summary>Ends one dismount. The last one puts the sneak key back.</summary>
    public void ReleaseDismount()
    {
        if (_dismounts == 0 || --_dismounts > 0)
            return;

        Self.Sneaking = _sneakedBeforeDismount;
        _onFoot = null;
    }

    public void Reset()
    {
        _driver.Reset();
        _motion.Reset();
        _serverTime = null;
        _seated = null;
        _steered = null;
        _sneakedLastTick = false;
        _onFoot?.TrySetCanceled();
        _onFoot = null;
        if (_dismounts > 0)
            Self.Sneaking = _sneakedBeforeDismount;
        _dismounts = 0;
    }

    /// <summary>Moves the vehicle that the player steers.</summary>
    /// <returns>The vehicle when it moved.</returns>
    public Entity? Drive(PhysicsEngineHolder physics)
    {
        if (_profile.HorseTurnsNewRider && Self.Vehicle is { } vehicle && !ReferenceEquals(vehicle, _seated) && RidingProfile.IsHorseLike(vehicle))
            (Self.Yaw, Self.Pitch) = (vehicle.Yaw, vehicle.Pitch);

        ReadClock();
        return _driver.Tick(physics, Input, _gameTime);
    }

    /// <summary>Puts the player into its seat after the entities of this tick have moved, as <c>Entity.rideTick</c> does: no velocity, and the position of the vehicle plus the seat.</summary>
    public void TakeSeat(PhysicsEngineHolder physics)
    {
        ReadClock();
        Sit(physics);
        if (services.State.WorldTicks.RunsNormally)
            _gameTime++;
    }

    /// <summary>Follows the game time of the server, which sends it about once per second. In between each tick counts one.</summary>
    private void ReadClock()
    {
        if (services.State.WorldOrNull is not { } world || world.WorldAge == _serverTime)
            return;

        _serverTime = _gameTime = world.WorldAge;
    }

    private void Sit(PhysicsEngineHolder physics)
    {
        if (Self.Vehicle is not { } vehicle)
        {
            _seated = null;
            _steered = null;
            return;
        }

        if (!ReferenceEquals(vehicle, _seated))
        {
            _seated = vehicle;
            _sneakedLastTick = false;
            _motion.Reset();
            if (_profile.BoatTurnsNewRider && RidingProfile.IsBoat(vehicle))
                Self.Yaw = vehicle.Yaw;
        }

        (int index, int riders) = services.State.EntityMotion.LocalSeat;
        _motion.Tick(vehicle, _driver.Rears ?? RidingProfile.IsRearing(vehicle, _profile.Protocol));
        Self.Position = vehicle.Position.Add(_profile.SeatOffset(vehicle, index, riders, Self.Attributes.Value(s_scale, 1.0), _motion.Shift(vehicle, index, _gameTime)));
        Self.Velocity = Vec3d.Zero;
        Self.OnGround = false;
        float yaw = Self.Yaw;
        Self.Yaw = _profile.LimitYaw(vehicle, yaw + _driver.Turn);
        ReportedYaw = _profile.SeatsAfterReport ? yaw : Self.Yaw;

        // The engine does not step while the player rides. It keeps the seat as its position, so that the first free step starts there.
        physics.ResyncPosition();
    }

    /// <summary>Ends a tick after its packets left. Once that tick was on foot, the dismount is over.</summary>
    public void EndTick()
    {
        if (_onFoot is not { } waiting || IsRiding)
            return;

        _onFoot = null;
        waiting.TrySetResult();
    }

    /// <summary>The steer packet that 1.8 to 1.21.1 send on every tick of a ride.</summary>
    public ServerboundSteerVehiclePacket Steer(MovementInput input)
    {
        bool slowed = _profile.Sneaking switch
        {
            SneakSlowdown.AtOnce => input.Sneak,
            SneakSlowdown.NextTick => _sneakedLastTick,
            _ => false,
        };
        _sneakedLastTick = input.Sneak;
        float scale = slowed ? DefaultSneakingSpeed * InputScale : InputScale;
        return new ServerboundSteerVehiclePacket(
            Axis(input.Left, input.Right) * scale,
            Axis(input.Forward, input.Back) * scale,
            (byte)((input.Jump ? JumpFlag : 0) | (input.Sneak ? SneakFlag : 0)));
    }

    private static int Axis(bool positive, bool negative) => (positive ? 1 : 0) - (negative ? 1 : 0);

    private static InvalidOperationException NoVehicle() => new("The player rides no vehicle.");
}
