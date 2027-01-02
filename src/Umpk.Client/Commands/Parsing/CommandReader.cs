using System.Globalization;

namespace Umpk.Client.Commands.Parsing;

/// <summary>A cursor over command text with the reading rules of Brigadier's <c>StringReader</c>. A method that returns false has met text that vanilla rejects, and the cursor is then unspecified.</summary>
internal struct CommandReader(string text, int cursor)
{
    public readonly string Text { get; } = text;

    public int Cursor { get; set; } = cursor;

    public readonly bool CanRead => Cursor < Text.Length;

    public readonly ReadOnlySpan<char> Remaining => Text.AsSpan(Cursor);

    /// <summary>Whether the character at <paramref name="offset"/> from the cursor exists and equals <paramref name="c"/>.</summary>
    public readonly bool Next(char c, int offset = 0) => Cursor + offset < Text.Length && Text[Cursor + offset] == c;

    public bool TryTake(char c)
    {
        if (!Next(c))
            return false;

        Cursor++;
        return true;
    }

    public void SkipWhitespace()
    {
        while (CanRead && IsWhitespace(Text[Cursor]))
            Cursor++;
    }

    /// <summary>Skips whitespace, then takes <paramref name="c"/>.</summary>
    public bool TakeToken(char c)
    {
        SkipWhitespace();
        return TryTake(c);
    }

    public string ReadWhile(Func<char, bool> accept)
    {
        int start = Cursor;
        while (CanRead && accept(Text[Cursor]))
            Cursor++;

        return Text[start..Cursor];
    }

    public string ReadUntilSpace() => ReadWhile(static c => c != ' ');

    public string ReadUnquoted() => ReadWhile(static c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.' or '+');

    /// <summary>Reads a quoted string, in which a backslash escapes only itself and the quote.</summary>
    public bool ReadQuoted(out string value)
    {
        value = string.Empty;
        if (!Next('"') && !Next('\''))
            return false;

        char quote = Text[Cursor++];
        int start = Cursor;
        bool escaped = false;
        for (; CanRead; Cursor++)
        {
            char c = Text[Cursor];
            if (escaped)
            {
                if (c != quote && c != '\\')
                    return false;

                escaped = false;
            }
            else if (c == '\\')
                escaped = true;
            else if (c == quote)
            {
                value = Unescape(Text.AsSpan(start, Cursor - start));
                Cursor++;
                return true;
            }
        }

        return false;
    }

    /// <summary>Reads a quoted string when a quote is next, else an unquoted one, which can be empty.</summary>
    public bool ReadString(out string value)
    {
        if (Next('"') || Next('\''))
            return ReadQuoted(out value);

        value = ReadUnquoted();
        return true;
    }

    public bool ReadBoolean() => ReadString(out string value) && value is "true" or "false";

    public bool ReadInt(out int value) =>
        int.TryParse(ReadNumberText(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);

    public bool ReadLong(out long value) =>
        long.TryParse(ReadNumberText(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);

    public bool ReadFloat(out float value) =>
        float.TryParse(ReadNumberText(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);

    public bool ReadDouble(out double value) =>
        double.TryParse(ReadNumberText(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);

    /// <summary>Reads a resource identifier. An empty one is well formed, but it names nothing in any registry.</summary>
    public bool ReadIdentifier(out string value)
    {
        value = ReadWhile(IsIdentifierCharacter);
        int colon = value.IndexOf(':');
        return colon < 0 || (value.IndexOf(':', colon + 1) < 0 && !value.AsSpan(0, colon).Contains('/'));
    }

    /// <summary>Reads a resource identifier that vanilla looks up while it parses.</summary>
    public bool ReadRegisteredName(out string value) => ReadIdentifier(out value) && value.Length > 0;

    public static bool IsIdentifierCharacter(char c) =>
        char.IsAsciiDigit(c) || char.IsAsciiLetterLower(c) || c is '_' or ':' or '/' or '.' or '-';

    // Java's Character.isWhitespace: no non-breaking spaces and no U+0085, but the four ASCII separators.
    private static bool IsWhitespace(char c) => c switch
    {
        >= '\t' and <= '\r' or >= '\u001C' and <= '\u001F' => true,
        '\u0085' or '\u00A0' or '\u2007' or '\u202F' => false,
        _ => char.IsWhiteSpace(c),
    };

    private string ReadNumberText() => ReadWhile(static c => char.IsAsciiDigit(c) || c is '.' or '-');

    private static string Unescape(ReadOnlySpan<char> content)
    {
        if (!content.Contains('\\'))
            return content.ToString();

        var builder = new System.Text.StringBuilder(content.Length);
        for (int i = 0; i < content.Length; i++)
            builder.Append(content[i] == '\\' ? content[++i] : content[i]);

        return builder.ToString();
    }
}
