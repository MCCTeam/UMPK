namespace Umpk.Physics;

/// <summary>The movement rules that changed between releases and have no field in the dataset: when block effects apply, how fall distance accumulates, what bounces, and how the swim state and block faces are read.</summary>
/// <remarks>Select an instance with <see cref="ForProtocol"/>. Two instances are equal when every rule is equal, so neighbouring protocols without a movement change share one value.</remarks>
public sealed record MovementRules
{
    private MovementRules()
    {
    }

    /// <summary>Whether blocks act on the body inside each move (through 1.21.1) and not once after the tick's travel.</summary>
    internal bool BlockEffectsDuringMove { get; private init; }

    /// <summary>How far a body must reach into a cell before the cell's block acts on it.</summary>
    internal double BlockContactInset { get; private init; }

    /// <summary>Whether contact follows moves of every length (from 1.21.9). Before, a move shorter than a block touches only the cells where it ends.</summary>
    internal bool BlockContactFollowsShortMoves { get; private init; }

    /// <summary>Whether a bubble column acts only on a body that ends its step in the column or moved a full block (from 1.21.9).</summary>
    internal bool BubbleColumnNeedsPreciseContact { get; private init; }

    /// <summary>Whether only air above a bubble column makes a mouth (through 1.21.4). Later any cell without collision and fluid does.</summary>
    internal bool BubbleColumnMouthNeedsAir { get; private init; }

    /// <summary>Whether a honey block reads the velocity before gravity and drag (from 1.21.2).</summary>
    internal bool HoneySlideUndoesGravity => !BlockEffectsDuringMove;

    /// <summary>How fall distance accumulates.</summary>
    internal FallDistanceRule FallDistance { get; private init; }

    /// <summary>Whether a move of a block or more loses its fall distance when the feet pass through water or a block that breaks a fall (1.18.2 through 26.3).</summary>
    internal bool FallResetsAlongMove { get; private init; }

    /// <summary>What a landing bounces on.</summary>
    internal BounceRule Bounce { get; private init; }

    /// <summary>Whether soul sand slows a body once for each cell it overlaps (through 1.14.4). Later the block under the feet scales the velocity at the end of every move.</summary>
    internal bool SoulSandSlowsOnContact { get; private init; }

    /// <summary>How far below the feet the block that drives friction, speed and jump height lies.</summary>
    internal double GroundProbeDepth { get; private init; }

    /// <summary>Whether the nearest block that supports the body drives ground effects, and not the block under its centre (from 1.20).</summary>
    internal bool TracksSupportingBlock { get; private init; }

    /// <summary>What a body that started the tick out of water senses again after each move.</summary>
    internal FluidRecheck FluidRecheck { get; private init; }

    /// <summary>Whether a swim starts from the eye state of the previous tick (1.16 through 26.3).</summary>
    internal bool SwimStartsFromPreviousEyes { get; private init; }

    /// <summary>Whether a swim also needs water in the feet cell to start (from 1.17).</summary>
    internal bool SwimStartNeedsFeetInWater { get; private init; }

    /// <summary>How far below the eyes the water surface is tested.</summary>
    internal double EyeSampleDrop { get; private init; }

    /// <summary>Whether the lowered eye also selects the tested cell (1.16 through 1.20.4).</summary>
    internal bool EyeSampleDropMovesCell { get; private init; }

    /// <summary>Whether a source block under a full ceiling covers the eyes up to that ceiling (from 26.3).</summary>
    internal bool CeilingRaisesEyeSurface { get; private init; }

    /// <summary>Which faces hold a falling fluid against a wall.</summary>
    internal FaceSupportRule FaceSupport { get; private init; }

    /// <summary>Whether a swimming or flying body keeps its full input while sneak is held, and a low ceiling slows a body that does not hold it (from 1.14).</summary>
    internal bool PoseSelectsInputSlowdown { get; private init; }

    /// <summary>How a body with leather boots climbs powder snow.</summary>
    internal PowderSnowClimbRule PowderSnowClimb { get; private init; }

    /// <summary>The rules of the reference modern protocol, 770 (1.21.5).</summary>
    internal static MovementRules Modern { get; } = ForProtocol(770);

