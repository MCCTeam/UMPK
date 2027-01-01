using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Umpk.Protocol.Java.Crypto;

/// <summary>The secrets both peers of a 26.4 encrypted login derive from the X25519 agreement.</summary>
/// <param name="ServerToClientKey">The AES-128 key for server-to-client bytes.</param>
/// <param name="ClientToServerKey">The AES-128 key for client-to-server bytes.</param>
/// <param name="ServerToClientIv">The initial CFB8 register for server-to-client bytes.</param>
/// <param name="ClientToServerIv">The initial CFB8 register for client-to-server bytes.</param>
/// <param name="Signature">The transcript signature the client returns in the serverbound <c>key</c> packet.</param>
/// <param name="SessionServerId">The digest the client joins with and the server verifies at the session service.</param>
internal sealed record LoginSessionKeys(
    byte[] ServerToClientKey,
    byte[] ClientToServerKey,
    byte[] ServerToClientIv,
    byte[] ClientToServerIv,
    byte[] Signature,
    string SessionServerId);

/// <summary>The 26.4 login key schedule. HKDF-SHA256 turns the X25519 secret into one AES key per direction, a transcript signing key, and a session-service signing key.</summary>
internal static class LoginKeyExchange
{
    /// <summary>The name vanilla's server gives itself in the <c>key</c> packet and the key schedule.</summary>
    public const string ServerName = "server";

    /// <summary>The fixed length of the transcript signature.</summary>
    public const int SignatureSize = 32;

    private const int StreamKeySize = 16;

    private const int SigningKeySize = 32;

    private const int IvSize = 16;

    /// <summary>200 bits encode to exactly 40 base-32 digits.</summary>
    private const int SessionDigestSize = 25;

    private const string Base32HexDigits = "0123456789ABCDEFGHIJKLMNOPQRSTUV";

    /// <summary>Derives the session secrets.</summary>
    /// <param name="sharedSecret">The X25519 agreement of the two keys.</param>
    /// <param name="protocol">The protocol number both peers run.</param>
    /// <param name="salt">The salt from the clientbound <c>key</c> packet.</param>
    /// <param name="shouldAuthenticate">The authentication flag from the clientbound <c>key</c> packet.</param>
    /// <param name="serverName">The server name from the clientbound <c>key</c> packet.</param>
    /// <param name="serverKey">The server's SubjectPublicKeyInfo, exactly as sent.</param>
    /// <param name="clientName">The username from login start.</param>
    /// <param name="clientKey">The client's SubjectPublicKeyInfo, exactly as sent.</param>
    /// <returns>The derived secrets.</returns>
    public static LoginSessionKeys Derive(
        byte[] sharedSecret,
        int protocol,
        long salt,
        bool shouldAuthenticate,
        string serverName,
        ReadOnlySpan<byte> serverKey,
        string clientName,
        ReadOnlySpan<byte> clientKey)
    {
        byte[] extractSalt = new byte[32];
        BinaryPrimitives.WriteInt64BigEndian(extractSalt, salt);
        BinaryPrimitives.WriteInt64BigEndian(extractSalt.AsSpan(8), 3195254534265565831L);
        BinaryPrimitives.WriteInt64BigEndian(extractSalt.AsSpan(16), 8302438179253405948L);
        BinaryPrimitives.WriteInt64BigEndian(extractSalt.AsSpan(24), 6794457759077931664L);
        byte[] extracted = HKDF.Extract(HashAlgorithmName.SHA256, sharedSecret, extractSalt);

        string peers = $"a={serverName};b={clientName}";
        string stream = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{peers};protocol={protocol}");
        byte[] serverToClient = Expand(extracted, StreamKeySize, "a_to_b;" + stream);
        byte[] clientToServer = Expand(extracted, StreamKeySize, "b_to_a;" + stream);
        byte[] authenticateKey = Expand(extracted, SigningKeySize, "authenticate;" + peers);
        byte[] verifyKey = Expand(extracted, SigningKeySize, "verify;" + peers);

        byte[] signature = Sign(verifyKey, protocol, salt, shouldAuthenticate, serverName, serverKey, clientName, clientKey);
        string sessionServerId = SessionDigest(authenticateKey, serverKey, clientKey);

        // Vanilla derives both initial registers from one java.util.Random seeded with the signature's hash.
        var random = new JavaRandom(JavaRandom.HashCode(signature));
        byte[] serverToClientIv = new byte[IvSize];
        byte[] clientToServerIv = new byte[IvSize];
        random.NextBytes(serverToClientIv);
        random.NextBytes(clientToServerIv);

        return new LoginSessionKeys(
            serverToClient, clientToServer, serverToClientIv, clientToServerIv, signature, sessionServerId);
    }

    private static byte[] Expand(byte[] extracted, int length, string label) =>
        HKDF.Expand(HashAlgorithmName.SHA256, extracted, length, Encoding.UTF8.GetBytes(label));

    private static byte[] Sign(
        byte[] key,
        int protocol,
        long salt,
        bool shouldAuthenticate,
        string serverName,
        ReadOnlySpan<byte> serverKey,
        string clientName,
        ReadOnlySpan<byte> clientKey)
    {
        using var mac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, key);
        Span<byte> number = stackalloc byte[sizeof(long)];

        BinaryPrimitives.WriteInt32BigEndian(number, protocol);
        mac.AppendData(number[..sizeof(int)]);
        mac.AppendData("+"u8);
        BinaryPrimitives.WriteInt64BigEndian(number, salt);
        mac.AppendData(number);
        mac.AppendData("+"u8);
        mac.AppendData([(byte)(shouldAuthenticate ? 1 : 2)]);
        mac.AppendData("+"u8);
        mac.AppendData(Encoding.UTF8.GetBytes(serverName));
        mac.AppendData("+"u8);
        mac.AppendData(serverKey);
        mac.AppendData("+"u8);
        mac.AppendData(Encoding.UTF8.GetBytes(clientName));
        mac.AppendData("+"u8);
        mac.AppendData(clientKey);
        return mac.GetHashAndReset();
    }

    private static string SessionDigest(byte[] key, ReadOnlySpan<byte> serverKey, ReadOnlySpan<byte> clientKey)
    {
        using var mac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, key);
        mac.AppendData(serverKey);
        mac.AppendData("+"u8);
        mac.AppendData(clientKey);
        return ToBase32Hex(mac.GetHashAndReset().AsSpan(0, SessionDigestSize));
    }

    private static string ToBase32Hex(ReadOnlySpan<byte> bytes)
    {
        var digits = new StringBuilder(((bytes.Length * 8) + 4) / 5);
        int buffer = 0;
        int bits = 0;
        foreach (byte b in bytes)
        {
            buffer = ((buffer << 8) | b) & 0xFFF;
            bits += 8;
            while (bits >= 5)
            {
                bits -= 5;
                digits.Append(Base32HexDigits[(buffer >> bits) & 31]);
            }
        }

        if (bits > 0)
            digits.Append(Base32HexDigits[(buffer << (5 - bits)) & 31]);

        return digits.ToString();
    }
}
