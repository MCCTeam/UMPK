using System.Runtime.CompilerServices;
using System.Security.Cryptography;

namespace Umpk.Protocol.Java.Crypto;

/// <summary>X25519 key agreement (RFC 7748) over 51-bit limbs, for the 26.4 login key exchange. The ladder runs a fixed number of steps and selects its operands without branching on key bits.</summary>
/// <remarks>.NET 10 has no cross-platform X25519 API, so the field arithmetic lives here. Vanilla sends the public key as an X.509 SubjectPublicKeyInfo, which for this curve is a fixed 12-byte prefix followed by the 32-byte u-coordinate.</remarks>
internal static class X25519
{
    /// <summary>The length of a private key, a raw public key and a shared secret.</summary>
    public const int KeySize = 32;

    /// <summary>The length of an X25519 SubjectPublicKeyInfo.</summary>
    public const int SubjectPublicKeyInfoSize = 44;

    private const ulong LimbMask = (1UL << 51) - 1;

    private static ReadOnlySpan<byte> SubjectPublicKeyInfoPrefix =>
        [0x30, 0x2A, 0x30, 0x05, 0x06, 0x03, 0x2B, 0x65, 0x6E, 0x03, 0x21, 0x00];

    /// <summary>Creates a random private key. Clamping happens when the key is used.</summary>
    public static byte[] GeneratePrivateKey() => RandomNumberGenerator.GetBytes(KeySize);

    /// <summary>Derives the raw public key of <paramref name="privateKey"/>.</summary>
    public static byte[] GetPublicKey(ReadOnlySpan<byte> privateKey)
    {
        Span<byte> basePoint = stackalloc byte[KeySize];
        basePoint.Clear();
        basePoint[0] = 9;
        return ScalarMultiply(privateKey, basePoint);
    }

    /// <summary>Computes the shared secret of a private key and the peer's raw public key.</summary>
    /// <exception cref="CryptographicException">The peer's key has small order, so the result would not depend on the private key.</exception>
    public static byte[] DeriveSharedSecret(ReadOnlySpan<byte> privateKey, ReadOnlySpan<byte> peerPublicKey)
    {
        byte[] secret = ScalarMultiply(privateKey, peerPublicKey);
        int bits = 0;
        foreach (byte b in secret)
            bits |= b;

        if (bits == 0)
            throw new CryptographicException("The peer's X25519 public key has small order.");

        return secret;
    }

    /// <summary>Wraps a raw public key in its SubjectPublicKeyInfo encoding.</summary>
    public static byte[] ExportSubjectPublicKeyInfo(ReadOnlySpan<byte> publicKey)
    {
        RequireKeySize(publicKey, nameof(publicKey));
        return [.. SubjectPublicKeyInfoPrefix, .. publicKey];
    }

    /// <summary>Extracts the raw public key from a SubjectPublicKeyInfo.</summary>
    /// <exception cref="CryptographicException">The encoding is not an X25519 public key.</exception>
    public static byte[] ImportSubjectPublicKeyInfo(ReadOnlySpan<byte> encoded)
    {
        if (encoded.Length != SubjectPublicKeyInfoSize || !encoded.StartsWith(SubjectPublicKeyInfoPrefix))
            throw new CryptographicException("The encoded key is not an X25519 SubjectPublicKeyInfo.");

        return encoded[SubjectPublicKeyInfoPrefix.Length..].ToArray();
    }

