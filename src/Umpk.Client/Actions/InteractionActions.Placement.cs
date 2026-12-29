using Umpk.Client.Internal;
using Umpk.Client.State;
using Umpk.Data.Java;
using Umpk.Game.Blocks;
using Umpk.Game.Items;
using Umpk.Game.Players;
using Umpk.Game.Registries;
using Umpk.Game.World;
using Umpk.Geometry;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Client.Actions;

public sealed partial class InteractionActions
{
    private async ValueTask<int?> SendBlockUseOnLoopAsync(BlockPos position, Direction face, Vec3d cursor, Hand hand, bool insideBlock, CancellationToken ct, CancellationToken session)
    {
        ct.ThrowIfCancellationRequested();
        RequireBlockUseHand(hand, nameof(PlaceBlockAsync));
        // Minecraft rejects a known disabled held input before entering the controller. Border and legacy placement rejection occur inside it, after carried synchronization.
        if (IsBlockUseItemEnabled(hand) is false)
            return null;
        IPacketSink sink = await PrepareInteractionPacketSinkAsync(session).ConfigureAwait(false);
        BlockUsePrediction prediction = PredictBlockUseCore(position, face, cursor, hand, out int? localState, out bool localStatePrecedesUse, out CakeConsumption? cakeConsumption, out CakeAttachment? cakeAttachment, out ToolBlockMutation? toolMutation, out StonePlacementMutation? stonePlacement);
        if (!prediction.SendPacket)
            return null;
        // Once the input is committed, finish its packet group while this session lives. Caller cancellation can stop the acknowledgment wait, but cannot omit an animation after an already-written use.
        int? sequence = _services.Wire.CanSendPlay(ItemPackets.Serverbound.UseItemOn) ? _sequences.Next() : null;
        // Native candle attachment consumes the selected stack before changing the block; both precede the use write. The session inventory remains the single stack owner.
        if (cakeAttachment is { } attached)
        {
            // Pure prediction selected this same entry on this owner without an intervening await. Commit its native lookup only after both cancellation checks and sequence capture.
            if (!VanillaCakeUse.ForProtocol(_services.Version.Version.Protocol).UsesInfiniteMaterials)
                _ = _creativeMiningRestriction.IsOwnCreative(_services.State, _services.Version.Version.Protocol);
            int slot = hand == Hand.Main ? 36 + _services.Self.HeldSlot : 45;
            _services.State.Inventory.SetSlot(InventoryState.PlayerWindowId, slot, attached.RemainingStack);
            _services.State.JukeboxPrediction.Commit(_services.State.World, position, attached.State, HasSequences() ? sequence : null, _services.ReadPhysicsState()?.Position ?? _services.Self.Position);
        }
        // Native cake activation changes local nutrition and the client block before the use packet is written. The received public world remains separate from the existing prediction shadow.
        if (cakeConsumption is { } eaten)
        {
            _services.Self.Food = eaten.Food;
            _services.Self.Saturation = eaten.Saturation;
            _services.State.JukeboxPrediction.Commit(_services.State.World, position, eaten.State, HasSequences() ? sequence : null, _services.ReadPhysicsState()?.Position ?? _services.Self.Position);
        }
        if (toolMutation is { } transformed)
        {
            Vec3d capturedPosition = _services.ReadPhysicsState()?.Position ?? _services.Self.Position;
            // Original recursive neighbor writes retain their server states before the outer clicked-cell write returns. Both local writes precede USE and share the captured lifetime/sequence.
            if (transformed.NeighborPosition is { } neighbor && transformed.NeighborState is int neighborState)
                _services.State.JukeboxPrediction.Commit(_services.State.World, neighbor, neighborState, sequence, capturedPosition);
            _services.State.JukeboxPrediction.Commit(_services.State.World, transformed.Position, transformed.State, sequence, capturedPosition);
        }
        if (stonePlacement is { } placed)
        {
            // Original BlockItem.place writes the client block before consuming the held stack; both precede construction and transport of USE.
            _services.State.JukeboxPrediction.Commit(_services.State.World, placed.Position, placed.State, sequence, _services.ReadPhysicsState()?.Position ?? _services.Self.Position);
            int slot = hand == Hand.Main ? 36 + _services.Self.HeldSlot : 45;
            _services.State.Inventory.SetSlot(InventoryState.PlayerWindowId, slot, placed.RemainingStack);
        }
        if (localState is int pressed && localStatePrecedesUse)
            _services.State.JukeboxPrediction.Commit(_services.State.World, position, pressed, HasSequences() ? sequence : null, _services.ReadPhysicsState()?.Position ?? _services.Self.Position);
        if (sequence is null)
            await SendLegacyBlockPlaceAsync(nameof(PlaceBlockAsync), position, (int)face, cursor, session, sink).ConfigureAwait(false);
        else
        {
            await sink.SendAsync(new ServerboundUseItemOnPacket((int)hand, position, (int)face, (float)cursor.X, (float)cursor.Y, (float)cursor.Z, insideBlock, WorldBorderHit: false, sequence.Value), session).ConfigureAwait(false);
        }
        if (localState is int changed && !localStatePrecedesUse)
            _services.State.JukeboxPrediction.Commit(_services.State.World, position, changed, HasSequences() ? sequence : null, _services.ReadPhysicsState()?.Position ?? _services.Self.Position);
        if (prediction.Swing == BlockUseSwing.Packet)
            await SendSwingAsync(sink, hand, session).ConfigureAwait(false);
        return sequence;
    }

