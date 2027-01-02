using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

public static partial class LoginCodecs
{
    /// <summary>Connection-option acknowledgement: no fields.</summary>
    public static readonly PacketCodec<ServerboundOptionsAppliedPacket> OptionsApplied =
        PacketCodec<ServerboundOptionsAppliedPacket>.Of(
            static (ref PacketWriter _, ServerboundOptionsAppliedPacket _, PacketCodecContext _) => { },
            static (ref PacketReader _, PacketCodecContext _) => new ServerboundOptionsAppliedPacket(),
            WireShape.Of("empty"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareOptionsApplied(PacketBindings bindings)
    {
        bindings.Packet(LoginPackets.Serverbound.OptionsApplied)
            .From(JavaProtocols.V26_4, LoginCodecs.OptionsApplied);
    }
}
