using Umpk.Client.Internal;
using Umpk.Client.State;
using Umpk.Data.Java;
using Umpk.Game.Blocks;
using Umpk.Game.Items;
using Umpk.Game.Items.Components;
using Umpk.Game.Players;
using Umpk.Game.Registries;
using Umpk.Game.World;
using Umpk.Geometry;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Client.Actions;

public sealed partial class InteractionActions
{
    private MiningRequest? _mining;
    private MiningTarget? _destroyTarget;
    private readonly VanillaAttackCharge _attackCharge = new();
    private readonly VanillaCreativeMiningRestriction _creativeMiningRestriction = new();
    private readonly VanillaFlattenedMiningPermission _flattenedMiningPermission = new();
    private readonly VanillaComponentMiningPermission _componentMiningPermission = new();
    private long? _interactionLifetime;
    private int _destroyDelay;

    private sealed class MiningRequest(BlockPos position, Direction face, double? viewDistance, bool endWhenImpossible, long playerLifetime, SequenceTracker.Lifetime sequenceLifetime, CancellationToken cancellation)
    {
        public BlockPos Position { get; } = position;
        public Direction Face { get; set; } = face;
        public double? ViewDistance { get; } = viewDistance;
        public bool EndWhenImpossible { get; } = endWhenImpossible;
        public bool Started { get; set; }
        public long PlayerLifetime { get; } = playerLifetime;
        public SequenceTracker.Lifetime SequenceLifetime { get; } = sequenceLifetime;
        public CancellationToken Cancellation { get; } = cancellation;
        public TaskCompletionSource<int?> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public World? World { get; set; }
        public bool InitialAttackPending { get; set; } = true;
        public bool CompleteAfterInitialContinuation { get; set; }
        public int? InitialCompletionSequence { get; set; }
    }

    // The game mode retains its target/item after stopDestroyBlock. Its active flag is separate from the held request and from this cached identity.
    private sealed class MiningTarget(MiningRequest request, ItemStack item)
    {
        public BlockPos Position { get; } = request.Position;
        public long PlayerLifetime { get; } = request.PlayerLifetime;
        public WeakReference<World> World { get; } = new(request.World!);
        public ItemStack Item { get; } = item;
        public Direction? DestroyDirection { get; set; } = request.Face;
        public bool Active { get; set; } = true;
        public float Progress { get; set; }
    }

    private class MiningUnavailableException(string message) : InvalidOperationException(message);

    /// <summary>Only local facts about the terrain or the break time are missing. The server has both, so an explicit coordinate can still be dug.</summary>
    private sealed class MiningUnmeasuredException(string message) : MiningUnavailableException(message);

    /// <summary>Vanilla rules say this player can never finish the block.</summary>
    private sealed class MiningRefusedException(string message) : MiningUnavailableException(message);

    private MiningRequest QueueMining(BlockPos position, Direction face, double? viewDistance, bool endWhenImpossible, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (_mining is not null)
            throw new InvalidOperationException("A block attack is already active. Cancel it before starting another.");
        if (viewDistance is double distance)
        {
            if (_services.ReadInteractionPick(distance) is not { Kind: InteractionPickKind.Block, BlockHit: { Hit: true } hit } || hit.BlockPos != position)
                throw new OperationCanceledException("The requested block is no longer in view.", new CancellationToken(true));
            face = hit.Face;
        }
        return _mining = new MiningRequest(position, face, viewDistance, endWhenImpossible, _services.State.PlayerLifetime, _sequences.CaptureLifetime(), ct);
    }

    internal void TickAttackChargeOnLoop(bool playerTicking)
    {
        _attackCharge.Synchronize(_services.State.PlayerLifetime);
        if (_blockProfile.ChargedPiercingAttack && playerTicking)
        {
            if (HasUnavailableTrackedHeldItem())
                _attackCharge.AdvanceUnavailable(_services.State.PlayerLifetime);
            else
                _attackCharge.Advance(_services.State.PlayerLifetime, HeldItem());
        }
    }

