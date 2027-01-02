using Umpk.Client.Actions;
using Umpk.Client.Events;
using Umpk.Client.Internal;
using Umpk.Client.Navigation;
using Umpk.Data.Java;
using Umpk.Game.Entities;
using Umpk.Game.Items;
using Umpk.Game.Players;
using Umpk.Game.Registries;
using Umpk.Geometry;
using Umpk.Physics;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Client.Appliers;

/// <summary>Applies entity state: spawn/despawn, relative and absolute movement, head look, velocity, metadata, effects, attributes, passengers, equipment, item pickup, and entity status. Requires the Entities feature.</summary>
internal sealed class EntityApplier : IApplier
{
    public async ValueTask<bool> TryApplyAsync(object packet, ApplierContext context, CancellationToken ct)
    {
        EntityStore store = context.State.Entities;
        switch (packet)
        {
            // add_entity is the SpawnObject packet on every version below 1.14, where its type id lives in an id space disjoint from add_mob's. From 1.14 the two merged and the space parameter is inert. Getting this wrong does not produce a miss, it produces a wrong name.
            //
            // The spawn's INITIAL VELOCITY rides the same frame and is applied here, through the same scale decode and the same self routing set_entity_motion uses, so the two cannot diverge. See SpawnVelocity for the wire form per era and for what vanilla does with the value.
            case ClientboundAddEntityPacket add:
                Vec3d addVelocity = SpawnVelocity(add.VelocityX, add.VelocityY, add.VelocityZ, add.ModernVelocityRaw);
                await SpawnAsync(store, context, add.EntityId, add.Uuid, add.TypeId, EntitySpawnSpace.Object,
                    add.X, add.Y, add.Z, add.YRot, add.XRot, add.YHeadRot, addVelocity, objectData: add.Data).ConfigureAwait(false);
                TryApplySelfVelocity(context, add.EntityId, addVelocity);
                return true;

            case ClientboundAddMobPacket mob:
                Vec3d mobVelocity = SpawnVelocity(mob.VelocityX, mob.VelocityY, mob.VelocityZ, modernVelocityRaw: null);
                mobVelocity = LegacyAmbientMobProfile.SpawnVelocity(context.Version.Version.Protocol, mob.TypeId, mob.VelocityX, mob.VelocityY, mob.VelocityZ, mobVelocity);
                await SpawnAsync(store, context, mob.EntityId, mob.Uuid, mob.TypeId, EntitySpawnSpace.Living,
                    mob.X, mob.Y, mob.Z, mob.Yaw, mob.Pitch, mob.HeadPitch, mobVelocity, mob.Metadata).ConfigureAwait(false);
                TryApplySelfVelocity(context, mob.EntityId, mobVelocity);
                return true;

            // add_player and add_experience_orb carry no type id: the packet identity is the type, so the type is resolved by key rather than by a made-up id. None of these three frames carries a velocity on any protocol, so they spawn at rest and the velocity parameter is left at its default.
            case ClientboundAddPlayerPacket player:
                await SpawnKeyedAsync(store, context, player.EntityId, player.Uuid, PlayerType,
                    player.X, player.Y, player.Z, player.Yaw, player.Pitch, player.Yaw, player.Metadata).ConfigureAwait(false);
                return true;

            case ClientboundAddExperienceOrbPacket orb:
                await SpawnKeyedAsync(store, context, orb.EntityId, Guid.Empty, ExperienceOrbType,
                    orb.X, orb.Y, orb.Z, 0, 0, 0).ConfigureAwait(false);
                return true;

            case ClientboundAddPaintingPacket painting:
                await SpawnKeyedAsync(store, context, painting.EntityId, painting.Uuid ?? Guid.Empty, PaintingType,
                    painting.Position.X, painting.Position.Y, painting.Position.Z, HangingEntityState.Yaw(HangingEntityState.Horizontal(painting.Facing)), 0, 0, painting: painting).ConfigureAwait(false);
                return true;

            case ClientboundRemoveEntitiesPacket remove:
                foreach (int id in remove.EntityIds)
                {
                    if (store.Remove(id) is { } removed)
                    {
                        context.State.PacketBases.Remove(removed);
                        context.State.HangingEntities.Remove(removed);
                        context.State.EntityMotion.Remove(removed);
                        context.State.EntityGeometry.Remove(removed);
                        context.State.EntityMembership.Remove(removed);
                    }
                    await context.PublishAsync(new EntityRemoved(id)).ConfigureAwait(false);
                }

                return true;

            case ClientboundMoveEntityPosPacket move:
                if (store.TryGet(move.EntityId, out Entity? posEntity) && posEntity is not null)
                {
                    Vec3d target = DecodeRelative(posEntity, context, move.Steps, move.DeltaX, move.DeltaY, move.DeltaZ, out VanillaPositionStep[] movePath);
                    if (IsSteered(posEntity, context))
                        return true;

                    context.State.EntityTrail.Leave(posEntity, context.State.SessionTick);
                    bool deferred = (movePath.Length != 0 && context.State.EntityMotion.TryObservePath(posEntity, movePath, null, null, move.StartImmediately))
                        || context.State.EntityMotion.TryObserveInterpolation(posEntity, target, null, null);
                    if (!deferred)
                    {
                        posEntity.Position = context.State.HangingEntities.Place(posEntity, target);
                        context.State.EntityGeometry.ObservePosition(posEntity, independent: true);
                        context.State.EntityMembership.ObserveShulkerPosition(posEntity);
                    }
                    posEntity.OnGround = move.OnGround;
                    if (!deferred)
                        await context.PublishAsync(new EntityMoved(move.EntityId)).ConfigureAwait(false);
                }

                return true;

            case ClientboundMoveEntityRotPacket rot:
                if (store.TryGet(rot.EntityId, out Entity? rotEntity) && rotEntity is not null)
                {
                    if (IsSteered(rotEntity, context))
                        return true;

                    context.State.EntityTrail.Leave(rotEntity, context.State.SessionTick);
                    Vec3d previous = rotEntity.Position;
                    Vec3d? target = null;
                    EntityPacketPosition profile = EntityPacketPosition.ForProtocol(context.Version.Version.Protocol);
                    if (profile.RotationUsesPacketBase)
                    {
                        target = profile.Decode(context.State.PacketBases.Get(rotEntity), 0, 0, 0);
                        context.State.PacketBases.Set(rotEntity, target.Value);
                    }
                    if (!context.State.EntityMotion.TryObserveInterpolation(rotEntity, target, SignedPacketAngle(rot.Yaw), SignedPacketAngle(rot.Pitch)))
                    {
                        if (target is { } current)
                        {
                            rotEntity.Position = context.State.HangingEntities.Place(rotEntity, current);
                            context.State.EntityGeometry.ObservePosition(rotEntity);
                            context.State.EntityMembership.ObserveShulkerPosition(rotEntity);
                        }
                        rotEntity.Yaw = SignedPacketAngle(rot.Yaw);
                        rotEntity.Pitch = SignedPacketAngle(rot.Pitch);
                    }
                    rotEntity.OnGround = rot.OnGround;
                    if (rotEntity.Position != previous)
                        await context.PublishAsync(new EntityMoved(rot.EntityId)).ConfigureAwait(false);
                }

                return true;

            case ClientboundMoveEntityPosRotPacket posRot:
                if (store.TryGet(posRot.EntityId, out Entity? prEntity) && prEntity is not null)
                {
                    Vec3d target = DecodeRelative(prEntity, context, posRot.Steps, posRot.DeltaX, posRot.DeltaY, posRot.DeltaZ, out VanillaPositionStep[] rotationPath);
                    if (IsSteered(prEntity, context))
                        return true;

                    context.State.EntityTrail.Leave(prEntity, context.State.SessionTick);
                    bool deferred = (rotationPath.Length != 0 && context.State.EntityMotion.TryObservePath(prEntity, rotationPath, SignedPacketAngle(posRot.Yaw), SignedPacketAngle(posRot.Pitch), posRot.StartImmediately))
                        || context.State.EntityMotion.TryObserveInterpolation(prEntity, target, SignedPacketAngle(posRot.Yaw), SignedPacketAngle(posRot.Pitch));
                    if (!deferred)
                    {
                        prEntity.Position = context.State.HangingEntities.Place(prEntity, target);
                        prEntity.Yaw = SignedPacketAngle(posRot.Yaw);
                        prEntity.Pitch = SignedPacketAngle(posRot.Pitch);
                        context.State.EntityGeometry.ObservePosition(prEntity, independent: true);
                        context.State.EntityMembership.ObserveShulkerPosition(prEntity);
                    }
                    prEntity.OnGround = posRot.OnGround;
                    if (!deferred)
                        await context.PublishAsync(new EntityMoved(posRot.EntityId)).ConfigureAwait(false);
                }

                return true;

            case ClientboundTeleportEntityPacket teleport:
                if (store.TryGet(teleport.EntityId, out Entity? tpEntity) && tpEntity is not null)
                {
                    context.State.EntityTrail.Leave(tpEntity, context.State.SessionTick);
                    if (teleport.ModernValues is null && IsSteered(tpEntity, context))
                    {
                        context.State.PacketBases.Set(tpEntity, new Vec3d(teleport.X, teleport.Y, teleport.Z));
                        return true;
                    }

                    // A modern relative teleport changes displayed state; the independent base is replaced by entity_position_sync instead.
                    _ = context.State.PacketBases.Get(tpEntity);
                    Vec3d previous = tpEntity.Position;
                    bool deferred;
                    if (teleport.ModernValues is { } change)
                    {
                        deferred = context.State.EntityMotion.TryObserveTeleport(tpEntity, change, teleport.Relatives);
                        if (!deferred)
                        {
                            var source = new PositionMoveRotation(tpEntity.Position, tpEntity.Velocity, tpEntity.Yaw, tpEntity.Pitch);
                            PositionMoveRotation destination = EntityTeleportProfile.ForProtocol(context.Version.Version.Protocol).Resolve(source, change, teleport.Relatives);
                            tpEntity.Position = context.State.HangingEntities.Place(tpEntity, destination.Position);
                            context.State.EntityMotion.SetCurrentVelocity(tpEntity, destination.DeltaMovement);
                            tpEntity.Yaw = destination.YRot;
                            tpEntity.Pitch = destination.XRot;
                        }
                    }
                    else
                    {
                        var target = new Vec3d(teleport.X, teleport.Y, teleport.Z);
                        deferred = context.State.EntityMotion.TryObserveLegacyTeleport(tpEntity, target, SignedPacketAngle(teleport.Yaw), SignedPacketAngle(teleport.Pitch), context.State.EntityGeometry);
                        if (!deferred)
                        {
                            tpEntity.Position = context.State.HangingEntities.Place(tpEntity, target);
                            tpEntity.Yaw = SignedPacketAngle(teleport.Yaw);
                            tpEntity.Pitch = SignedPacketAngle(teleport.Pitch);
                        }
                    }
                    if (EntityPacketPosition.ForProtocol(context.Version.Version.Protocol).TeleportResetsPacketBase)
                        context.State.PacketBases.Set(tpEntity, new Vec3d(teleport.X, teleport.Y, teleport.Z));
                    tpEntity.OnGround = teleport.OnGround;
                    if (!deferred || tpEntity.Position != previous)
                    {
                        context.State.EntityGeometry.ObservePosition(tpEntity, independent: teleport.ModernValues is null || (teleport.Relatives & 7) == 0);
                        context.State.EntityMembership.ObserveShulkerPosition(tpEntity);
                        await context.PublishAsync(new EntityMoved(teleport.EntityId)).ConfigureAwait(false);
                    }
                }

                return true;

            case ClientboundEntityPositionSyncPacket sync:
                if (store.TryGet(sync.EntityId, out Entity? syncEntity) && syncEntity is not null)
                {
                    context.State.PacketBases.Set(syncEntity, sync.Values.Position);
                    if (IsSteered(syncEntity, context))
                        return true;

                    context.State.EntityTrail.Leave(syncEntity, context.State.SessionTick);
                    Vec3d previous = syncEntity.Position;
                    bool deferred = context.State.EntityMotion.TryObservePositionSync(syncEntity, sync.Values, DecodePath(sync.Path), sync.Path is EntityPositionPath.Stepped { StartImmediately: true });
                    if (sync.Path?.HeadYRot is { } headYaw)
                        syncEntity.HeadYaw = headYaw;
                    if (!deferred)
                    {
                        syncEntity.Position = context.State.HangingEntities.Place(syncEntity, sync.Values.Position);
                        syncEntity.Yaw = sync.Values.YRot;
                        syncEntity.Pitch = sync.Values.XRot;
                    }
                    syncEntity.OnGround = sync.OnGround;
                    if (!deferred || syncEntity.Position != previous)
                    {
                        context.State.EntityGeometry.ObservePosition(syncEntity, independent: true);
                        context.State.EntityMembership.ObserveShulkerPosition(syncEntity);
                        await context.PublishAsync(new EntityMoved(sync.EntityId)).ConfigureAwait(false);
                    }
                }

                return true;

            case ClientboundMoveVehiclePacket vehicleMove:
                await ApplyVehicleCorrectionAsync(store, vehicleMove, context, ct).ConfigureAwait(false);
                return true;

            case ClientboundRotateHeadPacket head:
                if (store.TryGet(head.EntityId, out Entity? headEntity) && headEntity is not null)
                    headEntity.HeadYaw = SignedPacketAngle(head.HeadYaw);

                return true;

            // Every server-applied velocity arrives here: knockback from a mob or a player, an explosion, a piston, a fishing rod, or a bounce. The vanilla client includes the local player in its entity lookup, so the player's own id resolves and the update sets its delta movement. Self is not in UMPK's entity store, so the store lookup alone dropped every knockback aimed at the client.
            case ClientboundSetEntityMotionPacket motion:
                Vec3d motionVelocity = ReadVelocity(motion);
                if (!TryApplySelfVelocity(context, motion.EntityId, motionVelocity)
                    && store.TryGet(motion.EntityId, out Entity? motionEntity) && motionEntity is not null)
                    context.State.EntityMotion.ObserveVelocity(motionEntity, motionVelocity);

                return true;

            // 26.4+: an impulse, which the client adds to the current velocity. Explosions and other server pushes use it in place of an absolute velocity.
            case ClientboundAddEntityMotionPacket impulse:
                Vec3d added = LowPrecisionVelocity.Decode(impulse.ImpulseRaw);
                if (!TryApplySelfVelocity(context, impulse.EntityId, context.State.Self.Velocity.Add(added))
                    && store.TryGet(impulse.EntityId, out Entity? impulseEntity) && impulseEntity is not null)
                    context.State.EntityMotion.ObserveVelocity(impulseEntity, impulseEntity.Velocity.Add(added));

                return true;

            // The decoded fields are written into the tracked entity's tier-1 (index-keyed) metadata store before the event is published, so a subscriber that reads Metadata sees this frame's values. Publishing the event alone left the store permanently empty on EVERY protocol: health, custom name, name visibility, pose, age and item-entity contents were decoded off the wire and then dropped on the floor, which is indistinguishable from the packet never arriving. Storing them is only half of it: the typed Entity properties are the surface a consumer actually reads, so the semantic keys are projected onto them here (tier 2).
            case ClientboundSetEntityDataPacket metadata:
                if (store.TryGet(metadata.EntityId, out Entity? metadataEntity) && metadataEntity is not null)
                {
                    bool hangingMoved = ApplyMetadata(metadataEntity, metadata.Metadata, context);
                    await context.PublishAsync(new EntityMetadataChanged(metadata.EntityId)).ConfigureAwait(false);
                    if (hangingMoved)
                        await context.PublishAsync(new EntityMoved(metadata.EntityId)).ConfigureAwait(false);
                }

                return true;

            case ClientboundUpdateMobEffectPacket effect:
                await ApplyEffectAsync(store, context, effect).ConfigureAwait(false);
                return true;

            case ClientboundUpdateAttributesPacket attributes:
                ApplyAttributes(store, context, attributes);
                return true;

            case ClientboundRemoveMobEffectPacket removeEffect:
                if (removeEffect.EntityId == context.State.Self.EntityId)
                {
                    context.State.Self.RemoveEffect(removeEffect.EffectId);
                    context.PhysicsConditionsDirty();
                    await context.PublishAsync(new EntityEffectRemoved(removeEffect.EntityId, removeEffect.EffectId)).ConfigureAwait(false);
                }
                else if (store.TryGet(removeEffect.EntityId, out Entity? reEntity) && reEntity is not null)
                {
                    reEntity.RemoveEffect(removeEffect.EffectId);
                    await context.PublishAsync(new EntityEffectRemoved(removeEffect.EntityId, removeEffect.EffectId)).ConfigureAwait(false);
                }

                return true;

            // The decoded slot is written into the tracked entity BEFORE the event is published, for the same reason set_entity_data does it: Entity.Equipment is the surface a consumer reads, and publishing an event alone would leave that dictionary permanently empty. Nothing applied this packet on any protocol before, so even the eras that already decoded it (47, and 735 upward) threw the result away. From 1.16 the packet is a list of slots, which has its own arm below.
            case ClientboundSetEquipmentPacket equipment when equipment.LegacyItem is not null:
                if (store.TryGet(equipment.EntityId, out Entity? equipEntity) && equipEntity is not null)
                {
                    equipEntity.SetEquipment(
                        equipment.LegacySlot,
                        equipment.LegacyItem.IsEmpty ? null : equipment.LegacyItem);
                    await context.PublishAsync(
                        new EntityEquipmentChanged(equipment.EntityId, equipment.LegacySlot)).ConfigureAwait(false);
                }

                return true;

            case ClientboundSetEquipmentPacket { Slots: { } slots } worn:
                if (store.TryGet(worn.EntityId, out Entity? wearer) && wearer is not null)
                    foreach (EquipmentSlotItem slot in slots)
                    {
                        wearer.SetEquipment(slot.Slot, slot.Item.IsEmpty ? null : slot.Item);
                        await context.PublishAsync(new EntityEquipmentChanged(worn.EntityId, slot.Slot)).ConfigureAwait(false);
                    }

                return true;

            case ClientboundSetPassengersPacket passengers:
                ApplyPassengers(store, passengers, context);
                await context.PublishAsync(new EntityPassengersChanged(passengers.VehicleId)).ConfigureAwait(false);
                return true;

            case ClientboundSetEntityLinkPacket link:
                if (store.TryGet(link.SourceId, out Entity? envelopeSource) && envelopeSource is not null)
                    context.State.EntityGeometry.InvalidatePlacementEnvelope(envelopeSource);
                if (store.TryGet(link.DestId, out Entity? envelopeDestination) && envelopeDestination is not null)
                    context.State.EntityGeometry.InvalidatePlacementEnvelope(envelopeDestination);
                Entity? previousVehicle = VehicleOf(link.SourceId);
                if (link.LegacyLeash == false && store.TryGet(link.SourceId, out Entity? linkedActor) && linkedActor is not null && store.TryGet(link.DestId, out _))
                {
                    context.State.EntityGeometry.InvalidateFallingBlock(linkedActor);
                    if (LegacyFallingBlockProfile.UsesVoxelCollisionQuery(context.Version.Version.Protocol))
                        context.State.EntityMembership.InvalidateFallingRegistration(linkedActor);
                }
                Entity? leftVehicle = context.State.EntityMotion.LocalMount;
                context.State.EntityMotion.ObserveLocalLegacyMount(context.State.Self.EntityId, link.SourceId, link.DestId, link.LegacyLeash, store.Get(link.DestId));
                StepOffLegacyVehicle(leftVehicle, context);
                context.State.EntityMotion.ObserveLeash(store, context.Version.Version.Protocol, context.State.Self.EntityId, link);
                context.State.EntityMotion.ObserveLegacyLink(store, context.State.EntityGeometry, context.Version.Version.Protocol, context.State.Self.EntityId, link);
                if (EntityMotionState.UsesLegacyMountTraversal(context.Version.Version.Protocol) && link.LegacyLeash == false)
                {
                    if (store.TryGet(link.SourceId, out Entity? source) && !context.State.EntityGeometry.IsPositionKnown(source))
                        context.State.EntityMembership.InvalidateLegacyRiderRegistration(source);
                    if (store.TryGet(link.DestId, out Entity? destination) && !context.State.EntityGeometry.IsPositionKnown(destination))
                        context.State.EntityMembership.InvalidateLegacyRiderRegistration(destination);
                }
                Entity? currentVehicle = VehicleOf(link.SourceId);
                if (!ReferenceEquals(previousVehicle, currentVehicle))
                {
                    if (previousVehicle is not null)
                        await context.PublishAsync(new EntityPassengersChanged(previousVehicle.Id)).ConfigureAwait(false);
                    if (currentVehicle is not null)
                        await context.PublishAsync(new EntityPassengersChanged(currentVehicle.Id)).ConfigureAwait(false);
                }
                return true;

                Entity? VehicleOf(int id) => id == context.State.Self.EntityId ? context.State.Self.Vehicle : store.Get(id)?.Vehicle;

            case ClientboundUseBedPacket bed:
                if (store.TryGet(bed.PlayerId, out Entity? sleepingPlayer) && sleepingPlayer is not null)
                {
                    Vec3d previous = sleepingPlayer.Position;
                    if (context.State.EntityGeometry.BeginLegacySleep(sleepingPlayer, context.State.WorldOrNull,
                        JavaGameData.BedInteractionData(context.Version.Version.Protocol), bed.Position, context.State.EntityMembership))
                        context.State.EntityMotion.SetCurrentVelocity(sleepingPlayer, Vec3d.Zero);
                    if (sleepingPlayer.Position != previous)
                        await context.PublishAsync(new EntityMoved(bed.PlayerId)).ConfigureAwait(false);
                }
                return true;

            case ClientboundAnimatePacket { Action: 2 } wake:
                if (store.TryGet(wake.EntityId, out Entity? wakingPlayer) && wakingPlayer is not null)
                {
                    Vec3d previous = wakingPlayer.Position;
                    context.State.EntityGeometry.WakeLegacyPlayer(wakingPlayer, context.State.WorldOrNull,
                        JavaGameData.BedInteractionData(context.Version.Version.Protocol), context.State.EntityMembership);
                    if (wakingPlayer.Position != previous)
                        await context.PublishAsync(new EntityMoved(wake.EntityId)).ConfigureAwait(false);
                }
                return true;

            case ClientboundTakeItemEntityPacket pickup:
                ItemPickupProfile pickupProfile = ItemPickupProfile.ForProtocol(context.Version.Version.Protocol);
                if (store.TryGet(pickup.ItemEntityId, out Entity? taken) && taken is not null
                    && pickupProfile.ShrinksItemStack && TryShrinkItem(taken, pickup.Amount ?? 0, context))
                    await context.PublishAsync(new EntityMetadataChanged(pickup.ItemEntityId)).ConfigureAwait(false);
                else if (!(pickupProfile.KeepsExperienceOrb && taken?.Type.Id == ExperienceOrbType)
                    && store.Remove(pickup.ItemEntityId) is { } pickedUp)
                {
                    context.State.PacketBases.Remove(pickedUp);
                    context.State.HangingEntities.Remove(pickedUp);
                    context.State.EntityMotion.Remove(pickedUp);
                    context.State.EntityGeometry.Remove(pickedUp);
                    context.State.EntityMembership.Remove(pickedUp);
                }
                await context.PublishAsync(new ItemPickedUp(pickup.ItemEntityId, pickup.CollectorEntityId, pickup.Amount ?? 0)).ConfigureAwait(false);
                return true;

            case ClientboundEntityEventPacket entityEvent:
                if (entityEvent.EventId == 3 && store.TryGet(entityEvent.EntityId, out Entity? dyingPlayer) && dyingPlayer is not null
                    && context.State.EntityGeometry.ObserveLegacyDeath(dyingPlayer))
                {
                    if (context.MetadataKeys.TryResolveIndex(dyingPlayer.Type, EntityMetadataKeys.Health, out int healthIndex))
                        dyingPlayer.Metadata.Set(healthIndex, MetadataValue.Float(0));
                    LegacyPlayerGeometryProfile profile = LegacyPlayerGeometryProfile.ForProtocol(context.Version.Version.Protocol);
                    // Original remote-player damage overrides perform no local damage calculation. These packet paths retain the constructor/reset damage yaw of zero.
                    context.State.EntityMotion.SetCurrentVelocity(dyingPlayer, profile.DeathVelocity(dyingPlayer.Yaw, damageYaw: 0));
                    if (profile.ClearsFireOnDeath && (!dyingPlayer.Metadata.TryGet(0, out MetadataValue flags) || flags.Kind == MetadataValueKind.Byte))
                    {
                        byte value = flags.Kind == MetadataValueKind.Byte ? unchecked((byte)flags.AsByte()) : (byte)0;
                        dyingPlayer.Metadata.Set(0, MetadataValue.Byte(unchecked((sbyte)(value & ~1))));
                        context.State.EntityGeometry.ObserveMetadata(dyingPlayer, 0);
                    }
                }
                if (entityEvent.EventId == 3 && ModernHardCollisionProfile.Supports(context.Version.Version.Protocol)
                    && store.TryGet(entityEvent.EntityId, out Entity? dyingShulker) && dyingShulker is not null && dyingShulker.Type.Id == Identifier.Minecraft("shulker")
                    && context.MetadataKeys.TryResolveIndex(dyingShulker.Type, EntityMetadataKeys.Health, out int shulkerHealth))
                    // Original LivingEntity.handleEntityEvent(3) sets non-player health to zero before publishing the death effects. The hard-box predicate reads that health independently of placement obstruction.
                    dyingShulker.Metadata.Set(shulkerHealth, MetadataValue.Float(0));
                if (entityEvent.EventId is BoatPulledDown or BoatThrownUp && store.TryGet(entityEvent.EntityId, out Entity? boat) && boat is not null && IsSteered(boat, context) && RidingProfile.IsBoat(boat))
                    boat.Velocity = BoatRules.ForProtocol(context.Version.Version.Protocol).AfterBubbleColumn(boat.Velocity, entityEvent.EventId == BoatPulledDown);
                if (store.TryGet(entityEvent.EntityId, out Entity? statusCow) && statusCow is not null)
                {
                    context.State.EntityMotion.ObserveCowStatus(statusCow, entityEvent.EventId);
                    _ = context.State.EntityMotion.ObserveLegacyAmbientStatus(statusCow, entityEvent.EventId);
                }
                await context.PublishAsync(new EntityStatusChanged(entityEvent.EntityId, entityEvent.EventId)).ConfigureAwait(false);
                return true;

            case ClientboundDamageEventPacket damage:
                // damage is transient (no entity-state field); surface it as an event.
                await context.PublishAsync(new EntityDamaged(
                    damage.EntityId, damage.SourceTypeId, damage.SourceCauseId, damage.SourceDirectId, damage.SourcePosition)).ConfigureAwait(false);
                return true;

            case ClientboundHurtAnimationPacket hurt:
                await context.PublishAsync(new EntityHurt(hurt.EntityId, hurt.Yaw)).ConfigureAwait(false);
                return true;

            default:
                return false;
        }
    }

