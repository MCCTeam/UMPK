using System.Globalization;
using System.Text.Json;
using Umpk.Protocol.Java.Crypto;
using Umpk.TestKit;
using Xunit;

namespace Umpk.Protocol.Java.Tests.Crypto;

public sealed class LoginKeyExchangeNativeTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void BothSidesDeriveTheNativeSecrets(int index)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(
            FixturePaths.RepoRoot(), "tests", "Umpk.Protocol.Java.Tests", "Fixtures", "LoginKeyExchange.native.json")));
        JsonElement row = document.RootElement.GetProperty("cases")[index];
        byte[] serverPublic = Bytes(row, "server_public");
        byte[] clientPublic = Bytes(row, "client_public");

        foreach ((byte[] privateKey, byte[] peer) in new[]
        {
            (Bytes(row, "server_private"), clientPublic),
            (Bytes(row, "client_private"), serverPublic),
        })
        {
            LoginSessionKeys keys = LoginKeyExchange.Derive(
                X25519.DeriveSharedSecret(privateKey, X25519.ImportSubjectPublicKeyInfo(peer)),
                row.GetProperty("protocol").GetInt32(),
                long.Parse(Text(row, "salt"), CultureInfo.InvariantCulture),
                row.GetProperty("authenticate").GetBoolean(),
                Text(row, "server_name"), serverPublic, Text(row, "client_name"), clientPublic);

            Assert.Equal(Bytes(row, "server_to_client_key"), keys.ServerToClientKey);
            Assert.Equal(Bytes(row, "client_to_server_key"), keys.ClientToServerKey);
            Assert.Equal(Bytes(row, "server_to_client_iv"), keys.ServerToClientIv);
            Assert.Equal(Bytes(row, "client_to_server_iv"), keys.ClientToServerIv);
            Assert.Equal(Bytes(row, "signature"), keys.Signature);
            Assert.Equal(Text(row, "session_server_id"), keys.SessionServerId);
        }

        Assert.Equal(serverPublic, X25519.ExportSubjectPublicKeyInfo(X25519.GetPublicKey(Bytes(row, "server_private"))));
    }

    private static string Text(JsonElement row, string name) => row.GetProperty(name).GetString()!;

    private static byte[] Bytes(JsonElement row, string name) => Convert.FromHexString(Text(row, name));
}