    /// <summary>Selects the movement rules for a session. Like the pose and cadence selectors, these have no <c>features.json</c> field.</summary>
    public static MovementRules ForProtocol(int protocol) => new()
    {
        BlockEffectsDuringMove = protocol < 768,
        BlockContactInset = protocol switch
        {
            < 761 => 0.001,
            < 768 => 1.0E-7,
            _ => 1.0E-5F,
        },
        BlockContactFollowsShortMoves = protocol >= 773,
        BubbleColumnNeedsPreciseContact = protocol >= 773,
        BubbleColumnMouthNeedsAir = protocol < 770,
        FallDistance = protocol switch
        {
            < 770 => FallDistanceRule.ExcludesLandingMove,
            < 778 => FallDistanceRule.EveryMove,
            _ => FallDistanceRule.EndOfTick,
        },
        FallResetsAlongMove = protocol is >= 758 and < 778,
        Bounce = protocol switch
        {
            < 335 => BounceRule.Slime,
            < 776 => BounceRule.SlimeAndBeds,
            _ => BounceRule.Restitution,
        },
        SoulSandSlowsOnContact = protocol < 573,
        GroundProbeDepth = protocol < 573 ? 1.0 : 0.500001F,
        TracksSupportingBlock = protocol >= 763,
        FluidRecheck = protocol switch
        {
            < 775 => FluidRecheck.Water,
            < 778 => FluidRecheck.WaterAndLava,
            _ => FluidRecheck.None,
        },
        SwimStartsFromPreviousEyes = protocol is >= 735 and < 778,
        SwimStartNeedsFeetInWater = protocol >= 755,
        EyeSampleDrop = protocol < 766 ? 0.11111111F : 0.0,
        EyeSampleDropMovesCell = protocol is >= 735 and < 766,
        CeilingRaisesEyeSurface = protocol >= 777,
        FaceSupport = protocol switch
        {
            < 335 => FaceSupportRule.Collision,
            < 477 => FaceSupportRule.SolidFaces,
            < 735 => FaceSupportRule.CollisionExceptLeaves,
            < 778 => FaceSupportRule.SupportShape,
            _ => FaceSupportRule.SupportShapeWithHoney,
        },
        PoseSelectsInputSlowdown = protocol >= 477,
        PowderSnowClimb = protocol switch
        {
            < 755 => PowderSnowClimbRule.None,
            < 770 => PowderSnowClimbRule.FeetCell,
            _ => PowderSnowClimbRule.PreviousContact,
        },
    };
}

/// <summary>How fall distance accumulates.</summary>
internal enum FallDistanceRule
{
    /// <summary>Protocols through 769: the move that lands does not add its own descent.</summary>
    ExcludesLandingMove,

    /// <summary>Protocols 770 through 777: every descending move out of water counts, the landing one included.</summary>
    EveryMove,

    /// <summary>Protocols 778+: the tick's whole descent counts once, after block contact, scaled by the fluid the body touched.</summary>
    EndOfTick,
}

/// <summary>What a landing bounces on.</summary>
internal enum BounceRule
{
    /// <summary>Protocols through 334: slime returns the whole speed.</summary>
    Slime,

    /// <summary>Protocols 335 through 775: beds return 0.66 of the speed.</summary>
    SlimeAndBeds,

    /// <summary>Protocols 776+: each block has a restitution, the bounciness attribute applies on every axis, and the bounce corrects for the part of the tick after the contact.</summary>
    Restitution,
}

/// <summary>What a body that started the tick out of water senses again after each move.</summary>
internal enum FluidRecheck
{
    /// <summary>Nothing (protocols 778+).</summary>
    None,

    /// <summary>Water and its current (protocols through 774).</summary>
    Water,

    /// <summary>Every fluid, its current and the eyes (protocols 775 through 777).</summary>
    WaterAndLava,
}

/// <summary>Which faces hold a falling fluid against a wall.</summary>
internal enum FaceSupportRule
{
    /// <summary>Protocols through 316: one collision box covers the face.</summary>
    Collision,

    /// <summary>Protocols 335 through 404: as <see cref="Collision"/>, without leaves, glass and the other blocks a piston base does not attach to.</summary>
    SolidFaces,

    /// <summary>Protocols 477 through 578: the collision shape covers the face, and leaves never do.</summary>
    CollisionExceptLeaves,

    /// <summary>Protocols 735 through 777: the block support shape, which is full for soul sand, mud and eight snow layers.</summary>
    SupportShape,

    /// <summary>Protocols 778+: the support shape of honey is full as well.</summary>
    SupportShapeWithHoney,
}

/// <summary>How a body with leather boots climbs powder snow.</summary>
internal enum PowderSnowClimbRule
{
    /// <summary>Protocols through 754: there is no powder snow.</summary>
    None,

    /// <summary>Protocols 755 through 769: the feet cell holds powder snow after the move.</summary>
    FeetCell,

    /// <summary>Protocols 770+: the body touched powder snow in the previous tick.</summary>
    PreviousContact,
}