    internal async ValueTask TickMiningOnLoopAsync(CancellationToken ct)
    {
        SynchronizeMiningOwner();
        MiningRequest? request = _mining;
        if (request is null)
        {
            await StopReleasedMiningOnLoopAsync(ct).ConfigureAwait(false);
            return;
        }
        if (request.Cancellation.IsCancellationRequested)
        {
            await ReleaseMiningOnLoopAsync(request, ct).ConfigureAwait(false);
            return;
        }
        try
        {
            if (request.PlayerLifetime != _services.State.PlayerLifetime)
                throw new MiningUnavailableException("The mining player's lifetime has ended.");
            if (!_services.State.HasWorld || _services.State.World.GetColumn(request.Position) is null)
                throw new MiningUnmeasuredException("Mining requires the target's loaded terrain.");
            World world = _services.State.World;
            if (request.World is { } previous && !ReferenceEquals(previous, world))
                throw new MiningUnavailableException("The mining world has ended.");
            request.World = world;
            if (HasUnavailableTrackedHeldItem())
                throw new MiningUnavailableException("The held-item state is unavailable.");
            if (_services.Self.GameMode == GameMode.Spectator
                || _services.Self.GameMode == GameMode.Adventure
                && !VanillaLegacyMiningPermission.Supports(_services.Version.Version.Protocol)
                && !VanillaFlattenedMiningPermission.Supports(_services.Version.Version.Protocol)
                && !VanillaComponentMiningPermission.Supports(_services.Version.Version.Protocol))
                throw new MiningUnavailableException("This game mode requires an allowed block interaction before mining.");

            if (request.ViewDistance is double distance)
            {
                if (_services.ReadInteractionPick(distance) is not { Kind: InteractionPickKind.Block, BlockHit: { Hit: true } hit } || hit.BlockPos != request.Position)
                {
                    await ReleaseMiningOnLoopAsync(request, ct).ConfigureAwait(false);
                    return;
                }
                request.Face = hit.Face;
            }

            ItemStack item = HeldItem();
            bool piercing = IsPiercing(item);
            if (request.InitialAttackPending)
            {
                request.InitialAttackPending = false;
                if (!InitialAttackIsBlocked(item))
                {
                    if (piercing)
                    {
                        await _sink.SendAsync(new ServerboundPlayerActionPacket(_blockProfile.StabAction, default, (byte)Direction.Down, 0), ct).ConfigureAwait(false);
                        _attackCharge.Reset();
                        if (!_blockProfile.UseSwingIsLocal)
                            await SwingAsync(Hand.Main, ct).ConfigureAwait(false);
                        return;
                    }

                    BlockState initialBlock = _services.State.JukeboxPrediction.GetBlock(world, request.Position);
                    if (!initialBlock.IsValid)
                        throw new MiningUnmeasuredException("The target block state is unknown.");
                    if (initialBlock.IsAir)
                    {
                        _attackCharge.Reset();
                        await SwingAsync(Hand.Main, ct).ConfigureAwait(false);
                        CompleteMining(request, null);
                        return;
                    }

                    float initialProgress = ReadMiningProgress(initialBlock, item);
                    if (_blockProfile.InitialSwingBeforeStart)
                        await SwingAsync(Hand.Main, ct).ConfigureAwait(false);
                    bool started = await StartMiningTargetOnLoopAsync(request, item, initialProgress, ct, initialAttack: true).ConfigureAwait(false);
                    if (!_blockProfile.InitialSwingBeforeStart)
                        await SwingAsync(Hand.Main, ct).ConfigureAwait(false);
                    ThrowIfRefused(request, started, initialProgress);
                    if (!ReferenceEquals(_mining, request))
                    {
                        await StopReleasedMiningOnLoopAsync(ct).ConfigureAwait(false);
                        return;
                    }
                }
            }

            // The piercing guard covers the whole continuation, including ordinary release. A later charge-ready tick is not another click.
            if (piercing)
                return;

            BlockState block = _services.State.JukeboxPrediction.GetBlock(world, request.Position);
            if (!block.IsValid)
                throw new MiningUnmeasuredException("The target block state is unknown.");
            if (block.IsAir)
            {
                // Complete the one-block request without inventing a STOP or mutating server-owned terrain.
                CompleteMining(request, null);
                return;
            }

            if (_destroyDelay > 0)
            {
                _destroyDelay--;
                await SwingAsync(Hand.Main, ct).ConfigureAwait(false);
                if (request.CompleteAfterInitialContinuation)
                    CompleteMining(request, request.InitialCompletionSequence);
                return;
            }

            float progress = ReadMiningProgress(block, item);
            if (_blockProfile.CanBreakInstantly(_services.Self) || !SameDestroyTarget(request.Position, item))
            {
                bool started = await StartMiningTargetOnLoopAsync(request, item, progress, ct).ConfigureAwait(false);
                if (started)
                    await SwingAsync(Hand.Main, ct).ConfigureAwait(false);
                ThrowIfRefused(request, started, progress);
                return;
            }

            MiningTarget target = _destroyTarget!;
            // Float accumulation matters: bare-hand stone reaches one after 151 updates, not the rounded mathematical estimate of 150.
            target.Progress += progress;
            int? finished = null;
            bool complete = target.Progress >= 1.0F;
            if (complete)
            {
                target.Active = false;
                finished = NextSequence();
                _creativeMiningRestriction.PreventsLocalRemoval(item, _services.State, _services.Version.Version.Protocol);
                await _sink.SendAsync(new ServerboundPlayerActionPacket(_blockProfile.StopDestroyAction, request.Position, (byte)request.Face, finished), ct).ConfigureAwait(false);
                target.Progress = 0;
                target.DestroyDirection = null;
                _destroyDelay = 5;
            }
            else if (_blockProfile.HasDestroyDirectionAction && target.DestroyDirection != request.Face)
            {
                target.DestroyDirection = request.Face;
                await _sink.SendAsync(new ServerboundPlayerActionPacket(1, request.Position, (byte)request.Face, 0), ct).ConfigureAwait(false);
            }
            await SwingAsync(Hand.Main, ct).ConfigureAwait(false);
            if (complete)
                CompleteMining(request, finished);
        }
        catch (MiningUnmeasuredException) when (request is { ViewDistance: null, Started: false })
        {
            await SendServerOwnedDigOnLoopAsync(request, ct).ConfigureAwait(false);
        }
        catch (MiningUnavailableException error)
        {
            if (request.PlayerLifetime == _services.State.PlayerLifetime && ReferenceEquals(request.World, _services.State.WorldOrNull))
                await StopReleasedMiningOnLoopAsync(ct).ConfigureAwait(false);
            FailMining(request, error);
        }
        catch (Exception error)
        {
            // Transport and unexpected controller failures retain the tick pipeline's failure behavior and release the waiting caller.
            FailMining(request, error);
            throw;
        }
    }

