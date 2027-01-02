using Umpk.Geometry;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

public static partial class WorldBlockCodecs
{
    /// <summary>Jigsaw block edit (26.3+): the position, three ids, the final state, the joint name and two priorities.</summary>
    internal static readonly PacketCodec<ServerboundSetJigsawBlockPacket> SetJigsawBlockV26_3 =
        PacketCodec<ServerboundSetJigsawBlockPacket>.Of(
            static (ref PacketWriter w, ServerboundSetJigsawBlockPacket p, PacketCodecContext _) =>
            {
                w.WriteBlockPos(p.Position, BlockPosLayout.Packed114);
                w.WriteString(p.Name.ToString());
                w.WriteString(p.Target.ToString());
                w.WriteString(p.Pool.ToString());
                w.WriteString(p.FinalState);
                w.WriteString(p.Joint);
                w.WriteVarInt(p.SelectionPriority);
                w.WriteVarInt(p.PlacementPriority);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
            {
                return new ServerboundSetJigsawBlockPacket(
                    r.ReadBlockPos(BlockPosLayout.Packed114),
                    Identifier.Parse(r.ReadString()),
                    Identifier.Parse(r.ReadString()),
                    Identifier.Parse(r.ReadString()),
                    r.ReadString(),
                    r.ReadString(),
                    r.ReadVarInt(),
                    r.ReadVarInt());
            },
            WireShape.Of("block_pos,3*identifier,2*string,2*varint"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareSetJigsawBlock(PacketBindings bindings)
    {
        bindings.Packet(WorldPackets.Serverbound.SetJigsawBlock)
            .From(JavaProtocols.V26_3, WorldBlockCodecs.SetJigsawBlockV26_3);
    }
}
