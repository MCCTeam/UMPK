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
/// <param name="ColdStriderSpeed">The share of its speed that a cold strider keeps under a rider.</param>
/// <param name="FloatSpeeds">Whether the speed of a pig or strider and its boost are products of floats (through 1.19.3).</param>
/// <param name="StandsUpInWater">Whether the client itself lets a sitting camel stand up in water (from 1.20).</param>
/// <param name="LavaSlowsFlightFirst">Whether the drag of lava wins for a flying animal that touches water too (from 26.4).</param>
/// <param name="SkipsTinyMoves">See <see cref="VehicleBody.SkipsTinyMoves"/>.</param>
/// <param name="StopsTinySteps">See <see cref="VehicleBody.StopsTinySteps"/>.</param>
/// <param name="LavaCurrentsPush">See <see cref="VehicleBody.LavaCurrentsPush"/>.</param>
/// <param name="FeelsLavaByTouch">See <see cref="VehicleBody.FeelsLavaByTouch"/>.</param>
/// <param name="SineIndex">How an angle selects a sine.</param>
internal readonly record struct MountRules(
    bool DampsEveryTick,
    bool JumpWaitsForGround,
    bool RearsAtOnce,
    bool DiagonalKeysShareLength,
    bool AirSpeedLags,
    bool TouchesBlocksTwice,
    bool FloatsWithRider,
    double ColdStriderSpeed,
    bool FloatSpeeds,
    bool StandsUpInWater,
    bool LavaSlowsFlightFirst,
    bool SkipsTinyMoves,
    bool StopsTinySteps,
    bool LavaCurrentsPush,
    bool FeelsLavaByTouch,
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
        ColdStriderSpeed: protocol < 762 ? 0.23F : (1.0 - 0.34F) * 0.35F,
        FloatSpeeds: protocol < 762,
        StandsUpInWater: protocol >= 763,
        LavaSlowsFlightFirst: protocol >= 778,
        SkipsTinyMoves: protocol < 768,
        StopsTinySteps: protocol < 757,
        LavaCurrentsPush: protocol >= 735,
        FeelsLavaByTouch: protocol < 751,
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

    /// <summary>A strider, which always walks ahead and stands on lava.</summary>
    Strider,

    /// <summary>A camel or camel husk, which dashes instead of a jump and does not walk while it sits.</summary>
    Camel,

    /// <summary>A nautilus or zombie nautilus, which swims and dashes where its rider looks.</summary>
    Nautilus,

    /// <summary>A happy ghast, which flies where its rider looks and rises with the jump key.</summary>
    HappyGhast,
}

/// <summary>The attributes of a ridden animal.</summary>
/// <param name="Speed">The movement speed, which is the flying speed of a happy ghast. A strider has it without the slowdown of the cold, which the client adds itself.</param>
/// <param name="JumpStrength">The jump strength.</param>
/// <param name="Gravity">The vertical speed the animal loses per tick.</param>
/// <param name="StepHeight">The highest edge the animal walks up. A player on its back raises it to at least one block.</param>
/// <param name="Scale">The size of the animal.</param>
internal readonly record struct MountAttributes(double Speed, double JumpStrength, double Gravity = PhysicsConstants.DefaultGravity, double StepHeight = 1.0, double Scale = 1.0);

/// <summary>The movement of a saddled animal that the local player steers. The travel step is the one of <see cref="PlayerPhysics"/>; the rider's input, the charged jump, the dash, the pose and the boost are here.</summary>
internal sealed class MountPhysics : ISteeredBody
{
    private const float HorseSideways = 0.5F;
    private const float HorseBackward = 0.25F;
    private const float InputScale = 0.98F;
    private const float DiagonalInput = 0.70710677F;
    private const int RearingTicks = 20;
    private const int CamelDashTicks = 55;
    private const int NautilusDashTicks = 40;
    private const int SittingDownTicks = 40;
    private const int StandingUpTicks = 52;
    private const float SittingDrop = 1.43F;
    private const double WaterFlightDrag = 0.8F;
    private const double LavaFlightDrag = 0.5;
    private const double AirFlightDrag = 0.91F;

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
    private float _pitch;
    private bool _sprinting;
    private long _now;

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

    /// <summary>Whether the horse stood on its hind legs when it ended its tick, which was before the rider released the jump key.</summary>
    public bool Reared { get; private set; }

