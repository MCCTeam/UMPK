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

    /// <summary>Whether contact follows a move of a block or more along its diagonal (1.21.2 through 1.21.4). Later it follows one axis after the other.</summary>
    internal bool BlockContactSweepsDiagonally { get; private init; }

    /// <summary>Whether a bubble column acts only on a body that ends its step in the column or moved a full block (from 1.21.10, which shares its protocol with 1.21.9).</summary>
    internal bool BubbleColumnNeedsPreciseContact { get; private init; }

    /// <summary>Whether only air above a bubble column makes a mouth (through 1.21.4). Later any cell without collision and fluid does.</summary>
    internal bool BubbleColumnMouthNeedsAir { get; private init; }

    /// <summary>Whether a honey block reads the velocity before gravity and drag (from 1.21.2).</summary>
    internal bool HoneySlideUndoesGravity => !BlockEffectsDuringMove;

    /// <summary>How fall distance accumulates.</summary>
    internal FallDistanceRule FallDistance { get; private init; }

    /// <summary>Whether a move of a block or more loses its fall distance when the feet pass through water or a block that breaks a fall (1.18.2 through 26.3).</summary>
    internal bool FallResetsAlongMove { get; private init; }

    /// <summary>How many blocks of such a move count (8 from 1.21.9).</summary>
    internal double FallResetReach { get; private init; }

    /// <summary>How a slow glide limits the fall distance.</summary>
    internal GlideFallRule GlideFall { get; private init; }

    /// <summary>What a landing bounces on.</summary>
    internal BounceRule Bounce { get; private init; }

    /// <summary>Whether a landing at exactly the speed of one tick of gravity bounces (26.2). Later it needs more.</summary>
    internal bool BouncesAtGravity { get; private init; }

    /// <summary>Whether the height of a fluid is a float (from 1.13).</summary>
    internal bool FluidHeightIsFloat { get; private init; }

    /// <summary>Whether soul sand slows a body once for each cell it overlaps (through 1.14.4). Later the block under the feet scales the velocity at the end of every move.</summary>
    internal bool SoulSandSlowsOnContact { get; private init; }

    /// <summary>How far below the feet the block that drives friction, speed and jump height lies.</summary>
    internal double GroundProbeDepth { get; private init; }

    /// <summary>Whether the nearest block that supports the body drives ground effects, and not the block under its centre (from 1.20).</summary>
    internal bool TracksSupportingBlock { get; private init; }

    /// <summary>What a body that started the tick out of water senses again after each move.</summary>
    internal FluidRecheck FluidRecheck { get; private init; }

    /// <summary>Whether a current whose summed direction is shorter than about 0.003 does not push (26.1 through 26.3). <see cref="FluidInteractionEra.Combined"/> has its own limit.</summary>
    internal bool IgnoresFaintCurrents { get; private init; }

    /// <summary>Whether a swim starts from the eye state of the previous tick (1.16 through 26.3).</summary>
    internal bool SwimStartsFromPreviousEyes { get; private init; }

    /// <summary>Whether a swim also needs water in the feet cell to start (from 1.17.1).</summary>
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

    /// <summary>Whether a held sneak key slows the input in every pose, a swim included (through 1.14.4).</summary>
    internal bool SneakKeyAlwaysSlowsInput { get; private init; }

    /// <summary>What starts and ends a sprint.</summary>
    internal SprintRule Sprint { get; private init; }

    /// <summary>Whether the sprint decision reads the eyes of the previous tick (from 1.16).</summary>
    internal bool SprintReadsPreviousEyes { get; private init; }

    /// <summary>Whether a crouching, crawling or gliding body starts a sprint by the eyes of the tick itself, while the test for shallow water still reads the previous tick (from 26.4).</summary>
    internal bool SprintExemptionReadsCurrentEyes { get; private init; }

    /// <summary>Whether a gliding body cannot start a sprint (from 1.19.4). From 1.21.5 one under water can.</summary>
    internal bool GlidePreventsSprintStart { get; private init; }

    /// <summary>Whether the item in use decides if a sprint can start (from 1.21.11). Before, every item prevents it.</summary>
    internal bool ItemDecidesSprintStart { get; private init; }

    /// <summary>Whether a wall that the body only grazes leaves the sprint on (from 1.18).</summary>
    internal bool GrazingKeepsSprint { get; private init; }

    /// <summary>How a body with leather boots climbs powder snow.</summary>
    internal PowderSnowClimbRule PowderSnowClimb { get; private init; }

    /// <summary>When the world border is part of the collision shapes around a body.</summary>
    internal BorderRule Border { get; private init; }

    /// <summary>Whether the edge guard of a sneaking body looks one block down (through 1.10.2). Later it looks as far as a step goes up.</summary>
    internal bool EdgeGuardLooksOneBlockDown { get; private init; }

    /// <summary>Whether the edge guard tests the whole body at the lower height (through 1.20.4) and not only the space below the feet.</summary>
    internal bool EdgeGuardTestsWholeBody { get; private init; }

    /// <summary>How far the space below the feet is smaller than the body on each side.</summary>
    internal double EdgeGuardInset { get; private init; }

    /// <summary>How much deeper than a step the space below the feet reaches.</summary>
    internal double EdgeGuardExtraDepth { get; private init; }

    /// <summary>Whether the edge guard also holds a body in the air that is less than a step above the ground (from 1.16.2).</summary>
    internal bool EdgeGuardHoldsInAir { get; private init; }

    /// <summary>Whether the edge guard lets go of a body that moves up (from 1.19).</summary>
    internal bool EdgeGuardIgnoresAscent { get; private init; }

    /// <summary>How a body finds the height of a step.</summary>
    internal StepRule Step { get; private init; }

    /// <summary>Whether knee-deep lava slows the vertical speed less than the horizontal one and adds the sinking of a fluid (from 1.16).</summary>
    internal bool ShallowLavaSinksLikeWater { get; private init; }

    /// <summary>How an angle selects an entry of the sine table.</summary>
    internal SineIndex SineIndex { get; private init; }

    /// <summary>Whether the look vector turns the yaw by half a circle and negates the result (through 1.12.2). The table gives a slightly different value there.</summary>
    internal bool LookTurnsHalfway { get; private init; }

    /// <summary>Whether the lift of a glide takes its cosine from the sine table (through 1.18.1).</summary>
    internal bool GlideLiftReadsSineTable { get; private init; }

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
        BlockContactSweepsDiagonally = protocol is 768 or 769,
        BubbleColumnNeedsPreciseContact = protocol >= 773,
        BubbleColumnMouthNeedsAir = protocol < 770,
        FallDistance = protocol switch
        {
            < 770 => FallDistanceRule.ExcludesLandingMove,
            < 778 => FallDistanceRule.EveryMove,
            _ => FallDistanceRule.EndOfTick,
        },
        FallResetsAlongMove = protocol is >= 758 and < 778,
        FallResetReach = protocol < 773 ? double.PositiveInfinity : 8.0,
        GlideFall = protocol switch
        {
            < 761 => GlideFallRule.SetsToOne,
            < 768 => GlideFallRule.CapsAtOne,
            _ => GlideFallRule.CapsBeforeTravel,
        },
        Bounce = protocol switch
        {
            < 335 => BounceRule.Slime,
            < 776 => BounceRule.SlimeAndBeds,
            _ => BounceRule.Restitution,
        },
        BouncesAtGravity = protocol == 776,
        FluidHeightIsFloat = protocol >= 393,
        SoulSandSlowsOnContact = protocol < 573,
        GroundProbeDepth = protocol switch
        {
            < 573 => 1.0,
            < 763 => 0.5000001,
            _ => 0.500001F,
        },
        TracksSupportingBlock = protocol >= 763,
        FluidRecheck = protocol switch
        {
            < 775 => FluidRecheck.Water,
            < 778 => FluidRecheck.WaterAndLava,
            _ => FluidRecheck.None,
        },
        IgnoresFaintCurrents = protocol is >= 775 and < 778,
        SwimStartsFromPreviousEyes = protocol is >= 735 and < 778,
        SwimStartNeedsFeetInWater = protocol >= 756,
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
        SneakKeyAlwaysSlowsInput = protocol < 573,
        Sprint = protocol switch
        {
            < 393 => SprintRule.OnFoot,
            < 485 => SprintRule.FullInput,
            < 769 => SprintRule.FullInputToStart,
            < 770 => SprintRule.NotWhileSlowed,
            < 773 => SprintRule.ForwardKey,
            _ => SprintRule.ForwardKeyOrFlight,
        },
        SprintReadsPreviousEyes = protocol >= 735,
        SprintExemptionReadsCurrentEyes = protocol >= 778,
        GlidePreventsSprintStart = protocol >= 762,
        ItemDecidesSprintStart = protocol >= 774,
        GrazingKeepsSprint = protocol >= 757,
        PowderSnowClimb = protocol switch
        {
            < 755 => PowderSnowClimbRule.None,
            < 770 => PowderSnowClimbRule.FeetCell,
            _ => PowderSnowClimbRule.PreviousContact,
        },
        Border = protocol switch
        {
            < 477 => BorderRule.StoneCells,
            < 757 => BorderRule.UnlessTouching,
            < 767 => BorderRule.WhenNear,
            _ => BorderRule.WhenNearInclusive,
        },
        EdgeGuardLooksOneBlockDown = protocol < 315,
        EdgeGuardTestsWholeBody = protocol < 766,
        EdgeGuardInset = protocol < 770 ? 0.0 : PhysicsConstants.CollisionEpsilon,
        EdgeGuardExtraDepth = protocol < 770 ? 1.0E-5F : PhysicsConstants.CollisionEpsilon,
        EdgeGuardHoldsInAir = protocol >= 751,
        EdgeGuardIgnoresAscent = protocol >= 759,
        Step = protocol switch
        {
            < 477 => StepRule.Lift,
            < 767 => StepRule.LiftThenMove,
            _ => StepRule.LowestHeight,
        },
        ShallowLavaSinksLikeWater = protocol >= 735,
        SineIndex = VanillaSineTable.IndexFor(protocol),
        LookTurnsHalfway = protocol < 393,
        GlideLiftReadsSineTable = protocol < 758,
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

