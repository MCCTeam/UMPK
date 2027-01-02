namespace Umpk.Client.Commands.Parsing;

/// <summary>Reads the coordinate arguments, whose parts are separated by single spaces.</summary>
internal static class CoordinateSyntax
{
    /// <summary>Reads three world coordinates, or three local ones (<c>^ ^ ^</c>).</summary>
    public static bool SkipPosition(ref CommandReader reader, bool whole) => SkipParts(ref reader, 3, whole, reader.Next('^'));

    /// <summary>Reads two coordinates.</summary>
    public static bool SkipHorizontal(ref CommandReader reader, bool whole, bool allowLocal) =>
        SkipParts(ref reader, 2, whole, allowLocal && reader.Next('^'));

    public static bool SkipAngle(ref CommandReader reader)
    {
        if (!reader.CanRead)
            return false;

        reader.TryTake('~');
        return AtPartEnd(reader) || reader.ReadFloat(out _);
    }

    private static bool SkipParts(ref CommandReader reader, int count, bool whole, bool local)
    {
        for (int i = 0; i < count; i++)
        {
            if ((i > 0 && !reader.TryTake(' ')) || !SkipPart(ref reader, whole, local))
                return false;
        }

        return true;
    }

    private static bool SkipPart(ref CommandReader reader, bool whole, bool local)
    {
        if (!reader.CanRead || reader.Next('^') != local)
            return false;

        bool offset = reader.TryTake('^') || reader.TryTake('~');
        if (AtPartEnd(reader))
            return true;

        return whole && !offset ? reader.ReadInt(out _) : reader.ReadDouble(out _);
    }

    private static bool AtPartEnd(in CommandReader reader) => !reader.CanRead || reader.Next(' ');
}
