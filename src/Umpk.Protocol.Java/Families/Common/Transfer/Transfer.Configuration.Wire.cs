using Umpk.Nbt;
using Umpk.Protocol.Java.Packets;
using Umpk.Text;
using Umpk.Text.Serialization;
using static Umpk.Protocol.Java.Codecs.LoginConfigWire;
using static Umpk.Protocol.Java.Codecs.UiCodecShared;

namespace Umpk.Protocol.Java.Codecs;

public static partial class ConfigurationCodecs
{
    /// <summary>Configuration transfer (host + VarInt port).</summary>
    public static readonly PacketCodec<ClientboundConfigTransferPacket> Transfer =
        PacketCodec<ClientboundConfigTransferPacket>.Of(
            static (ref PacketWriter w, ClientboundConfigTransferPacket p, PacketCodecContext _) =>
                CommonPayloads.WriteTransfer(ref w, p.Host, p.Port),
            static (ref PacketReader r, PacketCodecContext _) =>
            {
                (string host, int port) = CommonPayloads.ReadTransfer(ref r);
                return new ClientboundConfigTransferPacket(host, port);
            },
            WireShape.Of("string,varint"));

    /// <summary>The 26.4 transfer: host, VarInt port, then the connection-property map.</summary>
    public static readonly PacketCodec<ClientboundConfigTransferPacket> TransferV26_4 =
        PacketCodec<ClientboundConfigTransferPacket>.Of(
            static (ref PacketWriter w, ClientboundConfigTransferPacket p, PacketCodecContext _) =>
            {
                CommonPayloads.WriteTransfer(ref w, p.Host, p.Port);
                CommonPayloads.WriteTransferProperties(ref w, p.Properties);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
            {
                (string host, int port) = CommonPayloads.ReadTransfer(ref r);
                return new ClientboundConfigTransferPacket(host, port) { Properties = CommonPayloads.ReadTransferProperties(ref r) };
            },
            WireShape.Of("string,varint,string_map"));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareTransferConfiguration(PacketBindings bindings)
    {
        bindings.Packet(LoginFamilyPackets.Config.Transfer)
            .From(JavaEras.ItemComponents, ConfigurationCodecs.Transfer)
            .From(JavaProtocols.V26_4, ConfigurationCodecs.TransferV26_4);
    }
}
