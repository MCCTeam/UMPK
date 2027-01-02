using Umpk.Game.Blocks;
using Umpk.Geometry;

namespace Umpk.Physics;

/// <summary>Where a boat is, which selects its buoyancy and its drag.</summary>
internal enum BoatStatus
{
    /// <summary>The boat floats.</summary>
    InWater,

    /// <summary>Still water covers the boat.</summary>
    UnderWater,

    /// <summary>Flowing water covers the boat.</summary>
    UnderFlowingWater,

    /// <summary>The boat stands on blocks.</summary>
    OnLand,

    /// <summary>The boat touches neither water nor ground.</summary>
    InAir,
}

/// <summary>The boat rules that changed between releases.</summary>
/// <param name="ChecksRoomToSurface">Whether a boat that fell into water rises to the surface only where it has room there (from 1.21).</param>
/// <param name="ReadsFallSpeedAfterMove">Whether the fall speed that finds the surface is the one left after the move and its block contact (from 26.4).</param>
/// <param name="BubbleEventsMoveBoat">Whether the server's bubble column events change the speed of a boat that this side steers (from 26.3). Before, only the server's own copy of the boat changed, and it follows the rider.</param>
/// <param name="SkipsTinyMoves">See <see cref="VehicleBody.SkipsTinyMoves"/>.</param>
/// <param name="StopsTinySteps">See <see cref="VehicleBody.StopsTinySteps"/>.</param>
/// <param name="LavaCurrentsPush">See <see cref="VehicleBody.LavaCurrentsPush"/>.</param>
/// <param name="SlimeSlows">See <see cref="VehicleBody.SlimeSlows"/>.</param>
/// <param name="SineIndex">How an angle selects a sine.</param>
internal readonly record struct BoatRules(bool ChecksRoomToSurface, bool ReadsFallSpeedAfterMove, bool BubbleEventsMoveBoat, bool SkipsTinyMoves, bool StopsTinySteps, bool LavaCurrentsPush, bool SlimeSlows, SineIndex SineIndex)
{
    public static BoatRules ForProtocol(int protocol) => new(
        protocol >= 767,
        protocol >= 778,
        protocol >= 777,
        protocol < 768,
        protocol < 757,
        protocol >= 735,
        protocol >= 573,
        VanillaSineTable.IndexFor(protocol));

    /// <summary>The velocity after the server announced that a bubble column pulled the boat down or threw it up.</summary>
    public Vec3d AfterBubbleColumn(Vec3d velocity, bool dragsDown) =>
        BubbleEventsMoveBoat ? new Vec3d(velocity.X, dragsDown ? velocity.Y - 0.7 : 0.6, velocity.Z) : velocity;
}

/// <summary>A vehicle whose movement this side simulates.</summary>
internal interface ISteeredBody
{
    /// <summary>The position.</summary>
    Vec3d Position { get; }

    /// <summary>The velocity.</summary>
    Vec3d Velocity { get; }

    /// <summary>The heading in degrees.</summary>
    float Yaw { get; }

    /// <summary>Whether the vehicle stands on a surface.</summary>
    bool OnGround { get; }

    /// <summary>Starts a ride at rest.</summary>
    void Reset(Vec3d position, float yaw);

    /// <summary>Puts the vehicle where the server says it is. Its speed stays.</summary>
    void Correct(Vec3d position, float yaw);

    /// <summary>Replaces the velocity.</summary>
    void SetVelocity(Vec3d velocity);
}

/// <summary>The movement of a boat or raft that the local player steers. Collision, currents and block contact come from <see cref="PlayerPhysics"/>; buoyancy, drag and paddling are here.</summary>
internal sealed class BoatPhysics : ISteeredBody
{
    /// <summary>The width of every boat and raft.</summary>
    public const float Width = 1.375F;

    /// <summary>The height of every boat and raft.</summary>
    public const float Height = 0.5625F;

    private const double Gravity = 0.04;
    private const float DegreesToRadians = (float)(Math.PI / 180.0);

    private static readonly VehicleBody Hull = new()
    {
        Width = Width,
        Height = Height,
        StepHeight = 0F,
        Gravity = Gravity,
        Living = false,
        AirDrag = 1F,
    };

    private readonly IPhysicsWorldView _world;
    private readonly PlayerPhysics _body;
    private readonly BoatRules _rules;
    private readonly ColliderBuffer _scratch = new();

    private MovementInput _keys;
    private double _waterLevel;
    private double _fallSpeed;
    private float _landFriction;

    /// <summary>Creates a boat over a world view.</summary>
    public BoatPhysics(IPhysicsWorldView world, PhysicsProfile profile, BoatRules rules)
    {
        _world = world;
        _rules = rules;
        _body = new PlayerPhysics(world, profile);
        _body.BecomeVehicle(Hull with
        {
            SkipsTinyMoves = rules.SkipsTinyMoves,
            StopsTinySteps = rules.StopsTinySteps,
            LavaCurrentsPush = rules.LavaCurrentsPush,
            SlimeSlows = rules.SlimeSlows,
        });
    }

