using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

public static partial class LoginCodecs
{
    /// <summary>Key-exchange response: length-prefixed X25519 key, then the signature with no length prefix.</summary>
    public static readonly PacketCodec<ServerboundKeyExchangePacket> KeyExchange =
        PacketCodec<ServerboundKeyExchangePacket>.Of(
            static (ref PacketWriter w, ServerboundKeyExchangePacket p, PacketCodecContext _) =>
            {
                if (p.Signature.Length != Crypto.LoginKeyExchange.SignatureSize)
                    throw new ProtocolViolationException($"Login key signature must be {Crypto.LoginKeyExchange.SignatureSize} bytes, not {p.Signature.Length}.");

                w.WriteByteArray(p.PublicKey);
                w.WriteBytes(p.Signature);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
                new ServerboundKeyExchangePacket(ReadExchangeKey(ref r), r.ReadBytes(Crypto.LoginKeyExchange.SignatureSize).ToArray()),
            WireShape.Of("bytes,fixed32"));
}
