namespace Umpk.Protocol.Java.Packets;

public static partial class LoginPackets
{
    public static partial class Clientbound
    {
        /// <summary>Compression threshold announcement (<c>minecraft:setup_compression</c>, 26.4+).</summary>
        public static readonly PacketType<ClientboundSetupCompressionPacket> SetupCompression =
            new(ProtocolPhase.Login, PacketFlow.Clientbound, Identifier.Minecraft("setup_compression"));
    }
}

/// <summary>Compression threshold announcement (26.4+). Unlike <see cref="ClientboundLoginCompressionPacket"/> it changes nothing by itself: compression starts when a later packet carries <see cref="LoginConnectionOptions.Compression"/>.</summary>
/// <param name="Threshold">The smallest frame body that is compressed.</param>
public sealed record ClientboundSetupCompressionPacket(int Threshold) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => LoginPackets.Clientbound.SetupCompression;
}
