using Umpk.Client.State;
using Umpk.Game.Players;
using Umpk.Game.Registries;

namespace Umpk.Client.Actions;

/// <summary>Client-side block input boundaries established by the matching vanilla client artifacts.</summary>
internal readonly record struct BlockInteractionProfile(bool InitialSwingBeforeStart, bool InstantBreakUsesAbilities, bool ExponentialMiningFatigue, bool HasDestroyDirectionAction, bool ItemToolComponents, bool UseSwingIsLocal, bool VoxelPlacementObstruction, bool DiscardThinObstructionShapes, bool SpectatorUseSwings, bool ChargedPiercingAttack, bool TeleportStopsDestroying, bool PrechecksBlockItemPlacement)
{
    private const int OffHandIntroduced = 107;
    private const int InstantBuildCriterionIntroduced = 770;
    private const int ExponentialMiningFatigueIntroduced = 777;
    private const int DestroyDirectionActionIntroduced = 777;
    private const int CancelUseActionIntroduced = 778;
    private const int ItemToolComponentIntroduced = 766;
    private const int NamedMiningEnchantmentsIntroduced = 393;
    private const int NbtMiningEnchantmentLevelClampIntroduced = 573;
    private const int LocalPredictedUseSwingIntroduced = 777;
    private const int VoxelPlacementObstructionIntroduced = 393;
    private const int ItemBlockPlacementPrecheckRemoved = 393;
    private const int EmptyThinShapesIntroduced = 755;
    private const int SpectatorConsumeResultIntroduced = 768;
    private const int ChargedPiercingAttackIntroduced = 774;
    private const int TeleportStopsDestroyingIntroduced = 777;

    public BlockRayClipModel ProjectedOutlineClipModel { get; init; }

    public bool AirUsePublishesPosition { get; init; }

    /// <summary>26.4 inserts CANCEL_USE_ITEM after RELEASE_USE_ITEM, which moves the actions after it by one.</summary>
    public bool HasCancelUseAction { get; init; }

    /// <summary>Whether the client removes a dropped item from its own inventory (from 1.14).</summary>
    public bool PredictsDrop { get; init; }

    /// <summary>Whether a drop sends an arm swing (1.15 through 26.2). Later the swing is local.</summary>
    public bool DropSendsSwing { get; init; }

    public bool PredictCreativeStoneRemoval { get; init; }

    public MiningEnchantmentFormat MiningEnchantments { get; init; }

    public static BlockInteractionProfile ForProtocol(int protocol)
        => new(protocol < OffHandIntroduced, protocol >= InstantBuildCriterionIntroduced, protocol >= ExponentialMiningFatigueIntroduced, protocol >= DestroyDirectionActionIntroduced, protocol >= ItemToolComponentIntroduced, protocol >= LocalPredictedUseSwingIntroduced, protocol >= VoxelPlacementObstructionIntroduced, protocol >= EmptyThinShapesIntroduced, protocol < SpectatorConsumeResultIntroduced, protocol >= ChargedPiercingAttackIntroduced, protocol >= TeleportStopsDestroyingIntroduced, protocol < ItemBlockPlacementPrecheckRemoved)
        {
            HasCancelUseAction = protocol >= CancelUseActionIntroduced,
            PredictsDrop = protocol >= 477,
            DropSendsSwing = protocol is >= 573 and < DestroyDirectionActionIntroduced,
            PredictCreativeStoneRemoval = protocol is 766 or 769,
            MiningEnchantments = protocol < NamedMiningEnchantmentsIntroduced ? MiningEnchantmentFormat.NumericShortNbt : protocol < NbtMiningEnchantmentLevelClampIntroduced ? MiningEnchantmentFormat.NamedIntNbt : protocol < ItemToolComponentIntroduced ? MiningEnchantmentFormat.ClampedNamedIntNbt : MiningEnchantmentFormat.Components,
            ProjectedOutlineClipModel = protocol < 393 ? BlockRayClipModel.LegacyBox : protocol < 477 ? BlockRayClipModel.VoxelForwardInside : BlockRayClipModel.VoxelOppositeInside,
            // Native useItem sends PosRot in 1.17–1.20.6; 1.21 carries look in UseItem instead. This explicit report does not advance ordinary movement cadence.
            AirUsePublishesPosition = protocol is >= 755 and <= 766,
        };

    // 26.3 inserts CHANGE_DESTROY_DIRECTION after START; every following wire enum ordinal moves by one. The packet's public Action remains the actual wire ordinal.
    public int AbortDestroyAction => HasDestroyDirectionAction ? 2 : 1;
    public int StopDestroyAction => HasDestroyDirectionAction ? 3 : 2;
    public int DropStackAction => StopDestroyAction + 1;
    public int DropOneAction => StopDestroyAction + 2;
    public int ReleaseUseAction => StopDestroyAction + 3;
    public int SwapHandsAction => StabAction - 1;
    public int StabAction => 7 + (HasDestroyDirectionAction ? 1 : 0) + (HasCancelUseAction ? 1 : 0);

    public bool CanBreakInstantly(SelfState player)
        => InstantBreakUsesAbilities ? player.InstantBuild : player.GameMode == GameMode.Creative;
}
