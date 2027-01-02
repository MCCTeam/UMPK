using Umpk.Game.Blocks;
using Umpk.Geometry;

namespace Umpk.Physics;

/// <summary>The body of an entity that the local player steers. Its environment, collision, bounce and block contact are the player's own step with these values.</summary>
internal sealed record VehicleBody
{
    /// <summary>The width of the box.</summary>
    public required float Width { get; init; }

    /// <summary>The height of the box.</summary>
    public required float Height { get; init; }

    /// <summary>The highest edge the body walks up.</summary>
    public required float StepHeight { get; init; }

    /// <summary>The vertical speed the body loses per tick.</summary>
    public required double Gravity { get; init; }

    /// <summary>Whether the entity is alive. A boat is not: berry bushes do not hold it, powder snow always does, and it bounces less.</summary>
    public required bool Living { get; init; }

    /// <summary>The drag that a bounce corrects for, or null for the one of a living body.</summary>
    public float? AirDrag { get; init; }

    /// <summary>Whether a move shorter than about 0.0003 blocks leaves the body where it is (through 1.21.1).</summary>
    public bool SkipsTinyMoves { get; init; }

    /// <summary>Whether a step along one axis that is shorter than the collision margin counts as blocked even in free space (through 1.17.1).</summary>
    public bool StopsTinySteps { get; init; }

    /// <summary>Whether flowing lava pushes the body (from 1.16).</summary>
    public bool LavaCurrentsPush { get; init; } = true;

    /// <summary>Whether the body is in lava when its box reaches a lava block below its surface after a move, and not when it dips into the lava at the start of a tick (1.16 and 1.16.1).</summary>
    public bool FeelsLavaByTouch { get; init; }

    /// <summary>Whether the body senses the fluids again after each move, for the releases that do so.</summary>
    public bool SensesFluidsAfterMove { get; init; } = true;

    /// <summary>Whether a slime block slows the body that stands on it. Through 1.14.4 only an entity that makes step sounds is slowed.</summary>
    public bool SlimeSlows { get; init; } = true;

    /// <summary>The horizontal drag in water.</summary>
    public float WaterDrag { get; init; } = PhysicsConstants.WaterSlowDown;

    /// <summary>Whether the body rises in water that is deep enough to swim in (from 1.21.11, for the animals that the game lists).</summary>
    public bool FloatsInWater { get; init; }

    /// <summary>Whether lava carries the body, as it does a strider.</summary>
    public bool StandsOnLava { get; init; }

    /// <summary>Whether water and lava flow past the body without a push.</summary>
    public bool IgnoresCurrents { get; init; }

    /// <summary>How an angle selects a sine.</summary>
    public SineIndex SineIndex { get; init; }

    internal Aabb BoxAt(Vec3d position) => Aabb.OfSize(position.X, position.Y, position.Z, Width, Height);
}

public sealed partial class PlayerPhysics
{
    /// <summary>The share of a bounce that a body without life keeps.</summary>
    private const double LifelessBounce = 0.8;

    private VehicleBody? _vehicle;
    private float _vehicleAirSpeed;
    private bool _touchedLava;

    private double BounceShare => _vehicle is { Living: false } ? LifelessBounce : 1.0;

    /// <summary>Gives the engine the body of a vehicle. <see cref="Step"/> keeps the rules of a player and is not for such a body.</summary>
    internal void BecomeVehicle(VehicleBody body) => _vehicle = body;

    /// <summary>The velocity the next move starts from.</summary>
    internal Vec3d Velocity => _velocity;

    /// <summary>Whether the last move ended on a surface.</summary>
    internal bool OnGround => _onGround;

    /// <summary>Takes over whether the vehicle stood on a surface before this side moved it.</summary>
    internal void SetVehicleOnGround(bool onGround) => _onGround = onGround;

    /// <summary>The bounds at the current position.</summary>
    internal Aabb Bounds => BoundingBox;

    /// <summary>Places the body and keeps its velocity and contacts.</summary>
    internal void PlaceVehicle(Vec3d position) => _position = position;

    /// <summary>Senses the fluids around a vehicle and lets their currents push it.</summary>
    internal void BeginVehicleTick()
    {
        bool touchedLava = _touchedLava;
        UpdateEnvironment();
        if (_vehicle is { FeelsLavaByTouch: true })
            _inLava = touchedLava;
    }

    /// <summary>Moves a vehicle by its velocity.</summary>
    /// <returns>The vertical speed the move started with, which is zero for a body that a block held.</returns>
    internal double MoveVehicle()
    {
        double speed = _stuckSpeedMultiplier.LengthSqr() > 1.0E-7 ? 0.0 : _velocity.Y;
        Move(_velocity);
        return speed;
    }

    /// <summary>Slows a ridden animal as the releases do that treat the client's copy as remote, and stops each axis that moves slower than the game keeps.</summary>
    internal void SettleMountVelocity(bool damped)
    {
        Vec3d velocity = damped ? _velocity.Scale(0.98) : _velocity;
        _velocity = new Vec3d(StopSlow(velocity.X), StopSlow(velocity.Y), StopSlow(velocity.Z));

        static double StopSlow(double speed) => Math.Abs(speed) < PhysicsConstants.AxisVelocityThreshold ? 0.0 : speed;
    }

