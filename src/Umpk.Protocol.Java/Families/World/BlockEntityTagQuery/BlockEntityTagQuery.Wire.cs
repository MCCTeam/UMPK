using Umpk.Geometry;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

public static partial class WorldBlockCodecs
{
    /// <summary>Block entity NBT query (26.3+): the transaction id and the block position.</summary>
    internal static readonly PacketCodec<ServerboundBlockEntityTagQueryPacket> BlockEntityTagQueryV26_3 =
        PacketCodec<ServerboundBlockEntityTagQueryPacket>.Of(
            static (ref PacketWriter w, ServerboundBlockEntityTagQueryPacket p, PacketCodecContext _) =>
            {
                w.WriteVarInt(p.TransactionId);
                w.WriteBlockPos(p.Position, BlockPosLayout.Packed114);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
                new ServerboundBlockEntityTagQueryPacket(r.ReadVarInt(), r.ReadBlockPos(BlockPosLayout.Packed114)),
            WireShape.Of("varint,block_pos"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareBlockEntityTagQuery(PacketBindings bindings)
    {
        bindings.Packet(WorldPackets.Serverbound.BlockEntityTagQuery)
            .From(JavaProtocols.V26_3, WorldBlockCodecs.BlockEntityTagQueryV26_3);
    }
}
