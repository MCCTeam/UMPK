using Umpk.Geometry;

namespace Umpk.Physics;

/// <summary>The rules of ridden animals that changed between releases.</summary>
/// <param name="DampsEveryTick">Whether the client slows the animal by a fiftieth before each tick (through 1.21.4).</param>
/// <param name="JumpWaitsForGround">Whether a jump that the rider charged in the air happens after the landing (from 1.19.4). Before, the landing cancels it.</param>
/// <param name="RearsAtOnce">Whether the client itself lets a horse stand up for a jump (through 1.19.3 and from 1.21.5). Otherwise it waits for the server to say so.</param>
/// <param name="DiagonalKeysShareLength">Whether two keys give the rider's input the length one before the animal halves its sideways part (from 1.21.5).</param>
/// <param name="AirSpeedLags">Whether the speed in the air follows the walking speed of the tick before (through 1.19.3).</param>
/// <param name="TouchesBlocksTwice">Whether the blocks around the animal act on it again after its move (1.17 through 1.19.3).</param>
/// <param name="FloatsWithRider">Whether horses, donkeys, mules and zombie horses swim under a rider (from 1.21.11).</param>
/// <param name="SkipsTinyMoves">See <see cref="VehicleBody.SkipsTinyMoves"/>.</param>
/// <param name="StopsTinySteps">See <see cref="VehicleBody.StopsTinySteps"/>.</param>
/// <param name="LavaCurrentsPush">See <see cref="VehicleBody.LavaCurrentsPush"/>.</param>
/// <param name="SineIndex">How an angle selects a sine.</param>
internal readonly record struct MountRules(
    bool DampsEveryTick,
    bool JumpWaitsForGround,
    bool RearsAtOnce,
    bool DiagonalKeysShareLength,
    bool AirSpeedLags,
    bool TouchesBlocksTwice,
    bool FloatsWithRider,
    bool SkipsTinyMoves,
    bool StopsTinySteps,
    bool LavaCurrentsPush,
    SineIndex SineIndex)
{
    public static MountRules ForProtocol(int protocol) => new(
        DampsEveryTick: protocol < 770,
        JumpWaitsForGround: protocol >= 762,
        RearsAtOnce: protocol is < 762 or >= 770,
        DiagonalKeysShareLength: protocol >= 770,
        AirSpeedLags: protocol < 762,
        TouchesBlocksTwice: protocol is >= 755 and < 762,
        FloatsWithRider: protocol >= 774,
        SkipsTinyMoves: protocol < 768,
        StopsTinySteps: protocol < 757,
        LavaCurrentsPush: protocol >= 735,
        VanillaSineTable.IndexFor(protocol));
}

/// <summary>The animals that <see cref="MountPhysics"/> moves.</summary>
internal enum MountKind
{
    /// <summary>A horse, donkey, mule or zombie horse.</summary>
    Horse,

    /// <summary>A skeleton horse, which sinks and keeps its speed in water.</summary>
    SkeletonHorse,

    /// <summary>A pig, which always walks ahead.</summary>
    Pig,
}

/// <summary>The attributes of a ridden animal.</summary>
/// <param name="Speed">The movement speed.</param>
/// <param name="JumpStrength">The jump strength.</param>
/// <param name="Gravity">The vertical speed the animal loses per tick.</param>
/// <param name="StepHeight">The highest edge the animal walks up. A player on its back raises it to at least one block.</param>
/// <param name="Scale">The size of the animal.</param>
internal readonly record struct MountAttributes(double Speed, double JumpStrength, double Gravity = PhysicsConstants.DefaultGravity, double StepHeight = 1.0, double Scale = 1.0);

/// <summary>The movement of a saddled animal that the local player steers. The travel step is the one of <see cref="PlayerPhysics"/>; the rider's input, the charged jump and the boost are here.</summary>
internal sealed class MountPhysics : ISteeredBody
{
    private const float HorseSideways = 0.5F;
    private const float HorseBackward = 0.25F;
    private const float InputScale = 0.98F;
    private const float DiagonalInput = 0.70710677F;
    private const int RearingTicks = 20;

