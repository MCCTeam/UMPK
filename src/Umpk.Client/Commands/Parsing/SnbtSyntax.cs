using System.Runtime.CompilerServices;

namespace Umpk.Client.Commands.Parsing;

/// <summary>Finds the end of one SNBT value inside command text. Two syntaxes exist: the <c>TagParser</c> one up to 1.21.4 and the extended grammar of 1.21.5.</summary>
internal static class SnbtSyntax
{
    /// <summary>Skips one value of any type.</summary>
    public static bool SkipValue(ref CommandReader reader, bool grammar) =>
        grammar ? SkipLiteral(ref reader) : SkipTagParserValue(ref reader);

    /// <summary>Skips one value that must be a compound.</summary>
    public static bool SkipCompound(ref CommandReader reader, bool grammar)
    {
        reader.SkipWhitespace();
        return reader.Next('{') && SkipValue(ref reader, grammar);
    }

    private static bool SkipTagParserValue(ref CommandReader reader)
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            return false;

        reader.SkipWhitespace();
        if (reader.TryTake('{'))
            return SkipTagParserMembers(ref reader, '}', named: true);

        if (!reader.Next('['))
            return reader.Next('"') || reader.Next('\'') ? reader.ReadQuoted(out _) : reader.ReadUnquoted().Length > 0;

        // Any character may precede the semicolon, but only these three name an array type.
        if (reader.Next(';', offset: 2) && !reader.Next('"', offset: 1) && !reader.Next('\'', offset: 1))
        {
            if (!reader.Next('B', offset: 1) && !reader.Next('L', offset: 1) && !reader.Next('I', offset: 1))
                return false;

            reader.Cursor += 2;
        }

