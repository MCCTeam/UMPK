using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java;

/// <summary>World-family timelines: block changes, chunk metadata, world metadata, audio-visual effects, and map data. Several 1.8 packets use different registry identifiers than their modern counterparts (for example <c>update_time</c> vs <c>set_time</c>); those legacy names are registered as aliases onto the same timeline, whose identity is the modern name.</summary>
internal static class WorldBindings
{
    /// <summary>Adds this family's packet timelines to the binding table.</summary>
    public static void Register(PacketBindings bindings)
    {
        WorldBlockCodecs.DeclareAddTransientBlock(bindings);
        WorldBlockCodecs.DeclareBlockChangedAck(bindings);
        WorldBlockCodecs.DeclareBlockDestruction(bindings);
        WorldBlockCodecs.DeclareBlockEntityData(bindings);
        WorldBlockCodecs.DeclareBlockEntityTagQuery(bindings);
        WorldBlockCodecs.DeclareBlockEvent(bindings);
        WorldBlockCodecs.DeclareBlockUpdate(bindings);
        WorldBlockCodecs.DeclareJigsawGenerate(bindings);
        WorldBlockCodecs.DeclareSectionBlocksUpdate(bindings);
        WorldBlockCodecs.DeclareSetCommandBlock(bindings);
        WorldBlockCodecs.DeclareSetJigsawBlock(bindings);
        WorldBlockCodecs.DeclareSetStructureBlock(bindings);
        WorldBlockCodecs.DeclareSetTestBlock(bindings);
        WorldBlockCodecs.DeclareTestInstanceBlockAction(bindings);
        WorldBorderCodecs.DeclareInitializeBorder(bindings);
        WorldBorderCodecs.DeclareSetBorderCenter(bindings);
        WorldBorderCodecs.DeclareSetBorderLerpSize(bindings);
        WorldBorderCodecs.DeclareSetBorderSize(bindings);
        WorldBorderCodecs.DeclareSetBorderWarningDelay(bindings);
        WorldBorderCodecs.DeclareSetBorderWarningDistance(bindings);
        WorldBorderCodecs.DeclareWorldBorder(bindings);
        WorldEffectCodecs.DeclareCustomSound(bindings);
        WorldEffectCodecs.DeclareExplode(bindings);
        WorldEffectCodecs.DeclareLevelEvent(bindings);
        WorldEffectCodecs.DeclareLevelParticles(bindings);
        WorldEffectCodecs.DeclareSound(bindings);
        WorldEffectCodecs.DeclareSoundEffect(bindings);
        WorldEffectCodecs.DeclareSoundEntity(bindings);
        WorldEffectCodecs.DeclareStopSound(bindings);
        WorldMapCodecs.DeclareMapItemData(bindings);
        WorldStateCodecs.DeclareAwardStats(bindings);
        WorldStateCodecs.DeclareChangeDifficulty(bindings);
        WorldStateCodecs.DeclareChangeGameMode(bindings);
        WorldStateCodecs.DeclareChunkBatchFinished(bindings);
        WorldStateCodecs.DeclareChunkBatchReceived(bindings);
        WorldStateCodecs.DeclareChunkBatchStart(bindings);
        WorldStateCodecs.DeclareChunksBiomes(bindings);
        WorldStateCodecs.DeclareDebugBlockValue(bindings);
        WorldStateCodecs.DeclareDebugChunkValue(bindings);
        WorldStateCodecs.DeclareDebugEntityValue(bindings);
        WorldStateCodecs.DeclareDebugEvent(bindings);
        WorldStateCodecs.DeclareDebugSample(bindings);
        WorldStateCodecs.DeclareDebugSubscriptionRequest(bindings);
        WorldStateCodecs.DeclareForgetLevelChunk(bindings);
        WorldStateCodecs.DeclareGameEvent(bindings);
        WorldStateCodecs.DeclareGameRuleValues(bindings);
        WorldStateCodecs.DeclareSetGameRule(bindings);
        WorldStateCodecs.DeclareGameTestHighlightPos(bindings);
        WorldStateCodecs.DeclareLightUpdate(bindings);
        WorldStateCodecs.DeclareLockDifficulty(bindings);
        WorldStateCodecs.DeclareLowDiskSpaceWarning(bindings);
        WorldStateCodecs.DeclareRespawn(bindings);
        WorldStateCodecs.DeclareServerboundChangeDifficulty(bindings);
        WorldStateCodecs.DeclareSetChunkCacheCenter(bindings);
        WorldStateCodecs.DeclareSetChunkCacheRadius(bindings);
        WorldStateCodecs.DeclareSetDefaultSpawnPosition(bindings);
        WorldStateCodecs.DeclareSetSimulationDistance(bindings);
        WorldStateCodecs.DeclareSetTime(bindings);
        WorldStateCodecs.DeclareTagQuery(bindings);
        WorldStateCodecs.DeclareTestInstanceBlockStatus(bindings);
        WorldStateCodecs.DeclareTickingState(bindings);
        WorldStateCodecs.DeclareTickingStep(bindings);
        WorldTagCodecs.DeclareUpdateTags(bindings);
    }
}
