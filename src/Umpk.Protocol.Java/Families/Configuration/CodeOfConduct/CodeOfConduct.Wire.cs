using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

public static partial class ConfigurationCodecs
{
    /// <summary>Code of conduct (1.21.9+): one string.</summary>
    public static readonly PacketCodec<ClientboundCodeOfConductPacket> CodeOfConduct =
        PacketCodec<ClientboundCodeOfConductPacket>.Of(
            static (ref PacketWriter w, ClientboundCodeOfConductPacket p, PacketCodecContext _) => w.WriteString(p.Text),
            static (ref PacketReader r, PacketCodecContext _) => new ClientboundCodeOfConductPacket(r.ReadString()));

    /// <summary>Code-of-conduct acceptance (1.21.9+): an empty packet.</summary>
    public static readonly PacketCodec<ServerboundAcceptCodeOfConductPacket> AcceptCodeOfConduct =
        PacketCodec<ServerboundAcceptCodeOfConductPacket>.Of(
            static (ref PacketWriter _, ServerboundAcceptCodeOfConductPacket _, PacketCodecContext _) => { },
            static (ref PacketReader _, PacketCodecContext _) => new ServerboundAcceptCodeOfConductPacket());

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareCodeOfConduct(PacketBindings bindings)
    {
        bindings.Packet(ConfigurationPackets.Clientbound.CodeOfConduct)
            .From(JavaProtocols.V1_21_9, ConfigurationCodecs.CodeOfConduct);

        bindings.Packet(ConfigurationPackets.Serverbound.AcceptCodeOfConduct)
            .From(JavaProtocols.V1_21_9, ConfigurationCodecs.AcceptCodeOfConduct);
    }
}
