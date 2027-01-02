using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

internal static partial class ContainerCodecs
{
    /// <summary>Beacon effects (26.3+): two optional effect registry ids, each behind a presence flag.</summary>
    internal static readonly PacketCodec<ServerboundSetBeaconPacket> SetBeaconV26_3 =
        PacketCodec<ServerboundSetBeaconPacket>.Of(
            static (ref PacketWriter w, ServerboundSetBeaconPacket p, PacketCodecContext _) =>
            {
                w.WriteOptionalStruct(p.PrimaryEffectId, static (ref PacketWriter ew, int id) => ew.WriteVarInt(id));
                w.WriteOptionalStruct(p.SecondaryEffectId, static (ref PacketWriter ew, int id) => ew.WriteVarInt(id));
            },
            static (ref PacketReader r, PacketCodecContext _) =>
            {
                int? primary = r.ReadOptionalStruct(static (ref PacketReader er) => er.ReadVarInt());
                int? secondary = r.ReadOptionalStruct(static (ref PacketReader er) => er.ReadVarInt());
                return new ServerboundSetBeaconPacket(primary, secondary);
            },
            WireShape.Of("opt_varint,opt_varint"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareSetBeacon(PacketBindings bindings)
    {
        bindings.Packet(ItemPackets.Serverbound.SetBeacon)
            .From(JavaProtocols.V26_3, ContainerCodecs.SetBeaconV26_3);
    }
}
