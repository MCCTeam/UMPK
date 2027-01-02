using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

public static partial class WorldStateCodecs
{
    /// <summary>Debug entity value (26.3+): the entity id, the subscription id and an optional value.</summary>
    internal static readonly PacketCodec<ClientboundDebugEntityValuePacket> DebugEntityValueV26_3 =
        PacketCodec<ClientboundDebugEntityValuePacket>.Of(
            static (ref PacketWriter w, ClientboundDebugEntityValuePacket p, PacketCodecContext _) =>
            {
                w.WriteVarInt(p.EntityId);
                w.WriteVarInt(p.SubscriptionId);
                w.WriteBool(p.Value is not null);
                w.WriteBytes(p.Value ?? []);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
                new ClientboundDebugEntityValuePacket(r.ReadVarInt(), r.ReadVarInt(), r.ReadBool() ? r.ReadRemaining().ToArray() : null),
            WireShape.Of("varint,varint,opt_raw_tail"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareDebugEntityValue(PacketBindings bindings)
    {
        bindings.Packet(WorldPackets.Clientbound.DebugEntityValue)
            .MarkerFrom(
                JavaProtocols.V1_21_9,
                MarkerReason.NoConsumerWorthWriting,
                "A 1.21.9 debug-subscription payload carrying per-entity developer values, delivered only to a subscriber. Nothing here subscribes, so nothing would ever read a decoded one.")
            .From(JavaProtocols.V26_3, WorldStateCodecs.DebugEntityValueV26_3);
    }
}
