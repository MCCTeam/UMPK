using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

public static partial class WorldStateCodecs
{
    /// <summary>Debug event (26.3+): the subscription id and the event.</summary>
    internal static readonly PacketCodec<ClientboundDebugEventPacket> DebugEventV26_3 =
        PacketCodec<ClientboundDebugEventPacket>.Of(
            static (ref PacketWriter w, ClientboundDebugEventPacket p, PacketCodecContext _) =>
            {
                w.WriteVarInt(p.SubscriptionId);
                w.WriteBytes(p.Value);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
                new ClientboundDebugEventPacket(r.ReadVarInt(), r.ReadRemaining().ToArray()),
            WireShape.Of("varint,raw_tail"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareDebugEvent(PacketBindings bindings)
    {
        bindings.Packet(WorldPackets.Clientbound.DebugEvent)
            .MarkerFrom(
                JavaProtocols.V1_21_9,
                MarkerReason.NoConsumerWorthWriting,
                "A 1.21.9 debug-subscription payload carrying one-off developer events, delivered only to a subscriber. Nothing here subscribes, so the frame never arrives at all.")
            .From(JavaProtocols.V26_3, WorldStateCodecs.DebugEventV26_3);
    }
}
