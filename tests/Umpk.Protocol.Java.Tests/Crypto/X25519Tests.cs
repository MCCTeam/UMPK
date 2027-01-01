using System.Security.Cryptography;
using Umpk.Protocol.Java.Crypto;
using Xunit;

namespace Umpk.Protocol.Java.Tests.Crypto;

public sealed class X25519Tests
{
    // RFC 7748 section 5.2.
    [Theory]
    [InlineData("a546e36bf0527c9d3b16154b82465edd62144c0ac1fc5a18506a2244ba449ac4", "e6db6867583030db3594c1a424b15f7c726624ec26b3353b10a903a6d0ab1c4c", "c3da55379de9c6908e94ea4df28d084f32eccf03491c71f754b4075577a28552")]
    [InlineData("4b66e9d4d1b4673c5ad22691957d6af5c11b6421e0ea01d42ca4169e7918ba0d", "e5210f12786811d3f4b7959d0538ae2c31dbe7106fc03c3efc4cd549c715a493", "95cbde9476e8907d7aade45cb4b873f88b595a68799fa152e6f8f7647aac7957")]
    public void MatchesTheRfcVectors(string scalar, string u, string expected) =>
        Assert.Equal(expected, Convert.ToHexStringLower(X25519.ScalarMultiply(Convert.FromHexString(scalar), Convert.FromHexString(u))));

    [Fact]
    public void MatchesTheRfcIteration()
    {
        byte[] k = new byte[32];
        k[0] = 9;
        byte[] u = [.. k];
        for (int i = 0; i < 1000; i++)
            (k, u) = (X25519.ScalarMultiply(k, u), k);

        Assert.Equal("684cf59ba83309552800ef566f2f4d3c1c3887c49360e3875f2eb94d99532c51", Convert.ToHexStringLower(k));
    }

    [Fact]
    public void BothSidesAgree()
    {
        byte[] a = X25519.GeneratePrivateKey();
        byte[] b = X25519.GeneratePrivateKey();

        Assert.Equal(X25519.DeriveSharedSecret(a, X25519.GetPublicKey(b)), X25519.DeriveSharedSecret(b, X25519.GetPublicKey(a)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void RejectsSmallOrderPeerKeys(byte u)
    {
        byte[] peer = new byte[32];
        peer[0] = u;

        Assert.Throws<CryptographicException>(() => X25519.DeriveSharedSecret(X25519.GeneratePrivateKey(), peer));
    }

    [Fact]
    public void KeyEncodingRoundTripsAndRejectsOtherKeys()
    {
        byte[] key = X25519.GetPublicKey(X25519.GeneratePrivateKey());
        byte[] encoded = X25519.ExportSubjectPublicKeyInfo(key);

        Assert.Equal(key, X25519.ImportSubjectPublicKeyInfo(encoded));
        Assert.Throws<CryptographicException>(() => X25519.ImportSubjectPublicKeyInfo(encoded.AsSpan(1)));
        encoded[8] ^= 1; // The last byte of the curve identifier.
        Assert.Throws<CryptographicException>(() => X25519.ImportSubjectPublicKeyInfo(encoded));
    }
}