    /// <summary>The RFC 7748 X25519 function.</summary>
    internal static byte[] ScalarMultiply(ReadOnlySpan<byte> scalar, ReadOnlySpan<byte> u)
    {
        RequireKeySize(scalar, nameof(scalar));
        RequireKeySize(u, nameof(u));

        Span<byte> k = stackalloc byte[KeySize];
        scalar.CopyTo(k);
        k[0] &= 248;
        k[31] &= 127;
        k[31] |= 64;

        var x1 = Field.Decode(u);
        Field x2 = Field.One;
        Field z2 = default;
        Field x3 = x1;
        Field z3 = Field.One;
        ulong swap = 0;

        for (int t = 254; t >= 0; t--)
        {
            ulong bit = (ulong)(k[t >> 3] >> (t & 7)) & 1;
            swap ^= bit;
            Field.Swap(ref x2, ref x3, swap);
            Field.Swap(ref z2, ref z3, swap);
            swap = bit;

            Field a = x2 + z2;
            Field b = x2 - z2;
            Field aa = a * a;
            Field bb = b * b;
            Field e = aa - bb;
            Field da = (x3 - z3) * a;
            Field cb = (x3 + z3) * b;
            Field sum = da + cb;
            Field difference = da - cb;
            x3 = sum * sum;
            z3 = x1 * (difference * difference);
            x2 = aa * bb;
            z2 = e * (aa + e.MultiplySmall(121665));
        }

        Field.Swap(ref x2, ref x3, swap);
        Field.Swap(ref z2, ref z3, swap);
        CryptographicOperations.ZeroMemory(k);

        byte[] result = new byte[KeySize];
        (x2 * z2.Invert()).Encode(result);
        return result;
    }

    private static void RequireKeySize(ReadOnlySpan<byte> key, string name)
    {
        if (key.Length != KeySize)
            throw new ArgumentException($"An X25519 key is {KeySize} bytes.", name);
    }