    private bool? IsBlockUseItemEnabled(Hand hand)
    {
        bool inventoryKnown = _services.State.Features.Inventory;
        bool hasOffhand = _services.Wire.CanSendPlay(ItemPackets.Serverbound.UseItemOn);
        bool itemKnown = hand == Hand.Main
            ? inventoryKnown && _services.State.Inventory.IsPlayerSlotAvailable(36 + _services.Self.HeldSlot)
            : !hasOffhand || inventoryKnown && _services.State.Inventory.IsPlayerSlotAvailable(45);
        ItemStack item = hand == Hand.Main ? HeldItem()
            : inventoryKnown && hasOffhand && _services.State.Inventory.PlayerSlots.Count > 45 ? _services.State.Inventory.PlayerSlots[45] : ItemStack.Empty;
        return itemKnown
            ? item.IsEmpty ? true : _services.State.EnabledFeatures.IsItemEnabled(item.Item.Id, _services.Version.Version.Protocol)
            : _services.State.EnabledFeatures.IsUnobservedItemEnabled(_services.State.Registries, _services.Version.Version.Protocol);
    }

    private void RequireBlockUseHand(Hand hand, string action)
    {
        if (hand is not Hand.Main and not Hand.Off)
            throw new ArgumentOutOfRangeException(nameof(hand));
        // 1.8.9-client-decompiled bda.java:245 sends ja with the selected inventory stack; ja.java:19 has no hand field. The 1.9 use_item_on binding is the first form that can carry an offhand.
        Require(hand == Hand.Main || _services.Wire.CanSendPlay(ItemPackets.Serverbound.UseItemOn), action,
            ItemPackets.Serverbound.UseItemOn.Id, "This version cannot use the offhand; the legacy packet always uses the main hand.");
    }

    internal BlockUsePrediction PredictBlockUse(BlockPos position, Direction face, Vec3d cursor, Hand hand)
        => PredictBlockUseCore(position, face, cursor, hand, out _, out _, out _, out _, out _, out _);

