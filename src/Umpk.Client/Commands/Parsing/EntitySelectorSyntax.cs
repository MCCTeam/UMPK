namespace Umpk.Client.Commands.Parsing;

/// <summary>Reads an entity argument: a selector with its options, a player name, or a UUID.</summary>
internal static class EntitySelectorSyntax
{
    /// <summary>What a parsed selector can return, which the argument types use to accept or reject it.</summary>
    /// <param name="Single">Whether the selector returns at most one entity.</param>
    /// <param name="IncludesEntities">Whether the selector can return an entity that is not a player.</param>
    /// <param name="IsSelf">Whether the selector is <c>@s</c>.</param>
    public readonly record struct Selection(bool Single, bool IncludesEntities, bool IsSelf);

    /// <summary>What a selector can continue with at the point where its text ends or stops being valid.</summary>
    public enum SelectorPart
    {
        Nothing,
        Type,
        OpenOptions,
        OptionName,
        OptionValue,
        NextOption,
    }

    /// <param name="Part">What can follow.</param>
    /// <param name="Position">Where it starts.</param>
    /// <param name="Options">The options read so far, when the part is inside the brackets.</param>
    /// <param name="OptionName">The option that a value belongs to.</param>
    public readonly record struct Expectation(SelectorPart Part, int Position, Options? Options = null, string? OptionName = null);

    /// <summary>Finds what can follow in the selector at <paramref name="start"/>, for the suggestions.</summary>
    public static Expectation FindExpectation(string text, int start, in CommandSyntax syntax)
    {
        var reader = new CommandReader(text, start + 1);
        if (!reader.CanRead || !IsSelectorType(text[reader.Cursor], syntax))
            return new Expectation(SelectorPart.Type, start);

        var options = new Options(text[reader.Cursor++], syntax);
        if (!reader.Next('['))
            return new Expectation(SelectorPart.OpenOptions, reader.Cursor);

        options.Read(ref reader);
        return options.Expected;
    }

    public static bool Read(ref CommandReader reader, in CommandSyntax syntax, out Selection selection)
    {
        selection = default;
        if (!reader.TryTake('@'))
        {
            if (!reader.ReadString(out string name))
                return false;

            bool isUuid = IsUuid(name);
            selection = new Selection(Single: true, IncludesEntities: isUuid, IsSelf: false);
            return isUuid || name.Length is > 0 and <= 16;
        }

        if (!syntax.AllowsSelectors || !reader.CanRead)
            return false;

        char type = reader.Text[reader.Cursor++];
        if (!IsSelectorType(type, syntax))
            return false;

        var options = new Options(type, syntax);
        if (reader.Next('[') && !options.Read(ref reader))
            return false;

        selection = new Selection(options.Limit == 1, options.IncludesEntities, type == 's');
        return true;
    }

    /// <summary>Skips message text. Vanilla also reads the selectors inside a message: it ignores an <c>@</c> that starts none, and rejects the message when one has wrong options. For a player who may not use selectors the whole message is plain text.</summary>
    public static bool SkipMessage(ref CommandReader reader, in CommandSyntax syntax)
    {
        if (!syntax.AllowsSelectors)
            reader.Cursor = reader.Text.Length;

        while (reader.CanRead)
        {
            bool startsSelector = reader.Next('@') && reader.Remaining.Length > 1 && IsSelectorType(reader.Remaining[1], syntax);
            if (!startsSelector)
                reader.Cursor++;
            else if (!Read(ref reader, syntax, out _))
                return false;
        }

        return true;
    }

    /// <summary>Whether <paramref name="text"/> has the form Java's <c>UUID.fromString</c> accepts, in which the five groups may be short.</summary>
    public static bool IsUuid(string text)
    {
        if (text.Length > 36)
            return false;

        string[] groups = text.Split('-');
        return groups.Length == 5 && groups.All(static group => group.Length is > 0 and <= 16 && group.All(char.IsAsciiHexDigit));
    }

    /// <summary>Reads <c>min..max</c>, either of which can be missing, or one exact value.</summary>
    public static bool ReadRange(ref CommandReader reader, bool whole, bool ordered, double minimum)
    {
        if (!ReadBound(ref reader, whole, out double? min))
            return false;

        double? max = min;
        if (reader.Next('.') && reader.Next('.', offset: 1))
        {
            reader.Cursor += 2;
            if (!ReadBound(ref reader, whole, out max))
                return false;
        }

        if (min is null && max is null)
            return false;

        return !(min < minimum) && !(max < minimum) && !(ordered && min > max);
    }