    /// <summary>The velocity a <c>set_entity_motion</c> frame carries, in blocks per tick.</summary>
    /// <remarks>Two wire forms, and the era decides which one holds the value. Through protocol 772 the packet is three shorts of <c>value * 8000</c>, clamped SERVER-side to +/-3.9 before they are written, which is why the client applies no clamp of its own. From 1.21.9 (protocol 773, so 1.21.9/1.21.10/1.21.11/26.1/26.2) the three shorts are replaced by the low-precision quantized block and the bound codec parks it in <c>ModernVelocityRaw</c> with the shorts left at literal zero, so reading the shorts on those protocols yields zero for every entity.</remarks>
    private static Vec3d ReadVelocity(ClientboundSetEntityMotionPacket motion)
        => SpawnVelocity(motion.VelocityX, motion.VelocityY, motion.VelocityZ, motion.ModernVelocityRaw);

    /// <summary>The velocity a spawn frame (<c>add_entity</c> / <c>add_mob</c>) or a <c>set_entity_motion</c> frame carries, in blocks per tick. One decode for both, so the two paths cannot drift apart.</summary>
    /// <remarks>
    /// <para>Wire form. Through protocol 772 the value is three shorts of <c>value * 8000</c>, clamped server-side to +/-3.9 before encoding. Spawn and motion packets use identical arithmetic, so the client applies no clamp of its own. From 1.21.9 (protocol 773) the three shorts are replaced by the low-precision quantized block, and the bound codec parks it in <c>ModernVelocityRaw</c> with the shorts left at literal zero.</para>
    /// <para>One era omits the field: on 1.8 the three shorts are written ONLY when <c>data &gt; 0</c>, so the codec leaves them at zero otherwise and this returns the zero vector, which is what the vanilla client does too. <c>add_player</c>, <c>add_experience_orb</c> and <c>add_painting</c> carry no velocity at all.</para>
    /// <para>From 1.21.5 every spawned type applies the wire velocity directly. Earlier clients applied it in selected entity types. Remote players use their native spawn policy below; other types currently retain the decoded wire report pending their controller integration.</para>
    /// </remarks>
    private static Vec3d SpawnVelocity(short velocityX, short velocityY, short velocityZ, byte[]? modernVelocityRaw)
        => modernVelocityRaw is { } raw
            ? LowPrecisionVelocity.Decode(raw)
            : new Vec3d(velocityX / 8000.0, velocityY / 8000.0, velocityZ / 8000.0);

