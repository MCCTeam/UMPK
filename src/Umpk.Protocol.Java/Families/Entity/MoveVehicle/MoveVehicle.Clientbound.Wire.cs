using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

internal static partial class EntityMoveCodecs
{
    /// <summary>Vehicle correction (26.3+): three coordinates, yaw and pitch.</summary>
    internal static readonly PacketCodec<ClientboundMoveVehiclePacket> MoveVehicleV26_3 =
        PacketCodec<ClientboundMoveVehiclePacket>.Of(
            static (ref PacketWriter w, ClientboundMoveVehiclePacket p, PacketCodecContext _) =>
            {
                w.WriteDouble(p.X);
                w.WriteDouble(p.Y);
                w.WriteDouble(p.Z);
                w.WriteFloat(p.Yaw);
                w.WriteFloat(p.Pitch);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
                new ClientboundMoveVehiclePacket(r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadFloat(), r.ReadFloat()),
            WireShape.Of("3*double,2*float"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareMoveVehicle(PacketBindings bindings)
    {
        bindings.Packet(EntityPackets.Clientbound.MoveVehicle)
            .From(JavaProtocols.V26_3, EntityMoveCodecs.MoveVehicleV26_3);
    }
}