    // @n arrived in 1.21. 1.20.5 registers the same argument types, so there it is accepted too.
    private static bool IsSelectorType(char type, in CommandSyntax syntax) =>
        type is 'a' or 'e' or 'p' or 'r' or 's' || (type == 'n' && syntax.ItemComponents);

    private static bool ReadBound(ref CommandReader reader, bool whole, out double? value)
    {
        value = null;
        int start = reader.Cursor;
        while (reader.CanRead && (char.IsAsciiDigit(reader.Text[reader.Cursor]) || reader.Next('-') || (reader.Next('.') && !reader.Next('.', offset: 1))))
            reader.Cursor++;

        if (reader.Cursor == start)
            return true;

        var number = new CommandReader(reader.Text[start..reader.Cursor], 0);
        if (whole)
        {
            bool isInteger = number.ReadInt(out int integer);
            value = integer;
            return isInteger;
        }

        bool isReal = number.ReadDouble(out double real);
        value = real;
        return isReal;
    }

    /// <summary>The options in the brackets of a selector.</summary>
    internal sealed class Options(char type, CommandSyntax syntax)
    {
        // The options that were given an exact value, and with a leading '!' the ones that were only narrowed. A selector for players starts with its type given until 26.2.
        private readonly HashSet<string> _used = !syntax.ExclusiveTypeTags && type is ('a' or 'p' or 'r') ? ["type"] : [];

        public int Limit { get; private set; } = type is 'a' or 'e' ? int.MaxValue : 1;

        public bool IncludesEntities { get; private set; } = type is 'e' or 'n' or 's';

        /// <summary>What can follow where <see cref="Read"/> stopped.</summary>
        public Expectation Expected { get; private set; }

        public bool Read(ref CommandReader reader)
        {
            reader.Cursor++;
            reader.SkipWhitespace();
            Expect(SelectorPart.OptionName, reader);
            while (reader.CanRead && !reader.Next(']'))
            {
                reader.SkipWhitespace();
                Expect(SelectorPart.OptionName, reader);
                if (!reader.ReadString(out string key) || !CanUse(key) || !reader.TakeToken('='))
                    return false;

                reader.SkipWhitespace();
                Expect(SelectorPart.OptionValue, reader, key);
                if (!ReadValue(ref reader, key))
                    return false;

                reader.SkipWhitespace();
                Expect(SelectorPart.NextOption, reader);
                if (!reader.TryTake(','))
                    break;

                Expect(SelectorPart.OptionName, reader);
            }

            if (!reader.TryTake(']'))
                return false;

            Expect(SelectorPart.Nothing, reader);
            return true;
        }

        /// <summary>Whether the option can still appear.</summary>
        public bool CanUse(string key) => !_used.Contains(key) && (type != 's' || key is not ("limit" or "sort"));

        /// <summary>Whether the option can have an exact value, which it cannot after an exclusion.</summary>
        public bool CanBeExact(string key) => !_used.Contains("!" + key);

        /// <summary>Whether the entity type tag was given and cannot be given again.</summary>
        public bool HasTypeTag(Identifier tag) => _used.Contains("#" + tag);

        private void Expect(SelectorPart part, in CommandReader reader, string? key = null) => Expected = new Expectation(part, reader.Cursor, this, key);