    /// <summary>The ticks until the next dash.</summary>
    public int DashCooldown { get; private set; }

    /// <summary>The game time at which a camel last sat down, as a negative number, or stood up.</summary>
    public long PoseChangedAt { get; private set; }

    /// <summary>Whether a strider is out of the lava and slow.</summary>
    public bool Cold { get; private set; }

    /// <summary>Whether a camel sits or is on its way up or down, which holds it and its heading in place.</summary>
    public bool RefusesToMove => PoseChangedAt < 0 || IsChangingPose;

    private bool IsChangingPose => _kind == MountKind.Camel && _now - Math.Abs(PoseChangedAt) < (PoseChangedAt < 0 ? SittingDownTicks : StandingUpTicks);

    private bool CanChargeJump => _kind switch
    {
        MountKind.Pig or MountKind.Strider or MountKind.HappyGhast => false,
        MountKind.Camel => DashCooldown == 0 && !RefusesToMove,
        _ => DashCooldown == 0,
    };

    /// <summary>Starts a ride at rest.</summary>
    public void Reset(Vec3d position, float yaw)
    {
        _body.Reset(position, yaw, 0F);
        Yaw = yaw;
        Standing = Reared = false;
        _keys = default;
        _speed = 0F;
        _pendingJump = 0F;
        _jumping = _slidesWhileStanding = _boosted = _heldJump = false;
        _rearingTicks = _boostTicks = _boostLength = _chargeTicks = 0;
        _charge = 0F;
        DashCooldown = 0;
        Cold = false;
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
        BuildBody();
    }

    private void BuildBody() =>
        _body.BecomeVehicle(new VehicleBody
        {
            Width = _width * (float)_attributes.Scale,
            Height = (PoseChangedAt < 0 ? _height - SittingDrop : _height) * (float)_attributes.Scale,
            StepHeight = Math.Max((float)_attributes.StepHeight, 1F),
            Gravity = _attributes.Gravity,
            Living = true,
            WaterDrag = _kind == MountKind.SkeletonHorse ? 0.96F : PhysicsConstants.WaterSlowDown,
            FloatsInWater = _kind is MountKind.Horse or MountKind.Camel && _rules.FloatsWithRider,
            StandsOnLava = _kind == MountKind.Strider,
            IgnoresCurrents = _kind == MountKind.Nautilus,
            SkipsTinyMoves = _rules.SkipsTinyMoves,
            StopsTinySteps = _rules.StopsTinySteps,
            SensesFluidsAfterMove = _kind != MountKind.HappyGhast,
            LavaCurrentsPush = _rules.LavaCurrentsPush,
            FeelsLavaByTouch = _rules.FeelsLavaByTouch,
            SineIndex = _rules.SineIndex,
        });

    /// <summary>Takes over whether the rider sprints, which makes a camel faster.</summary>
    public void SetSprinting(bool sprinting) => _sprinting = sprinting;

    /// <summary>Takes over the pose of a camel: the game time at which it last sat down, as a negative number, or stood up, and the game time of the next tick.</summary>
    public void SetPose(long changedAt, long now)
    {
        _now = now;
        ChangePose(changedAt);
    }

    private void ChangePose(long changedAt)
    {
        if (changedAt == PoseChangedAt)
            return;

        bool resized = changedAt < 0 != PoseChangedAt < 0;
        PoseChangedAt = changedAt;
        if (resized)
            BuildBody();
    }

    /// <summary>Takes over a change of the dash flag that the server sent. It starts the wait for the next dash unless one runs already.</summary>
    public void ObserveDash()
    {
        if (DashCooldown == 0)
            DashCooldown = DashTicks;
    }

    private int DashTicks => _kind == MountKind.Nautilus ? NautilusDashTicks : CamelDashTicks;

    /// <summary>Takes over the server's word on whether the horse stands on its hind legs.</summary>
    public void SetStanding(bool standing) => Standing = standing;

    /// <summary>Starts the boost that a pig or strider got from the stick.</summary>
    public void Boost(int ticks)
    {
        _boosted = ticks > 0;
        _boostTicks = 0;
        _boostLength = ticks;
    }

