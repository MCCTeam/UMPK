using Umpk.Nbt;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

public static partial class WorldStateCodecs
{
    /// <summary>NBT query reply (26.3+): the transaction id and a compound, or an end tag for none.</summary>
    internal static readonly PacketCodec<ClientboundTagQueryPacket> TagQueryV26_3 =
        PacketCodec<ClientboundTagQueryPacket>.Of(
            static (ref PacketWriter w, ClientboundTagQueryPacket p, PacketCodecContext _) =>
            {
                w.WriteVarInt(p.TransactionId);
                w.WriteNbt((NbtTag?)p.Tag ?? NbtEnd.Instance, NbtWireFormat.JavaRootTagOrString);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
            {
                int transactionId = r.ReadVarInt();
                NbtTag tag = r.ReadNbt(NbtWireFormat.JavaRootTagOrString);
                return tag switch
                {
                    NbtEnd => new ClientboundTagQueryPacket(transactionId, Tag: null),
                    NbtCompound compound => new ClientboundTagQueryPacket(transactionId, compound),
                    _ => throw new ProtocolViolationException($"A tag query reply must carry a compound, not {tag.Type}."),
                };
            },
            WireShape.Of("varint,nbt"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareTagQuery(PacketBindings bindings)
    {
        bindings.Packet(WorldPackets.Clientbound.TagQuery)
            .From(JavaProtocols.V26_3, WorldStateCodecs.TagQueryV26_3);
    }
}
