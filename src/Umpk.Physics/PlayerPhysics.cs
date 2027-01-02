using Umpk.Game.Blocks;
using Umpk.Game.Entities;
using Umpk.Game.Players;
using Umpk.Geometry;

namespace Umpk.Physics;

/// <summary>
/// The player physics tick engine. One instance owns the live simulation state and steps it at 20 TPS through <see cref="Step"/>. The engine is a self-contained core: it reads the world only through <see cref="IPhysicsWorldView"/> and reads game state only from the <see cref="PhysicsConditions"/> the host pushes via <see cref="SetConditions"/>. It never reaches into client state, never logs, and never touches wall-clock or randomness (determinism).
///
/// <para>The engine uses a snapshot-and-step shape. It covers elytra, attribute-driven speed, sprint-swim, jump boost, block jump and speed factors, and entity colliders.</para>
/// </summary>
public sealed partial class PlayerPhysics : IPistonPushTarget
{
    private readonly IPhysicsWorldView _world;
    private PhysicsProfile _profile;
    private PhysicsConditions _conditions = PhysicsConditions.Default;

    private readonly ColliderBuffer _colliders = new();
    private readonly ColliderBuffer _stepColliders = new();
    private readonly ColliderBuffer _scratch = new();

    // Live working state
    private Vec3d _position;
    private Vec3d _velocity;
    private float _yaw;
    private float _pitch;
    private bool _onGround;
    private bool _horizontalCollision;
    private bool _verticalCollision;
    private bool _verticalCollisionBelow;
    private double _fallDistance;
    private Vec3d _stuckSpeedMultiplier = Vec3d.Zero;

    private EntityPose _pose = EntityPose.Standing;
    private float? _dimensionsScale;
    private PhysicsBodyDimensions? _bodyDimensions;
    private Aabb _bodyBounds;

    // Environment flags refreshed each tick.
    private bool _inWater;
    private bool _isUnderWater;
    private bool _swimming;
    private bool _inLava;
    private bool _onClimbable;

    /// <summary>Whether this tick's feet cell is scaffolding. Refreshed by <see cref="UpdateEnvironment"/>, which is the first thing <see cref="Step"/> does, so it is never read stale.</summary>
    private bool _inScaffolding;

    // Contact state carried between moves and ticks.
    private BlockPos? _supportingBlock;
    private bool _groundWithoutBlock;
    private bool _inPowderSnow;
    private bool _wasInPowderSnow;
    private bool _touchedWater;
    private double _fallMultiplier = 1.0;
    private double _movedY;
    private Vec3d _moveStart;
    private Vec3d _lastMove;

    // Mapped input for the current tick.
    private float _xxa;
    private float _zza;
    private float _yya;
    private bool _jumping;
    private bool _sprinting;
    private bool _sneaking;

    private int _noJumpDelay;