    /// <summary>Routes a server-applied velocity to <see cref="Umpk.Client.State.SelfState"/> when it names the local player, returning whether it did. Shared by the spawn and <c>set_entity_motion</c> arms.</summary>
    /// <remarks>Self is not in the entity store, so a store lookup alone drops every velocity aimed at the client. Writing self state is also only half of it: the physics engine steps from its OWN fields and syncs the result back into self state every tick, so a velocity left in the field alone is overwritten before it can move anything, which is why <see cref="ApplierContext.PhysicsVelocityDirty"/> is pushed here. A vanilla server never spawns the local player through <c>add_entity</c> (its own tracker does not track a player to itself), so the spawn caller is defensive; it costs one comparison and keeps the two arms structurally identical.</remarks>
    private static bool TryApplySelfVelocity(ApplierContext context, int entityId, Vec3d velocity)
    {
        if (entityId != context.State.Self.EntityId)
            return false;

        context.State.Self.Velocity = velocity;
        context.PhysicsVelocityDirty();
        return true;
    }

    private static Vec3d DecodeRelative(Entity entity, ApplierContext context, IReadOnlyList<EntityMoveStep> steps, short x, short y, short z, out VanillaPositionStep[] path)
    {
        EntityPacketPosition profile = EntityPacketPosition.ForProtocol(context.Version.Version.Protocol);
        Vec3d position = context.State.PacketBases.Get(entity);
        path = [];
        if (steps.Count != 0 && context.Version.Version.Protocol >= 777)
        {
            path = new VanillaPositionStep[steps.Count];
            for (int index = 0; index < steps.Count; index++)
            {
                EntityMoveStep step = steps[index];
                position = profile.Decode(position, step.DeltaX, step.DeltaY, step.DeltaZ);
                path[index] = new(position, step.Ticks);
            }
        }
        else
            position = profile.Decode(position, steps, x, y, z);
        context.State.PacketBases.Set(entity, position);
        return position;
    }