    /// <summary>Gives the animal the jump or dash that its rider charged, from 0 to 100.</summary>
    public void Jump(int charge)
    {
        if (DashCooldown > 0 || _kind == MountKind.Camel && !_body.OnGround)
            return;

        _slidesWhileStanding = true;
        if (_rules.RearsAtOnce && _kind is MountKind.Horse or MountKind.SkeletonHorse)
        {
            Standing = true;
            _rearingTicks = RearingTicks;
        }

        _pendingJump = charge >= 90 ? 1F : 0.4F + 0.4F * charge / 90F;
    }

    /// <summary>Runs one tick. The rider ticks after the animal, so the keys act in the next tick.</summary>
    /// <returns>The charge of the jump that the rider released in this tick, or null.</returns>
    public int? Step(in MovementInput keys, float yaw, float pitch = 0F)
    {
        Cold = _kind == MountKind.Strider && !_body.IsWarmedByLava();
        _body.BeginVehicleTick();
        _body.SettleMountVelocity(_rules.DampsEveryTick);
        Vec3d input = RiderInput(pitch);
        TurnTo(yaw, pitch);
        ReleaseJump(input, yaw, pitch);
        if (_kind == MountKind.Camel && _keys.Forward && !_keys.Back && PoseChangedAt < 0 && !IsChangingPose)
            ChangePose(_now);

        Travel(input);
        if (_rules.TouchesBlocksTwice)
            _body.TouchBlocksAgain();
        _body.TouchBlocksAfterMove();
        _body.EndVehicleTick();
        if (!_rules.JumpWaitsForGround && _body.OnGround)
        {
            _pendingJump = 0F;
            _jumping = false;
        }

        if (_kind == MountKind.Strider)
            _body.RiseInLava();

        StandDown();
        if (DashCooldown > 0)
            DashCooldown--;

        if (_rules.StandsUpInWater && PoseChangedAt < 0 && _body.InWater)
            ChangePose(Math.Max(0L, _now - StandingUpTicks - 1L));

        Reared = Standing;
        _now++;
        _keys = keys;
        return Charge(keys.Jump);
    }

    private void Travel(Vec3d input)
    {
        float lastSpeed = _speed;
        _speed = RiddenSpeed();
        switch (_kind)
        {
            case MountKind.HappyGhast:
                _body.GlideWithRider(input, Yaw, (float)_attributes.Speed * 5F / 3F, FlightDrag());
                return;
            case MountKind.Nautilus when _body.InWater:
                _body.GlideWithRider(input, Yaw, _speed, 0.9);
                return;
            case MountKind.Camel when RefusesToMove && _body.OnGround:
                _body.SetVelocity(new Vec3d(0.0, _body.Velocity.Y, 0.0));
                input = Vec3d.Zero;
                break;
        }

        float airSpeed = !_rules.AirSpeedLags ? _speed : _kind == MountKind.Strider ? (float)_attributes.Speed * (Cold ? 0.66F : 1F) : lastSpeed;
        _body.TravelWithRider(input, Yaw, _speed, airSpeed * 0.1F);
    }

    private float RiddenSpeed() => _kind switch
    {
        MountKind.Pig => BoostedSpeed(0.225F, 0.225),
        MountKind.Strider when Cold => BoostedSpeed((float)_rules.ColdStriderSpeed, _rules.ColdStriderSpeed),
        MountKind.Strider => BoostedSpeed(0.55F, 0.55F),
        MountKind.Camel => (float)_attributes.Speed + (_sprinting && DashCooldown == 0 ? 0.1F : 0F),
        MountKind.Nautilus => (_body.InWater ? 0.0325F : 0.02F) * (float)_attributes.Speed,
        _ => (float)_attributes.Speed,
    };

    private double FlightDrag()
    {
        bool lava = _body.InLava && (_rules.LavaSlowsFlightFirst || !_body.InWater);
        return lava ? LavaFlightDrag : _body.InWater ? WaterFlightDrag : AirFlightDrag;
    }

    /// <summary>Turns the animal with its rider. A horse follows at once, a swimming or flying animal turns a part of the way in each tick, and a camel that sits keeps its heading.</summary>
    private void TurnTo(float yaw, float pitch)
    {
        if (RefusesToMove)
            return;

        float turn = _kind switch { MountKind.Nautilus => 0.5F, MountKind.HappyGhast => 0.08F, _ => 1F };
        Yaw = turn == 1F ? yaw % 360F : (Yaw + Wrap(yaw - Yaw) * turn) % 360F;
        _pitch = pitch * 0.5F % 360F;
    }