    /// <summary>The position of the boat.</summary>
    public Vec3d Position => _body.State.Position;

    /// <summary>The velocity of the boat.</summary>
    public Vec3d Velocity => _body.Velocity;

    /// <summary>The heading in degrees.</summary>
    public float Yaw { get; private set; }

    /// <summary>The degrees the boat turned in the last tick. The rider turns with it.</summary>
    public float Turn { get; private set; }

    /// <summary>Whether the boat stands on a surface.</summary>
    public bool OnGround => _body.OnGround;

    /// <summary>Where the boat is.</summary>
    public BoatStatus Status { get; private set; }

    /// <summary>Whether the first paddle moves.</summary>
    public bool LeftPaddle { get; private set; }

    /// <summary>Whether the second paddle moves.</summary>
    public bool RightPaddle { get; private set; }

    /// <summary>Starts a ride at rest.</summary>
    public void Reset(Vec3d position, float yaw)
    {
        _body.Reset(position, yaw, 0F);
        Yaw = yaw;
        Turn = 0F;
        LeftPaddle = RightPaddle = false;
        _keys = default;
        _fallSpeed = 0.0;
        _landFriction = 0F;
        Status = ReadStatus();
    }

    /// <summary>Puts the boat where the server says it is. Its speed stays.</summary>
    public void Correct(Vec3d position, float yaw)
    {
        _body.PlaceVehicle(position);
        Yaw = yaw;
    }

    /// <summary>Replaces the velocity.</summary>
    public void SetVelocity(Vec3d velocity) => _body.SetVelocity(velocity);

    /// <summary>Sets whether lava flows as fast as in the Nether.</summary>
    public void SetUltraWarm(bool ultraWarm) => _body.SetConditions(_body.Conditions with { UltraWarmDimension = ultraWarm });

    /// <summary>Runs one tick. The keys reach the boat after it moved, so they act in the next tick.</summary>
    public void Step(in MovementInput keys)
    {
        BoatStatus before = Status;
        Status = ReadStatus();
        _body.BeginVehicleTick();
        Float(before);
        Paddle(_keys);
        double startSpeed = _body.MoveVehicle();
        _body.TouchBlocksAfterMove();
        _fallSpeed = _rules.ReadsFallSpeedAfterMove ? _body.Velocity.Y : startSpeed;
        _body.TouchBlocksAgain();
        _body.EndVehicleTick();
        _keys = keys;
    }

    private void Float(BoatStatus before)
    {
        Aabb box = _body.Bounds;
        if (before == BoatStatus.InAir && Status is not (BoatStatus.InAir or BoatStatus.OnLand))
        {
            _waterLevel = box.MaxY;
            double target = SurfaceAbove() - Height + 0.101;
            if (!_rules.ChecksRoomToSurface || HasRoomAt(box.Move(0.0, target - box.MinY, 0.0)))
            {
                Vec3d position = Position;
                _body.PlaceVehicle(new Vec3d(position.X, target, position.Z));
                _body.SetVelocity(_body.Velocity.Multiply(1.0, 0.0, 1.0));
                _fallSpeed = 0.0;
            }

            Status = BoatStatus.InWater;
            return;
        }

        double lift = 0.0;
        double sink = Gravity;
        float drag = 0.9F;
        switch (Status)
        {
            case BoatStatus.InWater:
                lift = (_waterLevel - box.MinY) / Height;
                break;
            case BoatStatus.UnderFlowingWater:
                sink = 7.0E-4;
                break;
            case BoatStatus.UnderWater:
                lift = 0.01F;
                drag = 0.45F;
                break;
            case BoatStatus.OnLand:
                drag = _landFriction;
                _landFriction /= 2F;
                break;
            default:
                break;
        }

        Vec3d velocity = _body.Velocity;
        double vy = velocity.Y - sink;
        Turn *= drag;
        if (lift > 0.0)
            vy = (vy + lift * (Gravity / 0.65)) * 0.75;

        _body.SetVelocity(new Vec3d(velocity.X * drag, vy, velocity.Z * drag));
    }

    private void Paddle(in MovementInput keys)
    {
        if (keys.Left)
            Turn--;

        if (keys.Right)
            Turn++;

        float power = 0F;
        if (keys.Right != keys.Left && !keys.Forward && !keys.Back)
            power += 0.005F;

        Yaw += Turn;
        if (keys.Forward)
            power += 0.04F;

        if (keys.Back)
            power -= 0.005F;

        float sin = VanillaSineTable.SinCos(-Yaw * DegreesToRadians, _rules.SineIndex).Sin;
        float cos = VanillaSineTable.SinCos(Yaw * DegreesToRadians, _rules.SineIndex).Cos;
        _body.SetVelocity(_body.Velocity.Add(sin * power, 0.0, cos * power));
        LeftPaddle = keys.Right && !keys.Left || keys.Forward;
        RightPaddle = keys.Left && !keys.Right || keys.Forward;
    }

