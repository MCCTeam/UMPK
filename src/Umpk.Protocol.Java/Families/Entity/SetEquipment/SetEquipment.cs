using Umpk.Game.Entities;
using Umpk.Game.Items;
using Umpk.Geometry;
using Umpk.Nbt;
using Umpk.Protocol.Java.Codecs;

namespace Umpk.Protocol.Java.Packets;

public static partial class EntityPackets
{
    public static partial class Clientbound
    {
        /// <summary>Equipment (<c>minecraft:set_equipment</c> / 1.8 <c>entity_equipment</c>).</summary>
        public static readonly PacketType<ClientboundSetEquipmentPacket> SetEquipment =
            new(ProtocolPhase.Play, PacketFlow.Clientbound, Identifier.Minecraft("set_equipment"));
    }
}

// Equipment / attributes / effects

/// <summary>Equipment. 1.8: a single slot short plus one item (the item is terminal, so it decodes fully via the legacy item codec). Modern: a grouped list where each entry is a slot byte (top bit = another entry follows) and a modern item stack. The payload after the entity id is in <see cref="ModernRaw"/>, and from 26.3 also decoded in <see cref="Slots"/>.</summary>
public sealed record ClientboundSetEquipmentPacket(
    int EntityId,
    EquipmentSlot LegacySlot,
    EntityItemSlot? LegacyItem,
    byte[]? ModernRaw) : IPacket
{
    /// <summary>The changed slots in wire order (26.3+), or null on earlier versions. A 26.3+ frame encodes from this list when it is set, and from <see cref="ModernRaw"/> otherwise.</summary>
    public IReadOnlyList<EquipmentSlotItem>? Slots { get; init; }

    /// <inheritdoc />
    public PacketType Type => EntityPackets.Clientbound.SetEquipment;
}

/// <summary>One equipment slot and the item in it.</summary>
/// <param name="Slot">The slot.</param>
/// <param name="Item">The item, or the empty stack.</param>
public sealed record EquipmentSlotItem(EquipmentSlot Slot, ItemStack Item);
