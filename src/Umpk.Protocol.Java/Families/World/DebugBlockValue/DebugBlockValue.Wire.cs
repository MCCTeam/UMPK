using Umpk.Geometry;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

public static partial class WorldStateCodecs
{
    /// <summary>Debug block value (26.3+): the position, the subscription id and an optional value.</summary>
    internal static readonly PacketCodec<ClientboundDebugBlockValuePacket> DebugBlockValueV26_3 =
        PacketCodec<ClientboundDebugBlockValuePacket>.Of(
            static (ref PacketWriter w, ClientboundDebugBlockValuePacket p, PacketCodecContext _) =>
            {
                w.WriteBlockPos(p.Position, BlockPosLayout.Packed114);
                w.WriteVarInt(p.SubscriptionId);
                w.WriteBool(p.Value is not null);
                w.WriteBytes(p.Value ?? []);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
                new ClientboundDebugBlockValuePacket(r.ReadBlockPos(BlockPosLayout.Packed114), r.ReadVarInt(), r.ReadBool() ? r.ReadRemaining().ToArray() : null),
            WireShape.Of("block_pos,varint,opt_raw_tail"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareDebugBlockValue(PacketBindings bindings)
    {
        bindings.Packet(WorldPackets.Clientbound.DebugBlockValue)
            .MarkerFrom(
                JavaProtocols.V1_21_9,
                MarkerReason.NoConsumerWorthWriting,
                "One of the 1.21.9 debug-subscription payloads. A vanilla server sends it only to a client that subscribed through minecraft:debug_subscription_request, and nothing here subscribes, so the frame never arrives.")
            .From(JavaProtocols.V26_3, WorldStateCodecs.DebugBlockValueV26_3);
    }
}
