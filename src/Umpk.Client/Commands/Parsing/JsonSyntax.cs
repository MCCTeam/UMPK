using System.Runtime.CompilerServices;

namespace Umpk.Client.Commands.Parsing;

/// <summary>Finds the end of one JSON value the way the strict mode of Gson's <c>JsonReader</c> does. It is not a validator for the value's meaning.</summary>
internal static class JsonSyntax
{
    public static bool SkipValue(ref CommandReader reader)
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            return false;

        SkipWhitespace(ref reader);
        if (!reader.CanRead)
            return false;

        return reader.Text[reader.Cursor] switch
        {
            '{' => SkipMembers(ref reader, '}', named: true),
            '[' => SkipMembers(ref reader, ']', named: false),
            '"' => SkipString(ref reader),
            _ => SkipKeyword(ref reader) || SkipNumber(ref reader),
        };
    }

    private static bool SkipMembers(ref CommandReader reader, char close, bool named)
    {
        reader.Cursor++;
        SkipWhitespace(ref reader);
        if (reader.TryTake(close))
            return true;

        while (true)
        {
            if (named)
            {
                SkipWhitespace(ref reader);
                if (!reader.Next('"') || !SkipString(ref reader))
                    return false;

                SkipWhitespace(ref reader);
                if (!reader.TryTake(':'))
                    return false;
            }

            if (!SkipValue(ref reader))
                return false;

            SkipWhitespace(ref reader);
            if (reader.TryTake(close))
                return true;

            if (!reader.TryTake(','))
                return false;
        }
    }

    private static bool SkipString(ref CommandReader reader)
    {
        reader.Cursor++;
        while (reader.CanRead)
        {
            char c = reader.Text[reader.Cursor++];
            if (c == '"')
                return true;

            if (c != '\\')
                continue;

            if (!reader.CanRead)
                return false;

            char escape = reader.Text[reader.Cursor++];
            if (escape == 'u')
            {
                if (reader.Remaining.Length < 4 || reader.Remaining[..4].ContainsAnyExcept("0123456789abcdefABCDEF"))
                    return false;

                reader.Cursor += 4;
            }
            else if (escape is not ('t' or 'b' or 'n' or 'r' or 'f' or '\n' or '\'' or '"' or '\\' or '/'))
                return false;
        }

        return false;
    }

    private static bool SkipKeyword(ref CommandReader reader)
    {
        foreach (string keyword in (ReadOnlySpan<string>)["true", "false", "null"])
            if (reader.Remaining.StartsWith(keyword, StringComparison.OrdinalIgnoreCase))
            {
                reader.Cursor += keyword.Length;
                return AtLiteralEnd(reader);
            }

        return false;
    }

    private static bool SkipNumber(ref CommandReader reader)
    {
        reader.TryTake('-');
        if (!reader.TryTake('0') && !SkipDigits(ref reader))
            return false;

        if (reader.TryTake('.') && !SkipDigits(ref reader))
            return false;

        if (reader.TryTake('e') || reader.TryTake('E'))
        {
            if (!reader.TryTake('+'))
                reader.TryTake('-');

            if (!SkipDigits(ref reader))
                return false;
        }

        return AtLiteralEnd(reader);
    }

    private static bool SkipDigits(ref CommandReader reader) => reader.ReadWhile(char.IsAsciiDigit).Length > 0;

    private static bool AtLiteralEnd(in CommandReader reader) =>
        !reader.CanRead || reader.Text[reader.Cursor] is '{' or '}' or '[' or ']' or ':' or ',' or ' ' or '\t' or '\f' or '\r' or '\n';

    private static void SkipWhitespace(ref CommandReader reader)
    {
        while (reader.CanRead && reader.Text[reader.Cursor] is ' ' or '\t' or '\r' or '\n')
            reader.Cursor++;
    }
}
