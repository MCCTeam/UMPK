namespace Umpk.Protocol.Java.Packets;

public static partial class LoginPackets
{
    public static partial class Clientbound
    {
        /// <summary>Key-exchange request (<c>minecraft:key</c>, 26.4+). It replaces the RSA encryption request (<c>minecraft:hello</c>).</summary>
        public static readonly PacketType<ClientboundKeyRequestPacket> KeyRequest =
            new(ProtocolPhase.Login, PacketFlow.Clientbound, Identifier.Minecraft("key"));
    }
}

/// <summary>Key-exchange request (26.4+): the server's X25519 public key and the values both peers mix into the session keys.</summary>
/// <param name="Salt">The per-connection salt of the key derivation.</param>
/// <param name="ServerName">The name the server gives itself in the key derivation. Vanilla sends <c>server</c>.</param>
/// <param name="PublicKey">The server's X25519 key as a DER SubjectPublicKeyInfo.</param>
/// <param name="ShouldAuthenticate">Whether the client must join at the session service before it answers.</param>
public sealed record ClientboundKeyRequestPacket(long Salt, string ServerName, byte[] PublicKey, bool ShouldAuthenticate) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => LoginPackets.Clientbound.KeyRequest;
}