    private readonly PlayerPhysics _body;
    private readonly MountRules _rules;
    private readonly MountKind _kind;
    private readonly float _width;
    private readonly float _height;

    private MountAttributes _attributes;
    private MovementInput _keys;
    private float _speed;
    private float _pendingJump;
    private bool _jumping;
    private bool _slidesWhileStanding;
    private int _rearingTicks;
    private int _boostTicks;
    private int _boostLength;
    private bool _boosted;
    private bool _heldJump;
    private int _chargeTicks;
    private float _charge;

    /// <summary>Creates an animal over a world view.</summary>
    public MountPhysics(IPhysicsWorldView world, PhysicsProfile profile, MountRules rules, MountKind kind, float width, float height)
    {
        _rules = rules;
        _kind = kind;
        _width = width;
        _height = height;
        _body = new PlayerPhysics(world, profile);
        SetAttributes(new MountAttributes(0.0, 0.0));
    }

    /// <summary>The position of the animal.</summary>
    public Vec3d Position => _body.State.Position;

    /// <summary>The velocity of the animal.</summary>
    public Vec3d Velocity => _body.Velocity;

    /// <summary>The heading in degrees, which is the rider's.</summary>
    public float Yaw { get; private set; }

    /// <summary>Whether the animal stands on a surface.</summary>
    public bool OnGround => _body.OnGround;

    /// <summary>Whether a horse stands on its hind legs, which holds it in place.</summary>
    public bool Standing { get; private set; }

    /// <summary>Starts a ride at rest.</summary>
    public void Reset(Vec3d position, float yaw)
    {
        _body.Reset(position, yaw, 0F);
        Yaw = yaw;
        Standing = false;
        _keys = default;
        _speed = 0F;
        _pendingJump = 0F;
        _jumping = _slidesWhileStanding = _boosted = _heldJump = false;
        _rearingTicks = _boostTicks = _boostLength = _chargeTicks = 0;
        _charge = 0F;
    }

    /// <summary>Takes over whether the animal stood on a surface before the ride, which decides how well it obeys in the first tick.</summary>
    public void SetOnGround(bool onGround) => _body.SetVehicleOnGround(onGround);

    /// <summary>Puts the animal where the server says it is. Its speed stays.</summary>
    public void Correct(Vec3d position, float yaw)
    {
        _body.PlaceVehicle(position);
        Yaw = yaw;
    }

    /// <summary>Replaces the velocity.</summary>
    public void SetVelocity(Vec3d velocity) => _body.SetVelocity(velocity);

    /// <summary>Takes over the effects on the animal and the dimension it is in.</summary>
    public void SetConditions(in PhysicsConditions conditions) => _body.SetConditions(conditions);

    /// <summary>Takes over the attributes that the server sent.</summary>
    public void SetAttributes(MountAttributes attributes)
    {
        if (attributes == _attributes)
            return;

        _attributes = attributes;
        _body.BecomeVehicle(new VehicleBody
        {
            Width = _width * (float)attributes.Scale,
            Height = _height * (float)attributes.Scale,
            StepHeight = Math.Max((float)attributes.StepHeight, 1F),
            Gravity = attributes.Gravity,
            Living = true,
            WaterDrag = _kind == MountKind.SkeletonHorse ? 0.96F : PhysicsConstants.WaterSlowDown,
            FloatsInWater = _kind == MountKind.Horse && _rules.FloatsWithRider,
            SkipsTinyMoves = _rules.SkipsTinyMoves,
            StopsTinySteps = _rules.StopsTinySteps,
            LavaCurrentsPush = _rules.LavaCurrentsPush,
            SineIndex = _rules.SineIndex,
        });
    }

    /// <summary>Takes over the server's word on whether the horse stands on its hind legs.</summary>
    public void SetStanding(bool standing) => Standing = standing;

    /// <summary>Starts the boost that a pig got from the stick.</summary>
    public void Boost(int ticks)
    {
        _boosted = ticks > 0;
        _boostTicks = 0;
        _boostLength = ticks;
    }

