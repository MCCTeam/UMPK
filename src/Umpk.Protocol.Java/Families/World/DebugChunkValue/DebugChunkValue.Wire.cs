using Umpk.Geometry;
using Umpk.Protocol.Java.Packets;
using static Umpk.Protocol.Java.Codecs.WorldCodecShared;

namespace Umpk.Protocol.Java.Codecs;

public static partial class WorldStateCodecs
{
    /// <summary>Debug chunk value (26.3+): the chunk position, the subscription id and an optional value.</summary>
    internal static readonly PacketCodec<ClientboundDebugChunkValuePacket> DebugChunkValueV26_3 =
        PacketCodec<ClientboundDebugChunkValuePacket>.Of(
            static (ref PacketWriter w, ClientboundDebugChunkValuePacket p, PacketCodecContext _) =>
            {
                WriteChunkPos(ref w, p.Position);
                w.WriteVarInt(p.SubscriptionId);
                w.WriteBool(p.Value is not null);
                w.WriteBytes(p.Value ?? []);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
                new ClientboundDebugChunkValuePacket(ReadChunkPos(ref r), r.ReadVarInt(), r.ReadBool() ? r.ReadRemaining().ToArray() : null),
            WireShape.Of("chunk_pos,varint,opt_raw_tail"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareDebugChunkValue(PacketBindings bindings)
    {
        bindings.Packet(WorldPackets.Clientbound.DebugChunkValue)
            .MarkerFrom(
                JavaProtocols.V1_21_9,
                MarkerReason.NoConsumerWorthWriting,
                "A 1.21.9 debug-subscription payload carrying per-chunk developer values, delivered only to a subscriber. Nothing here subscribes, so there is no consumer worth writing for it.")
            .From(JavaProtocols.V26_3, WorldStateCodecs.DebugChunkValueV26_3);
    }
}
