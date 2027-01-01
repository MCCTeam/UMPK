using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

public static partial class LoginCodecs
{
    /// <summary>Compression threshold announcement: one VarInt.</summary>
    public static readonly PacketCodec<ClientboundSetupCompressionPacket> SetupCompression =
        PacketCodec<ClientboundSetupCompressionPacket>.Of(
            static (ref PacketWriter w, ClientboundSetupCompressionPacket p, PacketCodecContext _) => w.WriteVarInt(p.Threshold),
            static (ref PacketReader r, PacketCodecContext _) => new ClientboundSetupCompressionPacket(r.ReadVarInt()),
            WireShape.Of("varint"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareSetupCompression(PacketBindings bindings)
    {
        bindings.Packet(LoginPackets.Clientbound.SetupCompression)
            .From(JavaProtocols.V26_4, LoginCodecs.SetupCompression);
    }
}
