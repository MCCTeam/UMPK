using Umpk.Geometry;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

public static partial class WorldBlockCodecs
{
    /// <summary>Test block edit (26.3+): the position, the mode and the message. Vanilla reads an unknown mode as start.</summary>
    internal static readonly PacketCodec<ServerboundSetTestBlockPacket> SetTestBlockV26_3 =
        PacketCodec<ServerboundSetTestBlockPacket>.Of(
            static (ref PacketWriter w, ServerboundSetTestBlockPacket p, PacketCodecContext _) =>
            {
                w.WriteBlockPos(p.Position, BlockPosLayout.Packed114);
                w.WriteVarInt(p.Mode);
                w.WriteString(p.Message);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
                new ServerboundSetTestBlockPacket(r.ReadBlockPos(BlockPosLayout.Packed114), r.ReadIdOrFirst(4), r.ReadString()),
            WireShape.Of("block_pos,varint,string"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareSetTestBlock(PacketBindings bindings)
    {
        bindings.Packet(WorldPackets.Serverbound.SetTestBlock)
            .MarkerFrom(
                JavaProtocols.V1_21_5,
                MarkerReason.NoConsumerWorthWriting,
                "Part of the 1.21.5 game-test block tooling, driven only by a developer running the test framework, and nothing a client session would ever send.")
            .From(JavaProtocols.V26_3, WorldBlockCodecs.SetTestBlockV26_3);
    }
}