    /// <summary>Ends a verified dig that holding the attack can never finish. A raw attack stays held like the vanilla button, so a permission or block change that arrives later can still start it.</summary>
    private static void ThrowIfRefused(MiningRequest request, bool started, float progress)
    {
        if (!request.EndWhenImpossible)
            return;
        if (!started)
            throw new MiningRefusedException("Adventure mode does not allow the held item to break this block.");
        if (progress <= 0)
            throw new MiningRefusedException("This block cannot be broken.");
    }

    /// <summary>Digs without a local break time. Vanilla servers time the block from START themselves and finish an early STOP once their own progress completes.</summary>
    private async ValueTask SendServerOwnedDigOnLoopAsync(MiningRequest request, CancellationToken ct)
    {
        try
        {
            await StopDestroyBlockOnLoopAsync(ct).ConfigureAwait(false);
            await _sink.SendAsync(new ServerboundPlayerActionPacket(0, request.Position, (byte)request.Face, NextSequence()), ct).ConfigureAwait(false);
            await SwingAsync(Hand.Main, ct).ConfigureAwait(false);
            int? finished = NextSequence();
            await _sink.SendAsync(new ServerboundPlayerActionPacket(_blockProfile.StopDestroyAction, request.Position, (byte)request.Face, finished), ct).ConfigureAwait(false);
            CompleteMining(request, finished);
        }
        catch (Exception error)
        {
            FailMining(request, error);
            throw;
        }
    }

