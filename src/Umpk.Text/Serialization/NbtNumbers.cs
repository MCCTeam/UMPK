using System.Buffers.Binary;
using Umpk.Nbt;

namespace Umpk.Text.Serialization;

/// <summary>Reads the number lists inside a component. A list whose numbers share one integer type arrives as an array tag, and vanilla reads every list and array form alike.</summary>
internal static class NbtNumbers
{
    /// <summary>Reads exactly <paramref name="count"/> numbers, or returns null when the tag holds something else.</summary>
    public static NbtNumeric[]? Read(NbtTag? tag, int count)
    {
        NbtNumeric[]? numbers = tag switch
        {
            NbtByteArray { Value.Length: var length } bytes when length == count => Array.ConvertAll(bytes.Value, static NbtNumeric (sbyte value) => new NbtByte(value)),
            NbtIntArray { Value.Length: var length } ints when length == count => Array.ConvertAll(ints.Value, static NbtNumeric (int value) => new NbtInt(value)),
            NbtLongArray { Value.Length: var length } longs when length == count => Array.ConvertAll(longs.Value, static NbtNumeric (long value) => new NbtLong(value)),
            NbtList list when list.Count == count && list.All(static item => item is NbtNumeric) => [.. list.Cast<NbtNumeric>()],
            _ => null,
        };
        return numbers;
    }

    /// <summary>Reads a shadow color: the packed number, or the four channels red, green, blue and alpha between 0 and 1. Vanilla writes the packed number.</summary>
    /// <exception cref="ComponentFormatException">The tag has neither form.</exception>
    public static int ReadShadowColor(NbtTag tag)
    {
        if (tag is NbtNumeric packed)
            return packed.AsInt;

        return Read(tag, 4) is [var red, var green, var blue, var alpha]
            ? ComponentSerializationNames.PackArgb(red.AsFloat, green.AsFloat, blue.AsFloat, alpha.AsFloat)
            : throw new ComponentFormatException("'shadow_color' must be a number or a list of four numbers");
    }

    /// <summary>Reads a UUID from its text or from its four 32-bit words, most significant first. Anything else gives the empty UUID.</summary>
    public static Guid ReadUuid(NbtTag? tag)
    {
        if (tag is NbtString text)
            return Guid.TryParse(text.Value, out Guid parsed) ? parsed : Guid.Empty;

        if (Read(tag, 4) is not { } words)
            return Guid.Empty;

        Span<byte> bytes = stackalloc byte[16];
        for (int i = 0; i < words.Length; i++)
            BinaryPrimitives.WriteInt32BigEndian(bytes[(i * sizeof(int))..], words[i].AsInt);

        return new Guid(bytes, bigEndian: true);
    }
}
