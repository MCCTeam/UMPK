namespace Umpk.Protocol.Java.Packets;

public static partial class EntityPackets
{
    public static partial class Serverbound
    {
        /// <summary>Ask for the NBT of an entity (<c>minecraft:entity_tag_query</c>).</summary>
        public static readonly PacketType<ServerboundEntityTagQueryPacket> EntityTagQuery =
            new(ProtocolPhase.Play, PacketFlow.Serverbound, Identifier.Minecraft("entity_tag_query"));
    }
}

/// <summary>Ask for the NBT of an entity.</summary>
/// <param name="TransactionId">The id that the reply repeats.</param>
/// <param name="EntityId">The entity id.</param>
public sealed record ServerboundEntityTagQueryPacket(int TransactionId, int EntityId) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => EntityPackets.Serverbound.EntityTagQuery;
}