    private bool HasUnavailableTrackedHeldItem()
        => _services.State.Features.Inventory &&
            !_services.State.Inventory.IsPlayerSlotAvailable(36 + _services.State.Self.HeldSlot);

    private bool IsPiercing(ItemStack item)
        => _blockProfile.ChargedPiercingAttack && item.Components.Has(DataComponents.PiercingWeapon);

    private bool InitialAttackIsBlocked(ItemStack item)
    {
        if (!_blockProfile.ChargedPiercingAttack || item.Components.Get(DataComponents.MinimumAttackCharge) is not { } charge || !(charge.Value > 0))
            return false;
        if (!_attackCharge.HasKnownStrength)
            throw new MiningUnavailableException("The attack-charge history is unavailable.");
        Identifier id = Identifier.Minecraft("attack_speed");
        RegistryAccess registries = _services.State.Registries ?? JavaGameData.Registries(_services.Version.Version.Protocol);
        if (!registries.Attributes.TryGetValue(id, out AttributeDefinition? attribute))
            throw new MiningUnavailableException("The attack-speed attribute is unavailable.");
        double speed = _services.Self.Attributes.Value(id, attribute.DefaultValue);
        return VanillaAttackCharge.IsBlocked(_attackCharge.StrengthTicks, speed, charge.Value);
    }

    private bool SameDestroyTarget(BlockPos position, ItemStack item)
    {
        if (_destroyTarget is not { } target || target.Position != position)
            return false;
        bool? matches = VanillaMiningItemIdentity.TryMatches(item, target.Item, _services.Version.Version.Protocol);
        return matches ?? throw new MiningUnavailableException("The held item's native component identity is unavailable.");
    }

    private void SynchronizeMiningOwner()
    {
        _creativeMiningRestriction.Synchronize(_services.State);
        _flattenedMiningPermission.Synchronize(_services.State.InteractionLifetime, _services.State.PlayerLifetime, _services.State.WorldOrNull);
        if (_interactionLifetime != _services.State.InteractionLifetime)
        {
            _interactionLifetime = _services.State.InteractionLifetime;
            _destroyDelay = 0;
            _destroyTarget = null;
        }
        _attackCharge.Synchronize(_services.State.PlayerLifetime);
        if (_destroyTarget is { } target
            && (target.PlayerLifetime != _services.State.PlayerLifetime || !target.World.TryGetTarget(out World? world) || !ReferenceEquals(world, _services.State.WorldOrNull)))
            _destroyTarget = null;
    }