    /// <summary>An element of GF(2^255 - 19), held as five limbs of at most 52 bits after every operation.</summary>
    private readonly struct Field(ulong l0, ulong l1, ulong l2, ulong l3, ulong l4)
    {
        private readonly ulong _l0 = l0;

        private readonly ulong _l1 = l1;

        private readonly ulong _l2 = l2;

        private readonly ulong _l3 = l3;

        private readonly ulong _l4 = l4;

        public static Field One => new(1, 0, 0, 0, 0);

        public static Field Decode(ReadOnlySpan<byte> bytes)
        {
            ulong a = System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(bytes);
            ulong b = System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(bytes[8..]);
            ulong c = System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(bytes[16..]);
            ulong d = System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(bytes[24..]);

            // The top bit is ignored, as RFC 7748 requires for this curve.
            return new Field(
                a & LimbMask,
                ((a >> 51) | (b << 13)) & LimbMask,
                ((b >> 38) | (c << 26)) & LimbMask,
                ((c >> 25) | (d << 39)) & LimbMask,
                (d >> 12) & LimbMask);
        }

        public void Encode(Span<byte> destination)
        {
            Field reduced = Carry(Carry(this));

            // Adding 19 carries out of bit 255 exactly when the value is at least p; folding that carry back in subtracts p.
            ulong q = (reduced._l0 + 19) >> 51;
            q = (reduced._l1 + q) >> 51;
            q = (reduced._l2 + q) >> 51;
            q = (reduced._l3 + q) >> 51;
            q = (reduced._l4 + q) >> 51;

            ulong r0 = reduced._l0 + (19 * q);
            ulong r1 = reduced._l1 + (r0 >> 51);
            ulong r2 = reduced._l2 + (r1 >> 51);
            ulong r3 = reduced._l3 + (r2 >> 51);
            ulong r4 = reduced._l4 + (r3 >> 51);
            r0 &= LimbMask;
            r1 &= LimbMask;
            r2 &= LimbMask;
            r3 &= LimbMask;
            r4 &= LimbMask;

            System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(destination, r0 | (r1 << 51));
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(destination[8..], (r1 >> 13) | (r2 << 38));
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(destination[16..], (r2 >> 26) | (r3 << 25));
            System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(destination[24..], (r3 >> 39) | (r4 << 12));
        }

        public static void Swap(ref Field left, ref Field right, ulong swap)
        {
            ulong mask = unchecked(0UL - swap);
            ulong d0 = mask & (left._l0 ^ right._l0);
            ulong d1 = mask & (left._l1 ^ right._l1);
            ulong d2 = mask & (left._l2 ^ right._l2);
            ulong d3 = mask & (left._l3 ^ right._l3);
            ulong d4 = mask & (left._l4 ^ right._l4);
            left = new Field(left._l0 ^ d0, left._l1 ^ d1, left._l2 ^ d2, left._l3 ^ d3, left._l4 ^ d4);
            right = new Field(right._l0 ^ d0, right._l1 ^ d1, right._l2 ^ d2, right._l3 ^ d3, right._l4 ^ d4);
        }

        public static Field operator +(Field a, Field b) =>
            Carry(new Field(a._l0 + b._l0, a._l1 + b._l1, a._l2 + b._l2, a._l3 + b._l3, a._l4 + b._l4));

        public static Field operator -(Field a, Field b)
        {
            // Add 4p first so no limb goes below zero.
            const ulong FourP0 = ((1UL << 51) - 19) * 4;
            const ulong FourP = LimbMask * 4;
            return Carry(new Field(
                a._l0 + FourP0 - b._l0,
                a._l1 + FourP - b._l1,
                a._l2 + FourP - b._l2,
                a._l3 + FourP - b._l3,
                a._l4 + FourP - b._l4));
        }

        public static Field operator *(Field a, Field b)
        {
            // Limbs above 2^255 wrap around multiplied by 19.
            ulong b1 = b._l1 * 19;
            ulong b2 = b._l2 * 19;
            ulong b3 = b._l3 * 19;
            ulong b4 = b._l4 * 19;

            return Reduce(
                Wide(a._l0, b._l0) + Wide(a._l1, b4) + Wide(a._l2, b3) + Wide(a._l3, b2) + Wide(a._l4, b1),
                Wide(a._l0, b._l1) + Wide(a._l1, b._l0) + Wide(a._l2, b4) + Wide(a._l3, b3) + Wide(a._l4, b2),
                Wide(a._l0, b._l2) + Wide(a._l1, b._l1) + Wide(a._l2, b._l0) + Wide(a._l3, b4) + Wide(a._l4, b3),
                Wide(a._l0, b._l3) + Wide(a._l1, b._l2) + Wide(a._l2, b._l1) + Wide(a._l3, b._l0) + Wide(a._l4, b4),
                Wide(a._l0, b._l4) + Wide(a._l1, b._l3) + Wide(a._l2, b._l2) + Wide(a._l3, b._l1) + Wide(a._l4, b._l0));
        }

        public Field MultiplySmall(ulong factor) =>
            Reduce(Wide(_l0, factor), Wide(_l1, factor), Wide(_l2, factor), Wide(_l3, factor), Wide(_l4, factor));

        /// <summary>Raises the element to p - 2, which is its inverse.</summary>
        public Field Invert()
        {
            // The exponent is 2^255 - 21: every bit from 254 down to 5 is set, and the low five bits are 01011. It is a public constant, so branching on it reveals nothing.
            Field result = One;
            for (int bit = 254; bit >= 0; bit--)
            {
                result *= result;
                if (bit >= 5 || bit is 3 or 1 or 0)
                    result *= this;
            }

            return result;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static UInt128 Wide(ulong a, ulong b)
        {
            ulong high = Math.BigMul(a, b, out ulong low);
            return new UInt128(high, low);
        }

        private static Field Reduce(UInt128 r0, UInt128 r1, UInt128 r2, UInt128 r3, UInt128 r4)
        {
            r1 += r0 >> 51;
            r2 += r1 >> 51;
            r3 += r2 >> 51;
            r4 += r3 >> 51;
            return Carry(new Field(
                ((ulong)r0 & LimbMask) + ((ulong)(r4 >> 51) * 19),
                (ulong)r1 & LimbMask,
                (ulong)r2 & LimbMask,
                (ulong)r3 & LimbMask,
                (ulong)r4 & LimbMask));
        }

        private static Field Carry(Field f) => new(
            (f._l0 & LimbMask) + ((f._l4 >> 51) * 19),
            (f._l1 & LimbMask) + (f._l0 >> 51),
            (f._l2 & LimbMask) + (f._l1 >> 51),
            (f._l3 & LimbMask) + (f._l2 >> 51),
            (f._l4 & LimbMask) + (f._l3 >> 51));
    }
}