    /// <summary>Throws a ridden animal up, and ahead when it walks forward.</summary>
    internal void JumpWithRider(double strength, float charge, float yaw, bool forward)
    {
        _velocity = new Vec3d(_velocity.X, JumpLift(strength, charge), _velocity.Z);
        if (!forward)
            return;

        (float sin, float cos) = VanillaSineTable.SinCos(yaw * (float)(Math.PI / 180.0), _vehicle!.SineIndex);
        _velocity = _velocity.Add(-0.4F * sin * charge, 0.0, 0.4F * cos * charge);
    }

    /// <summary>Runs the travel step of a ridden animal.</summary>
    internal void TravelWithRider(Vec3d input, float yaw, float speed, float airSpeed)
    {
        _yaw = yaw;
        _conditions = _conditions with { BaseMovementSpeedAttribute = speed };
        _vehicleAirSpeed = airSpeed;
        bool inWater = _inWater;
        if (_vehicle is { StandsOnLava: true } && IsLava(BlockAtFeet()))
        {
            TravelInAir(input);
            return;
        }

        Travel(input);
        if (inWater && _vehicle is { FloatsInWater: true } && _waterHeight > PhysicsConstants.FluidJumpThreshold)
            _velocity = _velocity.Add(0.0, PhysicsConstants.FluidJumpImpulse, 0.0);

    }

    /// <summary>Moves a ridden animal that swims or flies where it looks: no gravity, and the same drag along every axis.</summary>
    internal void GlideWithRider(Vec3d input, float yaw, float speed, double drag)
    {
        _yaw = yaw;
        MoveRelative(speed, input);
        Move(_velocity);
        _velocity = _velocity.Scale(drag);
    }

    /// <summary>Whether the body touched water when its tick began.</summary>
    internal bool InWater => _inWater;

    /// <summary>Whether the body touched lava when its tick began.</summary>
    internal bool InLava => _inLava;

    /// <summary>The share of its speed that the ground leaves to the body.</summary>
    internal float GroundSpeedFactor => GetBlockSpeedFactor();

    /// <summary>The direction of a look.</summary>
    internal Vec3d Look(float yaw, float pitch) => LookAngle(yaw, pitch);

    /// <summary>The upward speed of a jump with this strength.</summary>
    internal double JumpLift(double strength, float charge)
    {
        double lift = strength * charge * GetBlockJumpFactor();
        return _conditions.HasJumpBoost ? lift + PhysicsConstants.JumpBoostPerLevel * (_conditions.JumpBoostAmplifier + 1) : lift;
    }

    /// <summary>Whether a strider is warm here: it is in lava, or the block a fifth of a block below its feet is lava.</summary>
    internal bool IsWarmedByLava() =>
        _lavaHeight > 0.0 || IsLava(BlockAtFeet()) || IsLava(_world.GetBlock(GroundPosition(EffectProbeDepth)));

    /// <summary>Lets lava carry a strider after its move: it stands on the surface, or rises to it.</summary>
    internal void RiseInLava()
    {
        if (_vehicle is { FeelsLavaByTouch: true })
            _inLava = _touchedLava = TouchesLavaCell();

        if (!_inLava)
            return;

        if (LavaCollision.Carries(_world, BlockPos.Containing(_position.X, _position.Y, _position.Z), _position.Y))
            _onGround = true;
        else
            _velocity = _velocity.Scale(0.5).Add(0.0, 0.05, 0.0);
    }

    private bool TouchesLavaCell()
    {
        CellRange cells = CellRange.Of(BoundingBox, _profile.Movement.BlockContactInset);
        for (int x = cells.MinX; x <= cells.MaxX; x++)
            for (int y = cells.MinY; y <= cells.MaxY; y++)
                for (int z = cells.MinZ; z <= cells.MaxZ; z++)
                {
                    BlockState state = _world.GetBlock(new BlockPos(x, y, z));
                    if (IsLava(state) && _position.Y < (float)(y + FluidHeight(state, x, y, z, water: false)))
                        return true;
                }

        return false;
    }

    /// <summary>Whether a body that is out of water senses the fluids again after this move. A strider in lava does not.</summary>
    private bool SensesFluidsAgain => _vehicle is not { Living: false } and not { SensesFluidsAfterMove: false } && !(_vehicle is { StandsOnLava: true } && _inLava);

    /// <summary>Lets the blocks on the way of the last move act on a vehicle, for releases that do this after the move.</summary>
    internal void TouchBlocksAfterMove()
    {
        if (!_profile.Movement.BlockEffectsDuringMove)
            ApplyEffectsFromBlocks();

    }

