using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

public static partial class LoginCodecs
{
    /// <summary>Connection-option switch: one flag byte.</summary>
    public static readonly PacketCodec<ClientboundApplyOptionsPacket> ApplyOptions =
        PacketCodec<ClientboundApplyOptionsPacket>.Of(
            static (ref PacketWriter w, ClientboundApplyOptionsPacket p, PacketCodecContext _) => w.WriteByte((byte)p.Options),
            static (ref PacketReader r, PacketCodecContext _) => new ClientboundApplyOptionsPacket((LoginConnectionOptions)r.ReadByte()),
            WireShape.Of("byte"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareApplyOptions(PacketBindings bindings)
    {
        bindings.Packet(LoginPackets.Clientbound.ApplyOptions)
            .From(JavaProtocols.V26_4, LoginCodecs.ApplyOptions);
    }
}
