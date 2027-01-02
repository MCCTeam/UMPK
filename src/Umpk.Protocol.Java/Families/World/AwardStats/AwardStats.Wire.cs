using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

public static partial class WorldStateCodecs
{
    /// <summary>Statistics (26.3+): a counted map from statistic type id and value id to the amount.</summary>
    internal static readonly PacketCodec<ClientboundAwardStatsPacket> AwardStatsV26_3 =
        PacketCodec<ClientboundAwardStatsPacket>.Of(
            static (ref PacketWriter w, ClientboundAwardStatsPacket p, PacketCodecContext _) =>
            {
                w.WriteList(p.Values, static (ref PacketWriter sw, StatisticValue stat) =>
                {
                    sw.WriteVarInt(stat.TypeId);
                    sw.WriteVarInt(stat.ValueId);
                    sw.WriteVarInt(stat.Amount);
                });
            },
            static (ref PacketReader r, PacketCodecContext _) =>
            {
                return new ClientboundAwardStatsPacket(r.ReadList(static (ref PacketReader sr) =>
                    new StatisticValue(sr.ReadVarInt(), sr.ReadVarInt(), sr.ReadVarInt())));
            },
            WireShape.Of("varint*(varint,varint,varint)"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareAwardStats(PacketBindings bindings)
    {
        bindings.Packet(WorldPackets.Clientbound.AwardStats)
            .From(JavaProtocols.V26_3, WorldStateCodecs.AwardStatsV26_3);
    }
}
