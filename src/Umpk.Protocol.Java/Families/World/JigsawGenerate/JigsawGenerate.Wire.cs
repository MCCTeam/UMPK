using Umpk.Geometry;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

public static partial class WorldBlockCodecs
{
    /// <summary>Jigsaw generation (26.3+): the position, the depth and the keep flag.</summary>
    internal static readonly PacketCodec<ServerboundJigsawGeneratePacket> JigsawGenerateV26_3 =
        PacketCodec<ServerboundJigsawGeneratePacket>.Of(
            static (ref PacketWriter w, ServerboundJigsawGeneratePacket p, PacketCodecContext _) =>
            {
                w.WriteBlockPos(p.Position, BlockPosLayout.Packed114);
                w.WriteVarInt(p.Levels);
                w.WriteBool(p.KeepJigsaws);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
                new ServerboundJigsawGeneratePacket(r.ReadBlockPos(BlockPosLayout.Packed114), r.ReadVarInt(), r.ReadBool()),
            WireShape.Of("block_pos,varint,bool"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareJigsawGenerate(PacketBindings bindings)
    {
        bindings.Packet(WorldPackets.Serverbound.JigsawGenerate)
            .From(JavaProtocols.V26_3, WorldBlockCodecs.JigsawGenerateV26_3);
    }
}
