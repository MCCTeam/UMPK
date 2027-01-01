namespace Umpk.Protocol.Java.Crypto;

/// <summary>The byte stream of <c>java.util.Random</c>. The 26.4 login seeds one from the transcript signature, so both peers reach the same initial cipher registers without sending them. It is never used as a source of secrets.</summary>
internal sealed class JavaRandom(long seed)
{
    private const long Multiplier = 0x5DEECE66DL;

    private const long Mask = (1L << 48) - 1;

    private long _state = (seed ^ Multiplier) & Mask;

    /// <summary>Fills <paramref name="destination"/> the way <c>Random.nextBytes</c> does: each draw supplies four bytes, low byte first.</summary>
    public void NextBytes(Span<byte> destination)
    {
        for (int i = 0; i < destination.Length;)
        {
            int draw = NextInt();
            for (int n = 0; n < sizeof(int) && i < destination.Length; n++, draw >>= 8)
                destination[i++] = unchecked((byte)draw);
        }
    }

    /// <summary>Computes <c>Arrays.hashCode(byte[])</c>. Java bytes are signed.</summary>
    public static int HashCode(ReadOnlySpan<byte> bytes)
    {
        int hash = 1;
        foreach (byte b in bytes)
            hash = unchecked((31 * hash) + (sbyte)b);

        return hash;
    }

    private int NextInt()
    {
        _state = unchecked((_state * Multiplier) + 0xBL) & Mask;
        return unchecked((int)(_state >> 16));
    }
}