    private static VanillaPositionStep[] DecodePath(EntityPositionPath? path)
    {
        if (path is not EntityPositionPath.Stepped stepped)
            return [];
        var result = new VanillaPositionStep[stepped.Steps.Count];
        for (int index = 0; index < result.Length; index++)
            result[index] = new(stepped.Steps[index].Position, stepped.Steps[index].TickOffset);
        return result;
    }

    // 1.8.9-client-decompiled gv.java and 26.3-client-decompiled ClientboundMoveEntityPacket.java expose signed angles; PacketReader.ReadAngle intentionally exposes unsigned degrees.
    private static float SignedPacketAngle(float angle) => angle >= 180.0F ? angle - 360.0F : angle;

    private static readonly Identifier PlayerType = Identifier.Minecraft("player");
    private static readonly Identifier ExperienceOrbType = Identifier.Minecraft("experience_orb");
    private static readonly Identifier ItemType = Identifier.Minecraft("item");
    private static readonly Identifier PaintingType = Identifier.Minecraft("painting");

    private static ValueTask SpawnAsync(
        EntityStore store, ApplierContext context, int entityId, Guid uuid, int typeId, EntitySpawnSpace space,
        double x, double y, double z, float yaw, float pitch, float headYaw, Vec3d velocity, EntityMetadataList? initialMetadata = null, int? objectData = null)
    {
        RegistryEntry<EntityTypeDefinition> type =
            context.EntityTypes.Resolve(context.State.Registries, typeId < 0 ? 0 : typeId, space);

        // From 1.20.2 add_player is gone and players arrive here, on the generic spawn path, carrying the player entity type. That is the only signal available, so the profile hook keys on it.
        return AddAsync(store, context, entityId, uuid, type, x, y, z, yaw, pitch, headYaw, velocity,
            isPlayer: type.Id == PlayerType, initialMetadata, objectData);
    }