/// <summary>How a glide that sinks slower than half a block a tick limits the fall distance.</summary>
internal enum GlideFallRule
{
    /// <summary>Protocols through 760: the glide sets it to 1, also when it was shorter.</summary>
    SetsToOne,

    /// <summary>Protocols 761 through 767: the glide cuts a longer one to 1.</summary>
    CapsAtOne,

    /// <summary>Protocols 768+: as <see cref="CapsAtOne"/>, before the travel, so in a fluid as well.</summary>
    CapsBeforeTravel,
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

/// <summary>What starts and ends a sprint. Hunger and a wall end it in every release.</summary>
internal enum SprintRule
{
    /// <summary>Protocols through 340: it needs at least 0.8 of the forward input, so a sneak ends it. Water does not matter.</summary>
    OnFoot,

    /// <summary>Protocols 393 through 480: as <see cref="OnFoot"/>, and water that does not cover the eyes ends it. A swim keeps it on the ground or while sneak is held, and ends it out of the water.</summary>
    FullInput,

    /// <summary>Protocols 485 through 768: as <see cref="FullInput"/>, but any forward input keeps it, and under water any starts it.</summary>
    FullInputToStart,

    /// <summary>Protocol 769: as <see cref="FullInputToStart"/>, and a crouch or a crawl ends it.</summary>
    NotWhileSlowed,

