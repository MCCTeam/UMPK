using Umpk.Protocol.Java.Crypto;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Protocol.Java;

/// <summary>What one 26.4+ login has negotiated but not yet switched on. The key exchange and the compression announcement only record their result here; a later packet's <see cref="LoginConnectionOptions"/> says when each direction starts to use it.</summary>
internal sealed class LoginConnectionSwitch
{
    private LoginSessionKeys? _keys;

    private int _compressionThreshold;

    /// <summary>Records the keys of a completed key exchange.</summary>
    public void SetKeys(LoginSessionKeys keys) => _keys = keys;

    /// <summary>Records the announced compression threshold. Without an announcement it is 0. Only the option switches compression on, so a negative threshold does not prevent it: like 0, it compresses every frame.</summary>
    public void SetCompressionThreshold(int threshold) => _compressionThreshold = Math.Max(0, threshold);

    /// <summary>Starts the options on the client's inbound bytes.</summary>
    public void ApplyClientInbound(JavaConnection connection, LoginConnectionOptions options) =>
        connection.ApplyInboundOptions(Cipher(options, static k => (k.ServerToClientKey, k.ServerToClientIv)), Threshold(options));

    /// <summary>Starts the options on the client's outbound bytes.</summary>
    public void ApplyClientOutbound(JavaConnection connection, LoginConnectionOptions options) =>
        connection.ApplyOutboundOptions(Cipher(options, static k => (k.ClientToServerKey, k.ClientToServerIv)), Threshold(options));

    /// <summary>Starts the options on both of the server's directions. The server applies them together because the client's acknowledgement is the last frame without them.</summary>
    public void ApplyServer(JavaConnection connection, LoginConnectionOptions options)
    {
        connection.ApplyInboundOptions(Cipher(options, static k => (k.ClientToServerKey, k.ClientToServerIv)), Threshold(options));
        connection.ApplyOutboundOptions(Cipher(options, static k => (k.ServerToClientKey, k.ServerToClientIv)), Threshold(options));
    }

    private AesCfb8? Cipher(LoginConnectionOptions options, Func<LoginSessionKeys, (byte[] Key, byte[] Iv)> select)
    {
        if (!options.HasFlag(LoginConnectionOptions.Encryption))
            return null;

        (byte[] key, byte[] iv) = select(_keys
            ?? throw new ProtocolViolationException("The peer switched login encryption on before the key exchange."));
        return AesCfb8.Create(key, iv, forceSoftware: false);
    }

    private int? Threshold(LoginConnectionOptions options) =>
        options.HasFlag(LoginConnectionOptions.Compression) ? _compressionThreshold : null;
}