    private static ValueTask SpawnKeyedAsync(
        EntityStore store, ApplierContext context, int entityId, Guid uuid, Identifier typeKey,
        double x, double y, double z, float yaw, float pitch, float headYaw, EntityMetadataList? initialMetadata = null,
        ClientboundAddPaintingPacket? painting = null) =>
        AddAsync(store, context, entityId, uuid,
            context.EntityTypes.ResolveByKey(context.State.Registries, typeKey),
            x, y, z, yaw, pitch, headYaw, Vec3d.Zero,
            // The packet identity IS the type here, so a player spawn stays a player spawn even when the era's registry has no player key and the type degrades to the unknown placeholder.
            isPlayer: typeKey == PlayerType, initialMetadata, painting: painting);

    private static async ValueTask AddAsync(
        EntityStore store, ApplierContext context, int entityId, Guid uuid,
        RegistryEntry<EntityTypeDefinition> type,
        double x, double y, double z, float yaw, float pitch, float headYaw, Vec3d velocity,
        bool isPlayer, EntityMetadataList? initialMetadata, int? objectData = null, ClientboundAddPaintingPacket? painting = null)
    {
        // The key source is what makes the typed metadata properties readable at all: Entity builds its metadata store around it, and an entity constructed without one answers false to every tier-2 lookup no matter how complete the raw store is.
        //
        // The spawn velocity is set HERE, in the initializer, rather than after store.Add: EntitySpawned is published below and a subscriber that reads the new entity's Velocity has to see this frame's value, not a zero that a later set_entity_motion happens to correct.
        var entity = new Entity(entityId, uuid, type, context.MetadataKeys)
        {
            Position = new Vec3d(x, y, z),
            Yaw = SignedPacketAngle(yaw),
            Pitch = SignedPacketAngle(pitch),
            HeadYaw = SignedPacketAngle(headYaw),
            Velocity = velocity,
            VillagerData = VillagerDefaults.For(type.Id, context.Version.Version.Protocol),
        };

        context.State.HangingEntities.Register(entity, context.Version.Version.Protocol, objectData ?? 0, painting);

        // The spawn packet carries the uuid but never the name, so the profile comes from the tab list. A spawn that beats its own tab-list entry onto the wire leaves this null; UiApplier backfills it when the entry lands, so the ordering does not decide whether a name is ever resolvable.
        if (isPlayer && context.State.TabList.TryGet(uuid, out TabListEntry? tabEntry))
            entity.PlayerProfile = tabEntry.Profile;

        // Through 1.14.4 the spawn frame itself carries metadata. Install it before publishing the completed spawn, since an unchanged native field may never arrive again in a dirty-only update.
        context.State.EntityGeometry.RegisterPlacementEnvelope(entity, context.Version.Version.Protocol, store);
        context.State.EntityGeometry.Register(entity, JavaGameData.EntityGeometryData(context.Version.Version.Protocol), context.Version.Version.Protocol, isPlayer);
        context.State.EntityMotion.RegisterFallingBlock(entity, context.Version.Version.Protocol, objectData, context.State.EntityGeometry);
        int? healthIndex = context.MetadataKeys.TryResolveIndex(entity.Type, EntityMetadataKeys.Health, out int resolvedHealthIndex) ? resolvedHealthIndex : null;
        context.State.EntityMembership.Register(entity, context.Version.Version.Protocol, isPlayer, healthIndex);
        if (LegacyFallingBlockProfile.UsesVoxelCollisionQuery(context.Version.Version.Protocol) && LegacyFallingBlockProfile.Supports(entity, context.Version.Version.Protocol)
            && !context.State.EntityGeometry.TryGetFallingBlock(entity, out _))
            context.State.EntityMembership.InvalidateFallingRegistration(entity);
        context.State.EntityMotion.RegisterBoat(entity, context.Version.Version.Protocol, context.State.EntityGeometry, context.State.EntityMembership, context.State.JukeboxPrediction);
        context.State.EntityMotion.RegisterCow(entity, context.Version.Version.Protocol, context.State.EntityGeometry, context.State.EntityMembership);
        context.State.EntityMotion.RegisterLegacyAmbient(entity, context.State.EntityGeometry);
        if (initialMetadata is not null)
            ApplyMetadata(entity, initialMetadata, context);
        if (isPlayer)
            context.State.EntityMotion.RegisterRemotePlayer(entity, context.Version.Version.Protocol);
        else if (context.State.EntityGeometry.IgnoresVelocity(entity))
            context.State.EntityMotion.RegisterImmovable(entity);
        context.State.PacketBases.Set(entity, new Vec3d(x, y, z));

        // Native client insertion discards the previous entity with this id before installing the new instance.
        if (store.Remove(entityId) is { } previous)
        {
            context.State.PacketBases.Remove(previous);
            context.State.HangingEntities.Remove(previous);
            context.State.EntityMotion.Remove(previous);
            context.State.EntityGeometry.Remove(previous);
            context.State.EntityMembership.Remove(previous);
            await context.PublishAsync(new EntityRemoved(entityId)).ConfigureAwait(false);
        }
        store.Add(entity);
        context.State.EntityGeometry.RefreshPlacementEnvelopes(store);
        await context.PublishAsync(new EntitySpawned(entityId, entity)).ConfigureAwait(false);
    }