    private async ValueTask<bool> StartMiningTargetOnLoopAsync(MiningRequest request, ItemStack item, float progress, CancellationToken ct, bool initialAttack = false)
    {
        // Native checks Adventure permission before aborting an old target or sending START. Ordinary same-target continuation does not repeat this check.
        if (_services.Self.GameMode == GameMode.Adventure)
        {
            int protocol = _services.Version.Version.Protocol;
            BlockState block = _services.State.JukeboxPrediction.GetBlock(request.World!, request.Position);
            bool? allowed = VanillaLegacyMiningPermission.Supports(protocol)
                ? VanillaLegacyMiningPermission.Allows(item, block, protocol)
                : VanillaFlattenedMiningPermission.Supports(protocol)
                    ? _flattenedMiningPermission.Allows(item, block, (_services.State.Registries ?? JavaGameData.Registries(protocol)).Blocks, _services.State.RegistryTags, protocol)
                    : _componentMiningPermission.Allows(item, block, _services.State.RegistryTags, protocol);
            if (allowed is null)
                throw new MiningUnavailableException("The Adventure permission requires unavailable tag, property-kind or block-entity facts.");
            if (!allowed.Value)
                return false;
        }
        bool instantBuild = _blockProfile.CanBreakInstantly(_services.Self);
        if (!instantBuild && _destroyTarget is { Active: true } previous)
        {
            if (SameDestroyTarget(request.Position, item))
                return true;
            await SendAbortMiningAsync(previous.Position, request.Face, ct).ConfigureAwait(false);
        }

        bool localRemovalFailed = (instantBuild || progress >= 1.0F)
            && _creativeMiningRestriction.PreventsLocalRemoval(item, _services.State, _services.Version.Version.Protocol) == true;
        bool initialItemEnabled = item.IsEmpty || _services.State.EnabledFeatures.IsItemEnabled(item.Item.Id, _services.Version.Version.Protocol) == true;
        int? sequence = NextSequence();
        if (_blockProfile.PredictCreativeStoneRemoval && sequence is not null && TryCreateCreativeStoneRemoval(request.Position, item, out int air))
            _services.State.JukeboxPrediction.Commit(request.World!, request.Position, air, sequence, _services.ReadPhysicsState()?.Position ?? _services.Self.Position);
        request.Started = true;
        await _sink.SendAsync(new ServerboundPlayerActionPacket(0, request.Position, (byte)request.Face, sequence), ct).ConfigureAwait(false);
        if (instantBuild || progress >= 1.0F)
        {
            if (instantBuild)
                _destroyDelay = 5;
            if (initialAttack && instantBuild && localRemovalFailed && initialItemEnabled)
            {
                // A failed local destroy leaves the target for this input phase's held continuation. Finish the public request after that captured packet group, without predicting server-owned terrain or holding another request.
                request.CompleteAfterInitialContinuation = true;
                request.InitialCompletionSequence = sequence;
            }
            else
                CompleteMining(request, sequence);
        }
        else
            _destroyTarget = new MiningTarget(request, item);
        return true;
    }

    private bool TryCreateCreativeStoneRemoval(BlockPos position, ItemStack item, out int air)
    {
        air = 0;
        ClientState state = _services.State;
        World world = state.World;
        int protocol = _services.Version.Version.Protocol;
        if (!item.IsEmpty || state.Self.GameMode != GameMode.Creative || !state.Self.InstantBuild
            || state.Self.AbilitiesObservationLifetime != state.PlayerLifetime
            || state.Inventory.HasOpenContainer || state.Inventory.HasPendingPrediction
            || !world.Border.IsWithinBounds(position.X, position.Z, WorldBorderState.ContainmentEraForProtocol(protocol))
            || !KnownCell(position) || !Canonical(state.JukeboxPrediction.GetBlock(world, position), "stone")
            || world.GetBlockEntityNbt(position) is not null || state.EnabledFeatures.IsBlockEnabled(Identifier.Minecraft("stone"), protocol) != true)
            return false;
        // These original AIR/STONE classes have no state-changing shape callback; an arbitrary empty or full shape does not establish that fact.
        ReadOnlySpan<Direction> neighbors = [Direction.Down, Direction.Up, Direction.North, Direction.South, Direction.West, Direction.East];
        foreach (Direction direction in neighbors)
        {
            BlockPos neighbor = position.Offset(direction);
            if (!KnownCell(neighbor))
                return false;
            BlockState current = state.JukeboxPrediction.GetBlock(world, neighbor);
            if (!Canonical(current, "air") && !Canonical(current, "stone"))
                return false;
        }
        RegistryEntry<BlockDefinition> empty = JavaGameData.Registries(protocol).Blocks[Identifier.Minecraft("air")];
        if (empty.Value.Properties.Count != 0 || empty.Value.StateCount != 1)
            return false;
        air = empty.Value.DefaultStateId;
        return true;

        bool KnownCell(BlockPos cell) => cell.X is >= -30000000 and < 30000000 && cell.Z is >= -30000000 and < 30000000
            && cell.Y >= world.Dimension.MinY && cell.Y < world.Dimension.MaxY
            && world.GetColumn(cell) is not null && state.EntityMembership.HasColumn(cell);

        bool Canonical(BlockState current, string name)
        {
            Identifier id = Identifier.Minecraft(name);
            return current.IsValid && current.Block.Id == id && JavaGameData.Registries(protocol).Blocks.TryGet(id, out RegistryEntry<BlockDefinition> canonical)
                && ReferenceEquals(current.Block.Value, canonical.Value) && canonical.Value.Properties.Count == 0 && canonical.Value.StateCount == 1
                && current.StateId == canonical.Value.DefaultStateId;
        }
    }

