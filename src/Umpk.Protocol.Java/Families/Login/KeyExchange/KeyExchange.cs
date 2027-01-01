namespace Umpk.Protocol.Java.Packets;

public static partial class LoginPackets
{
    public static partial class Serverbound
    {
        /// <summary>Key-exchange response (<c>minecraft:key</c>, 26.4+). Earlier protocols bind the same identifier to <see cref="Key"/>.</summary>
        public static readonly PacketType<ServerboundKeyExchangePacket> KeyExchange =
            new(ProtocolPhase.Login, PacketFlow.Serverbound, Identifier.Minecraft("key"));
    }
}

/// <summary>Key-exchange response (26.4+): the client's X25519 public key and the signature over the exchange.</summary>
/// <param name="PublicKey">The client's X25519 key as a DER SubjectPublicKeyInfo.</param>
/// <param name="Signature">The 32-byte HMAC-SHA256 signature over both peers' names and keys.</param>
public sealed record ServerboundKeyExchangePacket(byte[] PublicKey, byte[] Signature) : IPacket
{
    /// <inheritdoc />
    public PacketType Type => LoginPackets.Serverbound.KeyExchange;
}