    /// <summary>Takes <paramref name="amount"/> items off a dropped item, and returns whether any are left. An item whose stack is unknown counts as empty, as the default stack of the vanilla entity does.</summary>
    private static bool TryShrinkItem(Entity entity, int amount, ApplierContext context)
    {
        if (entity.Type.Id != ItemType || entity.CarriedItem is not ItemStack stack || stack.Shrink(amount) is not { IsEmpty: false } rest
            || !context.MetadataKeys.TryResolveIndex(entity.Type, EntityMetadataKeys.CarriedItem, out int index))
            return false;

        ApplyMetadata(entity, new EntityMetadataList([new EntityDataEntry(index, MetadataValue.Slot(rest))], []), context);
        return true;
    }

    /// <summary>Stores the metadata and applies what follows from it. Returns whether a hanging entity moved, because its direction or size is metadata too.</summary>
    private static bool ApplyMetadata(Entity entity, EntityMetadataList metadata, ApplierContext context)
    {
        bool moved = false;
        foreach (EntityDataEntry entry in metadata.Entries)
        {
            entity.Metadata.Set(entry.Index, entry.Value);
            ProjectSemanticMetadata(entity);

            // Only villagers and zombie villagers have a value of this kind, so the kind identifies the field on every era. Vanilla raises a level below 1 to 1.
            if (entry.Value.Kind == MetadataValueKind.VillagerData)
            {
                VillagerData villager = entry.Value.AsVillagerData();
                entity.VillagerData = villager with { Level = Math.Max(1, villager.Level) };
            }

            context.State.EntityGeometry.ObserveMetadata(entity, entry.Index);
            moved |= context.State.HangingEntities.ObserveMetadata(entity, entry);
        }

        return moved;
    }

