using Umpk.Geometry;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

public static partial class WorldStateCodecs
{
    /// <summary>Game test highlight (26.3+): the world position and the relative position.</summary>
    internal static readonly PacketCodec<ClientboundGameTestHighlightPosPacket> GameTestHighlightPosV26_3 =
        PacketCodec<ClientboundGameTestHighlightPosPacket>.Of(
            static (ref PacketWriter w, ClientboundGameTestHighlightPosPacket p, PacketCodecContext _) =>
            {
                w.WriteBlockPos(p.AbsolutePos, BlockPosLayout.Packed114);
                w.WriteBlockPos(p.RelativePos, BlockPosLayout.Packed114);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
                new ClientboundGameTestHighlightPosPacket(r.ReadBlockPos(BlockPosLayout.Packed114), r.ReadBlockPos(BlockPosLayout.Packed114)),
            WireShape.Of("block_pos,block_pos"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareGameTestHighlightPos(PacketBindings bindings)
    {
        bindings.Packet(WorldPackets.Clientbound.GameTestHighlightPos)
            .MarkerFrom(
                JavaProtocols.V1_21_9,
                MarkerReason.NoConsumerWorthWriting,
                "A game-test harness packet a vanilla server emits only while running the developer test framework. It has no gameplay meaning, so nothing would read a decoded value.")
            .From(JavaProtocols.V26_3, WorldStateCodecs.GameTestHighlightPosV26_3);
    }
}