    /// <summary>Creates an engine over a world view with a per-version profile.</summary>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    public PlayerPhysics(IPhysicsWorldView world, PhysicsProfile profile)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(profile);
        _world = world;
        _profile = profile;
    }

    /// <summary>The current physics snapshot.</summary>
    public PhysicsState State => Snapshot();

    /// <summary>The profile in effect. Hosts swap this at version/phase boundaries.</summary>
    public PhysicsProfile Profile
    {
        get => _profile;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _profile = value;
            _bodyDimensions = null;
            _bodyBounds = default;
        }
    }

    /// <summary>The conditions last pushed by the host.</summary>
    public PhysicsConditions Conditions => _conditions;

    /// <summary>Starts fresh player physics at a spawn position. Clears velocity, pose, fall distance, and all collision and environment flags.</summary>
    public void Reset(Vec3d position, float yaw, float pitch)
    {
        _position = position;
        _velocity = Vec3d.Zero;
        _yaw = yaw;
        _pitch = pitch;
        _onGround = false;
        _horizontalCollision = false;
        _verticalCollision = false;
        _verticalCollisionBelow = false;
        _fallDistance = 0;
        _stuckSpeedMultiplier = Vec3d.Zero;
        _pose = EntityPose.Standing;
        _bodyDimensions = null;
        _bodyBounds = default;
        _dimensionsScale = _conditions.Scale is not null ? 1F : null;
        if (_conditions.Scale is not null)
            _conditions = _conditions with { RefreshScaleDimensions = true };
        _inWater = false;
        _isUnderWater = false;
        _swimming = false;
        _inLava = false;
        _waterHeight = 0;
        _lavaHeight = 0;
        _eyeInWater = false;
        _onClimbable = false;
        _inScaffolding = false;
        _xxa = 0;
        _zza = 0;
        _yya = 0;
        _jumping = false;
        _sprinting = false;
        _sneaking = false;
        _noJumpDelay = 0;
        _wasGliding = false;
        _outsideBorder = false;
        _grazedWall = false;
        _bouncedThisTick = false;
        _lastLandingFallDistance = 0;
        ResetContacts();
    }

    private void ResetContacts()
    {
        _supportingBlock = null;
        _groundWithoutBlock = false;
        _inPowderSnow = false;
        _wasInPowderSnow = false;
        _touchedWater = false;
        _movedY = 0;
        _lastMove = Vec3d.Zero;
        if (_onGround)
            UpdateSupportingBlock(Vec3d.Zero);

    }

    /// <summary>Applies a server-resolved position, rotation, and velocity while preserving the existing player's pose, fall, contact, environment, and input state.</summary>
    public void ApplyPositionCorrection(Vec3d position, float yaw, float pitch, Vec3d velocity)
    {
        _position = position;
        _yaw = yaw;
        _pitch = pitch;
        _velocity = velocity;
        if (_bodyDimensions is { } body)
            _bodyBounds = Aabb.OfSize(position.X, position.Y, position.Z, body.Width, body.Height);

        _movedY = 0;
        _lastMove = Vec3d.Zero;
        UpdateSupportingBlock(Vec3d.Zero);
    }

    /// <summary>Installs the host's exact cached body and float dimensions without changing observed position, velocity, pose or contact state. Null dimensions restore the existing pose-derived body.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The supplied dimensions or bounds contain a non-finite value, or body dimensions are not positive.</exception>
    public void ApplyBodyGeometry(Aabb bounds, PhysicsBodyDimensions? dimensions)
    {
        if (dimensions is { } body && (!float.IsFinite(body.Width) || body.Width <= 0F || !float.IsFinite(body.Height) || body.Height <= 0F || !float.IsFinite(body.EyeHeight)
            || !double.IsFinite(bounds.MinX) || !double.IsFinite(bounds.MinY) || !double.IsFinite(bounds.MinZ) || !double.IsFinite(bounds.MaxX) || !double.IsFinite(bounds.MaxY) || !double.IsFinite(bounds.MaxZ)))
            throw new ArgumentOutOfRangeException(nameof(dimensions));
        _bodyDimensions = dimensions;
        _bodyBounds = dimensions is null ? default : bounds;
    }

    /// <summary>Pushes host-computed game conditions (abilities, effects, resolved attributes, equipment). Call whenever they change; the engine never pulls them.</summary>
    public void SetConditions(in PhysicsConditions conditions)
    {
        if (conditions.Scale is { } scale && (!float.IsFinite(scale) || scale <= 0F))
            throw new ArgumentOutOfRangeException(nameof(conditions));
        bool pending = conditions.Scale is not null && (_conditions.RefreshScaleDimensions || conditions.RefreshScaleDimensions);
        _conditions = conditions with { RefreshScaleDimensions = pending };
        _dimensionsScale = conditions.Scale is not null ? _dimensionsScale ?? 1F : null;
    }

    /// <summary>Installs a full snapshot into the working state (used by <see cref="PhysicsSimulator"/> for forward prediction). Restores every field a <see cref="PhysicsState"/> carries; fields the snapshot does not carry (stuck multiplier, jump delay) reset to their neutral values.</summary>
    internal void LoadState(in PhysicsState state)
    {
        _position = state.Position;
        _velocity = state.Velocity;
        _yaw = state.Yaw;
        _pitch = state.Pitch;
        _onGround = state.OnGround;
        _horizontalCollision = state.HorizontalCollision;
        _verticalCollision = state.VerticalCollision;
        _verticalCollisionBelow = state.VerticalCollision && state.Velocity.Y < 0.0;
        _fallDistance = state.FallDistance;
        _pose = state.Pose;
        _bodyDimensions = state.BodyDimensions;
        _bodyBounds = state.BodyDimensions is null ? default : state.BoundingBox;
        _dimensionsScale = state.DimensionsScale ?? (_conditions.Scale is not null ? 1F : null);
        _inWater = state.InWater;
        _isUnderWater = state.IsUnderWater;
        _swimming = state.IsSwimming;
        _sprinting = state.IsSprinting;
        _inLava = state.InLava;
        _waterHeight = state.InWater ? 1.0 : 0.0; // refreshed by the next Step's environment pass
        _lavaHeight = state.InLava ? 1.0 : 0.0;
        _eyeInWater = state.IsUnderWater;
        _onClimbable = state.OnClimbable;
        _inScaffolding = false; // refreshed by the next Step's environment pass, like _waterHeight above
        _stuckSpeedMultiplier = Vec3d.Zero;
        _noJumpDelay = 0;
        _bouncedThisTick = false;
        _lastLandingFallDistance = 0;
        _outsideBorder = false;
        _grazedWall = false;
        _wasGliding = state.IsGliding;
        ResetContacts();
    }

    /// <summary>Overwrites the current facing (host rotation input, independent of movement input).</summary>
    public void SetRotation(float yaw, float pitch)
    {
        _yaw = yaw;
        _pitch = pitch;
    }

    /// <summary>Overwrites the current velocity without changing position or other player state.</summary>
    public void SetVelocity(Vec3d velocity) => _velocity = velocity;

    // Piston push

    /// <summary>Per-tick piston displacement, indexed by axis (0=X, 1=Y, 2=Z).</summary>
    private readonly double[] _pistonDeltas = new double[3];

    /// <summary>Clears the per-game-tick piston accumulator. The engine has no clock, so the host indicates when a tick begins. Call once per tick before ticking any <see cref="MovingPiston"/>.</summary>
    public void BeginPistonTick() => Array.Clear(_pistonDeltas);

    /// <inheritdoc/>
    Aabb IPistonPushTarget.BoundingBox => BoundingBox;

    /// <inheritdoc/>
    void IPistonPushTarget.MoveByPiston(Vec3d motion)
    {
        Vec3d limited = LimitPistonMovement(motion);
        if (limited == Vec3d.Zero)
            return;

        Move(limited, byPiston: true);
    }

    /// <summary>Clamps the total piston displacement an entity may take on one axis in one game tick to <see cref="MovingPiston.TickMovement"/>, and reduces the result to a single axis. Two pistons pushing the same entity in the same tick is the case this exists for.</summary>
    private Vec3d LimitPistonMovement(Vec3d motion)
    {
        if (motion.LengthSqr() <= 1.0E-7)
            return motion;

        if (motion.X != 0.0)
        {
            double x = ApplyPistonMovementRestriction(motion.X, 0);
            return Math.Abs(x) <= 1.0E-7 ? Vec3d.Zero : new Vec3d(x, 0.0, 0.0);
        }

        if (motion.Y != 0.0)
        {
            double y = ApplyPistonMovementRestriction(motion.Y, 1);
            return Math.Abs(y) <= 1.0E-7 ? Vec3d.Zero : new Vec3d(0.0, y, 0.0);
        }

        if (motion.Z != 0.0)
        {
            double z = ApplyPistonMovementRestriction(motion.Z, 2);
            return Math.Abs(z) <= 1.0E-7 ? Vec3d.Zero : new Vec3d(0.0, 0.0, z);
        }

        return Vec3d.Zero;
    }

    /// <summary>Applies the per-axis piston displacement restriction.</summary>
    private double ApplyPistonMovementRestriction(double amount, int axis)
    {
        double clamped = Math.Clamp(
            amount + _pistonDeltas[axis], -MovingPiston.TickMovement, MovingPiston.TickMovement);
        double allowed = clamped - _pistonDeltas[axis];
        _pistonDeltas[axis] = clamped;
        return allowed;
    }

    /// <summary>Runs one 20-TPS physics tick in compatibility order: environment sensing, pose update, tiny velocity zeroing, input mapping, jump handling, travel, and collision.</summary>
    public StepResult Step(in MovementInput input) => Advance(input, decidesSprint: false, maySprint: true);

    /// <summary>Advances one tick for a player who holds these keys. <see cref="MovementInput.Sprint"/> is the sprint key here, and the release's own rule decides whether the body sprints; <see cref="PhysicsState.IsSprinting"/> reports it. <paramref name="maySprint"/> is the part that the engine cannot see: enough food, or the ability to fly.</summary>
    internal StepResult StepKeys(in MovementInput keys, bool maySprint) => Advance(keys, decidesSprint: true, maySprint);

    private StepResult Advance(MovementInput input, bool decidesSprint, bool maySprint)
    {
        EntityPose poseBefore = _pose;
        bool onGroundBefore = _onGround;
        bool glidingBefore = _wasGliding;
        bool glidingNow = _conditions.ElytraFlying && _profile.ElytraAvailable;

        _lastLandingFallDistance = 0;
        UpdateEnvironment();
        if (decidesSprint)
            input = input with { Sprint = input.Sprint && maySprint && DecidesToSprint(input) };

        MapInput(input);
        if (_bodyDimensions is not null)
            // Input still owns the public pose report; the host's exact body remains authoritative and needs no modern prospective-fit query.
            _pose = GetDesiredPose();
        else if (_conditions.Scale is null)
            UpdatePlayerPose();

        ZeroTinyVelocity();

        HandleJumping();

        var travelInput = new Vec3d(_xxa, _yya, _zza);
        if (glidingNow && _profile.Movement.GlideFall == GlideFallRule.CapsBeforeTravel)
            LimitGlideFall();

        if (_conditions.HasSlowFalling || _conditions.HasLevitation || _conditions.CreativeFlying)
            _fallDistance = 0.0;

        Travel(travelInput);

        if (!_profile.Movement.BlockEffectsDuringMove)
            ApplyEffectsFromBlocks();

        if (_profile.Movement.FallDistance == FallDistanceRule.EndOfTick)
            SettleFallDistance();

        _movedY = 0.0;
        _lastMove = Vec3d.Zero;

        if (_bodyDimensions is null && _conditions.Scale is { } scale)
        {
            if (_conditions.RefreshScaleDimensions)
                _dimensionsScale = scale;
            _conditions = _conditions with { RefreshScaleDimensions = false };
            // Player's pose phase follows the inherited living scale phase. Prospective fit already reads the current attribute while travel and eye sensing above use cached dimensions.
            UpdatePlayerPose();
        }

        if (_noJumpDelay > 0)
            _noJumpDelay--;

        bool landed = _onGround && !onGroundBefore;
        // Landing clears the fall distance, so the event reports the value recorded just before.
        double landingFall = landed ? _lastLandingFallDistance : 0;

        var events = new StepEvents
        {
            Landed = landed,
            LandingFallDistance = landingFall,
            Bounced = _bouncedThisTick,
            StartedGliding = glidingNow && !glidingBefore,
            StoppedGliding = !glidingNow && glidingBefore,
            PoseChanged = _pose != poseBefore,
            PreviousPose = poseBefore,
        };
        _bouncedThisTick = false;
        _wasGliding = glidingNow;

        return new StepResult(Snapshot(), events);
    }

    private double _lastLandingFallDistance;
    private bool _bouncedThisTick;
    private bool _wasGliding;

    // Environment

    // Fluid-height sensing scans the block cells the deflated bounding box overlaps, compute each fluid cell's surface height, and track the max (fluidTop - boxMinY) per fluid plus whether the eye cell is inside its fluid. In-water state is equivalent to water height greater than zero; underwater state means the eye is in water.
    private double _waterHeight;
    private double _lavaHeight;
    private bool _eyeInWater;
    private bool _eyesWereInWater;

    // Accumulated fluid current for this tick: one running sum and cell count per fluid. It is summed during the same cell scan that measures the heights, then applied by ApplyFluidPushing.
    private Vec3d _waterFlow;
    private int _waterFlowCells;
    private Vec3d _lavaFlow;
    private int _lavaFlowCells;

    private void UpdateEnvironment()
    {
        MovementRules rules = _profile.Movement;
        bool eyesWereInWater = _eyeInWater;
        _eyesWereInWater = eyesWereInWater;
        SenseFluids();
        _inWater = _waterHeight > 0.0;
        _isUnderWater = _eyeInWater && _inWater;
        _inLava = _lavaHeight > 0.0;
        _touchedWater = false;
        _wasInPowderSnow = _inPowderSnow;
        _inPowderSnow = false;
        ApplyFluidPushing();

        if (rules.FallDistance == FallDistanceRule.EndOfTick)
            _fallMultiplier = _inWater ? 0.0 : _inLava ? 0.5 : 1.0;

        else if (_inWater)
            _fallDistance = 0.0;

        else if (_inLava)
            _fallDistance *= 0.5;

        BlockState feet = _world.GetBlock(BlockPos.Containing(_position.X, _position.Y, _position.Z));
        // A swim starts with the eyes under water and then lasts while the sprinting body touches water. The sprint flag is still the previous tick's here.
        bool startsSwim = (rules.SwimStartsFromPreviousEyes ? eyesWereInWater : _eyeInWater)
            && (!rules.SwimStartNeedsFeetInWater || IsWater(feet));
        _swimming = _profile.SwimPoseAvailable && _sprinting && _inWater && !_conditions.CreativeFlying && (_swimming || startsSwim);
        _onClimbable = !feet.IsDefault && feet.IsClimbable;

        // Compute scaffolding contact here rather than in HandleOnClimbable because this is where the feet cell is already in hand: zero extra world reads, and BlockState.IsScaffolding short-circuits on the climbable flag before it ever compares a name.
        _inScaffolding = _onClimbable && feet.IsScaffolding;
    }

    /// <summary>Adds this tick's fluid current to the velocity, water first and then lava.</summary>
    /// <remarks>This runs from <see cref="UpdateEnvironment"/>, which is the first thing <see cref="Step"/> does, before tiny velocities are zeroed and before travel. The order is load-bearing: the minimum-push floor reads the pre-zeroing velocity, and the resulting 0.0045 impulse is above the 0.003 zeroing threshold, so a stationary player in a current starts moving instead of being zeroed back to rest every tick.</remarks>
    private void ApplyFluidPushing()
    {
        if (_profile.FluidInteraction == FluidInteractionEra.Combined)
        {
            ApplyCombinedCurrents();
            return;
        }

        ApplyCurrent(_waterFlow, _waterFlowCells, PhysicsConstants.WaterPushScale);
        if (_vehicle is { LavaCurrentsPush: false })
            return;

        ApplyCurrent(
            _lavaFlow,
            _lavaFlowCells,
            _conditions.UltraWarmDimension
                ? PhysicsConstants.LavaPushScaleUltraWarm
                : PhysicsConstants.LavaPushScale);
    }

    /// <summary>Sums the impulse of every fluid and applies it once. The minimum push tests the speed that would result, not the speed before the push.</summary>
    private void ApplyCombinedCurrents()
    {
        Vec3d impulse = AveragedImpulse(_waterFlow, _waterFlowCells, PhysicsConstants.WaterPushScale)
            .Add(AveragedImpulse(
                _lavaFlow,
                _lavaFlowCells,
                _conditions.UltraWarmDimension
                    ? PhysicsConstants.LavaPushScaleUltraWarm
                    : PhysicsConstants.LavaPushScale));
        double x = _velocity.X + impulse.X;
        double z = _velocity.Z + impulse.Z;
        double length = impulse.Length();
        if (x * x + z * z < PhysicsConstants.CombinedPushSpeedThresholdSqr
            && length > PhysicsConstants.CombinedPushEpsilon
            && length < PhysicsConstants.FluidPushMinimum)
            impulse = impulse.Normalize().Scale(PhysicsConstants.FluidPushMinimum);

        _velocity = _velocity.Add(impulse);
    }

    private Vec3d AveragedImpulse(Vec3d accumulated, int cells, double scale) =>
        cells == 0 || accumulated.LengthSqr() < PhysicsConstants.CombinedPushEpsilon
            ? Vec3d.Zero
            : MeanCurrent(accumulated, cells).Scale(scale);

    private void ApplyCurrent(Vec3d accumulated, int cells, double scale)
    {
        // A current is faint when the body barely dips into the fluid, because its strength follows the depth.
        double strength = accumulated.LengthSqr();
        if (cells <= 0 || strength <= 0.0 || _profile.Movement.IgnoresFaintCurrents && strength < PhysicsConstants.CombinedPushEpsilon)
            return;

        // The local player is a Player, so the accumulated flow is AVERAGED over the cells; only non-player entities normalize it instead.
        Vec3d impulse = MeanCurrent(accumulated, cells).Scale(scale);
        if (Math.Abs(_velocity.X) < PhysicsConstants.AxisVelocityThreshold
            && Math.Abs(_velocity.Z) < PhysicsConstants.AxisVelocityThreshold
            && impulse.Length() < PhysicsConstants.FluidPushMinimum)
            impulse = impulse.Normalize().Scale(PhysicsConstants.FluidPushMinimum);

        _velocity = _velocity.Add(impulse);
    }

    private void SenseFluids()
    {
        _waterHeight = 0.0;
        _lavaHeight = 0.0;
        _eyeInWater = false;
        _waterFlow = Vec3d.Zero;
        _waterFlowCells = 0;
        _lavaFlow = Vec3d.Zero;
        _lavaFlowCells = 0;

        // A flying player is not pushed by a current.
        bool pushedByFluid = !_conditions.CreativeFlying && _vehicle is not { IgnoresCurrents: true };

        // The fluid interaction box is the bounding box deflated by 0.001.
        Aabb box = BoundingBox.Deflate(
            PhysicsConstants.FluidInteractionBoxDeflate,
            PhysicsConstants.FluidInteractionBoxDeflate,
            PhysicsConstants.FluidInteractionBoxDeflate);

        int x0 = (int)Math.Floor(box.MinX);
        int y0 = (int)Math.Floor(box.MinY);
        int z0 = (int)Math.Floor(box.MinZ);
        int x1 = (int)Math.Ceiling(box.MaxX) - 1;
        int y1 = (int)Math.Ceiling(box.MaxY) - 1;
        int z1 = (int)Math.Ceiling(box.MaxZ) - 1;

        // Vanilla bails when any involved chunk is not loaded (hasFluidAndLoaded), leaving heights 0.
        if (!_world.IsChunkLoaded(new BlockPos(x0, y0, z0)) || !_world.IsChunkLoaded(new BlockPos(x1, y0, z1)))
            return;

        double entityY = _position.Y; // bounding box min Y (heights are measured from the feet)
        int eyeBlockX = (int)Math.Floor(_position.X);
        int eyeBlockZ = (int)Math.Floor(_position.Z);
        MovementRules rules = _profile.Movement;
        double eyeY = _position.Y + EyeHeight;
        double eyeCellY = rules.EyeSampleDropMovesCell ? eyeY - rules.EyeSampleDrop : eyeY;
        eyeY -= rules.EyeSampleDrop;

        for (int x = x0; x <= x1; x++)
        {
            for (int y = y0; y <= y1; y++)
            {
                for (int z = z0; z <= z1; z++)
                {
                    BlockState state = _world.GetBlock(new BlockPos(x, y, z));
                    bool water = IsWater(state);
                    bool lava = !water && IsLava(state);
                    if (!water && !lava)
                        continue;

                    // height behavior: 1.0 with the same fluid above, else getOwnHeight (amount/9).
                    double fluidTop;
                    BlockState above = _world.GetBlock(new BlockPos(x, y + 1, z));
                    if (water ? IsWater(above) : IsLava(above))
                        fluidTop = y + 1.0;

                    else
                        fluidTop = y + FluidOwnHeight(state, rules.FluidHeightIsFloat);

                    if (fluidTop < box.MinY)
                        continue;

                    double height = fluidTop - entityY;
                    if (water)
                    {
                        _waterHeight = Math.Max(_waterHeight, height);
                        if (x == eyeBlockX && z == eyeBlockZ && eyeCellY >= y && eyeCellY <= y + 1.0
                            && (eyeY <= fluidTop || rules.CeilingRaisesEyeSurface && IsSource(state) && HasFullUnderside(above)))
                            _eyeInWater = true;

                        if (pushedByFluid)
                        {
                            _waterFlow = _waterFlow.Add(ScaledFlow(x, y, z, state, water: true, _waterHeight));
                            _waterFlowCells++;
                        }
                    }
                    else
                    {
                        _lavaHeight = Math.Max(_lavaHeight, height);
                        if (pushedByFluid)
                        {
                            _lavaFlow = _lavaFlow.Add(ScaledFlow(x, y, z, state, water: false, _lavaHeight));
                            _lavaFlowCells++;
                        }
                    }
                }
            }
        }
    }

    // Fluid own-height is amount / 9. The block "level" property maps to fluid amount as follows: level 0 is a source with amount 8; levels 1-7 are flowing (amount 8 - level), levels 8+ = falling (amount 8). Waterlogged states carry a full water source. States without a parsable level default to a source.
    private static double FluidOwnHeight(BlockState state, bool single = true)
    {
        int amount = 8;
        if (state.IsFluid && state.TryGetProperty("level", out string level)
            && int.TryParse(level, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int parsed))
            amount = parsed switch
            {
                0 => 8,
                >= 1 and <= 7 => 8 - parsed,
                _ => 8,
            };

        return single ? amount / 9F : amount * PhysicsConstants.FluidHeightPerAmount;
    }

    private static bool IsWater(BlockState state)
    {
        if (state.IsDefault)
            return false;

        // Water sources, flowing water, waterlogged states, and bubble columns count as water for travel. The dataset marks bubble columns as waterlogged.
        return (state.IsFluid && !IsLava(state)) || state.IsWaterlogged;
    }

    internal static bool IsLava(BlockState state)
    {
        if (state.IsDefault || !state.IsFluid)
            return false;

        return state.Block.Id.Path.Contains("lava", StringComparison.Ordinal);
    }

    // Fluid current

    /// <summary>The four horizontal directions in compatibility order.</summary>
    private static readonly (int X, int Z)[] HorizontalSteps = [(0, -1), (1, 0), (0, 1), (-1, 0)];

    /// <summary>One cell's contribution to the accumulated current: the cell's flow vector, scaled by the running fluid depth while that depth is under 0.4.</summary>
    private Vec3d ScaledFlow(int x, int y, int z, BlockState state, bool water, double runningHeight)
    {
        Vec3d flow = GetFlow(_world, x, y, z, state, water, _profile.Movement);
        return runningHeight < PhysicsConstants.FluidPushDepthScaleThreshold ? flow.Scale(runningHeight) : flow;
    }

    /// <summary>The water depth a body standing with its feet plane at <paramref name="feetPlaneY"/> in column <c>(x, z)</c> would sense for that stance, and zero where the stance touches no water at all.</summary>
    /// <remarks>
    /// <para>Exposed for the same reason <see cref="GetWaterFlow(IPhysicsWorldView, BlockPos)"/> is: the PLANNER has to know whether a takeoff leaves the body a ground jump. A sensed height no deeper than <see cref="PhysicsConstants.FluidJumpThreshold"/> permits a 0.42 ground jump; deeper fluid permits only the 0.04 liquid impulse. A planner that re-derived the depth itself would be a second model of the same thing, which is the exact split that let the cost table and the executor disagree about every other medium.</para>
    /// <para>It is <see cref="SenseFluids"/>'s own scan restricted to ONE column, and that restriction is exact for the stance the planner asks about: the fluid box is deflated by <see cref="PhysicsConstants.FluidInteractionBoxDeflate"/> and a player is 0.6 wide, so a body centred in a cell overlaps no other column. A body pushed off centre can straddle two and would sense the deeper of them; the planner has no off-centre stance to ask about, and erring shallow here can only ever OFFER a jump, never refuse one, which is the direction a takeoff gate must not err in - so callers pass the stance they mean.</para>
    /// <para>A fluid column has height 1.0 when the cell above holds the same fluid. Otherwise its height is <c>amount / 9</c>, with the block <c>level</c> property mapped to that amount. A cell whose surface is below the feet plane contributes nothing.</para>
    /// </remarks>
    /// <param name="world">The world to read; a frozen planning capture is fine.</param>
    /// <param name="x">The column's X.</param>
    /// <param name="feetPlaneY">The body's bounding-box minimum Y, i.e. where its feet rest.</param>
    /// <param name="z">The column's Z.</param>
    /// <returns>The sensed water height in blocks, measured up from the feet plane.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="world"/> is null.</exception>
    public static double WaterHeightForStance(IPhysicsWorldView world, int x, double feetPlaneY, int z)
    {
        ArgumentNullException.ThrowIfNull(world);

        double minY = feetPlaneY + PhysicsConstants.FluidInteractionBoxDeflate;
        double maxY = feetPlaneY + PhysicsConstants.PlayerStandingHeight - PhysicsConstants.FluidInteractionBoxDeflate;
        int y0 = (int)Math.Floor(minY);
        int y1 = (int)Math.Ceiling(maxY) - 1;

        double height = 0.0;
        for (int y = y0; y <= y1; y++)
        {
            BlockState state = world.GetBlock(new BlockPos(x, y, z));
            if (!IsWater(state))
                continue;

            BlockState above = world.GetBlock(new BlockPos(x, y + 1, z));
            double fluidTop = IsWater(above) ? y + 1.0 : y + FluidOwnHeight(state);
            if (fluidTop < minY)
                continue;

            height = Math.Max(height, fluidTop - feetPlaneY);
        }

        return height;
    }

    /// <summary>The direction water in one cell flows: a unit vector, or exactly zero for still water and for a cell that holds no water at all.</summary>
    /// <remarks>
    /// <para>The same flow calculation that pushes a body, exposed because the PLANNER has to charge a swim against the current it will actually meet, and a planner that re-derives the gradient itself would be a second model of the same thing - the exact split that let the executor and the cost table disagree about every other medium. <c>PlanningWorldView</c> is an <see cref="IPhysicsWorldView"/>, so the planner calls this against its own frozen capture.</para>
    /// <para>The push a body actually receives is this vector scaled by <see cref="PhysicsConstants.WaterPushScale"/> and AVERAGED over every water cell the body overlaps (players average, other entities normalize), so a single cell's flow is the direction and the upper bound of the magnitude, not the impulse.</para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="world"/> is null.</exception>
    public static Vec3d GetWaterFlow(IPhysicsWorldView world, BlockPos pos) => GetWaterFlow(world, pos, PhysicsProfile.Modern);

    /// <summary>The direction water in one cell flows under a session's rules. Water that falls beside a wall is pulled down only where the block holds it, and which blocks do depends on the version.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="world"/> or <paramref name="profile"/> is null.</exception>
    public static Vec3d GetWaterFlow(IPhysicsWorldView world, BlockPos pos, PhysicsProfile profile)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(profile);
        BlockState state = world.GetBlock(pos);
        return IsWater(state) ? GetFlow(world, pos.X, pos.Y, pos.Z, state, water: true, profile.Movement) : Vec3d.Zero;
    }

    /// <summary>Computes the horizontal gradient of this fluid's own height against its four horizontal neighbours, plus a strong downward term for a FALLING fluid running against a solid face, normalized.</summary>
    /// <remarks>See <see cref="BlockFaceSupport"/> for what counts as a solid face. Only a falling fluid asks.</remarks>
    private static Vec3d GetFlow(IPhysicsWorldView world, int x, int y, int z, BlockState state, bool water, MovementRules rules)
    {
        bool single = rules.FluidHeightIsFloat;
        double ownHeight = FluidOwnHeight(state, single);
        double dx = 0.0;
        double dz = 0.0;

        foreach ((int stepX, int stepZ) in HorizontalSteps)
        {
            var neighbourPos = new BlockPos(x + stepX, y, z + stepZ);
            BlockState neighbour = world.GetBlock(neighbourPos);
            if (!AffectsFlow(neighbour, water))
                continue;

            double neighbourHeight = IsSameFluid(neighbour, water) ? FluidOwnHeight(neighbour, single) : 0.0;
            double delta = 0.0;
            if (neighbourHeight == 0.0)
            {
                if (!neighbour.BlocksMotion)
                {
                    BlockState below = world.GetBlock(new BlockPos(neighbourPos.X, neighbourPos.Y - 1, neighbourPos.Z));
                    if (AffectsFlow(below, water) && IsSameFluid(below, water))
                    {
                        double belowHeight = FluidOwnHeight(below, single);
                        if (belowHeight > 0.0)
                            delta = Rounded(ownHeight - Rounded(belowHeight - PhysicsConstants.FluidBelowNeighbourOffset));

                    }
                }
            }
            else
                delta = Rounded(ownHeight - neighbourHeight);

            if (delta != 0.0)
            {
                dx += stepX * delta;
                dz += stepZ * delta;
            }
        }

        var flow = new Vec3d(dx, 0.0, dz);
        if (IsFallingFluid(state))
            foreach ((int stepX, int stepZ) in HorizontalSteps)
            {
                var side = new BlockPos(x + stepX, y, z + stepZ);
                if (IsSolidFace(world, side, stepX, stepZ, water, rules.FaceSupport)
                    || IsSolidFace(world, new BlockPos(side.X, side.Y + 1, side.Z), stepX, stepZ, water, rules.FaceSupport))
                {
                    flow = flow.Normalize().Add(0.0, PhysicsConstants.FluidFallingFlowDownward, 0.0);
                    break;
                }
            }

        return flow.Normalize();

        double Rounded(double height) => single ? (float)height : height;
    }

    /// <summary>A neighbour affects flow when it holds no fluid at all or the SAME fluid. A water cell beside lava is not part of the water's gradient.</summary>
    private static bool AffectsFlow(BlockState state, bool water)
        => (!IsWater(state) && !IsLava(state)) || IsSameFluid(state, water);

    private static bool IsSameFluid(BlockState state, bool water) => water ? IsWater(state) : IsLava(state);

    /// <summary>The falling fluid-state flag. Block level 0 is a source, levels 1-7 map to flowing amounts 7-1, and levels 8 or more are the falling state. A waterlogged block carries a plain source, so it never falls.</summary>
    private static bool IsFallingFluid(BlockState state)
    {
        if (!state.IsFluid || !state.TryGetProperty("level", out string level))
            return false;

        return int.TryParse(level, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int parsed)
            && parsed >= PhysicsConstants.FluidFallingLevel;
    }

    private static bool IsSolidFace(IPhysicsWorldView world, BlockPos pos, int stepX, int stepZ, bool water, FaceSupportRule support)
    {
        BlockState state = world.GetBlock(pos);
        // Ice that can melt never holds a waterfall. Packed and blue ice are ordinary blocks here.
        return !IsSameFluid(state, water) && !IsMeltingIce(state) && BlockFaceSupport.IsFull(world, state, stepX, stepZ, support);
    }

    private static bool IsMeltingIce(BlockState state) =>
        !state.IsDefault && state.Block.Id.Path is "ice" or "frosted_ice" or "brittle_ice";

    internal static bool IsSource(BlockState state) =>
        state.IsWaterlogged || !state.TryGetProperty("level", out string level) || level == "0";

    private bool HasFullUnderside(BlockState state)
    {
        if (!state.BlocksMotion)
            return false;

        foreach (Aabb box in _world.GetCollisionShapes(state))
            if (box.MinY <= 0.0 && box.MinX <= 0.0 && box.MaxX >= 1.0 && box.MinZ <= 0.0 && box.MaxZ >= 1.0)
                return true;

        return false;
    }

    // Pose

    private void UpdatePlayerPose()
    {
        // Only change pose when the swim box fits.
        if (!CanFitWithPose(EntityPose.Swimming))
            return;

        EntityPose desired = GetDesiredPose();
        EntityPose actual;
        if (_conditions.GameMode == GameMode.Spectator || CanFitWithPose(desired))
            actual = desired;

        else if (CanFitWithPose(EntityPose.Crouching))
            actual = EntityPose.Crouching;

        else
            actual = EntityPose.Swimming;

        if (_pose != actual && _conditions.Scale is { } scale)
            _dimensionsScale = scale;
        _pose = actual;
    }

    private EntityPose GetDesiredPose()
    {
        if (_conditions.ElytraFlying && _profile.ElytraAvailable)
            return EntityPose.FallFlying;

        if (_swimming)
            return EntityPose.Swimming;

        if (_sneaking && !_conditions.CreativeFlying)
            return EntityPose.Crouching;

        return EntityPose.Standing;
    }

    private bool CanFitWithPose(EntityPose pose)
    {
        double height = ScaledHeight(pose, _conditions.Scale);
        Aabb box = Aabb.OfSize(_position.X, _position.Y, _position.Z, ScaledWidth(pose, _conditions.Scale), height);
        Aabb deflated = box.Deflate(PhysicsConstants.CollisionEpsilon, PhysicsConstants.CollisionEpsilon, PhysicsConstants.CollisionEpsilon);
        return CollisionResolver.NoCollision(_world, deflated, _position.Y, Body, _scratch);
    }

    /// <summary>The entity half of vanilla's <c>collision-context construction</c>, rebuilt per query because every field of it changes within a tick: the sneak flag is written by the travel input, the fall distance by the previous move's resolution.</summary>
    /// <remarks><c>PowderSnowWalkable</c> comes off the pushed conditions rather than being derived here, because "leather boots in the feet slot" is an inventory read and the engine reads no game state of its own. See <see cref="PhysicsConditions.PowderSnowWalkable"/>.</remarks>
    private BodyCollisionContext Body =>
        new(_sneaking, _fallDistance, _conditions.PowderSnowWalkable, _position, new BorderBody(_profile.Movement.Border, BoundingBox, ReadOutsideBorder()), _vehicle is { StandsOnLava: true });

    /// <summary>The state from <see cref="BorderCollision.CountsAsOutside"/>. Each collision query renews it from the position, and a second query at the same position gives the same answer.</summary>
    private bool ReadOutsideBorder()
    {
        if (_profile.Movement.Border == BorderRule.StoneCells)
            _outsideBorder = _world.Border is { } border && BorderCollision.CountsAsOutside(border, _position, _outsideBorder);

        return _outsideBorder;
    }

    private bool _outsideBorder;

    private double HeightForPose(EntityPose pose) => pose switch
    {
        EntityPose.Crouching => _profile.CrouchHeight,
        EntityPose.Swimming or EntityPose.FallFlying or EntityPose.SpinAttack => _profile.SwimHeight,
        _ => _profile.StandingHeight,
    };

    private double EyeHeightForPose(EntityPose pose) => PhysicsProfile.EyeHeightForPose(pose, _profile.PoseDimensions);

    private double ScaledWidth(EntityPose pose, float? scale) => scale is { } value
        ? pose is EntityPose.Sleeping or EntityPose.Dying ? .2F : (float)_profile.Width * value
        : _profile.Width;

    private double ScaledHeight(EntityPose pose, float? scale) => scale is { } value
        ? pose is EntityPose.Sleeping or EntityPose.Dying ? .2F : (float)HeightForPose(pose) * value
        : HeightForPose(pose);

    private double Height => _bodyDimensions is { } body ? body.Height : ScaledHeight(_pose, _dimensionsScale);

    private double EyeHeight => _bodyDimensions is { } body ? body.EyeHeight : _dimensionsScale is { } scale
        ? _pose switch
        {
            EntityPose.Sleeping => .2F,
            EntityPose.Dying => 1.62F,
            _ => (float)EyeHeightForPose(_pose) * scale,
        }
        : EyeHeightForPose(_pose);

    private Aabb BoundingBox => _vehicle is { } vehicle ? vehicle.BoxAt(_position) : _bodyDimensions is not null ? _bodyBounds : Aabb.OfSize(_position.X, _position.Y, _position.Z, ScaledWidth(_pose, _dimensionsScale), Height);

    // Velocity zeroing

    private void ZeroTinyVelocity()
    {
        double dx = _velocity.X;
        double dy = _velocity.Y;
        double dz = _velocity.Z;

        if (dx * dx + dz * dz < PhysicsConstants.PlayerHorizontalVelocityThresholdSqr)
        {
            dx = 0;
            dz = 0;
        }

        if (Math.Abs(dy) < PhysicsConstants.AxisVelocityThreshold)
            dy = 0;

        _velocity = new Vec3d(dx, dy, dz);
    }

    // Input mapping

    private void MapInput(in MovementInput input)
    {
        // Two keys stay at full size here. GetInputVector cuts a length above 1, so a slowed body loses less on a diagonal.
        float rawXxa = ((input.Left ? 1F : 0F) - (input.Right ? 1F : 0F)) * PhysicsConstants.InputFriction;
        float rawZza = ((input.Forward ? 1F : 0F) - (input.Back ? 1F : 0F)) * PhysicsConstants.InputFriction;

        if (_conditions.ItemUseSpeedFactor is { } itemFactor)
        {
            rawXxa *= itemFactor;
            rawZza *= itemFactor;
        }

        if (SlowsInput(input.Sneak))
        {
            // Vanilla's tick behavior scales both impulses by the crouch factor, which is 0.3 for a player with nothing equipped and clamp(0.3 + 0.15*L, 0, 1) with swift sneak L. It is a REPLACEMENT of the 0.3, never a second multiplier. See PhysicsConditions.SneakingSpeedFactor.
            rawXxa *= _conditions.SneakingSpeedFactor;
            rawZza *= _conditions.SneakingSpeedFactor;
        }

        _xxa = rawXxa;
        _zza = rawZza;
        _yya = 0;
        _sneaking = input.Sneak;
        _sprinting = input.Sprint;

        bool wantJump = input.Jump;
        if (input.AutoJump && !wantJump && _onGround && _horizontalCollision && (rawXxa != 0 || rawZza != 0))
            wantJump = true;

        _jumping = wantJump;

        if (_conditions.CreativeFlying)
        {
            double lift = _conditions.FlyingSpeed * 3.0f;
            _velocity = _velocity.Add(0, (input.Jump ? lift : 0.0) - (input.Sneak ? lift : 0.0), 0);
        }
        else if (input.Sneak && _inWater && _profile.SwimPoseAvailable)
            _velocity = _velocity.Add(0, -PhysicsConstants.WaterDescendImpulse, 0);

    }

    /// <summary>Whether a player who holds the sprint key sprints this tick. The swim state is already this tick's; the wall and the ground are the last tick's.</summary>
    private bool DecidesToSprint(in MovementInput keys)
    {
        MovementRules rules = _profile.Movement;
        SprintRule rule = rules.Sprint;
        bool forward = keys.Forward && !keys.Back;
        bool slowed = SlowsInput(keys.Sneak);
        bool underWater = rules.SprintReadsPreviousEyes ? _eyesWereInWater : _eyeInWater;
        bool usesItem = _conditions.ItemUseSpeedFactor is not null;
        bool itemPreventsStart = usesItem && !(rules.ItemDecidesSprintStart && _conditions.ItemUseAllowsSprint);
        float input = (slowed ? _conditions.SneakingSpeedFactor : 1F) * (_conditions.ItemUseSpeedFactor ?? 1F);
        bool fullInput = forward && input >= FullSprintInput;
        bool inShallowWater = rule != SprintRule.OnFoot && _inWater && !underWater
            && (rule != SprintRule.ForwardKeyOrFlight || !_conditions.CreativeFlying);

        if (!_sprinting)
        {
            bool enoughInput = rule >= SprintRule.ForwardKey || rule >= SprintRule.FullInputToStart && underWater ? forward : fullInput;
            bool exempt = rules.SprintExemptionReadsCurrentEyes ? _eyeInWater : underWater;
            bool hampered = slowed && rule >= SprintRule.NotWhileSlowed && !exempt;
            bool glides = _conditions.ElytraFlying && rules.GlidePreventsSprintStart && (rule < SprintRule.ForwardKey || !exempt);
            if (!enoughInput || hampered || glides || inShallowWater || itemPreventsStart || _conditions.HasBlindness)
                return false;
        }

        if (rule >= SprintRule.NotWhileSlowed && _conditions.HasBlindness)
            return false;

        if (rule == SprintRule.NotWhileSlowed && (slowed || _conditions.ElytraFlying || usesItem && !underWater))
            return false;

        bool keepsInput = rule >= SprintRule.FullInputToStart ? forward : fullInput;
        if (_swimming)
            return _inWater && (keepsInput || _onGround || keys.Sneak);

        return keepsInput && !inShallowWater && (!_horizontalCollision || _grazedWall);
    }

    /// <summary>The forward input that counts as walking at full speed.</summary>
    private const float FullSprintInput = 0.8F;

    /// <summary>Whether the last move ran into a wall at less than eight degrees.</summary>
    private bool _grazedWall;

    private bool GrazesWall(Vec3d resolved)
    {
        (double sin, double cos) = SinCos(_yaw);
        double wantedX = _xxa * cos - _zza * sin;
        double wantedZ = _zza * cos + _xxa * sin;
        double wantedSqr = wantedX * wantedX + wantedZ * wantedZ;
        double movedSqr = resolved.X * resolved.X + resolved.Z * resolved.Z;
        if (wantedSqr < 1.0E-5F || movedSqr < 1.0E-5F)
            return false;

        return Math.Acos((wantedX * resolved.X + wantedZ * resolved.Z) / Math.Sqrt(wantedSqr * movedSqr)) < 0.13962634F;
    }

    /// <summary>Whether this tick's input moves the body at the crouching speed: a held sneak on foot, a crouch that the ceiling forces, or a crawl.</summary>
    private bool SlowsInput(bool sneak)
    {
        MovementRules rules = _profile.Movement;
        if (sneak && rules.SneakKeyAlwaysSlowsInput || !rules.PoseSelectsInputSlowdown || _bodyDimensions is not null)
            return sneak;

        // A crawl is the swimming pose out of water.
        if (_pose == EntityPose.Swimming && !_inWater)
            return true;

        if (_conditions.CreativeFlying || _swimming)
            return false;

        return sneak || _pose == EntityPose.Crouching && !CanFitWithPose(EntityPose.Standing);
    }

    // Jump

    // The jump gate treats a player on the ground with player on the ground and the fluid no deeper than the jump threshold, a jump is a FULL ground jump (jumpFromGround: 0.42 power, sprint boost, 10-tick delay); only a genuinely deep fluid gets the 0.04 liquid impulse. A creative-flying player skips fluid jump handling entirely.
    private void HandleJumping()
    {
        if (!_jumping || _conditions.CreativeFlying)
        {
            _noJumpDelay = 0;
            return;
        }

        if (_profile.FluidInteraction == FluidInteractionEra.Combined)
        {
            double requiredHeight = _onGround ? GetFluidJumpThreshold() : 0.0;
            if (_waterHeight > requiredHeight || _lavaHeight > requiredHeight)
                JumpInLiquid();

            else if (_onGround && _noJumpDelay == 0)
            {
                JumpFromGround();
                _noJumpDelay = PhysicsConstants.JumpDelayTicks;
            }

            return;
        }

        double fluidHeight = _inLava ? _lavaHeight : _waterHeight;
        bool inWaterAndHasFluidHeight = _inWater && fluidHeight > 0.0;
        double fluidJumpThreshold = GetFluidJumpThreshold();

        if (inWaterAndHasFluidHeight && (!_onGround || fluidHeight > fluidJumpThreshold))
            JumpInLiquid();

        else if (_inLava && (!_onGround || _lavaHeight > fluidJumpThreshold))
            JumpInLiquid();

        else if ((_onGround || (inWaterAndHasFluidHeight && fluidHeight <= fluidJumpThreshold)) && _noJumpDelay == 0)
        {
            JumpFromGround();
            _noJumpDelay = PhysicsConstants.JumpDelayTicks;
        }
    }

    // A liquid jump is a flat upward impulse with no delay.
    private void JumpInLiquid() => _velocity = _velocity.Add(0, PhysicsConstants.FluidJumpImpulse, 0);

    // The fluid jump threshold is 0.4 unless the current eye height is under 0.4, then 0.
    private double GetFluidJumpThreshold() =>
        EyeHeight < PhysicsConstants.FluidJumpThresholdMinEyeHeight ? 0.0 : PhysicsConstants.FluidJumpThreshold;

    private void JumpFromGround()
    {
        float jumpPower = GetJumpPower();
        if (jumpPower <= 1.0E-5f)
            return;

        _velocity = new Vec3d(_velocity.X, Math.Max(jumpPower, _velocity.Y), _velocity.Z);

        if (_sprinting)
        {
            (float sin, float cos) = SinCos(_yaw);
            _velocity = _velocity.Add(-sin * PhysicsConstants.SprintJumpHorizontalBoost, 0, cos * PhysicsConstants.SprintJumpHorizontalBoost);
        }
    }

    // Jump power is jump strength times block jump factor, plus jump-boost power.
    private float GetJumpPower()
    {
        float blockJumpFactor = GetBlockJumpFactor();
        float power = (_conditions.JumpStrength ?? PhysicsConstants.BaseJumpPower) * blockJumpFactor;
        if (_conditions.HasJumpBoost)
            power += PhysicsConstants.JumpBoostPerLevel * (_conditions.JumpBoostAmplifier + 1);

        return power;
    }

    private float GetBlockJumpFactor()
    {
        BlockState here = BlockAtFeet();
        float jumpHere = here.IsDefault ? 1.0f : here.JumpFactor;
        if (jumpHere != 1.0f)
            return jumpHere;

        BlockState below = BlockBelowFeet();
        return below.IsDefault ? 1.0f : below.JumpFactor;
    }

    // Travel dispatch

    // Travel dispatches fluid first, then fall-flying, then air. shouldTravelInFluid = (isInWater || isInLava) && isAffectedByFluids (= !abilities.flying for players). A gliding player who enters water therefore switches to fluid travel immediately, before the host clears the glide flag. The elytra branch keeps its own climbable fallback to air travel.
    private void Travel(Vec3d input)
    {
        if ((_inWater || _inLava) && !_conditions.CreativeFlying)
        {
            if (_inWater)
            {
                ApplySwimSteer();
                TravelInWater(input);
            }
            else
                TravelInLava(input);

            return;
        }

        if (_conditions.ElytraFlying && _profile.ElytraAvailable && !_conditions.CreativeFlying && !_onClimbable)
        {
            TravelFallFlying();
            return;
        }

        TravelInAir(input);
    }

    // Air and ground travel

    private void TravelInAir(Vec3d input)
    {
        // Creative flight records the Y velocity before, runs the parent travel (which moves the position and applies gravity), then replaces the resulting Y velocity with originalY * 0.6.
        double originalY = _velocity.Y;

        float blockFriction = _onGround ? ModifiedFriction(GetBlockFriction(), _conditions.FrictionModifier) : 1.0f;

        float speed = GetFrictionInfluencedSpeed(blockFriction);
        MoveRelative(speed, input);

        HandleOnClimbable();

        Move(_velocity);

        Vec3d postMove = _velocity;
        double vy = postMove.Y;

        if ((_horizontalCollision || _jumping) && (IsOnClimbable() || ClimbsPowderSnow()))
            vy = PhysicsConstants.ClimbWallBump;

        if (_conditions.HasLevitation)
            vy += (0.05 * (_conditions.LevitationAmplifier + 1) - vy) * 0.2;

        else if (!_world.IsChunkLoaded(BlockPos.Containing(_position.X, _position.Y - PhysicsConstants.BelowFeetOffset, _position.Z)))
        {
            // Vanilla client-side: drift down slowly through unloaded chunks instead of full gravity.
            vy = -0.1;
        }
        else
            vy -= GetEffectiveGravity();

        float friction = blockFriction * ModifiedFriction(PhysicsConstants.FrictionMultiplier, _conditions.AirDragModifier);
        _velocity = new Vec3d(postMove.X * friction, vy * ModifiedFriction(PhysicsConstants.DragY, _conditions.AirDragModifier), postMove.Z * friction);

        if (_conditions.CreativeFlying)
        {
            // Creative flight replaces Y velocity with the damped pre-travel Y.
            _velocity = new Vec3d(_velocity.X, originalY * PhysicsConstants.FlyVerticalDamping, _velocity.Z);
        }
    }

    /// <summary>Scales how far a friction lies from 1. A modifier of 0 removes the slowdown, and a large one stops the body.</summary>
    private static float ModifiedFriction(float friction, float? modifier) =>
        modifier is { } value ? Math.Clamp(1.0F - (1.0F - friction) * value, 0.0F, 1.0F) : friction;

    private bool IsOnClimbable()
    {
        BlockState feet = BlockAtFeet();
        return !feet.IsDefault && feet.IsClimbable;
    }

    private bool ClimbsPowderSnow() => _conditions.PowderSnowWalkable && _profile.Movement.PowderSnowClimb switch
    {
        PowderSnowClimbRule.FeetCell => BlockAtFeet().IsPowderSnow,
        PowderSnowClimbRule.PreviousContact => _wasInPowderSnow,
        _ => false,
    };

    /// <summary>The movement-speed attribute for this tick: the host's sprint-free value with the sprint modifier folded back in when the tick's input holds Sprint.</summary>
    /// <remarks>
    /// <para>The game's movement-speed attribute is sprint-inclusive. UMPK has no self-side attribute map for the engine to hang a transient modifier on, so the resolution is performed here instead, from the input bit, which is also what keeps <c>PhysicsSimulator</c>'s lookahead and the live engine the same predictor, since both see the same input and the same frozen conditions.</para>
    /// <para>The fold is deliberately <c>(float)(double_value * (1.0 + (double)0.3f))</c> and not <c>value * 1.3f</c>: attribute calculation works in double over an amount that was widened from the <c>0.3F</c> literal, so the product is rounded to float exactly once, at the end. A float fold lands one ulp low for most attribute values.</para>
    /// </remarks>
    private float ResolvedMovementSpeed() => _sprinting
        ? (float)(_conditions.BaseMovementSpeedAttribute * (1.0 + PhysicsConstants.SprintSpeedModifier))
        : _conditions.BaseMovementSpeedAttribute;

    private float GetFrictionInfluencedSpeed(float blockFriction)
    {
        // The modifier is folded in BEFORE the friction branch because both arms must carry it: vanilla's getFrictionInfluencedSpeed returns getSpeed() unscaled when friction <= 0.6, and 0.6 is ordinary ground. Folding it inside the scaled arm alone would leave every stone floor walking.
        float effectiveSpeed = ResolvedMovementSpeed();
        if (_onGround)
        {
            // Vanilla getFrictionInfluencedSpeed: only scale when friction > 0.6, else return speed.
            if (blockFriction > PhysicsConstants.FrictionSpeedThreshold)
                return effectiveSpeed * (PhysicsConstants.GroundAccelerationFactor / (blockFriction * blockFriction * blockFriction));

            return effectiveSpeed;
        }

        if (_vehicle is not null)
            return _vehicleAirSpeed;

        // Off-ground: flat air speed (getFlyingSpeed), not attribute-scaled. Creative-fly scales speed.
        if (_conditions.CreativeFlying)
        {
            float flySpeed = _sprinting ? _conditions.FlyingSpeed * 2.0f : _conditions.FlyingSpeed;
            return flySpeed;
        }

        return _sprinting ? PhysicsConstants.SprintingAirSpeed : PhysicsConstants.AirSpeed;
    }

    // Water travel

    private void TravelInWater(Vec3d input)
    {
        bool isFalling = _velocity.Y <= 0.0;
        double oldY = _position.Y;
        double baseGravity = GetEffectiveGravity();

        // The water-travel era adds the sprint-aware slowdown from protocol 393 onward.
        bool sprintAwareWater = _profile.WaterTravel == WaterTravelEra.SprintAware;
        float slowDown = sprintAwareWater && _sprinting
            ? PhysicsConstants.WaterSprintSlowDown
            : _vehicle?.WaterDrag ?? PhysicsConstants.WaterSlowDown;
        float speed = PhysicsConstants.WaterBaseSpeed;

        // Water movement efficiency blend (swimming-update era only).
        if (_profile.FluidMovement == FluidMovementEra.SwimmingUpdate)
        {
            float waterWalker = _conditions.WaterMovementEfficiency;
            if (!_onGround)
                waterWalker *= 0.5f;

            if (waterWalker > 0.0f)
            {
                // The blend target is sprint-inclusive. Blending the sprint-free base here leaves a depth-strider sprint-swim 30% slow. The 0.9/0.8 slow-down split above is a separate sprint consumer and stays as it is.
                slowDown += (PhysicsConstants.WaterWalkerSlowDownTarget - slowDown) * waterWalker;
                speed += (ResolvedMovementSpeed() - speed) * waterWalker;
            }
        }

        if (_conditions.HasDolphinsGrace)
            slowDown = PhysicsConstants.DolphinsGraceSlowDown;

        MoveRelative(speed, input);
        Move(_velocity);

        Vec3d vel = _velocity;

        // The in-water climbable bump is available from protocol 477 (1.14).
        if (_profile.WaterClimbBumpAvailable && _horizontalCollision && IsOnClimbable())
            vel = new Vec3d(vel.X, PhysicsConstants.ClimbWallBump, vel.Z);

        vel = vel.Multiply(slowDown, PhysicsConstants.WaterYDamping, slowDown);

        // Before 1.13 the vertical tail is a flat subtraction. Later protocols use the gravity-derived fluid-falling adjustment. The zero-gravity guard is currently inert.
        if (sprintAwareWater)
            _velocity = GetFluidFallingAdjustedMovement(baseGravity, isFalling, vel);

        else
            _velocity = baseGravity == 0.0
                ? vel
                : new Vec3d(vel.X, vel.Y - PhysicsConstants.LegacyWaterSink, vel.Z);

        JumpOutOfFluid(oldY);
    }

    /// <summary>
    /// A player pressed against a bank whose box, offset by the delta movement and raised by <c>0.6F</c> of the tick's net vertical travel, is free of blocks and liquid gets a <c>0.3F</c> vertical velocity: this is what lets a swimmer climb out onto a shore.
    ///
    /// <para>This clause is present in every supported era and in both fluid arms. From 26.4 it also needs the player to jump or swim.</para>
    /// </summary>
    /// <param name="oldY">The entity Y captured before relative and collision-aware movement.</param>
    private void JumpOutOfFluid(double oldY)
    {
        if (_profile.FluidInteraction == FluidInteractionEra.Combined && !_jumping && !_swimming && _vehicle is null)
            return;

        Vec3d movement = _velocity;
        if (_horizontalCollision
            && IsFree(movement.X, movement.Y + PhysicsConstants.FluidLedgeProbeUp - _position.Y + oldY, movement.Z))
            _velocity = new Vec3d(movement.X, PhysicsConstants.FluidLedgeHop, movement.Z);

    }

    /// <summary>The bounding box offset by the given delta must have no collision and contain no liquid. It reuses the same collider collection the engine's own <c>move</c> path uses, so a shape the collision resolver respects is a shape this probe respects.</summary>
    private bool IsFree(double dx, double dy, double dz)
    {
        Aabb box = BoundingBox.Move(dx, dy, dz);
        return CollisionResolver.NoCollision(_world, box, _position.Y, Body, _scratch) && !ContainsAnyLiquid(box);
    }

    /// <summary>Returns true when any block cell overlapped by the box carries a non-empty fluid state.</summary>
    /// <remarks>
    /// <para>Protocol 47 scans an additional cell layer when a maximum bound is integral; this model uses the exclusive-maximum rule from later protocols for every era. A flush horizontal collision commonly produces such an integral maximum, so protocol 47 can reject a ledge hop that this model permits when the extra wall column contains liquid.</para>
    /// <para>The answer includes water-containing blocks as well as fluid blocks. The method is internal so tests can verify the ledge-hop query directly.</para>
    /// </remarks>
    internal bool ContainsAnyLiquid(in Aabb box)
    {
        int x0 = (int)Math.Floor(box.MinX);
        int x1 = (int)Math.Ceiling(box.MaxX);
        int y0 = (int)Math.Floor(box.MinY);
        int y1 = (int)Math.Ceiling(box.MaxY);
        int z0 = (int)Math.Floor(box.MinZ);
        int z1 = (int)Math.Ceiling(box.MaxZ);

        for (int x = x0; x < x1; x++)
            for (int y = y0; y < y1; y++)
                for (int z = z0; z < z1; z++)
                {
                    BlockState state = _world.GetBlock(new BlockPos(x, y, z));
                    if (IsWater(state) || IsLava(state))
                        return true;

                }

        return false;
    }

    // Fluid falling adjustment
    private Vec3d GetFluidFallingAdjustedMovement(double baseGravity, bool isFalling, Vec3d movement)
    {
        if (baseGravity == 0.0 || _sprinting)
            return movement;

        double yd;
        if (isFalling
            && Math.Abs(movement.Y - 0.005) >= PhysicsConstants.AxisVelocityThreshold
            && Math.Abs(movement.Y - baseGravity / 16.0) < PhysicsConstants.AxisVelocityThreshold)
            yd = -0.003;

        else
            yd = movement.Y - baseGravity / 16.0;

        return new Vec3d(movement.X, yd, movement.Z);
    }

    // Swim ascend and descend steering
    private void ApplySwimSteer()
    {
        if (!_swimming)
            return;

        double lookY = LookAngle().Y;
        double multiplier = lookY < PhysicsConstants.SwimSteerSteepThreshold
            ? PhysicsConstants.SwimSteerMultiplierSteep
            : PhysicsConstants.SwimSteerMultiplier;

        double aboveHeadY = _position.Y + 1.0 - 0.1;
        BlockState aboveHead = _world.GetBlock(BlockPos.Containing(_position.X, aboveHeadY, _position.Z));
        bool fluidAboveHead = IsWater(aboveHead) || IsLava(aboveHead);

        if (lookY <= 0.0 || _jumping || fluidAboveHead)
            _velocity = _velocity.Add(0, (lookY - _velocity.Y) * multiplier, 0);

    }

    // Lava travel

    // Shallow lava (isInShallowFluid: height <= jump threshold) damps (0.5, 0.8, 0.5) with the fluid-falling adjustment; deep lava scales uniformly by 0.5. Both then add -gravity/4.
    private void TravelInLava(Vec3d input)
    {
        bool isFalling = _velocity.Y <= 0.0;
        double oldY = _position.Y;
        double baseGravity = GetEffectiveGravity();

        MoveRelative(PhysicsConstants.LavaSpeed, input);
        Move(_velocity);

        if (_profile.Movement.ShallowLavaSinksLikeWater && _lavaHeight <= GetFluidJumpThreshold())
        {
            _velocity = _velocity.Multiply(PhysicsConstants.LavaShallowDamping, PhysicsConstants.LavaShallowVerticalDamping, PhysicsConstants.LavaShallowDamping);
            _velocity = GetFluidFallingAdjustedMovement(baseGravity, isFalling, _velocity);
        }
        else
            _velocity = _velocity.Scale(PhysicsConstants.LavaDeepScale);

        if (baseGravity != 0.0)
            _velocity = _velocity.Add(0, -baseGravity / 4.0, 0);

        JumpOutOfFluid(oldY);
    }

    // Elytra and fall-flying travel

    // Fall-flying movement
    private void TravelFallFlying()
    {
        if (_profile.Movement.GlideFall != GlideFallRule.CapsBeforeTravel)
            LimitGlideFall();

        Vec3d movement = _velocity;
        double moveHorLength = Math.Sqrt(movement.HorizontalDistanceSqr());

        Vec3d look = LookAngle();
        float leanAngle = _pitch * (MathF.PI / 180.0f);
        double lookHorLength = Math.Sqrt(look.X * look.X + look.Z * look.Z);
        double gravity = GetEffectiveGravity();
        (float leanSin, float leanCos) = SinCos(_pitch);
        double liftForce = _profile.Movement.GlideLiftReadsSineTable ? leanCos : Math.Cos(leanAngle);
        liftForce *= liftForce;

        movement = movement.Add(0, gravity * (-1.0 + liftForce * 0.75), 0);

        if (movement.Y < 0.0 && lookHorLength > 0.0)
        {
            double convert = movement.Y * -0.1 * liftForce;
            movement = movement.Add(look.X * convert / lookHorLength, convert, look.Z * convert / lookHorLength);
        }

        if (leanAngle < 0.0f && lookHorLength > 0.0)
        {
            double convert = moveHorLength * -leanSin * 0.04;
            movement = movement.Add(-look.X * convert / lookHorLength, convert * 3.2, -look.Z * convert / lookHorLength);
        }

        if (lookHorLength > 0.0)
            movement = movement.Add(
                (look.X / lookHorLength * moveHorLength - movement.X) * 0.1,
                0.0,
                (look.Z / lookHorLength * moveHorLength - movement.Z) * 0.1);

        movement = movement.Multiply(PhysicsConstants.ElytraHorizontalDrag, PhysicsConstants.ElytraVerticalDrag, PhysicsConstants.ElytraHorizontalDrag);

        _velocity = movement;
        Move(_velocity);
    }

    private void LimitGlideFall()
    {
        if (_velocity.Y > -0.5 && (_fallDistance > 1.0 || _profile.Movement.GlideFall == GlideFallRule.SetsToOne))
            _fallDistance = 1.0;

    }

    private Vec3d LookAngle() => LookAngle(_yaw, _pitch);

    private Vec3d LookAngle(float yawDegrees, float pitchDegrees)
    {
        SineIndex index = _profile.Movement.SineIndex;
        float yaw = -yawDegrees * DegreesToRadians;
        float pitch = pitchDegrees * DegreesToRadians;
        if (_profile.Movement.LookTurnsHalfway)
        {
            (float turnedSin, float turnedCos) = VanillaSineTable.SinCos(yaw - MathF.PI, index);
            (float height, float width) = VanillaSineTable.SinCos(-pitch, index);
            return new Vec3d(turnedSin * -width, height, turnedCos * -width);
        }

        (float yawSin, float yawCos) = VanillaSineTable.SinCos(yaw, index);
        (float pitchSin, float pitchCos) = VanillaSineTable.SinCos(pitch, index);
        return new Vec3d(yawSin * pitchCos, -pitchSin, yawCos * pitchCos);
    }

    private const float DegreesToRadians = (float)(Math.PI / 180.0);

    private (float Sin, float Cos) SinCos(float degrees) => VanillaSineTable.SinCos(degrees * DegreesToRadians, _profile.Movement.SineIndex);

    // Shared movement helpers

    private void MoveRelative(float speed, Vec3d input)
    {
        _velocity = _velocity.Add(GetInputVector(input, speed));
    }

    private Vec3d GetInputVector(Vec3d input, float speed)
    {
        double lenSqr = input.LengthSqr();
        if (lenSqr < 1.0E-7)
            return Vec3d.Zero;

        Vec3d scaled = (lenSqr > 1.0 ? input.Normalize() : input).Scale(speed);
        (float sinYaw, float cosYaw) = SinCos(_yaw);

        return new Vec3d(
            scaled.X * cosYaw - scaled.Z * sinYaw,
            scaled.Y,
            scaled.Z * cosYaw + scaled.X * sinYaw);
    }

    private void Move(Vec3d movement) => Move(movement, byPiston: false);

    /// <summary>Moves the body with collision. Piston movement clears a pending stuck-speed multiplier and zeroes velocity without applying the multiplier, and it skips edge back-off. Per-tick piston displacement limiting is applied by the caller (<see cref="IPistonPushTarget.MoveByPiston"/>) because its accumulator is per game tick and the block entity, not the engine, knows when a tick started.</summary>
    private void Move(Vec3d movement, bool byPiston)
    {
        if (_stuckSpeedMultiplier.LengthSqr() > 1.0E-7)
        {
            if (!byPiston)
                movement = movement.Multiply(_stuckSpeedMultiplier);

            _stuckSpeedMultiplier = Vec3d.Zero;
            _velocity = Vec3d.Zero;
        }

        if (!byPiston && _sneaking)
            movement = MaybeBackOffFromEdge(movement);

        Aabb box = BoundingBox;
        Vec3d resolved = CollisionResolver.Collide(
            _world, box, movement, _onGround, Body, _vehicle?.StepHeight ?? _conditions.StepHeight ?? PhysicsConstants.StepHeight, _profile.Movement.Step, _colliders, _stepColliders);

        if (_vehicle is { StopsTinySteps: true })
            resolved = StopTinySteps(resolved);

        Vec3d from = _position;
        double resolvedLenSqr = resolved.LengthSqr();
        if (_bodyDimensions is not null)
        {
            _bodyBounds = box.Move(resolved.X, resolved.Y, resolved.Z);
            _position = new Vec3d((_bodyBounds.MinX + _bodyBounds.MaxX) / 2D, _bodyBounds.MinY, (_bodyBounds.MinZ + _bodyBounds.MaxZ) / 2D);
        }
        else if (resolvedLenSqr > 1.0E-7 || _vehicle is not { SkipsTinyMoves: true } && movement.LengthSqr() - resolvedLenSqr < 1.0E-7)
            _position = _position.Add(resolved);

        bool blockedX = !MthEqual(movement.X, resolved.X);
        bool blockedZ = !MthEqual(movement.Z, resolved.Z);
        _horizontalCollision = blockedX || blockedZ;
        _grazedWall = _horizontalCollision && _profile.Movement.GrazingKeepsSprint && GrazesWall(resolved);
        _verticalCollision = movement.Y != resolved.Y;
        _verticalCollisionBelow = _verticalCollision && movement.Y < 0.0;
        _onGround = _verticalCollisionBelow;

        MovementRules rules = _profile.Movement;
        if (_position != from)
        {
            _moveStart = from;
            _lastMove = resolved;
            _movedY += _position.Y - from.Y;
            if (rules.FallResetsAlongMove && _fallDistance != 0.0 && resolvedLenSqr >= 1.0 && PathBreaksFall(from, from.Add(resolved.Scale(Math.Min(1.0, rules.FallResetReach / Math.Sqrt(resolvedLenSqr))))))
                _fallDistance = 0.0;

        }

        UpdateSupportingBlock(resolved);
        if (!_inWater && rules.FluidRecheck != FluidRecheck.None && SensesFluidsAgain)
            SenseFluidsAfterMove(rules.FluidRecheck == FluidRecheck.WaterAndLava);

        if (rules.FallDistance == FallDistanceRule.ExcludesLandingMove)
        {
            if (!_onGround && resolved.Y < 0)
                _fallDistance -= resolved.Y;

            LandIfOnGround();
        }
        else if (rules.FallDistance == FallDistanceRule.EveryMove)
        {
            if (!_inWater && resolved.Y < 0)
                _fallDistance -= (float)resolved.Y;

            LandIfOnGround();
        }

        BlockState effectBlock = _world.GetBlock(GroundPosition(EffectProbeDepth));
        if (rules.Bounce == BounceRule.Restitution)
        {
            if (_horizontalCollision || _verticalCollision)
                ReboundFromCollision(effectBlock, blockedX, blockedZ, resolved);

        }
        else
        {
            if (_horizontalCollision)
                _velocity = new Vec3d(
                    blockedX ? 0 : _velocity.X,
                    _velocity.Y,
                    blockedZ ? 0 : _velocity.Z);

            if (_verticalCollision)
                UpdateMovementAfterFallOn(effectBlock, rules.Bounce);

        }

        if (rules.BlockEffectsDuringMove)
            ApplyEffectsFromBlocks();

        if (!rules.SoulSandSlowsOnContact)
            ApplyBlockSpeedFactor();

    }

    /// <summary>How far below the feet the block lies that a landing or a step acts on.</summary>
    private const double EffectProbeDepth = 0.2F;

    private void LandIfOnGround()
    {
        if (!_onGround)
            return;

        if (_fallDistance > 0)
            _lastLandingFallDistance = _fallDistance;

        _fallDistance = 0;
    }

    /// <summary>Adds the tick's whole descent once, scales it by the fluid the body was in or moved through, and lands.</summary>
    private void SettleFallDistance()
    {
        if (_movedY < 0.0)
            _fallDistance -= _movedY;

        _fallDistance *= _touchedWater ? 0.0 : _fallMultiplier;
        LandIfOnGround();
    }

    /// <summary>Senses the fluids at the position after a move. A current that the move reached pushes the body in the same tick.</summary>
    private void SenseFluidsAfterMove(bool includeLava)
    {
        double lavaHeight = _lavaHeight;
        bool eyeInWater = _eyeInWater;
        SenseFluids();
        _inWater = _waterHeight > 0.0;
        if (_inWater)
            _fallDistance = 0.0;

        ApplyCurrent(_waterFlow, _waterFlowCells, PhysicsConstants.WaterPushScale);
        if (!includeLava)
        {
            _lavaHeight = lavaHeight;
            _eyeInWater = eyeInWater;
            return;
        }

        _inLava = _lavaHeight > 0.0;
        _isUnderWater = _eyeInWater && _inWater;
        ApplyCurrent(
            _lavaFlow,
            _lavaFlowCells,
            _conditions.UltraWarmDimension ? PhysicsConstants.LavaPushScaleUltraWarm : PhysicsConstants.LavaPushScale);
    }

    /// <summary>Whether the feet pass through water or a block that breaks a fall on a straight move of at least one block.</summary>
    private bool PathBreaksFall(Vec3d from, Vec3d to)
    {
        Vec3d delta = to.Subtract(from);
        int x = (int)Math.Floor(from.X);
        int y = (int)Math.Floor(from.Y);
        int z = (int)Math.Floor(from.Z);
        int endX = (int)Math.Floor(to.X);
        int endY = (int)Math.Floor(to.Y);
        int endZ = (int)Math.Floor(to.Z);
        while (true)
        {
            BlockState state = _world.GetBlock(new BlockPos(x, y, z));
            if (BreaksFall(state))
                return true;

            double nextX = CrossingTime(from.X, delta.X, x);
            double nextY = CrossingTime(from.Y, delta.Y, y);
            double nextZ = CrossingTime(from.Z, delta.Z, z);
            double exit = Math.Min(1.0, Math.Min(nextX, Math.Min(nextY, nextZ)));
            if (IsWater(state) && from.Y + delta.Y * exit <= y + FluidHeight(state, x, y, z, water: true))
                return true;

            if (exit >= 1.0 || x == endX && y == endY && z == endZ)
                return false;

            if (exit == nextY)
                y += Math.Sign(delta.Y);

            else if (exit == nextX)
                x += Math.Sign(delta.X);

            else
                z += Math.Sign(delta.Z);

        }
    }

    private static double CrossingTime(double start, double delta, int cell) =>
        delta == 0.0 ? double.PositiveInfinity : ((delta > 0.0 ? cell + 1 : cell) - start) / delta;

    private double FluidHeight(BlockState state, int x, int y, int z, bool water) =>
        IsSameFluid(_world.GetBlock(new BlockPos(x, y + 1, z)), water) ? 1.0 : FluidOwnHeight(state, _profile.Movement.FluidHeightIsFloat);

    /// <summary>The fall-damage-resetting block tag: every climbable, sweet berry bushes and cobwebs.</summary>
    private static bool BreaksFall(BlockState state) =>
        !state.IsDefault && (state.IsClimbable || state.Block.Id.Path is "sweet_berry_bush" or "cobweb");

    private void UpdateMovementAfterFallOn(BlockState below, BounceRule rule)
    {
        double vy = _velocity.Y;
        double returned = _sneaking || vy >= 0.0 ? 0.0
            : IsSlime(below) ? -vy
            : rule == BounceRule.SlimeAndBeds && IsBed(below) ? -vy * 0.66F
            : 0.0;
        returned *= BounceShare;
        _bouncedThisTick |= returned > 0.0;
        _velocity = new Vec3d(_velocity.X, returned, _velocity.Z);
    }

    /// <summary>Returns the velocity of every blocked axis by the restitution of the body or the block it lands on.</summary>
    /// <remarks>The vertical result removes the gravity and drag that the rest of the tick adds to a body that was still falling for part of it, so the height of a bounce does not depend on where in the tick the contact falls.</remarks>
    private void ReboundFromCollision(BlockState effectBlock, bool blockedX, bool blockedZ, Vec3d resolved)
    {
        Vec3d current = _velocity;
        double own = _sneaking ? 0.0 : _conditions.Bounciness;
        double x = blockedX ? Rebound(current.X, own) : current.X;
        double z = blockedZ ? Rebound(current.Z, own) : current.Z;
        double y = current.Y;
        if (_verticalCollision)
        {
            double gravity = GetEffectiveGravity();
            double restitution = own;
            if (_verticalCollisionBelow)
                restitution = (_profile.Movement.BouncesAtGravity ? -current.Y < gravity : -current.Y <= gravity) || _sneaking || SuppressesBounce(effectBlock)
                    ? 0.0
                    : Math.Max(own, BounceRestitution(effectBlock) * BounceShare);

            if (restitution > 0.0 && current.Y != 0.0)
            {
                double portion = resolved.Y / current.Y;
                double drag = 1.0 + portion * ((_vehicle?.AirDrag ?? ModifiedFriction(PhysicsConstants.DragY, _conditions.AirDragModifier)) - 1.0);
                y = (portion * gravity - current.Y) * drag * restitution;
                _bouncedThisTick |= _verticalCollisionBelow;
            }
            else
                y = 0.0;

        }

        _velocity = new Vec3d(x, y, z);
    }

    private static double Rebound(double speed, double restitution) => restitution == 0.0 ? 0.0 : -speed * restitution;

    private static bool SuppressesBounce(BlockState state) => !state.IsDefault && state.Block.Id.Path is "honey_block";

    private static double BounceRestitution(BlockState state)
    {
        if (IsSlime(state))
            return 1.0;

        return IsBed(state) || !state.IsDefault && state.Block.Id.Path is "shelf_mushroom" ? 0.75 : 0.0;
    }

    /// <summary>A wool bed. Straw beds do not bounce.</summary>
    private static bool IsBed(BlockState state)
    {
        if (state.IsDefault)
            return false;

        string path = state.Block.Id.Path;
        return path.EndsWith("_bed", StringComparison.Ordinal) ? path != "straw_bed" : path == "bed";
    }

    /// <summary>Finds the block that carries the body after a move: of the blocks that touch the underside of its box, the one nearest to its feet.</summary>
    private void UpdateSupportingBlock(Vec3d movement)
    {
        if (!_profile.Movement.TracksSupportingBlock)
            return;

        if (!_onGround)
        {
            _supportingBlock = null;
            _groundWithoutBlock = false;
            return;
        }

        Aabb box = BoundingBox;
        var underside = new Aabb(box.MinX, box.MinY - 1.0E-6, box.MinZ, box.MaxX, box.MinY, box.MaxZ);
        BlockPos? found = CollisionResolver.FindSupportingBlock(_world, underside, _position, box.MinY, Body, _scratch);
        // A body that has just left the edge keeps the block it stood on before this move.
        if (found is null && !_groundWithoutBlock)
            found = CollisionResolver.FindSupportingBlock(_world, underside.Move(-movement.X, 0.0, -movement.Z), _position, box.MinY, Body, _scratch);

        _supportingBlock = found;
        _groundWithoutBlock = found is null;
    }

    /// <summary>The position of the block at a depth below the feet, in the supporting block's column when one is known.</summary>
    private BlockPos GroundPosition(double depth)
    {
        if (_supportingBlock is not { } support)
            return BlockPos.Containing(_position.X, _position.Y - depth, _position.Z);

        // Fences, walls and gates are taller than their cell, so the cell below the feet is not the one that carries the body.
        string path = _world.GetBlock(support) is { IsDefault: false } state ? state.Block.Id.Path : string.Empty;
        bool tall = path.EndsWith("_wall", StringComparison.Ordinal) || path.EndsWith("_fence_gate", StringComparison.Ordinal)
            || depth <= 0.5 && path.EndsWith("_fence", StringComparison.Ordinal);
        return tall ? support : new BlockPos(support.X, (int)Math.Floor(_position.Y - depth), support.Z);
    }

    // Edge back-off uses a thin slice of height maxUpStep just below the feet. A full block-height probe would never clear the floor block.
    private Vec3d MaybeBackOffFromEdge(Vec3d movement)
    {
        MovementRules rules = _profile.Movement;
        double maxDownStep = rules.EdgeGuardLooksOneBlockDown ? 1.0 : _conditions.StepHeight ?? PhysicsConstants.StepHeight;
        if (rules.EdgeGuardIgnoresAscent && movement.Y > 0 || !EdgeGuardHolds(maxDownStep))
            return movement;

        double step = PhysicsConstants.EdgeBackoffStep;
        double dx = movement.X;
        double dz = movement.Z;
        double stepX = Math.Sign(dx) * step;
        double stepZ = Math.Sign(dz) * step;

        while (dx != 0.0 && CanFallAtLeast(dx, 0.0, maxDownStep))
        {
            if (Math.Abs(dx) <= step)
            {
                dx = 0.0;
                break;
            }

            dx -= stepX;
        }

        while (dz != 0.0 && CanFallAtLeast(0.0, dz, maxDownStep))
        {
            if (Math.Abs(dz) <= step)
            {
                dz = 0.0;
                break;
            }

            dz -= stepZ;
        }

        while (dx != 0.0 && dz != 0.0 && CanFallAtLeast(dx, dz, maxDownStep))
        {
            if (Math.Abs(dx) <= step)
                dx = 0.0;

            else
                dx -= stepX;

            if (Math.Abs(dz) <= step)
                dz = 0.0;

            else
                dz -= stepZ;

        }

        return new Vec3d(dx, movement.Y, dz);
    }

    private bool EdgeGuardHolds(double maxDownStep)
    {
        if (!_profile.Movement.EdgeGuardHoldsInAir)
            return _onGround;

        return !_conditions.CreativeFlying && (_onGround || _fallDistance < maxDownStep && !CanFallAtLeast(0.0, 0.0, maxDownStep - _fallDistance));
    }

    /// <summary>Whether the body, offset by (dx,dz), has nothing under it for the given height.</summary>
    private bool CanFallAtLeast(double dx, double dz, double minHeight)
    {
        MovementRules rules = _profile.Movement;
        Aabb box = BoundingBox;
        double inset = rules.EdgeGuardInset;
        Aabb slice = rules.EdgeGuardTestsWholeBody
            ? box.Move(dx, -minHeight, dz)
            : new Aabb(
                box.MinX + inset + dx,
                box.MinY - minHeight - rules.EdgeGuardExtraDepth,
                box.MinZ + inset + dz,
                box.MaxX - inset + dx,
                box.MinY,
                box.MaxZ - inset + dz);
        return CollisionResolver.NoCollision(_world, slice, _position.Y, Body, _scratch);
    }

    // Blocks containing the body

    /// <summary>A box of block cells, bounds included.</summary>
    private readonly record struct CellRange(int MinX, int MinY, int MinZ, int MaxX, int MaxY, int MaxZ)
    {
        public static CellRange Of(in Aabb box, double inset) => new(
            (int)Math.Floor(box.MinX + inset),
            (int)Math.Floor(box.MinY + inset),
            (int)Math.Floor(box.MinZ + inset),
            (int)Math.Floor(box.MaxX - inset),
            (int)Math.Floor(box.MaxY - inset),
            (int)Math.Floor(box.MaxZ - inset));

        public int Min(int axis) => axis switch { 0 => MinX, 1 => MinY, _ => MinZ };

        public CellRange With(int axis, int min, int max) => axis switch
        {
            0 => this with { MinX = min, MaxX = max },
            1 => this with { MinY = min, MaxY = max },
            _ => this with { MinZ = min, MaxZ = max },
        };

        public bool Contains(int x, int y, int z) => x >= MinX && x <= MaxX && y >= MinY && y <= MaxY && z >= MinZ && z <= MaxZ;
    }

    /// <summary>Lets the block underfoot and every block the body touches act on it.</summary>
    /// <remarks>
    /// <para>Through 1.21.1 this runs inside each move and reads the cells of the final box. Later it runs once after the tick's travel and follows the move, so a fast fall still meets a block it passes completely: along the diagonal through 1.21.4, then one axis at a time.</para>
    /// <para>The scan allocates nothing. At most three legs exist, and a cell acts once even when several legs cross it.</para>
    /// </remarks>
    private void ApplyEffectsFromBlocks()
    {
        ApplySlimeStepOn();

        MovementRules rules = _profile.Movement;
        Aabb box = BoundingBox;
        CellRange end = CellRange.Of(box, rules.BlockContactInset);

        // Two corner probes implement the loaded-range gate at the granularity this seam offers.
        if (!_world.IsChunkLoaded(new BlockPos(end.MinX, end.MinY, end.MinZ))
            || !_world.IsChunkLoaded(new BlockPos(end.MaxX, end.MaxY, end.MaxZ)))
            return;

        if (rules.BlockEffectsDuringMove || _lastMove == Vec3d.Zero)
        {
            TouchCells(end, end, _position, _position, [], ascending: true);
            return;
        }

        if (rules.BlockContactSweepsDiagonally)
        {
            SweepCells(box, end);
            return;
        }

        if (_vehicle is not null)
        {
            TouchVehiclePath(box);
            return;
        }

        Span<CellRange> touched = stackalloc CellRange[3];
        int legs = 0;
        Vec3d at = _moveStart;
        Aabb legBox = box.Move(_moveStart.Subtract(_position));
        bool zFirst = Math.Abs(_lastMove.X) < Math.Abs(_lastMove.Z);
        for (int i = 0; i < 3; i++)
        {
            int axis = i == 0 ? 1 : (i == 1) == zFirst ? 2 : 0;
            double distance = _lastMove.Get(axis);
            if (distance == 0.0)
                continue;

            Vec3d step = Vec3d.Zero.With(axis, distance);
            Vec3d to = at.Add(step);
            bool wholePath = rules.BlockContactFollowsShortMoves || Math.Abs(distance) > FullBlockMove;
            CellRange target = CellRange.Of(legBox.Move(step), rules.BlockContactInset);
            CellRange cells = wholePath ? CellRange.Of(legBox.ExpandTowards(step), rules.BlockContactInset) : target;
            TouchCells(cells, target, at, to, touched[..legs], ascending: !rules.BlockContactFollowsShortMoves || axis != 1 || distance > 0.0);
            touched[legs++] = cells;
            legBox = legBox.Move(step);
            at = to;
        }
    }

    /// <summary>The length from which a move counts as crossing a whole block.</summary>
    private const double FullBlockMove = 0.9999900000002526;

    /// <summary>The length from which a diagonal sweep replaces the cells where the move ends.</summary>
    private const double SweepMinimum = 0.99999F;

    /// <summary>The number of cells after which the sweep gives up.</summary>
    private const int MaxSweptCells = 17;

    /// <summary>How far the sweep reaches past both ends of the move.</summary>
    private const double SweepMargin = 1.0E-7;

    /// <summary>Touches the cells of a straight move and then those of its final box.</summary>
    /// <remarks>The lower corner of the box walks from cell to cell. Each cell it enters contributes the cells that the box covers from there, so the cells of the starting box count only when the corner enters one of them.</remarks>
    private void SweepCells(in Aabb box, in CellRange end)
    {
        Span<CellRange> touched = stackalloc CellRange[MaxSweptCells];
        int count = 0;
        Vec3d from = _position.Subtract(_lastMove);
        if (_lastMove.LengthSqr() >= SweepMinimum * SweepMinimum)
        {
            double inset = _profile.Movement.BlockContactInset;
            var size = new Vec3d(box.MaxX - inset - (box.MinX + inset), box.MaxY - inset - (box.MinY + inset), box.MaxZ - inset - (box.MinZ + inset));
            var corner = new Vec3d(box.MinX + inset, box.MinY + inset, box.MinZ + inset);
            Vec3d margin = _lastMove.Normalize().Scale(SweepMargin);
            Vec3d start = corner.Subtract(_lastMove).Subtract(margin);
            Vec3d path = corner.Add(margin).Subtract(start);
            int x = (int)Math.Floor(start.X);
            int y = (int)Math.Floor(start.Y);
            int z = (int)Math.Floor(start.Z);
            (double stepX, double nextX) = CellSteps(start.X, path.X);
            (double stepY, double nextY) = CellSteps(start.Y, path.Y);
            (double stepZ, double nextZ) = CellSteps(start.Z, path.Z);
            for (int cell = 0; cell < MaxSweptCells && (nextX <= 1.0 || nextY <= 1.0 || nextZ <= 1.0); cell++)
            {
                if (nextX < nextY && nextX < nextZ)
                {
                    x += Math.Sign(path.X);
                    nextX += stepX;
                }
                else if (nextX >= nextY && nextY < nextZ)
                {
                    y += Math.Sign(path.Y);
                    nextY += stepY;
                }
                else
                {
                    z += Math.Sign(path.Z);
                    nextZ += stepZ;
                }

                if (EntersCell(start, path, x, y, z) is not { } hit)
                    continue;

                var cells = new CellRange(
                    x,
                    y,
                    z,
                    (int)Math.Floor(Math.Clamp(hit.X, x + inset, x + 1.0 - inset) + size.X),
                    (int)Math.Floor(Math.Clamp(hit.Y, y + inset, y + 1.0 - inset) + size.Y),
                    (int)Math.Floor(Math.Clamp(hit.Z, z + inset, z + 1.0 - inset) + size.Z));
                TouchCells(cells, cells, from, _position, touched[..count], ascending: true);
                touched[count++] = cells;
            }
        }

        TouchCells(end, end, from, _position, touched[..count], ascending: true);
    }

    /// <summary>The part of the path between two cell borders on an axis, and the part up to the first one.</summary>
    private static (double Step, double First) CellSteps(double start, double path)
    {
        if (path == 0.0)
            return (double.MaxValue, double.MaxValue);

        double step = Math.Abs(1.0 / path);
        double fraction = start - Math.Floor(start);
        return (step, step * (path > 0.0 ? 1.0 - fraction : fraction));
    }

    /// <summary>Where a path enters a cell, or null when it misses the cell or starts inside it.</summary>
    private static Vec3d? EntersCell(Vec3d start, Vec3d path, int x, int y, int z)
    {
        double first = 1.0;
        ReadOnlySpan<int> cell = [x, y, z];
        for (int axis = 0; axis < 3; axis++)
        {
            double along = path.Get(axis);
            if (Math.Abs(along) <= SweepMargin)
                continue;

            int second = (axis + 1) % 3;
            int third = (axis + 2) % 3;
            double part = (cell[axis] + (along > 0.0 ? 0.0 : 1.0) - start.Get(axis)) / along;
            if (part > 0.0 && part < first
                && Touches(start.Get(second) + part * path.Get(second), cell[second])
                && Touches(start.Get(third) + part * path.Get(third), cell[third]))
                first = part;

        }

        return first < 1.0 ? start.Add(path.Scale(first)) : null;

        static bool Touches(double value, int cell) => value > cell - SweepMargin && value < cell + 1.0 + SweepMargin;
    }

    private void TouchCells(in CellRange cells, in CellRange target, Vec3d from, Vec3d to, ReadOnlySpan<CellRange> visited, bool ascending)
    {
        bool movedFar = Math.Abs(to.Subtract(from).LengthSqr()) > FullBlockMove * FullBlockMove;
        for (int z = cells.MinZ; z <= cells.MaxZ; z++)
            for (int step = 0; step <= cells.MaxY - cells.MinY; step++)
                for (int x = cells.MinX; x <= cells.MaxX; x++)
                {
                    int y = ascending ? cells.MinY + step : cells.MaxY - step;
                    bool seen = false;
                    foreach (CellRange range in visited)
                        seen |= range.Contains(x, y, z);

                    if (seen)
                        continue;

                    var pos = new BlockPos(x, y, z);
                    BlockState state = _world.GetBlock(pos);
                    if (state.IsDefault || state.IsAir)
                        continue;

                    TouchBlock(state, pos, from, to, movedFar || target.Contains(x, y, z));
                }

    }

    /// <summary>Applies the movement effect of one block the body touches.</summary>
    private void TouchBlock(BlockState state, BlockPos pos, Vec3d from, Vec3d to, bool precise)
    {
        MovementRules rules = _profile.Movement;
        if (rules.FallDistance == FallDistanceRule.EndOfTick)
        {
            if (BreaksFall(state) && PassesThroughCell(from, to, pos))
                _fallDistance = 0.0;

            if (IsWater(state) && Math.Min(from.Y, to.Y) < pos.Y + FluidHeight(state, pos.X, pos.Y, pos.Z, water: true) - PhysicsConstants.CollisionEpsilon)
                _touchedWater = true;

        }

        switch (state.Block.Id.Path)
        {
            case "bubble_column":
                if (!_conditions.CreativeFlying && (precise || !rules.BubbleColumnNeedsPreciseContact))
                    BubbleColumnInside(state, pos);

                break;
            // The short name is the one the registries before 1.13 use.
            case "cobweb" or "web":
                MakeStuckInBlock(_conditions.HasWeaving ? PhysicsConstants.WeavingStuckSpeedMultiplier : PhysicsConstants.WebStuckSpeedMultiplier);
                break;
            case "sweet_berry_bush" when _vehicle is not { Living: false }:
                MakeStuckInBlock(PhysicsConstants.SweetBerryStuckSpeedMultiplier);
                break;
            case "powder_snow":
                TouchPowderSnow(state, pos);
                break;
            case "honey_block":
                SlideDownHoney(pos);
                break;
            case "soul_sand" when rules.SoulSandSlowsOnContact:
                _velocity = _velocity.Multiply(0.4, 1.0, 0.4);
                break;
            default:
                break;
        }
    }

    private static bool PassesThroughCell(Vec3d from, Vec3d to, BlockPos pos) =>
        to.Subtract(from).LengthSqr() >= PhysicsConstants.CollisionEpsilon
        && Math.Min(from.X, to.X) < pos.X + 1.0 && Math.Max(from.X, to.X) > pos.X
        && Math.Min(from.Y, to.Y) < pos.Y + 1.0 && Math.Max(from.Y, to.Y) > pos.Y
        && Math.Min(from.Z, to.Z) < pos.Z + 1.0 && Math.Max(from.Z, to.Z) > pos.Z;

    private void TouchPowderSnow(BlockState state, BlockPos pos)
    {
        // A body that meets the snow as a surface stands on it and is not inside.
        Aabb box = BoundingBox;
        BodyCollisionContext body = Body;
        foreach (Aabb shape in PowderSnowCollision.ShapesFor(state, [], pos.Y, box.MinY, in body))
            if (box.MinY >= pos.Y + shape.MaxY - PhysicsConstants.CollisionEpsilon)
                return;

        _inPowderSnow = true;
        if (BlockAtFeet().IsPowderSnow || _vehicle is { Living: false })
            MakeStuckInBlock(PhysicsConstants.PowderSnowStuckSpeedMultiplier);

    }

    /// <summary>Slows a fall along the side of a honey block.</summary>
    private void SlideDownHoney(BlockPos pos)
    {
        bool undoGravity = _profile.Movement.HoneySlideUndoesGravity;
        double fallSpeed = undoGravity ? _velocity.Y / PhysicsConstants.DragY + PhysicsConstants.DefaultGravity : _velocity.Y;
        if (_onGround || _position.Y > pos.Y + HoneyHeight - PhysicsConstants.CollisionEpsilon || fallSpeed >= -PhysicsConstants.DefaultGravity)
            return;

        double reach = HoneyHalfWidth + (_vehicle?.Width ?? (float)ScaledWidth(_pose, _dimensionsScale)) / 2.0F - PhysicsConstants.CollisionEpsilon;
        if (Math.Abs(pos.X + 0.5 - _position.X) <= reach && Math.Abs(pos.Z + 0.5 - _position.Z) <= reach)
            return;

        double scale = fallSpeed < -0.13 ? -HoneySlideSpeed / fallSpeed : 1.0;
        double vy = undoGravity ? (-HoneySlideSpeed - PhysicsConstants.DefaultGravity) * PhysicsConstants.DragY : -HoneySlideSpeed;
        _velocity = new Vec3d(_velocity.X * scale, vy, _velocity.Z * scale);
        _fallDistance = 0.0;
    }

    private const double HoneyHeight = 0.9375;
    private const double HoneyHalfWidth = 0.4375;
    private const double HoneySlideSpeed = 0.05;

    /// <summary>Zeroes fall distance, then arms the multiplier the next <see cref="Move(Vec3d, bool)"/> consumes.</summary>
    private void MakeStuckInBlock(Vec3d multiplier)
    {
        if (_conditions.CreativeFlying)
            return;

        _fallDistance = 0.0;
        _stuckSpeedMultiplier = multiplier;
    }

    /// <summary>Applies the lift or the pull of a bubble column.</summary>
    /// <remarks>A column over soul sand lifts and one over magma pulls down. The topmost cell, with nothing above it, acts more strongly, and only the cells below it break a fall.</remarks>
    private void BubbleColumnInside(BlockState state, BlockPos pos)
    {
        bool down = state.TryGetProperty(DragProperty, out string drag) && drag != FalseValue;
        BlockState above = _world.GetBlock(new BlockPos(pos.X, pos.Y + 1, pos.Z));
        bool atMouth = _profile.Movement.BubbleColumnMouthNeedsAir
            ? above.IsDefault || above.IsAir
            : _world.GetCollisionShapes(above).Length == 0 && !IsWater(above) && !IsLava(above);

        if (atMouth && _vehicle is { Living: false })
            return;

        double vy = (atMouth, down) switch
        {
            (true, true) => Math.Max(PhysicsConstants.BubbleColumnAboveMaxDown, _velocity.Y - PhysicsConstants.BubbleColumnDown),
            (true, false) => Math.Min(PhysicsConstants.BubbleColumnAboveMaxUp, _velocity.Y + PhysicsConstants.BubbleColumnAboveUp),
            (false, true) => Math.Max(PhysicsConstants.BubbleColumnInsideMaxDown, _velocity.Y - PhysicsConstants.BubbleColumnDown),
            (false, false) => Math.Min(PhysicsConstants.BubbleColumnInsideMaxUp, _velocity.Y + PhysicsConstants.BubbleColumnInsideUp),
        };
        _velocity = new Vec3d(_velocity.X, vy, _velocity.Z);
        if (!atMouth)
            _fallDistance = 0.0;

    }

    private const string DragProperty = "drag";

    private const string FalseValue = "false";

    private void HandleOnClimbable()
    {
        if (!_onClimbable)
            return;

        _fallDistance = 0;
        double vx = Math.Clamp(_velocity.X, -PhysicsConstants.ClimbMaxSpeed, PhysicsConstants.ClimbMaxSpeed);
        double vz = Math.Clamp(_velocity.Z, -PhysicsConstants.ClimbMaxSpeed, PhysicsConstants.ClimbMaxSpeed);
        double vy = Math.Max(_velocity.Y, -PhysicsConstants.ClimbMaxSpeed);

        // The climb clamp cancels downward motion while sneaking on a climbable block, except on scaffolding. That exception is the whole of shift-descending a scaffold. Without it the shape half removes the plates under a sneaking body. Without this exception, the clamp would suspend the body where the plate had been. The rule is stable across all scaffolding eras.
        if (vy < 0.0 && _sneaking && !_inScaffolding)
            vy = 0.0;

        _velocity = new Vec3d(vx, vy, vz);
    }

    private double GetEffectiveGravity()
    {
        double gravity = _vehicle?.Gravity ?? _conditions.Gravity ?? PhysicsConstants.DefaultGravity;
        if (_conditions.HasSlowFalling && _velocity.Y <= 0.0)
            return Math.Min(gravity, PhysicsConstants.SlowFallingCap);

        return gravity;
    }

    private float GetBlockFriction()
    {
        BlockState below = BlockBelowFeet();
        return below.IsDefault ? 0.6f : below.Friction;
    }

    private void ApplyBlockSpeedFactor()
    {
        if (_conditions.CreativeFlying || _conditions.ElytraFlying && _profile.ElytraAvailable)
            return;

        float factor = GetBlockSpeedFactor();
        if (factor != 1.0f)
            _velocity = _velocity.Multiply(factor, 1.0, factor);

    }

    private float GetBlockSpeedFactor()
    {
        BlockState here = BlockAtFeet();
        float factor = here.IsDefault ? 1.0f : here.SpeedFactor;

        BlockState below = BlockBelowFeet();
        // Open water and bubble columns hide the floor under them. A waterlogged block does not.
        if (factor == 1.0f && !IsOpenWater(here))
            factor = below.IsDefault ? 1.0f : below.SpeedFactor;

        // Interpolation is correct for both eras because the enchantment era is the special case where the efficiency can only be 0 or 1:
        //   Attribute-era calculation:
        //     factor = lerp(movementEfficiency, factor, 1.0F)
        // so lerp(1, factor, 1) == 1 is exactly 1.20.6's `return 1.0F`, and lerp(0, factor, 1) == factor is exactly its `return super`. Writing the lerp rather than `if (efficiency > 0) factor = 1` is not stylistic: a FRACTIONAL efficiency is reachable (any ADD_VALUE modifier on the attribute produces one), and the `if` would round it up into a full bypass.
        //
        // On 767+ SoulSpeedLevel is 0 and on 735-766 MovementEfficiency is 0, so the maximum below is never a blend of two live sources.
        float efficiency = Math.Max(
            _conditions.MovementEfficiency,
            _conditions.SoulSpeedLevel > 0 && IsSoulSpeedBlock(below) ? 1.0f : 0.0f);
        if (efficiency > 0.0f)
            factor += efficiency * (1.0f - factor);

        return factor;
    }

    private static bool IsOpenWater(BlockState state) =>
        !state.IsDefault && (state.IsFluid && !IsLava(state) || state.Block.Id.Path is "bubble_column");

    // The soul-speed block tag contains exactly soul sand and soul soil. UMPK has no block-tag model, so this matches by identifier, following the precedent IsSlime sets below. Both names are stable from 1.16, which is also the first version soul speed exists in, so unlike slime there is no pre-flattening spelling to carry.
    //
    // Matching the TAG and not the speed factor is the whole point. 0.4 is the only sub-unit speed factor in the game, so `factor == 0.4` cannot tell soul sand from honey - but it also silently EXCLUDES soul soil, which is in the tag at factor 1.0 and which a soul-speed wearer is genuinely boosted on.
    private static bool IsSoulSpeedBlock(BlockState state)
    {
        if (state.IsDefault)
            return false;

        string path = state.Block.Id.Path;
        return path.Equals("soul_sand", StringComparison.Ordinal)
            || path.Equals("soul_soil", StringComparison.Ordinal);
    }

    // Vanilla step on behavior: reduces horizontal speed walking on slime with small vertical speed.
    private void ApplySlimeStepOn()
    {
        if (!_onGround || _vehicle is { SlimeSlows: false })
            return;

        if (!IsSlime(_world.GetBlock(GroundPosition(EffectProbeDepth))))
            return;

        double absDeltaY = Math.Abs(_velocity.Y);
        if (absDeltaY >= 0.1 || _sneaking)
            return;

        double scale = 0.4 + absDeltaY * 0.2;
        _velocity = _velocity.Multiply(scale, 1.0, scale);
    }

    private BlockState BlockAtFeet() => _world.GetBlock(BlockPos.Containing(_position.X, _position.Y, _position.Z));

    private BlockState BlockBelowFeet() =>
        _world.GetBlock(GroundPosition(_profile.Movement.GroundProbeDepth));

    // The flattening renamed minecraft:slime to minecraft:slime_block at 1.13; 1.8-1.12.2 registries spell it the short way (legacy block registration, id 165), so the modern name alone missed every bounce and every step-on slowdown on eleven protocols. MoveHelper's own slime predicate has carried both names since it was written; this one had not.
    private static bool IsSlime(BlockState state)
    {
        if (state.IsDefault)
            return false;

        string path = state.Block.Id.Path;
        return path.Equals("slime_block", StringComparison.Ordinal) || path.Equals("slime", StringComparison.Ordinal);
    }

    private static bool MthEqual(double a, double b) => Math.Abs(a - b) < PhysicsConstants.BlockedAxisEpsilon;

    // Snapshot

    private PhysicsState Snapshot() => new()
    {
        Position = _position,
        Velocity = _velocity,
        Yaw = _yaw,
        Pitch = _pitch,
        OnGround = _onGround,
        HorizontalCollision = _horizontalCollision,
        VerticalCollision = _verticalCollision,
        FallDistance = _fallDistance,
        Pose = _pose,
        PoseDimensions = _profile.PoseDimensions == PoseDimensionsEra.ModernCrawl ? null : _profile.PoseDimensions,
        BoundingBox = BoundingBox,
        BodyDimensions = _bodyDimensions,
        DimensionsScale = _dimensionsScale,
        InWater = _inWater,
        IsUnderWater = _isUnderWater,
        InLava = _inLava,
        OnClimbable = _onClimbable,
        IsSwimming = _swimming,
        IsSprinting = _sprinting,
        IsGliding = _conditions.ElytraFlying && _profile.ElytraAvailable,
    };
}