    /// <summary>Projects the semantic metadata keys onto the typed <see cref="Entity"/> properties (tier 2). The raw store keeps every index; this is what a consumer that asks for the custom name actually reads.</summary>
    /// <remarks>The custom name is a plain STRING on protocols 47-340 and an <c>Optional&lt;Component&gt;</c> from 393, so the projection is chosen from the stored value's own kind rather than from the protocol: the wire already told us. Vanilla's pre-1.13 form writes an EMPTY string for "no custom name", which is not the same thing as a name of "", so an empty legacy string clears the property.</remarks>
    private static void ProjectSemanticMetadata(Entity entity)
    {
        if (entity.Metadata.TryResolve(EntityMetadataKeys.CustomName, out MetadataValue rawName))
            entity.CustomName = rawName.Kind switch
            {
                MetadataValueKind.OptionalComponent => rawName.AsOptionalComponent(),
                MetadataValueKind.Component => rawName.AsComponent(),
                MetadataValueKind.String => rawName.AsString() is { Length: > 0 } legacy
                    ? Umpk.Text.Component.Text(legacy)
                    : null,
                _ => entity.CustomName,
            };

        if (entity.Metadata.TryGet(EntityMetadataKeys.Pose, out EntityPose pose))
            entity.Pose = pose;

        if (entity.Metadata.TryGet(EntityMetadataKeys.CarriedItem, out IMetadataSlot? carried))
            entity.CarriedItem = carried is { IsEmpty: false } ? carried : null;

    }

    private static async ValueTask ApplyEffectAsync(EntityStore store, ApplierContext context, ClientboundUpdateMobEffectPacket effect)
    {
        bool isSelf = effect.EntityId == context.State.Self.EntityId;

        // The local player's own effects are the ones the server actually sends update_mob_effect for (vanilla on effect added behavior sends it to the player; a standalone mob's effect is only reflected in its metadata particle colour). Self is not in the shared entity store, so track it in SelfState. Other entities apply into the entity store when they are tracked.
        if (isSelf)
        {
            // Stamped with the session tick so the remaining duration can be DERIVED later. The wire duration is kept verbatim: vanilla sends this packet on add and on refresh and nothing in between, so without a stamp a 600-tick potion still reports 600 nine seconds later. A refresh re-stamps because it re-enters this arm with the new duration.
            context.State.Self.ApplyEffect(
                new State.ActiveEffect(effect.EffectId, effect.Amplifier, effect.Duration, effect.Flags)
                {
                    AppliedAtTick = context.State.SessionTick,
                });
            context.PhysicsConditionsDirty();
        }
        else if (store.TryGet(effect.EntityId, out Entity? entity) && entity is not null)
        {
            RegistryEntryOrNull(context, effect.EffectId, out var effectEntry);
            if (effectEntry is { } entry)
                entity.AddOrRefreshEffect(new EffectInstance(entry, effect.Amplifier, effect.Duration, (EffectFlags)effect.Flags));

        }
        else
        {
            // An effect for an entity we are not tracking; nothing to apply, and no event to surface.
            return;
        }

        await context.PublishAsync(new EntityEffectApplied(effect.EntityId, effect.EffectId, effect.Amplifier, effect.Duration)).ConfigureAwait(false);
    }

    /// <summary>Applies an <c>update_attributes</c> frame to the local player's own map or to a tracked entity's.</summary>
    /// <remarks>
    /// <para>The self/other split mirrors <see cref="ApplyEffectAsync"/>'s exactly, and for the identical reason: the local player is not in the shared <c>EntityStore</c>, so its attributes live on <c>SelfState</c>. The self arm raises <c>PhysicsConditionsDirty</c> because <c>PhysicsConditions.BaseMovementSpeedAttribute</c> is captured from this map; the entity arm does not, because nothing in physics reads another entity's attributes.</para>
    /// <para>Each frame replaces the named attribute's base value and complete modifier set. Merging would retain modifiers that a later frame omits, such as <c>minecraft:enchantment.soul_speed</c> after the player leaves soul sand.</para>
    /// <para>Because the frame carries <c>base</c>, the seeded player defaults are a PRE-FIRST-PACKET value rather than a floor: the first frame naming an attribute overwrites its base outright.</para>
    /// <para>Attributes not already declared by the entity are retained as server-stated data. Physics only reads the attributes it recognizes.</para>
    /// </remarks>
    private static void ApplyAttributes(
        EntityStore store, ApplierContext context, ClientboundUpdateAttributesPacket packet)
    {
        Game.Registries.RegistryAccess? registries = context.State.Registries;
        if (registries is null)
            return;

        bool isSelf = packet.EntityId == context.State.Self.EntityId;
        Entity? entity = null;
        if (!isSelf && (!store.TryGet(packet.EntityId, out entity) || entity is null))
        {
            // An attribute frame for an entity we are not tracking; nothing to apply.
            return;
        }

        bool appliedAny = false;
        bool scaleDirty = false;
        foreach (AttributeSnapshot snapshot in packet.Attributes)
        {
            if (!TryResolveAttribute(registries, snapshot, out RegistryEntry<Game.Registries.AttributeDefinition> attribute))
                continue;

            Identifier canonical = AttributeIds.Canonical(attribute.Id);
            AttributeInstance instance = isSelf
                ? context.State.Self.Attributes.GetOrCreate(canonical, attribute)
                : entity!.Attributes.GetOrCreate(canonical, attribute);

            // Native setBaseValue dirties only a changed double; removing or adding any modifier also dirties, even when the final float remains the same.
            if (canonical == Identifier.Minecraft("scale"))
                scaleDirty |= instance.BaseValue != snapshot.BaseValue || instance.Modifiers.Count != 0 || snapshot.Modifiers.Count != 0;
            instance.BaseValue = snapshot.BaseValue;
            instance.ClearModifiers();
            foreach (AttributeModifierEntry modifier in snapshot.Modifiers)
                instance.AddOrReplaceModifier(new AttributeModifier(
                    AttributeModifierIds.Resolve(modifier.LegacyUuid, modifier.ModernId),
                    modifier.Amount,
                    (AttributeModifierOperation)modifier.Operation));

            if (isSelf)
                context.State.Self.Attributes.MarkServerStated(canonical);

            appliedAny = true;
        }

        if (isSelf && appliedAny)
        {
            context.State.SelfScaleDirty |= scaleDirty;
            context.PhysicsConditionsDirty();
        }
        else if (appliedAny && entity is not null)
            context.State.EntityGeometry.ObserveAttributes(entity, scaleDirty);

    }