    private BlockUsePrediction PredictBlockUseCore(BlockPos position, Direction face, Vec3d cursor, Hand hand, out int? localState, out bool localStatePrecedesUse, out CakeConsumption? cakeConsumption, out CakeAttachment? cakeAttachment, out ToolBlockMutation? toolMutation, out StonePlacementMutation? stonePlacement)
    {
        localState = null;
        localStatePrecedesUse = false;
        cakeConsumption = null;
        cakeAttachment = null;
        toolMutation = null;
        stonePlacement = null;
        bool inventoryKnown = _services.State.Features.Inventory;
        bool hasOffhand = _services.Wire.CanSendPlay(ItemPackets.Serverbound.UseItemOn);
        bool mainKnown = inventoryKnown && _services.State.Inventory.IsPlayerSlotAvailable(36 + _services.Self.HeldSlot);
        bool offKnown = !hasOffhand || inventoryKnown && _services.State.Inventory.IsPlayerSlotAvailable(45);
        ItemStack main = HeldItem();
        ItemStack off = inventoryKnown && hasOffhand && _services.State.Inventory.PlayerSlots.Count > 45 ? _services.State.Inventory.PlayerSlots[45] : ItemStack.Empty;
        ItemStack item = hand == Hand.Main ? main : off;
        bool itemKnown = hand == Hand.Main ? mainKnown : offKnown;
        // Minecraft.startUseItem rejects disabled nonempty stacks before useItemOn, independently of terrain and spectator mode. With an unavailable selected stack, only a completely classified and enabled native catalog can establish permission.
        bool? itemEnabled = IsBlockUseItemEnabled(hand);
        if (itemEnabled is false)
            return BlockUsePrediction.Rejected;
        if (!_services.State.HasWorld)
            return BlockUsePrediction.Unknown;
        World world = _services.State.World;
        if (!world.Border.IsWithinBounds(position.X, position.Z, WorldBorderState.ContainmentEraForProtocol(_services.Version.Version.Protocol)))
            return BlockUsePrediction.Rejected;
        // Block updates can synthesize storage without establishing native terrain.
        if (world.GetColumn(position) is null || !_services.State.EntityMembership.HasColumn(position))
            return BlockUsePrediction.Unknown;
        BlockState observed = world.GetBlock(position);
        bool projected = _services.State.JukeboxPrediction.TryProject(world, position, observed, out BlockState clicked);
        if (itemEnabled is null)
            return BlockUsePrediction.Unknown;
        // Before 1.21.2 the spectator controller returns SUCCESS before item use. Later clients return CONSUME, whose swing source is NONE.
        if (_services.Self.GameMode == GameMode.Spectator)
            return !clicked.IsValid || clicked.IsAir ? BlockUsePrediction.Unknown
                : _blockProfile.SpectatorUseSwings ? BlockUsePrediction.Success(_blockProfile.UseSwingIsLocal) : BlockUsePrediction.Consume;
        IBlockInteractionSource data = JavaGameData.BlockInteractionData(_services.Version.Version.Protocol);
        if (!clicked.IsValid || !data.TryGetBlock(clicked.Block.Id, out BlockInteractionInfo block))
            return BlockUsePrediction.Unknown;
        // 1.14.4 and 26.3 MultiPlayerGameMode.useItemOn/performUseItemOn suppress block activation only when secondary use has a nonempty stack in either hand. Activation runs before item cooldown and placement permissions.
        bool knownNonemptyHand = mainKnown && !main.IsEmpty || offKnown && !off.IsEmpty;
        if (_services.Self.Sneaking && !knownNonemptyHand && (!mainKnown || !offKnown))
            return BlockUsePrediction.Unknown;
        bool suppressActivation = _services.Self.Sneaking && knownNonemptyHand;
        // performUseItemOn fails on a disabled target before activation, but still commits the use packet. Native secondary use suppresses this entire target/activation phase.
        if (!suppressActivation)
        {
            bool? blockEnabled = _services.State.EnabledFeatures.IsBlockEnabled(clicked.Block.Id, _services.Version.Version.Protocol);
            if (blockEnabled is not true)
                return blockEnabled is false ? BlockUsePrediction.Fail : BlockUsePrediction.Unknown;
        }
        BlockUseActivationProfile activation = BlockUseActivationProfile.ForProtocol(_services.Version.Version.Protocol);
        BlockState lower = activation.RequiresLowerCell(clicked) && position.Y > world.Dimension.MinY ? _services.State.JukeboxPrediction.GetBlock(world, position.Below()) : default;
        bool hasActivation = activation.TryPredict(clicked, out BlockUseResult activationResult, lower);
        if (!suppressActivation && activation.HasCopperStatueAxePassRule(clicked))
        {
            if (!itemKnown)
                return BlockUsePrediction.Unknown;
            int statueItem = item.Item.NetworkId;
            if (item.IsEmpty)
            {
                if (_services.State.Registries is not { } registries || !registries.Items.TryGet(Identifier.Minecraft("air"), out var air))
                    return BlockUsePrediction.Unknown;
                statueItem = air.NetworkId;
            }
            // The native hook tests received item-tag membership, independently of the tool class or component patch. A missing or negative membership cannot prove the unowned pose/block-entity branch.
            if (_services.State.RegistryTags.Contains(RegistryIds.Item, Identifier.Minecraft("axes"), statueItem) is not true)
                return BlockUsePrediction.Unknown;
            hasActivation = true;
            activationResult = BlockUseResult.Pass;
        }
        // Modern LecternBlock.useItemOn checks the received item tag before cooldown or Adventure item permissions. Its client tryPlaceBook returns success without changing the stack, block state or block entity.
        if (!suppressActivation && activation.EmptyHandActivationIsMainHandOnly && clicked.Block.Id.IsMinecraft && clicked.Block.Id.Path == "lectern"
            && clicked.TryGetProperty("has_book", out string lecternHasBook) && lecternHasBook == "false")
        {
            if (!itemKnown)
                return BlockUsePrediction.Unknown;
            // Native empty stacks use the AIR holder for tag membership too.
            int lecternItem = item.Item.NetworkId;
            if (item.IsEmpty)
            {
                if (_services.State.Registries is not { } registries || !registries.Items.TryGet(Identifier.Minecraft("air"), out var air))
                    return BlockUsePrediction.Unknown;
                lecternItem = air.NetworkId;
            }
            bool? lecternBook = _services.State.RegistryTags.Contains(RegistryIds.Item, Identifier.Minecraft("lectern_books"), lecternItem);
            if (lecternBook is null)
                return BlockUsePrediction.Unknown;
            if (lecternBook is true)
                return BlockUsePrediction.Success(_blockProfile.UseSwingIsLocal);
            hasActivation = true;
            activationResult = hand == Hand.Main && !item.IsEmpty ? BlockUseResult.Consume : BlockUseResult.Pass;
        }
        VanillaCakeUse cake = VanillaCakeUse.ForProtocol(_services.Version.Version.Protocol);
        if (!suppressActivation && cake.Supports(clicked))
        {
            if (!itemKnown)
                return BlockUsePrediction.Unknown;
            bool? attachesCandle = cake.CanAttachCandle(clicked, item, item.IsEmpty ? false
                : _services.State.RegistryTags.Contains(RegistryIds.Item, Identifier.Minecraft("candles"), item.Item.NetworkId));
            if (attachesCandle is not false)
            {
                // The bounded stack mutation uses the closed player inventory. An open menu or pending click has a separate reconciliation owner.
                if (attachesCandle is not true || _services.State.Inventory.HasOpenContainer || _services.State.Inventory.HasPendingPrediction)
                    return BlockUsePrediction.Unknown;
                if (!cake.TryCreateAttachment(clicked, item, infiniteMaterials: true, out CakeAttachment attached))
                    return BlockUsePrediction.Unknown;
                // Prediction reads the existing owner without resetting or priming its first-nonnull cache. The admitted input commits that lookup together with its mutations.
                bool? infiniteMaterials = cake.UsesInfiniteMaterials
                    ? _services.Self.AbilitiesObservationLifetime == _services.State.PlayerLifetime ? _services.Self.InstantBuild : null
                    : _creativeMiningRestriction.PeekOwnCreative(_services.State, _services.Version.Version.Protocol);
                if (infiniteMaterials is not bool infinite)
                    return BlockUsePrediction.Unknown;
                cakeAttachment = infinite ? attached : attached with { RemainingStack = item.Shrink(1) };
                return BlockUsePrediction.Success(_blockProfile.UseSwingIsLocal);
            }
            BlockUsePrediction cakeUse = cake.Predict(clicked, item, hand, _services.Self, data, _blockProfile.UseSwingIsLocal,
                _services.Self.NutritionObservationLifetime == _services.State.PlayerLifetime && _services.Self.AbilitiesObservationLifetime == _services.State.PlayerLifetime, out cakeConsumption);
            if (cakeUse.Result != BlockUseResult.Pass)
                return cakeUse;
            hasActivation = true;
            activationResult = BlockUseResult.Pass;
        }
        if (projected && clicked.Block.Id.IsMinecraft && clicked.Block.Id.Path == "jukebox"
            && (clicked.LegacyId >= 0 && clicked.LegacyMeta == 0 || clicked.TryGetProperty("has_record", out string hasRecord) && hasRecord == "false"))
        {
            hasActivation = true;
            activationResult = BlockUseResult.Pass;
        }
        // Cached block updates do not establish the native terrain required by supported activation families or their item continuation.
        if (hasActivation && activation.RequiresNativeTerrain(clicked) && !_services.State.EntityMembership.HasColumn(position))
            return BlockUsePrediction.Unknown;
        bool activationPassesOffhand = hasActivation && activation.EmptyHandActivationIsMainHandOnly && hand == Hand.Off;
        if (!suppressActivation && hasActivation && !activationPassesOffhand)
        {
            if (activationResult != BlockUseResult.Pass)
            {
                if (activationResult == BlockUseResult.Success && activation.TryGetLocalMutation(clicked, out int changed))
                {
                    localState = changed;
                    localStatePrecedesUse = activation.CommitsButtonMutationBeforeUse(clicked);
                }
                return activationResult switch
                {
                    BlockUseResult.Success => BlockUsePrediction.Success(_blockProfile.UseSwingIsLocal),
                    BlockUseResult.Consume => BlockUsePrediction.Consume,
                    _ => BlockUsePrediction.Unknown,
                };
            }
        }
        VanillaStairPlacement stair = VanillaStairPlacement.ForProtocol(_services.Version.Version.Protocol);
        VanillaChainPlacement chain = VanillaChainPlacement.ForProtocol(_services.Version.Version.Protocol);
        VanillaLadderPlacement ladder = VanillaLadderPlacement.ForProtocol(_services.Version.Version.Protocol);
        if (!block.PassiveUse && !suppressActivation && !activationPassesOffhand && !(hasActivation && activationResult == BlockUseResult.Pass) && (hasActivation || !stair.HasPassiveUse(clicked)))
            return BlockUsePrediction.Unknown;
        if (!itemKnown)
            return BlockUsePrediction.Unknown;
        // The legacy controller checks ItemBlock placement before sending and before cooldown/Adventure item use. Default ordinary cubes and source-bound full-cube pillars share this precheck; other specialized items keep their own result and unknown context.
        if (_blockProfile.PrechecksBlockItemPlacement && !item.IsEmpty && VanillaPillarPlacement.SupportsStack(_services.Version.Version.Protocol, item)
            && data.TryGetItem(item.Item.Id, out ItemUseOnInfo legacyUse) && IsOrdinaryCubeItem(item.Item.Id, legacyUse))
        {
            BlockUsePrediction precheck = PredictCubePlacement(preSend: true);
            if (precheck.Result != BlockUseResult.Success)
                return precheck;
        }
        if (item.IsEmpty || _services.Self.IsItemOnCooldown(item, _services.Version.Version.Protocol))
            return BlockUsePrediction.Pass;
        VanillaEndCrystalUse crystal = VanillaEndCrystalUse.ForProtocol(_services.Version.Version.Protocol);
        if (crystal.Supports(item.Item.Id))
            return PredictEndCrystalUse(crystal, item, clicked, world, position, data);
        if (VanillaBoneMealUse.ForProtocol(_services.Version.Version.Protocol).TryPredict(item, clicked,
            _services.Self.GameMode == GameMode.Adventure, _blockProfile.UseSwingIsLocal, out BlockUsePrediction boneMealUse))
            return boneMealUse;
        if (Vanilla777ToolUse.Supports(_services.Version.Version.Protocol, item.Item.Id, out Identifier transformer))
        {
            // ItemStack.useOn checks Adventure before resolving the effective transformer. A known denial still passes after USE, even when transformer contents are unavailable.
            if (_services.Self.GameMode == GameMode.Adventure)
            {
                bool? allowed = _componentMiningPermission.Allows(item.Components.Get(DataComponents.CanPlaceOn), clicked, _services.State.RegistryTags, _services.Version.Version.Protocol);
                if (allowed is false)
                    return BlockUsePrediction.Pass;
                if (allowed is null)
                    return BlockUsePrediction.Unknown;
            }
            return Vanilla777ToolUse.SupportsStack(item) && _services.State.EntityMembership.HasColumn(position)
                ? Vanilla777ToolUse.Predict(transformer, clicked, world, position, face, hand, off, offKnown, _services.Self.Sneaking, _services.State.ToolTransformers, _services.State.RegistryTags, _services.State.JukeboxPrediction, out toolMutation)
                : BlockUsePrediction.Unknown;
        }
        if (_services.Self.GameMode == GameMode.Adventure)
        {
            // Native default axes have no CAN_PLACE_ON. After the measured statue activation PASS, ItemStack.useOn denies them before AxeItem.useOn or its offhand intent; custom patches retain the existing unknown result.
            if (!suppressActivation && hasActivation && activationResult == BlockUseResult.Pass && activation.HasCopperStatueAxePassRule(clicked)
                && VanillaAxeUse.ForProtocol(_services.Version.Version.Protocol).IsDefaultStack(item))
                return BlockUsePrediction.Pass;
            // Original legacy ItemBlock checks player permission after the controller's placement precheck and USE send. Default quartz has neither CanPlaceOn NBT nor canEditBlocks.
            if (VanillaPillarPlacement.IsLegacyQuartz(_services.Version.Version.Protocol, item) && VanillaPillarPlacement.SupportsStack(_services.Version.Version.Protocol, item))
                return BlockUsePrediction.Fail;
            if (ladder.SupportsStack(_services.Version.Version.Protocol, item) && data.TryGetItem(item.Item.Id, out ItemUseOnInfo ladderUse) && ladder.Supports(item.Item.Id, ladderUse, clicked.Source))
                return BlockUsePrediction.Pass;
            // Native ItemStack denies a default chain or heart without CanPlaceOn before entering BlockItem placement, including an occupied destination. The controller still commits USE.
            if (item.Components.HasNoPatch && data.TryGetItem(item.Item.Id, out ItemUseOnInfo chainUse)
                && (chain.Supports(item.Item.Id, chainUse, clicked.Source)
                    || VanillaCreakingHeartPlacement.Supports(_services.Version.Version.Protocol, item.Item.Id, chainUse, clicked.Source, JavaGameData.BlockShapes(_services.Version.Version.Protocol))))
                return BlockUsePrediction.Pass;
            if (!VanillaComponentMiningPermission.SupportsPlacement(_services.Version.Version.Protocol)
                || !data.TryGetItem(item.Item.Id, out ItemUseOnInfo adventureUse) || !IsOrdinaryCubeItem(item.Item.Id, adventureUse))
                return BlockUsePrediction.Unknown;
            // ItemStack.useOn checks the clicked block's can_place_on before ordinary item use. Native denial is PASS after the controller commits USE.
            bool? allowed = _componentMiningPermission.Allows(item.Components.Get(DataComponents.CanPlaceOn), clicked, _services.State.RegistryTags, _services.Version.Version.Protocol);
            if (allowed is false)
                return BlockUsePrediction.Pass;
            if (allowed is null || item.Components.Patch.Any(entry => !entry.Type.Equals(DataComponents.CanPlaceOn)))
                return BlockUsePrediction.Unknown;
            return PredictCubePlacement(preSend: false);
        }
        VanillaHoeUse hoe = VanillaHoeUse.ForProtocol(_services.Version.Version.Protocol);
        if (hoe.TryPredict(item.Item.Id, clicked, world, position, face, out BlockUsePrediction toolUse, _services.State.JukeboxPrediction))
            // A block update can synthesize a storage column before native chunk arrival or after unload. It does not establish the terrain needed by the tool.
            return hoe.SupportsStack(item) && _services.State.EntityMembership.HasColumn(position) ? toolUse : BlockUsePrediction.Unknown;
        VanillaShovelUse shovel = VanillaShovelUse.ForProtocol(_services.Version.Version.Protocol);
        if (shovel.TryPredict(item.Item.Id, clicked, world, position, face, out BlockUsePrediction shovelUse, _services.State.JukeboxPrediction))
            return shovel.SupportsStack(item) && _services.State.EntityMembership.HasColumn(position) ? shovelUse : BlockUsePrediction.Unknown;
        VanillaAxeUse axe = VanillaAxeUse.ForProtocol(_services.Version.Version.Protocol);
        if (axe.TryPredict(item.Item.Id, clicked, hand, off, _services.Self.Sneaking, out BlockUsePrediction axeUse, offKnown))
            return axe.SupportsStack(item) && _services.State.EntityMembership.HasColumn(position) ? axeUse : BlockUsePrediction.Unknown;
        VanillaIgnitionUse ignition = VanillaIgnitionUse.ForProtocol(_services.Version.Version.Protocol);
        if (ignition.Supports(item.Item.Id))
            return ignition.SupportsStack(item) && _services.State.EntityMembership.HasColumn(position)
                ? ignition.Predict(clicked,
                    _services.State.RegistryTags.Contains(RegistryIds.Block, Identifier.Minecraft("campfires"), clicked.Block.NetworkId),
                    _services.State.RegistryTags.Contains(RegistryIds.Block, Identifier.Minecraft("candles"), clicked.Block.NetworkId))
                : BlockUsePrediction.Unknown;
        if (!VanillaPillarPlacement.SupportsStack(_services.Version.Version.Protocol, item))
            return BlockUsePrediction.Unknown;
        if (VanillaHoneycombUse.TryPredict(_services.Version.Version.Protocol, item.Item.Id, clicked, out BlockUsePrediction waxUse))
            return _services.State.EntityMembership.HasColumn(position) ? waxUse : BlockUsePrediction.Unknown;
        if (!data.TryGetItem(item.Item.Id, out ItemUseOnInfo use))
            return BlockUsePrediction.Unknown;
        if (use.Kind == ItemUseOnKind.Pass)
            return BlockUsePrediction.Pass;
        VanillaSlabPlacement slab = VanillaSlabPlacement.ForProtocol(_services.Version.Version.Protocol);
        if (slab.Supports(item.Item.Id, use))
            return PredictSlabPlacement(slab, item.Item.Id);
        if (stair.Supports(item.Item.Id, use, clicked.Source))
            return PredictStairPlacement(stair, item.Item.Id);
        if (ladder.Supports(item.Item.Id, use, clicked.Source))
            return ladder.SupportsStack(_services.Version.Version.Protocol, item) ? PredictLadderPlacement(ladder) : BlockUsePrediction.Unknown;
        if (chain.Supports(item.Item.Id, use, clicked.Source))
            return PredictChainPlacement(chain, item.Item.Id);
        if (!IsOrdinaryCubeItem(item.Item.Id, use) || !_services.State.Features.Entities)
            return BlockUsePrediction.Unknown;
        BlockUsePrediction cubePrediction = PredictCubePlacement(preSend: false);
        if (cubePrediction.Result == BlockUseResult.Success
            && VanillaStoneLocalPlacement.ForProtocol(_services.Version.Version.Protocol).TryCreate(_services.Version.Version.Protocol, _services.State, position, face, item, out StonePlacementMutation placement))
            stonePlacement = placement;
        return cubePrediction;

        bool IsOrdinaryCubeItem(Identifier id, ItemUseOnInfo contract)
            => contract.Kind == ItemUseOnKind.SimpleCubePlacement || VanillaPillarPlacement.Supports(_services.Version.Version.Protocol, id, contract, clicked.Source, JavaGameData.BlockShapes(_services.Version.Version.Protocol))
                || VanillaCreakingHeartPlacement.Supports(_services.Version.Version.Protocol, id, contract, clicked.Source, JavaGameData.BlockShapes(_services.Version.Version.Protocol));

        BlockUsePrediction PredictCubePlacement(bool preSend)
        {
            if (!_services.State.Features.Entities || preSend && !_services.State.EntityMembership.HasColumn(position))
                return BlockUsePrediction.Unknown;
            if (!TryReplacement(position, clicked, out BlockReplacementInfo replacement))
                return BlockUsePrediction.Unknown;
            // Legacy ItemBlock.canPlaceBlockOnSide keeps snow layers at the clicked cell and changes only its queried face. ItemBlock.onItemUse separately resolves its original face/destination, so a successful precheck must not substitute this cell for actual placement.
            bool replacesClicked = replacement.ReplacesClickedBlock || preSend && clicked.Block.Id.Path == "snow_layer";
            BlockPos destination = replacesClicked ? position : position.Offset(face);
            // An out-of-height state/write is not a proven false ItemBlock precheck. Its original world/permission/write phases differ; retain packet-only uncertainty rather than turning a later failure into a pre-send rejection.
            if (destination.Y < world.Dimension.MinY || destination.Y >= world.Dimension.MaxY)
                return preSend ? BlockUsePrediction.Unknown : BlockUsePrediction.Fail;
            if (world.GetColumn(destination) is null || !_services.State.EntityMembership.HasColumn(destination))
                return BlockUsePrediction.Unknown;
            if (!replacesClicked)
            {
                BlockState previous = _services.State.JukeboxPrediction.GetBlock(world, destination);
                if (!previous.IsValid || !TryReplacement(destination, previous, out replacement))
                    return BlockUsePrediction.Unknown;
            }
            if (!replacement.AllowsPlacement)
                return preSend ? BlockUsePrediction.Rejected : BlockUsePrediction.Fail;
            if (VanillaCreakingHeartPlacement.IsFamily(item.Item.Id)
                && !VanillaCreakingHeartPlacement.HasSafeGetterContext(world, _services.State.EntityMembership, _services.State.JukeboxPrediction, _services.State.RegistryTags, destination, face))
                return BlockUsePrediction.Unknown;
            return PredictPlacementObstruction(destination, preSend, [new(0, 0, 0, 1, 1, 1)]);
        }

        BlockUsePrediction PredictSlabPlacement(VanillaSlabPlacement slab, Identifier slabId)
        {
            if (!_services.State.Features.Entities || !_services.State.EntityMembership.HasColumn(position))
                return BlockUsePrediction.Unknown;
            bool replacesClicked;
            if (clicked.Block.Id == slabId)
            {
                if (!VanillaSlabPlacement.TryGetType(clicked, out string clickedType))
                    return BlockUsePrediction.Unknown;
                replacesClicked = VanillaSlabPlacement.ReplacesClicked(clickedType, face, slab.AboveHalf(position, cursor));
            }
            else
            {
                if (!TryReplacement(position, clicked, out BlockReplacementInfo clickedReplacement))
                    return BlockUsePrediction.Unknown;
                replacesClicked = clickedReplacement.ReplacesClickedBlock;
            }
            BlockPos destination = replacesClicked ? position : position.Offset(face);
            if (destination.Y < world.Dimension.MinY || destination.Y >= world.Dimension.MaxY
                || world.GetColumn(destination) is null || !_services.State.EntityMembership.HasColumn(destination))
                return BlockUsePrediction.Unknown;
            BlockState previous = _services.State.JukeboxPrediction.GetBlock(world, destination);
            if (!previous.IsValid)
                return BlockUsePrediction.Unknown;
            string type;
            if (previous.Block.Id == slabId)
            {
                if (!VanillaSlabPlacement.TryGetType(previous, out string previousType))
                    return BlockUsePrediction.Unknown;
                if (previousType == "double")
                    return BlockUsePrediction.Fail;
                type = "double";
            }
            else
            {
                if (!TryReplacement(destination, previous, out BlockReplacementInfo replacement))
                    return BlockUsePrediction.Unknown;
                if (!replacement.AllowsPlacement)
                    return BlockUsePrediction.Fail;
                type = face == Direction.Down || face != Direction.Up && slab.AboveHalf(position, cursor) ? "top" : "bottom";
            }
            if (!VanillaSlabPlacement.TryGetCollisionShape(previous.Source, slabId, type, JavaGameData.BlockShapes(_services.Version.Version.Protocol), out Aabb shape))
                return BlockUsePrediction.Unknown;
            return PredictPlacementObstruction(destination, preSend: false, [shape]);
        }

        BlockUsePrediction PredictStairPlacement(VanillaStairPlacement stair, Identifier stairId)
        {
            if (!_services.State.Features.Entities || !_services.State.EntityMembership.HasColumn(position)
                || !TryReplacement(position, clicked, out BlockReplacementInfo replacement))
                return BlockUsePrediction.Unknown;
            BlockPos destination = replacement.ReplacesClickedBlock ? position : position.Offset(face);
            if (destination.Y < world.Dimension.MinY || destination.Y >= world.Dimension.MaxY)
                return BlockUsePrediction.Fail;
            if (world.GetColumn(destination) is null || !_services.State.EntityMembership.HasColumn(destination))
                return BlockUsePrediction.Unknown;
            BlockState previous = _services.State.JukeboxPrediction.GetBlock(world, destination);
            if (!previous.IsValid || !TryReplacement(destination, previous, out replacement))
                return BlockUsePrediction.Unknown;
            if (!replacement.AllowsPlacement)
                return BlockUsePrediction.Fail;
            if (!stair.TryGetCollisionRepresentative(stairId, previous.Source, world, _services.State.EntityMembership, _services.State.JukeboxPrediction,
                position, destination, face, cursor, _services.Self.Yaw, out BlockState selected))
                return BlockUsePrediction.Unknown;
            if (JavaGameData.BlockShapes(_services.Version.Version.Protocol) is not IBlockCollisionGridSource grids
                || grids.GetCollisionGrid(selected) is not { } grid)
                return BlockUsePrediction.Unknown;
            return PredictPlacementObstruction(destination, preSend: false, grid.Boxes);
        }

        BlockUsePrediction PredictLadderPlacement(VanillaLadderPlacement ladder)
        {
            if (!_services.State.Features.Entities || !_services.State.EntityMembership.HasColumn(position)
                || face.GetAxis() == Axis.Y || clicked.Block.Id != Identifier.Minecraft("stone")
                || !TryReplacement(position, clicked, out BlockReplacementInfo replacement) || replacement.ReplacesClickedBlock)
                return BlockUsePrediction.Unknown;
            BlockPos destination = position.Offset(face);
            if (destination.Y < world.Dimension.MinY || destination.Y >= world.Dimension.MaxY)
                return BlockUsePrediction.Fail;
            if (world.GetColumn(destination) is null || !_services.State.EntityMembership.HasColumn(destination))
                return BlockUsePrediction.Unknown;
            BlockState previous = _services.State.JukeboxPrediction.GetBlock(world, destination);
            if (!previous.IsValid || !TryReplacement(destination, previous, out replacement))
                return BlockUsePrediction.Unknown;
            if (!replacement.AllowsPlacement)
                return BlockUsePrediction.Fail;
            // Nonreplacement horizontal placement tests the clicked face first. Literal stone is a proven support, so later view-dependent candidates are never selected.
            if (!ladder.TryGetStoneWallCollisionRepresentative(clicked, face, clicked.Source, JavaGameData.BlockShapes(_services.Version.Version.Protocol), out BlockState selected)
                || JavaGameData.BlockShapes(_services.Version.Version.Protocol) is not IBlockCollisionGridSource grids
                || grids.GetCollisionGrid(selected) is not { } grid)
                return BlockUsePrediction.Unknown;
            return PredictPlacementObstruction(destination, preSend: false, grid.Boxes);
        }

        BlockUsePrediction PredictChainPlacement(VanillaChainPlacement chain, Identifier chainId)
        {
            if (!_services.State.Features.Entities || !_services.State.EntityMembership.HasColumn(position)
                || !TryReplacement(position, clicked, out BlockReplacementInfo replacement))
                return BlockUsePrediction.Unknown;
            BlockPos destination = replacement.ReplacesClickedBlock ? position : position.Offset(face);
            if (destination.Y < world.Dimension.MinY || destination.Y >= world.Dimension.MaxY)
                return BlockUsePrediction.Fail;
            if (world.GetColumn(destination) is null || !_services.State.EntityMembership.HasColumn(destination))
                return BlockUsePrediction.Unknown;
            BlockState previous = _services.State.JukeboxPrediction.GetBlock(world, destination);
            if (!previous.IsValid || !TryReplacement(destination, previous, out replacement))
                return BlockUsePrediction.Unknown;
            if (!replacement.AllowsPlacement)
                return BlockUsePrediction.Fail;
            if (!chain.TryGetCollisionRepresentative(chainId, face, previous.Source, JavaGameData.BlockShapes(_services.Version.Version.Protocol), out BlockState selected)
                || JavaGameData.BlockShapes(_services.Version.Version.Protocol) is not IBlockCollisionGridSource grids
                || grids.GetCollisionGrid(selected) is not { } grid)
                return BlockUsePrediction.Unknown;
            return PredictPlacementObstruction(destination, preSend: false, grid.Boxes);
        }

        BlockUsePrediction PredictPlacementObstruction(BlockPos destination, bool preSend, ReadOnlySpan<Aabb> shapes)
        {
            if (_services.State.EntityMotion.IsLocalMountUnresolved || _services.ReadPhysicsState() is not { } physics || physics.BoundingBox.XSize <= 0 || physics.BoundingBox.YSize <= 0)
                return BlockUsePrediction.Unknown;
            if (VanillaPlacementCollision.Intersects(destination, shapes, physics.BoundingBox, _blockProfile))
                return preSend ? BlockUsePrediction.Rejected : BlockUsePrediction.Fail;
            _services.State.EntityGeometry.RefreshPlacementEnvelopes(_services.State.EntitiesOrNull);
            Aabb destinationCell = Aabb.BlockAt(destination.X, destination.Y, destination.Z);
            foreach (var entity in _services.State.Entities.All)
            {
                if (entity.Id == _services.Self.EntityId || data.IsAlwaysNonObstructingEntity(entity.Type.Id)
                    || _services.State.EntityMotion.IsKnownSpectator(entity, _services.State.TabList)
                    || _services.State.EntityGeometry.IsProvenPlacementNonCandidate(entity, destinationCell))
                    continue;
                bool? member = _services.State.EntityMembership.IsWorldQueryMember(entity);
                if (member is false)
                    continue;
                if (member is null || !_services.State.EntityMotion.IsRiderGeometrySupported(entity) || !_services.State.EntityGeometry.IsPositionKnown(entity))
                {
                    if (_services.State.CanUnresolvedEntityReach(entity, destinationCell))
                        return BlockUsePrediction.Unknown;
                    continue;
                }
                Aabb bounds;
                if (data is IEntityGeometrySource geometry && _services.State.EntityGeometry.TryGet(entity, geometry, out bounds, out bool blocksBuilding, _services.Version.Version.Protocol))
                {
                    if (!blocksBuilding)
                        continue;
                }
                else if (!EntityGeometryState.IsFixedCrystal(entity, _services.Version.Version.Protocol)
                    && data.TryGetFixedEntityDimensions(entity.Type.Id, out float width, out float height))
                    bounds = VanillaEntityBounds.Create(entity.Position, width, height).Box;
                else if (_services.State.CanUnresolvedEntityReach(entity, destinationCell))
                    return BlockUsePrediction.Unknown;
                else
                    continue;
                if (destinationCell.Intersects(bounds)
                    && !_services.State.EntityMotion.IsSpectator(entity, _services.State.TabList)
                    && VanillaPlacementCollision.Intersects(destination, shapes, bounds, _blockProfile))
                    return preSend ? BlockUsePrediction.Rejected : BlockUsePrediction.Fail;
            }
            return BlockUsePrediction.Success(_blockProfile.UseSwingIsLocal);
        }

        bool TryReplacement(BlockPos cell, BlockState state, out BlockReplacementInfo info)
        {
            BlockState lower = _services.State.JukeboxPrediction.GetBlock(world, cell.Below());
            return data.TryGetCubeReplacement(state.StateId, lower.IsValid ? lower.StateId : null, out info);
        }
    }
}
