using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

public static partial class WorldStateCodecs
{
    /// <summary>Debug sample (26.3+): a counted array of longs and the sample type.</summary>
    internal static readonly PacketCodec<ClientboundDebugSamplePacket> DebugSampleV26_3 =
        PacketCodec<ClientboundDebugSamplePacket>.Of(
            static (ref PacketWriter w, ClientboundDebugSamplePacket p, PacketCodecContext _) =>
            {
                w.WriteList(p.Sample, static (ref PacketWriter sw, long value) => sw.WriteLong(value));
                w.WriteVarInt(p.SampleType);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
            {
                long[] sample = r.ReadList(static (ref PacketReader sr) => sr.ReadLong());
                return new ClientboundDebugSamplePacket(sample, r.ReadVarInt());
            },
            WireShape.Of("varint*long,varint"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareDebugSample(PacketBindings bindings)
    {
        bindings.Packet(WorldPackets.Clientbound.DebugSample)
            .MarkerFrom(
                JavaProtocols.V1_20_5,
                MarkerReason.NoConsumerWorthWriting,
                "The 1.20.5 tick-timing debug sample, sent only in reply to minecraft:debug_sample_subscription. Nothing here subscribes, so it never arrives and a decoded sample would have no reader.")
            .From(JavaProtocols.V26_3, WorldStateCodecs.DebugSampleV26_3);
    }
}
