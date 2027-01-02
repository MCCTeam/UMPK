namespace Umpk.Client.Commands.Parsing;

/// <summary>Reads the block, item and particle arguments: an identifier with optional properties, components or NBT.</summary>
internal static class ItemAndBlockSyntax
{
    public static bool SkipBlock(ref CommandReader reader, in CommandSyntax syntax, bool allowTag)
    {
        if (allowTag)
            reader.TryTake('#');

        return SkipBlockState(ref reader) && (!reader.Next('{') || SnbtSyntax.SkipCompound(ref reader, syntax.SnbtGrammar));
    }

    public static bool SkipItem(ref CommandReader reader, in CommandSyntax syntax)
    {
        if (!reader.ReadRegisteredName(out _))
            return false;

        if (!syntax.ItemComponents)
            return !reader.Next('{') || SnbtSyntax.SkipCompound(ref reader, grammar: false);

        if (!reader.TryTake('['))
            return true;

        reader.SkipWhitespace();
        while (reader.CanRead && !reader.Next(']'))
        {
            bool removed = reader.TryTake('!');
            if (!reader.ReadRegisteredName(out _))
                return false;

            if (!removed && !(reader.TakeToken('=') && SnbtSyntax.SkipValue(ref reader, syntax.SnbtGrammar)))
                return false;

            if (!reader.TakeToken(','))
                break;

            reader.SkipWhitespace();
        }

        return reader.TryTake(']');
    }

    public static bool SkipItemPredicate(ref CommandReader reader, in CommandSyntax syntax)
    {
        if (!syntax.ItemComponents)
        {
            reader.TryTake('#');
            return reader.ReadRegisteredName(out _) && (!reader.Next('{') || SnbtSyntax.SkipCompound(ref reader, grammar: false));
        }

        if (!reader.TakeToken('*'))
        {
            if (reader.TryTake('#'))
                reader.SkipWhitespace();

            if (!reader.ReadRegisteredName(out _))
                return false;
        }

        CommandReader tests = reader;
        if (!tests.TakeToken('['))
            return true;

        reader = tests;
        if (reader.TakeToken(']'))
            return true;

        // [a,b|c]: a comma joins tests that must all pass, a bar joins alternatives.
        do
        {
            if (!SkipComponentTest(ref reader, syntax))
                return false;
        }
        while (reader.TakeToken(',') || reader.TakeToken('|'));

        return reader.TakeToken(']');
    }

    public static bool SkipParticle(ref CommandReader reader, in CommandSyntax syntax)
    {
        if (!reader.ReadRegisteredName(out string id))
            return false;

        if (syntax.ItemComponents)
            return !reader.Next('{') || SnbtSyntax.SkipCompound(ref reader, syntax.SnbtGrammar);

        switch (id.StartsWith("minecraft:", StringComparison.Ordinal) ? id["minecraft:".Length..] : id)
        {
            case "dust":
                return SkipNumbers(ref reader, 4);

            case "dust_color_transition":
                return SkipNumbers(ref reader, 7);

            case "sculk_charge" or "shriek":
                return SkipNumbers(ref reader, 1);

            case "vibration":
                // 1.17 and 1.18 give the origin as well as the destination. The travel time comes last.
                return SkipNumbers(ref reader, syntax.IsStringKeyed ? 7 : 4);

            case "block" or "block_marker" or "falling_dust":
                return reader.TryTake(' ') && SkipBlockState(ref reader);

            case "item":
                return reader.TryTake(' ') && SkipItem(ref reader, syntax);

            default:
                return true;
        }
    }

    private static bool SkipNumbers(ref CommandReader reader, int count)
    {
        for (int i = 0; i < count; i++)
            if (!reader.TryTake(' ') || !reader.ReadDouble(out _))
                return false;

        return true;
    }

    private static bool SkipBlockState(ref CommandReader reader)
    {
        if (!reader.ReadRegisteredName(out _))
            return false;

        if (!reader.TryTake('['))
            return true;

        reader.SkipWhitespace();
        while (reader.CanRead && !reader.Next(']'))
        {
            reader.SkipWhitespace();
            if (!reader.ReadString(out _) || !reader.TakeToken('='))
                return false;

            reader.SkipWhitespace();
            if (!reader.ReadString(out _))
                return false;

            if (!reader.TakeToken(','))
                break;
        }

        return reader.TryTake(']');
    }

    private static bool SkipComponentTest(ref CommandReader reader, in CommandSyntax syntax)
    {
        if (reader.TakeToken('!'))
            reader.SkipWhitespace();

        if (!reader.ReadRegisteredName(out _))
            return false;

        CommandReader value = reader;
        if (!value.TakeToken('=') && !value.TakeToken('~'))
            return true;

        reader = value;
        return SnbtSyntax.SkipValue(ref reader, syntax.SnbtGrammar);
    }
}