    private static float Wrap(float degrees)
    {
        float wrapped = degrees % 360F;
        return wrapped >= 180F ? wrapped - 360F : wrapped < -180F ? wrapped + 360F : wrapped;
    }

    private Vec3d RiderInput(float pitch)
    {
        if (_kind is MountKind.Pig or MountKind.Strider)
            return new Vec3d(0.0, 0.0, 1.0);

        if (RefusesToMove || _kind is MountKind.Horse or MountKind.SkeletonHorse && _body.OnGround && _pendingJump == 0F && Standing && !_slidesWhileStanding)
            return Vec3d.Zero;

        float sideways = (_keys.Left ? 1F : 0F) - (_keys.Right ? 1F : 0F);
        float forward = (_keys.Forward ? 1F : 0F) - (_keys.Back ? 1F : 0F);
        float scale = _rules.DiagonalKeysShareLength && sideways != 0F && forward != 0F ? DiagonalInput : InputScale;
        if (_kind is MountKind.Nautilus or MountKind.HappyGhast)
            return LookInput(sideways * scale, forward, pitch);

        sideways *= scale * HorseSideways;
        forward *= scale;
        if (forward <= 0F)
            forward *= HorseBackward;

        return new Vec3d(sideways, 0.0, forward);
    }

    /// <summary>The input of an animal that follows the look up and down. Back is half as strong as forward, and the strength of the key does not count.</summary>
    private Vec3d LookInput(float sideways, float forward, float pitch)
    {
        float ahead = 0F, up = 0F;
        if (forward != 0F)
        {
            (float sin, float cos) = VanillaSineTable.SinCos(pitch * (float)(Math.PI / 180.0), _rules.SineIndex);
            float share = forward < 0F ? -0.5F : 1F;
            ahead = cos * share;
            up = -sin * share;
        }

        if (_kind == MountKind.Nautilus)
            return new Vec3d(sideways, up, ahead);

        return new Vec3d(sideways, _keys.Jump ? up + 0.5F : up, ahead).Scale(3.9F * _attributes.Speed);
    }

    private void ReleaseJump(Vec3d input, float yaw, float pitch)
    {
        switch (_kind)
        {
            case MountKind.Horse or MountKind.SkeletonHorse:
                JumpIfCharged(input.Z > 0.0);
                break;
            case MountKind.Camel when _body.OnGround:
                if (_pendingJump > 0F)
                    DashAhead();

                _pendingJump = 0F;
                break;
            case MountKind.Nautilus:
                if (_pendingJump > 0F)
                    Dash(_body.Look(yaw, pitch).Scale((_body.InWater ? 1.2F : 0.5F) * _pendingJump * _attributes.Speed * _body.GroundSpeedFactor));

                _pendingJump = 0F;
                break;
        }
    }

    private void DashAhead()
    {
        Vec3d look = _body.Look(Yaw, _pitch);
        Vec3d push = new Vec3d(look.X, 0.0, look.Z).Normalize().Scale(22.2222F * _pendingJump * _attributes.Speed * _body.GroundSpeedFactor);
        Dash(push.Add(0.0, 1.4285F * _pendingJump * _body.JumpLift(_attributes.JumpStrength, 1F), 0.0));
    }

    private void Dash(Vec3d push)
    {
        _body.SetVelocity(_body.Velocity.Add(push));
        DashCooldown = DashTicks;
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

    /// <summary>The speed of an animal that a stick steers: a share of its attribute, and up to 2.15 times as much during a boost.</summary>
    private float BoostedSpeed(float share, double exactShare)
    {
        if (_boosted && _boostTicks++ > _boostLength)
            _boosted = false;

        float wave = _boosted ? VanillaSineTable.SinCos((float)_boostTicks / _boostLength * (float)Math.PI, _rules.SineIndex).Sin : 0F;
        if (!_rules.FloatSpeeds)
            return (float)(_attributes.Speed * exactShare * (1F + 1.15F * wave));

        float speed = (float)_attributes.Speed * share;
        return speed + speed * 1.15F * wave;
    }

    /// <summary>Counts how long the jump key is down. The charge grows for ten ticks and then falls off towards 80.</summary>
    private int? Charge(bool jump)
    {
        bool held = _heldJump;
        _heldJump = jump;
        if (!CanChargeJump)
        {
            _charge = 0F;
            return null;
        }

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