    private bool HasRoomAt(in Aabb box) =>
        CollisionResolver.NoCollision(_world, box, box.MinY, BodyCollisionContext.Neutral, _scratch);

    private BoatStatus ReadStatus()
    {
        Aabb box = _body.Bounds;
        if (ReadCover(box) is { } covered)
        {
            _waterLevel = box.MaxY;
            return covered;
        }

        if (Floats(box))
            return BoatStatus.InWater;

        float friction = GroundFriction(box);
        if (!(friction > 0F))
            return BoatStatus.InAir;

        _landFriction = friction;
        return BoatStatus.OnLand;
    }

    private BoatStatus? ReadCover(in Aabb box)
    {
        double top = box.MaxY + 0.001;
        bool covered = false;
        foreach (BlockPos pos in Cells(box, box.MaxY, top))
        {
            if (PlayerPhysics.WaterHeightInCell(_world, pos) is not { } height || top >= pos.Y + height)
                continue;

            if (!PlayerPhysics.IsWaterSource(_world.GetBlock(pos)))
                return BoatStatus.UnderFlowingWater;

            covered = true;
        }

        return covered ? BoatStatus.UnderWater : null;
    }

    private bool Floats(in Aabb box)
    {
        bool floats = false;
        _waterLevel = -double.MaxValue;
        foreach (BlockPos pos in Cells(box, box.MinY, box.MinY + 0.001))
        {
            if (PlayerPhysics.WaterHeightInCell(_world, pos) is not { } height)
                continue;

            float surface = pos.Y + height;
            _waterLevel = Math.Max(surface, _waterLevel);
            floats |= box.MinY < surface;
        }

        return floats;
    }

    /// <summary>The height of the first open water surface between the top of the boat and where its top was before it fell.</summary>
    private float SurfaceAbove()
    {
        Aabb box = _body.Bounds;
        int end = (int)Math.Ceiling(box.MaxY - _fallSpeed);
        for (int y = (int)Math.Floor(box.MaxY); y < end; y++)
        {
            float height = 0F;
            foreach (BlockPos pos in Cells(box, y, y + 1))
                height = Math.Max(height, PlayerPhysics.WaterHeightInCell(_world, pos) ?? 0F);

            if (height < 1F)
                return y + height;
        }

        return end + 1;
    }

    /// <summary>The mean friction of the blocks that carry the boat, or NaN when none does.</summary>
    private float GroundFriction(in Aabb box)
    {
        var sole = new Aabb(box.MinX, box.MinY - 0.001, box.MinZ, box.MaxX, box.MinY, box.MaxZ);
        int x0 = (int)Math.Floor(sole.MinX) - 1;
        int x1 = (int)Math.Ceiling(sole.MaxX) + 1;
        int y0 = (int)Math.Floor(sole.MinY) - 1;
        int y1 = (int)Math.Ceiling(sole.MaxY) + 1;
        int z0 = (int)Math.Floor(sole.MinZ) - 1;
        int z1 = (int)Math.Ceiling(sole.MaxZ) + 1;
        float sum = 0F;
        int count = 0;
        for (int x = x0; x < x1; x++)
            for (int z = z0; z < z1; z++)
            {
                int edges = (x != x0 && x != x1 - 1 ? 0 : 1) + (z != z0 && z != z1 - 1 ? 0 : 1);
                if (edges == 2)
                    continue;

                for (int y = y0; y < y1; y++)
                {
                    if (edges > 0 && (y == y0 || y == y1 - 1))
                        continue;

                    BlockState state = _world.GetBlock(new BlockPos(x, y, z));
                    if (state.IsDefault || IsLilyPad(state) || !Carries(state, x, y, z, sole))
                        continue;

                    sum += state.Friction;
                    count++;
                }
            }

        return sum / count;
    }

    // The registries before 1.13 name the block waterlily.
    private static bool IsLilyPad(BlockState state) => state.Block.Id.Path is "lily_pad" or "waterlily";

    private bool Carries(BlockState state, int x, int y, int z, in Aabb sole)
    {
        foreach (Aabb shape in _world.GetCollisionShapes(state))
            if (shape.Move(x, y, z).Intersects(sole.Deflate(Overlap, Overlap, Overlap)))
                return true;

        return false;
    }

    /// <summary>The smallest overlap that counts as contact.</summary>
    private const double Overlap = 1.0E-7;

    private static IEnumerable<BlockPos> Cells(Aabb box, double fromY, double toY)
    {
        int x1 = (int)Math.Ceiling(box.MaxX);
        int y1 = (int)Math.Ceiling(toY);
        int z1 = (int)Math.Ceiling(box.MaxZ);
        for (int x = (int)Math.Floor(box.MinX); x < x1; x++)
            for (int y = (int)Math.Floor(fromY); y < y1; y++)
                for (int z = (int)Math.Floor(box.MinZ); z < z1; z++)
                    yield return new BlockPos(x, y, z);

    }
}