    /// <summary>Gives a horse the jump that its rider charged, from 0 to 100.</summary>
    public void Jump(int charge)
    {
        _slidesWhileStanding = true;
        if (_rules.RearsAtOnce)
        {
            Standing = true;
            _rearingTicks = RearingTicks;
        }

        _pendingJump = charge >= 90 ? 1F : 0.4F + 0.4F * charge / 90F;
    }

    /// <summary>Runs one tick. The rider ticks after the animal, so the keys act in the next tick.</summary>
    /// <returns>The charge of the jump that the rider released in this tick, or null.</returns>
    public int? Step(in MovementInput keys, float yaw)
    {
        Yaw = yaw % 360F;
        _body.BeginVehicleTick();
        _body.SettleMountVelocity(_rules.DampsEveryTick);
        Vec3d input = _kind == MountKind.Pig ? new Vec3d(0.0, 0.0, 1.0) : HorseInput();
        if (_kind != MountKind.Pig)
            JumpIfCharged(input.Z > 0.0);

        float lastSpeed = _speed;
        _speed = _kind == MountKind.Pig ? (float)(_attributes.Speed * 0.225 * BoostFactor()) : (float)_attributes.Speed;
        _body.TravelWithRider(input, Yaw, _speed, (_rules.AirSpeedLags ? lastSpeed : _speed) * 0.1F);
        if (_rules.TouchesBlocksTwice)
            _body.TouchBlocksAgain();
        _body.TouchBlocksAfterMove();
        _body.EndVehicleTick();
        if (!_rules.JumpWaitsForGround && _body.OnGround)
        {
            _pendingJump = 0F;
            _jumping = false;
        }

        StandDown();
        _keys = keys;
        return _kind == MountKind.Pig ? null : Charge(keys.Jump);
    }

    private Vec3d HorseInput()
    {
        if (_body.OnGround && _pendingJump == 0F && Standing && !_slidesWhileStanding)
            return Vec3d.Zero;

        float sideways = (_keys.Left ? 1F : 0F) - (_keys.Right ? 1F : 0F);
        float forward = (_keys.Forward ? 1F : 0F) - (_keys.Back ? 1F : 0F);
        float scale = _rules.DiagonalKeysShareLength && sideways != 0F && forward != 0F ? DiagonalInput : InputScale;
        sideways *= scale * HorseSideways;
        forward *= scale;
        if (forward <= 0F)
            forward *= HorseBackward;

        return new Vec3d(sideways, 0.0, forward);
    }

    private void JumpIfCharged(bool forward)
    {
        if (!_body.OnGround)
            return;

        if (_pendingJump > 0F && !_jumping)
        {
            _body.JumpWithRider(_attributes.JumpStrength, _pendingJump, Yaw, forward);
            _jumping = !_rules.JumpWaitsForGround;
        }

        _pendingJump = 0F;
    }

    private void StandDown()
    {
        if (_rearingTicks > 0 && --_rearingTicks == 0)
            Standing = false;

        if (!Standing)
            _slidesWhileStanding = false;

    }

    private float BoostFactor()
    {
        if (_boosted && _boostTicks++ > _boostLength)
            _boosted = false;

        return _boosted ? 1F + 1.15F * VanillaSineTable.SinCos((float)_boostTicks / _boostLength * (float)Math.PI, _rules.SineIndex).Sin : 1F;
    }

    /// <summary>Counts how long the jump key is down. The charge grows for ten ticks and then falls off towards 80.</summary>
    private int? Charge(bool jump)
    {
        bool held = _heldJump;
        _heldJump = jump;
        if (_chargeTicks < 0 && ++_chargeTicks == 0)
            _charge = 0F;

        if (held && !jump)
        {
            _chargeTicks = -10;
            int charge = (int)MathF.Floor(_charge * 100F);
            Jump(charge);
            return charge;
        }

        if (!held && jump)
        {
            _chargeTicks = 0;
            _charge = 0F;
        }
        else if (held)
        {
            _chargeTicks++;
            _charge = _chargeTicks < 10 ? _chargeTicks * 0.1F : 0.8F + 2F / (_chargeTicks - 9) * 0.1F;
        }

        return null;
    }
}