    /// <summary>Resolves the attribute a wire snapshot names, across the three eras of the packet's id field.</summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><description>
    /// 47-578 send a camelCase, unnamespaced key (<c>"generic.movementSpeed"</c>), and no protocol in that band carries a <c>minecraft:attribute</c> registry. <see cref="LegacyAttributes"/> holds vanilla's definitions.
    /// </description></item>
    /// <item><description>
    /// 735-765 send a <c>ResourceLocation</c> string, which is a direct registry lookup by the RAW name the registry is keyed by.
    /// </description></item>
    /// <item><description>
    /// 766+ send the holder VarInt only (1.20.5 moved attributes into a registry), resolved by network id. This is the era that is unreadable without a populated <c>minecraft:attribute</c>.
    /// </description></item>
    /// </list>
    /// </remarks>
    private static bool TryResolveAttribute(
        Game.Registries.RegistryAccess registries,
        AttributeSnapshot snapshot,
        out RegistryEntry<Game.Registries.AttributeDefinition> attribute)
    {
        if (snapshot.LegacyKey is { Length: > 0 } key)
            return registries.Attributes.Count == 0
                ? LegacyAttributes.TryGet(key, out attribute)
                : Identifier.TryParse(key, out Identifier id)
                    ? registries.Attributes.TryGet(id, out attribute)
                    : Fail(out attribute);

        return registries.Attributes.TryGet(snapshot.ModernId, out attribute);

        static bool Fail(out RegistryEntry<Game.Registries.AttributeDefinition> attribute)
        {
            attribute = default;
            return false;
        }
    }

    private static void RegistryEntryOrNull(ApplierContext context, int effectId, out RegistryEntry<Game.Registries.MobEffectDefinition>? entry)
    {
        entry = null;
        Game.Registries.RegistryAccess? registries = context.State.Registries;
        if (registries is not null && MobEffectNumbers.TryGetEntry(registries, effectId, out RegistryEntry<Game.Registries.MobEffectDefinition> resolved))
            entry = resolved;

    }

    /// <summary>Puts the vehicle that the local player controls where the server says it is, and reports the result. The server sends this only to the controlling rider, after it refused a vehicle move.</summary>
    private static async ValueTask ApplyVehicleCorrectionAsync(EntityStore store, ClientboundMoveVehiclePacket packet, ApplierContext context, CancellationToken ct)
    {
        if (context.State.EntityMotion.LocalMount is not { } vehicle)
            return;

        while (vehicle.Vehicle is { } parent)
            vehicle = parent;

        if (!store.TryGet(vehicle.Id, out Entity? tracked) || !ReferenceEquals(tracked, vehicle))
            return;

        var target = new Vec3d(packet.X, packet.Y, packet.Z);
        bool moved = target.Subtract(vehicle.Position).Length() > VehicleCorrectionThreshold;
        if (moved)
        {
            context.State.EntityTrail.Leave(vehicle, context.State.SessionTick);
            vehicle.Position = new Vec3d(Math.Clamp(target.X, -WorldLimit, WorldLimit), target.Y, Math.Clamp(target.Z, -WorldLimit, WorldLimit));
            vehicle.Yaw = packet.Yaw % 360.0F;
            vehicle.Pitch = Math.Clamp(packet.Pitch, -90.0F, 90.0F);
            context.State.EntityGeometry.ObservePosition(vehicle, independent: true);
            context.State.EntityMembership.ObserveShulkerPosition(vehicle);
        }

        // Vanilla confirms even when the vehicle is already there.
        await context.Sink.SendAsync(
            new ServerboundMoveVehiclePacket(vehicle.Position.X, vehicle.Position.Y, vehicle.Position.Z, vehicle.Yaw, vehicle.Pitch, vehicle.OnGround), ct).ConfigureAwait(false);
        if (moved)
            await context.PublishAsync(new EntityMoved(vehicle.Id)).ConfigureAwait(false);
    }

    /// <summary>Whether the local player steers this entity. Its movement packets then only move the base of later relative packets, as in <c>ClientPacketListener.handleMoveEntity</c>.</summary>
    private static bool IsSteered(Entity entity, ApplierContext context) => ReferenceEquals(entity, context.State.EntityMotion.SteeredVehicle);

    private const sbyte BoatPulledDown = 71, BoatThrownUp = 72;

    private const double VehicleCorrectionThreshold = 1.0E-5F;

    private const double WorldLimit = 3.0E7;

    private static void ApplyPassengers(EntityStore store, ClientboundSetPassengersPacket packet, ApplierContext context)
    {
        bool hasVehicle = store.TryGet(packet.VehicleId, out Entity? vehicle);
        context.State.EntityMotion.ObserveLocalPassengers(context.State.Self.EntityId, packet.VehicleId, packet.Passengers, vehicle);
        if (vehicle is not null)
        {
            context.State.EntityGeometry.InvalidatePlacementEnvelope(vehicle);
            if (vehicle.Passengers.Count != 0 || packet.Passengers.Count != 0)
                InvalidateFallingMount(vehicle, context);
            foreach (Entity oldPassenger in vehicle.Passengers)
            {
                context.State.EntityGeometry.InvalidatePlacementEnvelope(oldPassenger);
                InvalidateFallingMount(oldPassenger, context);
            }
        }
        foreach (int id in packet.Passengers)
            if (store.TryGet(id, out Entity? envelopePassenger) && envelopePassenger is not null)
            {
                context.State.EntityGeometry.InvalidatePlacementEnvelope(envelopePassenger);
                InvalidateFallingMount(envelopePassenger, context);
            }
        if (!hasVehicle || vehicle is null)
            return;

        var passengers = new List<Entity>();
        var mounts = new List<Entity>();
        foreach (int id in packet.Passengers)
            if (store.TryGet(id, out Entity? passenger) && passenger is not null)
            {
                passengers.Add(passenger);
                if (passenger.Vehicle != vehicle && context.State.EntityGeometry.IgnoresVelocity(passenger))
                    mounts.Add(passenger);
            }

        foreach (Entity entity in vehicle.Passengers.Union(passengers))
            context.State.EntityTrail.Leave(entity, context.State.SessionTick);
        store.SetPassengers(vehicle, passengers);
        foreach (Entity passenger in mounts)
            context.State.EntityGeometry.ObserveMount(passenger);
    }

    /// <summary>1.8 puts the local player on top of the vehicle that it leaves. The server's own position follows.</summary>
    private static void StepOffLegacyVehicle(Entity? left, ApplierContext context)
    {
        RidingProfile riding = RidingProfile.ForProtocol(context.Version.Version.Protocol);
        if (left is null || !riding.StepsOnTopOfVehicle || context.State.EntityMotion.LocalMount is not null)
            return;
        context.State.Self.Position = riding.OnTopOf(left);
        context.PhysicsPositionDirty();
    }

    private static void InvalidateFallingMount(Entity entity, ApplierContext context)
    {
        int protocol = context.Version.Version.Protocol;
        if (!LegacyFallingBlockProfile.UsesVoxelCollisionQuery(protocol) || !LegacyFallingBlockProfile.Supports(entity, protocol))
            return;
        context.State.EntityGeometry.InvalidateFallingBlock(entity);
        context.State.EntityMembership.InvalidateFallingRegistration(entity);
    }
}