    /// <summary>Lets the blocks around a vehicle act on it a second time in the same tick, as a boat does.</summary>
    internal void TouchBlocksAgain()
    {
        if (!_profile.Movement.BlockEffectsDuringMove)
        {
            Vec3d move = _lastMove;
            if (move.LengthSqr() < FullBlockMove * FullBlockMove)
                _lastMove = Vec3d.Zero;

            ApplyEffectsFromBlocks();
            _lastMove = move;
            return;
        }

        CellRange cells = CellRange.Of(BoundingBox, _profile.Movement.BlockContactInset);
        TouchCells(cells, cells, _position, _position, [], ascending: true);
    }

    /// <summary>Touches the blocks along the move of a vehicle, one axis at a time.</summary>
    /// <remarks>
    /// <para>A vehicle covers several block columns, so the order of the cells decides its speed at the mouth of a bubble column: a cell below the mouth caps the speed that the mouth gave.</para>
    /// <para>From 1.21.9 the cells follow in layers from the start of the move. Before, a move shorter than a block touches only the cells where it ends, and a longer one the cells that its lower corner enters.</para>
    /// </remarks>
    private void TouchVehiclePath(in Aabb box)
    {
        MovementRules rules = _profile.Movement;
        double inset = rules.BlockContactInset;
        Span<CellRange> touched = stackalloc CellRange[3 * (MaxCellsPerLeg + 1)];
        int count = 0;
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
            CellRange start = CellRange.Of(legBox, inset);
            CellRange target = CellRange.Of(legBox.Move(step), inset);
            if (rules.BlockContactFollowsShortMoves && Math.Abs(distance) >= ShortestPath)
            {
                CellRange whole = CellRange.Of(legBox.ExpandTowards(step), inset);
                bool ascending = axis != 1 || distance > 0.0;
                if (axis != 1)
                {
                    TouchLayers(start, target, at, to, touched[..count], ascending);
                    touched[count++] = start;
                }

                TouchLayers(whole, target, at, to, touched[..count], ascending);
                touched[count++] = whole;
            }
            else
            {
                if (!rules.BlockContactFollowsShortMoves && Math.Abs(distance) > FullBlockMove)
                {
                    int direction = Math.Sign(distance);
                    int first = start.Min(axis) + direction;
                    int last = target.Min(axis);
                    double size = Vec3d.Zero.With(0, legBox.MaxX - legBox.MinX).With(1, legBox.MaxY - legBox.MinY).With(2, legBox.MaxZ - legBox.MinZ).Get(axis) - 2.0 * inset;
                    for (int cell = first, entered = 0; (last - cell) * direction >= 0 && entered < MaxCellsPerLeg - 1; cell += direction, entered++)
                    {
                        double entry = direction > 0 ? cell + inset : cell + 1.0 - inset;
                        CellRange cells = start.With(axis, cell, (int)Math.Floor(entry + size));
                        TouchCells(cells, target, at, to, touched[..count], ascending: true);
                        touched[count++] = cells;
                    }
                }

                TouchCells(target, target, at, to, touched[..count], ascending: true);
                touched[count++] = target;
            }

            legBox = legBox.Move(step);
            at = to;
        }
    }

    private void TouchLayers(in CellRange cells, in CellRange target, Vec3d from, Vec3d to, ReadOnlySpan<CellRange> visited, bool ascending)
    {
        for (int step = 0; step <= cells.MaxY - cells.MinY; step++)
        {
            int y = ascending ? cells.MinY + step : cells.MaxY - step;
            TouchCells(cells with { MinY = y, MaxY = y }, target, from, to, visited, ascending);
        }
    }

    /// <summary>The length below which a move has no path.</summary>
    private const double ShortestPath = 1.0E-5F;

    private const int MaxCellsPerLeg = 17;

    /// <summary>Closes the tick of a vehicle.</summary>
    internal void EndVehicleTick()
    {
        if (_profile.Movement.FallDistance == FallDistanceRule.EndOfTick)
            SettleFallDistance();

        _movedY = 0.0;
        _lastMove = Vec3d.Zero;
        _bouncedThisTick = false;
    }

    /// <summary>The height of the water in one cell, or null when the cell holds none.</summary>
    internal static float? WaterHeightInCell(IPhysicsWorldView world, BlockPos pos)
    {
        BlockState state = world.GetBlock(pos);
        if (!IsWater(state))
            return null;

        return IsWater(world.GetBlock(new BlockPos(pos.X, pos.Y + 1, pos.Z))) ? 1F : (float)FluidOwnHeight(state);
    }

    /// <summary>Whether the water of a cell is a source.</summary>
    internal static bool IsWaterSource(BlockState state) => IsSource(state);

    private static Vec3d StopTinySteps(Vec3d step) => new(
        Math.Abs(step.X) < PhysicsConstants.CollisionEpsilon ? 0.0 : step.X,
        Math.Abs(step.Y) < PhysicsConstants.CollisionEpsilon ? 0.0 : step.Y,
        Math.Abs(step.Z) < PhysicsConstants.CollisionEpsilon ? 0.0 : step.Z);

    /// <summary>The direction of an accumulated current. A player gets the mean of the cells, every other body the plain direction.</summary>
    private Vec3d MeanCurrent(Vec3d accumulated, int cells) => _vehicle is null ? accumulated.Scale(1.0 / cells) : accumulated.Normalize();
}