        reader.Cursor++;
        return SkipTagParserMembers(ref reader, ']', named: false);
    }

    private static bool SkipTagParserMembers(ref CommandReader reader, char close, bool named)
    {
        reader.SkipWhitespace();
        while (reader.CanRead && !reader.Next(close))
        {
            if (named && !(reader.ReadString(out string key) && key.Length > 0 && reader.TakeToken(':')))
                return false;

            if (!SkipTagParserValue(ref reader))
                return false;

            if (!reader.TakeToken(','))
                break;

            reader.SkipWhitespace();
        }

        return reader.TakeToken(close);
    }

    // SnbtGrammar. Every terminal skips the whitespace before it, and an optional part that does not match gives its whitespace back.
    private static bool SkipLiteral(ref CommandReader reader)
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            return false;

        reader.SkipWhitespace();
        if (!reader.CanRead)
            return false;

        switch (reader.Text[reader.Cursor])
        {
            case '+' or '-' or '.' or (>= '0' and <= '9'):
                return SkipNumber(ref reader);

            case '"' or '\'':
                return SkipGrammarString(ref reader, out _);

            case '{':
                reader.Cursor++;
                return SkipGrammarMembers(ref reader, '}', named: true);

            case '[':
                reader.Cursor++;
                SkipArrayPrefix(ref reader);
                return SkipGrammarMembers(ref reader, ']', named: false);
        }

        string name = reader.ReadUnquoted();
        return name.Length > 0 && SkipOperationArguments(ref reader, name);
    }

    private static bool SkipGrammarMembers(ref CommandReader reader, char close, bool named)
    {
        while (!reader.TakeToken(close))
        {
            if (named && !(SkipGrammarKey(ref reader) && reader.TakeToken(':')))
                return false;

            if (!SkipLiteral(ref reader))
                return false;

            if (!reader.TakeToken(','))
                return reader.TakeToken(close);
        }

        return true;
    }

    private static bool SkipGrammarKey(ref CommandReader reader)
    {
        reader.SkipWhitespace();
        return reader.Next('"') || reader.Next('\'')
            ? SkipGrammarString(ref reader, out bool empty) && !empty
            : reader.ReadUnquoted().Length > 0;
    }

    private static void SkipArrayPrefix(ref CommandReader reader)
    {
        CommandReader attempt = reader;
        if ((attempt.TakeToken('B') || attempt.TakeToken('L') || attempt.TakeToken('I')) && attempt.TakeToken(';'))
            reader = attempt;
    }

    // name(argument): only bool and uuid exist, and both take one argument. Without a complete argument list the name is a plain string.
    private static bool SkipOperationArguments(ref CommandReader reader, string name)
    {
        CommandReader attempt = reader;
        if (!attempt.TakeToken('('))
            return true;

        int count = 0;
        while (!attempt.TakeToken(')'))
        {
            if (!SkipLiteral(ref attempt))
                return true;

            count++;
            if (attempt.TakeToken(','))
                continue;

            if (!attempt.TakeToken(')'))
                return true;

            break;
        }

        reader = attempt;
        return count == 1 && name is ("bool" or "uuid");
    }

    private static bool SkipGrammarString(ref CommandReader reader, out bool empty)
    {
        char quote = reader.Text[reader.Cursor++];
        empty = reader.Next(quote);
        while (reader.CanRead)
        {
            char c = reader.Text[reader.Cursor++];
            if (c == quote)
                return true;

            if (c == '\\' && !SkipEscape(ref reader))
                return false;
        }

        return false;
    }

    private static bool SkipEscape(ref CommandReader reader)
    {
        reader.SkipWhitespace();
        if (!reader.CanRead)
            return false;

        char escape = reader.Text[reader.Cursor++];
        switch (escape)
        {
            case 'b' or 's' or 't' or 'n' or 'f' or 'r' or '\\' or '\'' or '"':
                return true;

            case 'x' or 'u' or 'U':
                int digits = escape switch { 'x' => 2, 'u' => 4, _ => 8 };
                if (reader.Remaining.Length < digits || reader.Remaining[..digits].ContainsAnyExcept("0123456789abcdefABCDEF"))
                    return false;

                reader.Cursor += digits;
                return true;

            case 'N':
                return reader.TakeToken('{')
                    && reader.ReadWhile(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or ' ').Length > 0
                    && reader.TakeToken('}');

            default:
                return false;
        }
    }

    private static bool SkipNumber(ref CommandReader reader)
    {
        CommandReader attempt = reader;
        if (!SkipFloat(ref attempt))
            return SkipInteger(ref reader);

        reader = attempt;
        return true;
    }

    private static bool SkipFloat(ref CommandReader reader)
    {
        SkipSign(ref reader);
        bool whole = SkipOptionalDigits(ref reader);
        if (reader.TakeToken('.'))
        {
            bool fraction = SkipOptionalDigits(ref reader);
            SkipExponent(ref reader);
            SkipFloatSuffix(ref reader);
            return whole || fraction;
        }

        if (!whole)
            return false;

        bool exponent = SkipExponent(ref reader);
        return SkipFloatSuffix(ref reader) || exponent;
    }

    private static bool SkipOptionalDigits(ref CommandReader reader)
    {
        CommandReader attempt = reader;
        if (!SkipDigits(ref attempt, char.IsAsciiDigit))
            return false;

        reader = attempt;
        return true;
    }

    private static bool SkipExponent(ref CommandReader reader)
    {
        CommandReader attempt = reader;
        if (!attempt.TakeToken('e') && !attempt.TakeToken('E'))
            return false;

        SkipSign(ref attempt);
        if (!SkipDigits(ref attempt, char.IsAsciiDigit))
            return false;

        reader = attempt;
        return true;
    }

    private static bool SkipFloatSuffix(ref CommandReader reader) => TakeAny(ref reader, "fFdD");

    private static bool SkipInteger(ref CommandReader reader)
    {
        SkipSign(ref reader);
        if (reader.TakeToken('0'))
        {
            // A leading zero starts a hexadecimal or a binary number, or stands alone. "0b" without binary digits is a zero byte.
            CommandReader binary = reader;
            if (TakeAny(ref reader, "xX"))
            {
                if (!SkipDigits(ref reader, char.IsAsciiHexDigit))
                    return false;
            }
            else if (TakeAny(ref binary, "bB") && SkipDigits(ref binary, static c => c is '0' or '1'))
                reader = binary;
            else if (SkipOptionalDigits(ref reader))
                return false;
        }
        else if (!SkipDigits(ref reader, char.IsAsciiDigit))
            return false;

        SkipIntegerSuffix(ref reader);
        return true;
    }

    private static void SkipIntegerSuffix(ref CommandReader reader)
    {
        CommandReader attempt = reader;
        if (TakeAny(ref attempt, "uUsS") && TakeAny(ref attempt, "bBsSiIlL"))
            reader = attempt;
        else
            TakeAny(ref reader, "bBsSiIlL");
    }

    private static void SkipSign(ref CommandReader reader) => TakeAny(ref reader, "+-");

    // A digit run may hold underscores, but not at either end.
    private static bool SkipDigits(ref CommandReader reader, Func<char, bool> isDigit)
    {
        reader.SkipWhitespace();
        string run = reader.ReadWhile(c => c == '_' || isDigit(c));
        return run.Length > 0 && run[0] != '_' && run[^1] != '_';
    }

    private static bool TakeAny(ref CommandReader reader, string characters)
    {
        CommandReader attempt = reader;
        attempt.SkipWhitespace();
        if (!attempt.CanRead || !characters.Contains(attempt.Text[attempt.Cursor]))
            return false;

        attempt.Cursor++;
        reader = attempt;
        return true;
    }
}