    /// <summary>Protocols 770 through 772: the forward key starts and keeps it. A crouch or a crawl prevents the start and does not end it.</summary>
    ForwardKey,

    /// <summary>Protocols 773+: as <see cref="ForwardKey"/>, and a flying body also sprints through shallow water.</summary>
    ForwardKeyOrFlight,
}

/// <summary>How a body finds the height of a step.</summary>
internal enum StepRule
{
    /// <summary>Protocols through 404: the body goes up as far as a step allows, then along, then down by the same height.</summary>
    Lift,

    /// <summary>Protocols 477 through 766: as <see cref="Lift"/>, and the way down also includes the vertical movement of the tick.</summary>
    LiftThenMove,

    /// <summary>Protocols 767+: the lowest edge of a block around the body that lets it go farther.</summary>
    LowestHeight,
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

/// <summary>When the world border is part of the collision shapes around a body.</summary>
internal enum BorderRule
{
    /// <summary>Protocols through 404: for a body that counts as inside, every cell beyond the edge is a full stone block.</summary>
    StoneCells,

    /// <summary>Protocols 477 through 756: the border shape is solid until the body itself reaches into it.</summary>
    UnlessTouching,

    /// <summary>Protocols 757 through 766: the border shape is solid for every body close to it, also from up to a block outside.</summary>
    WhenNear,

    /// <summary>Protocols 767+: as <see cref="WhenNear"/>, with the lower edges included.</summary>
    WhenNearInclusive,
}
