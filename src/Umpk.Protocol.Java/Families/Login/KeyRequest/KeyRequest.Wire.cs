using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

public static partial class LoginCodecs
{
    /// <summary>The longest server name vanilla reads.</summary>
    private const int MaxServerNameLength = 20;

    /// <summary>The longest encoded X25519 key vanilla reads.</summary>
    private const int MaxExchangeKeyLength = 384;

    /// <summary>Key-exchange request: salt, server name, length-prefixed X25519 key, authentication flag.</summary>
    public static readonly PacketCodec<ClientboundKeyRequestPacket> KeyRequest =
        PacketCodec<ClientboundKeyRequestPacket>.Of(
            static (ref PacketWriter w, ClientboundKeyRequestPacket p, PacketCodecContext _) =>
            {
                w.WriteLong(p.Salt);
                w.WriteString(p.ServerName, MaxServerNameLength);
                w.WriteByteArray(p.PublicKey);
                w.WriteBool(p.ShouldAuthenticate);
            },
            static (ref PacketReader r, PacketCodecContext _) =>
                new ClientboundKeyRequestPacket(r.ReadLong(), r.ReadString(MaxServerNameLength), ReadExchangeKey(ref r), r.ReadBool()),
            WireShape.Of("long,string,bytes,bool"));

    private static byte[] ReadExchangeKey(ref PacketReader r)
    {
        ReadOnlySpan<byte> key = r.ReadByteArray();
        return key.Length <= MaxExchangeKeyLength
            ? key.ToArray()
            : throw new ProtocolViolationException($"Login key of {key.Length} bytes exceeds the maximum {MaxExchangeKeyLength}.");
    }

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareKeyRequest(PacketBindings bindings)
    {
        bindings.Packet(LoginPackets.Clientbound.KeyRequest)
            .From(JavaProtocols.V26_4, LoginCodecs.KeyRequest);
    }
}