    private void CompleteMining(MiningRequest request, int? sequence)
    {
        if (ReferenceEquals(_mining, request))
            _mining = null;
        request.Completion.TrySetResult(sequence);
    }

    private void FailMining(MiningRequest request, Exception error)
    {
        if (ReferenceEquals(_mining, request))
            _mining = null;
        request.Completion.TrySetException(error);
    }

    private ValueTask SendAbortMiningAsync(BlockPos position, Direction face, CancellationToken ct)
        => _sink.SendAsync(new ServerboundPlayerActionPacket(_blockProfile.AbortDestroyAction, position, (byte)face, HasSequences() ? 0 : null), ct);

    internal async ValueTask StopDestroyBlockOnLoopAsync(CancellationToken ct)
    {
        SynchronizeMiningOwner();
        if (_destroyTarget is not { Active: true } target)
            return;
        await SendAbortMiningAsync(target.Position, Direction.Down, ct).ConfigureAwait(false);
        target.Active = false;
        target.Progress = 0;
        _attackCharge.Reset();
    }

    private ValueTask StopReleasedMiningOnLoopAsync(CancellationToken ct)
        => !HasUnavailableTrackedHeldItem() && IsPiercing(HeldItem()) ? ValueTask.CompletedTask : StopDestroyBlockOnLoopAsync(ct);

    private async ValueTask ReleaseMiningOnLoopAsync(MiningRequest request, CancellationToken session)
    {
        if (!ReferenceEquals(_mining, request))
            return;
        _mining = null;
        request.Completion.TrySetCanceled(request.Cancellation.IsCancellationRequested ? request.Cancellation : new CancellationToken(true));
        if (!session.IsCancellationRequested && request.PlayerLifetime == _services.State.PlayerLifetime && ReferenceEquals(request.World, _services.State.WorldOrNull))
            await StopReleasedMiningOnLoopAsync(session).ConfigureAwait(false);
    }

    private ValueTask CancelMiningOnLoopAsync(BlockPos position, CancellationToken ct)
        => _mining is { } request && request.Position == position ? ReleaseMiningOnLoopAsync(request, ct) : ValueTask.CompletedTask;

