using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

public static partial class WorldStateCodecs
{
    private const int MaxDebugSubscriptions = 32;

    /// <summary>Debug subscriptions (26.3+): a counted set of subscription ids.</summary>
    internal static readonly PacketCodec<ServerboundDebugSubscriptionRequestPacket> DebugSubscriptionRequestV26_3 =
        PacketCodec<ServerboundDebugSubscriptionRequestPacket>.Of(
            static (ref PacketWriter w, ServerboundDebugSubscriptionRequestPacket p, PacketCodecContext _) =>
            {
                if (p.SubscriptionIds.Count > MaxDebugSubscriptions)
                    throw new ProtocolViolationException($"{p.SubscriptionIds.Count} debug subscriptions exceed the limit of {MaxDebugSubscriptions}.");

                w.WriteList(p.SubscriptionIds, static (ref PacketWriter sw, int id) => sw.WriteVarInt(id));
            },
            static (ref PacketReader r, PacketCodecContext _) =>
            {
                int[] ids = r.ReadList(static (ref PacketReader sr) => sr.ReadVarInt());
                return ids.Length <= MaxDebugSubscriptions
                    ? new ServerboundDebugSubscriptionRequestPacket(ids)
                    : throw new ProtocolViolationException($"{ids.Length} debug subscriptions exceed the limit of {MaxDebugSubscriptions}.");
            },
            WireShape.Of("varint*varint"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareDebugSubscriptionRequest(PacketBindings bindings)
    {
        bindings.Packet(WorldPackets.Serverbound.DebugSubscriptionRequest)
            .MarkerFrom(
                JavaProtocols.V1_21_9,
                MarkerReason.NoConsumerWorthWriting,
                "The 1.21.9 replacement for minecraft:debug_sample_subscription, and the gate for the whole debug payload family. Nothing subscribes, so none of those payloads ever arrive.")
            .From(JavaProtocols.V26_3, WorldStateCodecs.DebugSubscriptionRequestV26_3);
    }
}
