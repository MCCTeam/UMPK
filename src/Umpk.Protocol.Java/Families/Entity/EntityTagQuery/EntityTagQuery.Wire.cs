using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

internal static partial class EntityServerboundCodecs
{
    /// <summary>Entity NBT query (26.3+): the transaction id and the entity id.</summary>
    internal static readonly PacketCodec<ServerboundEntityTagQueryPacket> EntityTagQueryV26_3 =
        PacketCodec<ServerboundEntityTagQueryPacket>.Of(
            static (ref PacketWriter w, ServerboundEntityTagQueryPacket p, PacketCodecContext _) =>
            {
                w.WriteVarInt(p.TransactionId);
                w.WriteVarInt(p.EntityId);
            },
            static (ref PacketReader r, PacketCodecContext _) => new ServerboundEntityTagQueryPacket(r.ReadVarInt(), r.ReadVarInt()),
            WireShape.Of("varint,varint"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareEntityTagQuery(PacketBindings bindings)
    {
        bindings.Packet(EntityPackets.Serverbound.EntityTagQuery)
            .From(JavaProtocols.V26_3, EntityServerboundCodecs.EntityTagQueryV26_3);
    }
}
