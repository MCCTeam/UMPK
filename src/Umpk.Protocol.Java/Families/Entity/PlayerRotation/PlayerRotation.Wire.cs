using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

internal static partial class EntityMoveCodecs
{
    /// <summary>Player rotation (26.3+): yaw with its relative flag, then pitch with its relative flag.</summary>
    internal static readonly PacketCodec<ClientboundPlayerRotationPacket> PlayerRotationV26_3 =
        PacketCodec<ClientboundPlayerRotationPacket>.Of(
            static (ref PacketWriter w, ClientboundPlayerRotationPacket p, PacketCodecContext _) =>
            {
                w.WriteFloat(p.Yaw);
                w.WriteBool(p.RelativeYaw);
                w.WriteFloat(p.Pitch);
                w.WriteBool(p.RelativePitch);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
                new ClientboundPlayerRotationPacket(r.ReadFloat(), r.ReadBool(), r.ReadFloat(), r.ReadBool()),
            WireShape.Of("float,bool,float,bool"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclarePlayerRotation(PacketBindings bindings)
    {
        bindings.Packet(EntityPackets.Clientbound.PlayerRotation)
            .From(JavaProtocols.V26_3, EntityMoveCodecs.PlayerRotationV26_3);
    }
}