        private bool ReadValue(ref CommandReader reader, string key)
        {
            switch (key)
            {
                case "tag":
                    TakeInversion(ref reader);
                    reader.ReadUnquoted();
                    return true;

                case "nbt":
                    TakeInversion(ref reader);
                    return SnbtSyntax.SkipCompound(ref reader, syntax.SnbtGrammar);

                case "predicate":
                    TakeInversion(ref reader);
                    return reader.ReadIdentifier(out _);

                case "name":
                    return ClaimInvertible(key, TakeInversion(ref reader)) && reader.ReadString(out _);

                case "team":
                    bool notTeam = TakeInversion(ref reader);
                    reader.ReadUnquoted();
                    return ClaimInvertible(key, notTeam);

                case "gamemode":
                    IncludesEntities = false;
                    return ClaimInvertible(key, TakeInversion(ref reader)) && reader.ReadUnquoted() is "survival" or "creative" or "adventure" or "spectator";

                case "type":
                    return ReadType(ref reader);
            }

            // Every other option can appear once.
            if (!_used.Add(key))
                return false;

            switch (key)
            {
                case "x" or "y" or "z" or "dx" or "dy" or "dz":
                    return reader.ReadDouble(out _);

                case "distance":
                    return ReadRange(ref reader, whole: false, ordered: true, minimum: 0);

                case "x_rotation" or "y_rotation":
                    return ReadRange(ref reader, whole: false, ordered: false, minimum: double.NegativeInfinity);

                case "level":
                    IncludesEntities = false;
                    return ReadRange(ref reader, whole: true, ordered: true, minimum: 0);

                case "limit":
                    bool isNumber = reader.ReadInt(out int limit);
                    Limit = limit;
                    return type != 's' && isNumber && limit >= 1;

                case "sort":
                    return type != 's' && reader.ReadUnquoted() is "nearest" or "furthest" or "random" or "arbitrary";

                case "scores":
                    return ReadMap(ref reader, static (ref CommandReader r) =>
                    {
                        r.ReadUnquoted();
                        return r.TakeToken('=') && ReadScore(ref r);
                    }, out _);

                case "advancements":
                    bool read = ReadMap(ref reader, static (ref CommandReader r) =>
                    {
                        if (!r.ReadIdentifier(out _) || !r.TakeToken('='))
                            return false;

                        r.SkipWhitespace();
                        return r.Next('{') ? ReadMap(ref r, ReadCriterion, out _) : r.ReadBoolean();
                    }, out bool any);
                    IncludesEntities &= !any;
                    return read;

                default:
                    return false;
            }
        }

        private bool ReadType(ref CommandReader reader)
        {
            bool inverted = TakeInversion(ref reader);
            bool isTag = reader.TryTake('#');
            if (isTag)
                reader.SkipWhitespace();

            // Vanilla looks the type up while it parses, but never a tag.
            if (!reader.ReadIdentifier(out string id) || (!isTag && (id.Length == 0 || syntax.IsEntityType?.Invoke(id) == false)))
                return false;

            if (isTag)
                return syntax.ExclusiveTypeTags
                    ? ClaimInvertible("type", inverted: true) && _used.Add("#" + (Identifier.TryParse(id, out Identifier tag) ? tag.ToString() : id))
                    : inverted ? ClaimInvertible("type", inverted) : !_used.Contains("type") && !_used.Contains("!type");

            if (!inverted && id is ("player" or "minecraft:player"))
                IncludesEntities = false;

            return ClaimInvertible("type", inverted);
        }

        // An exact value excludes every other use of the option. Exclusions can repeat.
        private bool ClaimInvertible(string key, bool inverted)
        {
            if (_used.Contains(key))
                return false;

            if (!inverted)
                return !_used.Contains("!" + key) && _used.Add(key);

            _used.Add("!" + key);
            return true;
        }

        private static bool TakeInversion(ref CommandReader reader)
        {
            reader.SkipWhitespace();
            if (!reader.TryTake('!'))
                return false;

            reader.SkipWhitespace();
            return true;
        }

        private static bool ReadScore(ref CommandReader reader)
        {
            reader.SkipWhitespace();
            return ReadRange(ref reader, whole: true, ordered: true, minimum: double.NegativeInfinity);
        }

        private static bool ReadCriterion(ref CommandReader reader)
        {
            reader.ReadUnquoted();
            if (!reader.TakeToken('='))
                return false;

            reader.SkipWhitespace();
            return reader.ReadBoolean();
        }

        // {entry,entry}: the commas are optional in vanilla's loop.
        private static bool ReadMap(ref CommandReader reader, EntryReader readEntry, out bool any)
        {
            any = false;
            if (!reader.TryTake('{'))
                return false;

            reader.SkipWhitespace();
            while (reader.CanRead && !reader.Next('}'))
            {
                reader.SkipWhitespace();
                if (!readEntry(ref reader))
                    return false;

                any = true;
                reader.SkipWhitespace();
                reader.TryTake(',');
            }

            return reader.TryTake('}');
        }
    }

    private delegate bool EntryReader(ref CommandReader reader);
}
