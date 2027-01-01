using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

public static partial class ConfigurationCodecs
{
    /// <summary>The 26.4 configuration declare-commands codec, which shares its body with the play packet.</summary>
    public static readonly PacketCodec<ClientboundConfigCommandsPacket> CommandsV26_4 =
        PacketCodec<ClientboundConfigCommandsPacket>.Of(
            static (ref PacketWriter w, ClientboundConfigCommandsPacket p, PacketCodecContext _) => CommandTreeCodecs.Encode(ref w, p.Tree, CommandTreeCodecs.WireV26_4),
            static (ref PacketReader r, PacketCodecContext _) => new ClientboundConfigCommandsPacket(CommandTreeCodecs.Decode(ref r, CommandTreeCodecs.WireV26_4)),
            WireShape.Of("varint*node,varint", CommandTreeCodecs.WireV26_4.ShapeToken));

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareCommandsConfiguration(PacketBindings bindings)
    {
        bindings.Packet(LoginFamilyPackets.Config.Commands)
            .From(JavaProtocols.V26_4, ConfigurationCodecs.CommandsV26_4);
    }
}