    private float ReadMiningProgress(BlockState block, ItemStack item)
    {
        int protocol = _services.Version.Version.Protocol;
        IBlockMiningSource source = JavaGameData.BlockMiningData(protocol);
        Identifier itemId = item.IsEmpty ? Identifier.Minecraft("air") : item.Item.Id;
        if (!source.TryGetBlock(block.Block.Id, out BlockMiningInfo hardness) || !source.TryGetTool(itemId, block.Block.Id, out ToolMiningInfo tool))
            throw new MiningUnmeasuredException("No vanilla mining measurement is available for this block and item.");
        if (_blockProfile.CanBreakInstantly(_services.Self))
            return 1.0F;
        if (hardness.Hardness < 0)
            return 0.0F;
        if (_blockProfile.ItemToolComponents)
        {
            // Component-era stacks carry measured defaults plus their server patch. No effective Tool component means ordinary hand speed, including when the patch explicitly removed a pickaxe's default Tool.
            tool = new ToolMiningInfo(1.0F, false);
            if (item.Components.TryGet(DataComponents.Tool, out ToolComponent? overridden) && !VanillaToolRules.TryResolve(overridden, block.Block.NetworkId, _services.State.RegistryTags, out tool))
                throw new MiningUnmeasuredException("The tool's mining rules require unavailable tag membership or an unsupported mining speed.");
        }

        RegistryAccess registries = _services.State.Registries ?? JavaGameData.Registries(protocol);
        bool efficiencyAttribute = HasMiningAttribute(registries, "mining_efficiency");
        float efficiency = efficiencyAttribute ? (float)_services.Self.Attributes.Value(Identifier.Minecraft("mining_efficiency"), 0) : 0;
        if (!efficiencyAttribute && VanillaMiningEnchantments.TryGetLevel(item, Identifier.Minecraft("efficiency"), _blockProfile.MiningEnchantments, out int level) && level > 0)
            efficiency = unchecked(level * level + 1);
        float submerged = (float)_services.Self.Attributes.Value(Identifier.Minecraft("submerged_mining_speed"), 0.2);
        bool underwater = _services.ReadPhysicsState()?.IsUnderWater ?? false;
        bool legacyUnderwaterPenalty = !HasMiningAttribute(registries, "submerged_mining_speed");
        bool unknownArmor = false;
        if (legacyUnderwaterPenalty && _services.State.Features.Inventory)
        {
            // Native Aqua Affinity selects all armor slots, including server-supplied enchantments outside the ordinary helmet slot.
            for (int slot = 5; slot <= 8; slot++)
            {
                if (!_services.State.Inventory.IsPlayerSlotAvailable(slot))
                {
                    unknownArmor = true;
                    continue;
                }
                ItemStack armor = _services.State.Inventory.PlayerSlots[slot];
                if (VanillaMiningEnchantments.TryGetLevel(armor, Identifier.Minecraft("aqua_affinity"), _blockProfile.MiningEnchantments, out int aqua) && aqua > 0)
                {
                    submerged = 1.0F;
                    legacyUnderwaterPenalty = false;
                    break;
                }
            }
        }
        if (underwater && legacyUnderwaterPenalty && unknownArmor)
            throw _services.State.Features.Inventory
                ? new MiningUnavailableException("The underwater mining equipment is unavailable.")
                : new MiningUnmeasuredException("The underwater mining equipment is not tracked.");
        var modifiers = new MiningModifiers(
            efficiency,
            Math.Max(MiningEffectAmplifier(registries, "haste"), MiningEffectAmplifier(registries, "conduit_power")),
            MiningEffectAmplifier(registries, "mining_fatigue"),
            (float)_services.Self.Attributes.Value(Identifier.Minecraft("block_break_speed"), 1),
            submerged,
            underwater,
            _services.Self.OnGround)
        {
            LegacyUnderwaterPenalty = legacyUnderwaterPenalty,
        };
        return VanillaMiningProgress.Compute(hardness, tool, modifiers, _blockProfile.ExponentialMiningFatigue);
    }

    private static bool HasMiningAttribute(RegistryAccess registries, string name)
        => registries.Attributes.TryGetNetworkId(Identifier.Minecraft(name), out _)
            || registries.Attributes.TryGetNetworkId(Identifier.Minecraft("player." + name), out _)
            || registries.Attributes.TryGetNetworkId(Identifier.Minecraft("generic." + name), out _);

    private int MiningEffectAmplifier(RegistryAccess registries, string name)
    {
        if (!MobEffectNumbers.TryGetNumber(registries, Identifier.Minecraft(name), out int id) || !_services.Self.ActiveEffects.TryGetValue(id, out ActiveEffect? effect))
            return -1;
        return effect.RemainingTicksAt(_services.State.SessionTick) == 0 ? -1 : effect.Amplifier;
    }
}
