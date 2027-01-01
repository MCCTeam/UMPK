using System.Net;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java.Codecs;

/// <summary>Codecs for handshake packets. The intention fields are the same across all versions; only the address length bound differs.</summary>
public static partial class HandshakeCodecs
{
    // Vanilla's server-address bound, in characters. 26.4 raised it to make room for connection properties.
    private const int AddressMaxV1_8 = 255;
    private const int AddressMaxV26_4 = 1024;

    /// <summary>The handshake intention codec through 26.3.</summary>
    public static readonly PacketCodec<ServerboundHandshakePacket> Intention = MakeIntention(AddressMaxV1_8, WireShape.Of("varint,string,ushort,varint"));

    /// <summary>The 26.4 handshake intention codec: the same fields with a 1024-character address.</summary>
    public static readonly PacketCodec<ServerboundHandshakePacket> IntentionV26_4 = MakeIntention(AddressMaxV26_4, WireShape.Of("varint,string1024,ushort,varint"));

    /// <summary>The address field vanilla sends from 26.4: the host, then the properties as a query string when there are any.</summary>
    internal static string AddressWithProperties(string host, IReadOnlyDictionary<string, string>? properties)
    {
        if (properties is null || properties.Count == 0)
            return host;

        return host + "?" + string.Join('&', properties.Select(static property =>
            property.Value.Length == 0
                ? WebUtility.UrlEncode(property.Key)
                : WebUtility.UrlEncode(property.Key) + "=" + WebUtility.UrlEncode(property.Value)));
    }

    private static PacketCodec<ServerboundHandshakePacket> MakeIntention(int addressMax, WireShape shape) =>
        PacketCodec<ServerboundHandshakePacket>.Of(
            (ref PacketWriter w, ServerboundHandshakePacket p, PacketCodecContext _) =>
            {
                w.WriteVarInt(p.ProtocolVersion);
                w.WriteString(p.ServerAddress, addressMax);
                w.WriteUShort(p.ServerPort);
                w.WriteVarInt(p.NextState);
            },
            (ref PacketReader r, PacketCodecContext _) =>
                new ServerboundHandshakePacket(r.ReadVarInt(), r.ReadString(addressMax), r.ReadUShort(), r.ReadVarInt()),
            shape);

    /// <summary>Adds this packet's timelines to the binding table.</summary>
    internal static void DeclareIntention(PacketBindings bindings)
    {
        bindings.Packet(HandshakePackets.Serverbound.Intention)
            .From(JavaProtocols.V1_8, HandshakeCodecs.Intention)
            .From(JavaProtocols.V26_4, HandshakeCodecs.IntentionV26_4);
    }
}
