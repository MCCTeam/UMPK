using Umpk.Client.Commands.Parsing;
using Umpk.Game.Registries;

namespace Umpk.Client.Commands.Suggestions;

/// <summary>Suggests item and block arguments: the identifier or tag, and the properties of a block. The client has no list of item components and does not know which blocks have a block entity, so the server completes what follows an identifier where those matter.</summary>
internal static class ItemAndBlockSuggestions
{
    public static void AddItem(SuggestionBuffer buffer, bool allowTags, in CommandSyntax syntax, SuggestionRules rules, SuggestionSession session)
    {
        if (allowTags && syntax.ItemComponents)
        {
            AddItemPredicate(buffer, session);
            return;
        }

        if (!AddNames(buffer, RegistryIds.Item, session.EnabledItems, allowTags, rules, session, out int end))
            return;

        if (end == buffer.Input.Length)
            buffer.At(end).Add(syntax.ItemComponents ? "[" : "{");
        else if (syntax.ItemComponents)
            buffer.AskServer();
    }

    public static void AddBlock(SuggestionBuffer buffer, bool allowTags, SuggestionRules rules, SuggestionSession session)
    {
        if (!AddNames(buffer, RegistryIds.Block, session.EnabledBlocks, allowTags, rules, session, out int end))
            return;

        var reader = new CommandReader(buffer.Input, end);
        string name = buffer.Input[buffer.Start..end];
        if (!reader.TryTake('['))
        {
            if (!reader.CanRead)
                buffer.AskServer();
        }
        else if (Identifier.TryParse(name, out Identifier id) && session.Blocks?.TryGetValue(id, out BlockDefinition? block) == true && block.Properties.Count > 0)
            AddProperties(buffer, ref reader, block.Properties);
        else
            buffer.AskServer();
    }

    // From 1.20.5 a predicate is an item, a tag or any item, followed by tests. Vanilla's grammar offers the '#' first and the tags after it.
    private static void AddItemPredicate(SuggestionBuffer buffer, SuggestionSession session)
    {
        bool isTag = buffer.Remaining.StartsWith('#');
        IEnumerable<Identifier>? names = isTag ? session.Tags(RegistryIds.Item) : session.EnabledItems;
        if (names is null)
        {
            buffer.AskServer();
            return;
        }

        var reader = new CommandReader(buffer.Input, buffer.Start + (isTag ? 1 : 0));
        SuggestionBuffer atName = buffer.At(reader.Cursor);
        bool isComplete = (!isTag && reader.TryTake('*')) || (reader.ReadIdentifier(out string name) && Identifier.TryParse(name, out Identifier id) && names.Contains(id));
        if (isComplete && reader.CanRead)
            buffer.AskServer();
        else if (isComplete)
            buffer.At(reader.Cursor).Add("[");
        else
        {
            atName.AddIdentifiers(names);
            if (!isTag)
            {
                buffer.AddIfEmpty("#");
                buffer.AddIfEmpty("*");
            }
        }
    }

    /// <summary>Suggests the identifier while it names nothing. Returns true, with the end of the identifier, when it does.</summary>
    private static bool AddNames(SuggestionBuffer buffer, Identifier registry, IEnumerable<Identifier>? entries, bool allowTags, SuggestionRules rules, SuggestionSession session, out int end)
    {
        end = buffer.Start;
        IReadOnlyCollection<Identifier>? tags = allowTags ? session.Tags(registry) : [];
        if (entries is null || tags is null)
        {
            buffer.AskServer();
            return false;
        }

        var reader = new CommandReader(buffer.Input, buffer.Start);
        bool isTag = allowTags && reader.TryTake('#');
        IEnumerable<Identifier> candidates = isTag ? tags : entries;
        bool isKnown = reader.ReadIdentifier(out string name) && Identifier.TryParse(name, out Identifier id) && candidates.Contains(id);
        end = reader.Cursor;
        if (isTag && !rules.TagsKeepTheirPrefix)
        {
            // These clients do not look the tag up, and an item tag keeps its suggestions until its data starts.
            if (!reader.Next('{') && !reader.Next('['))
                buffer.At(buffer.Start + 1).AddIdentifiers(tags);

            if (registry == RegistryIds.Block && isKnown)
                buffer.AskServer();

            return false;
        }

        if (isKnown)
            return true;

        buffer.AddIdentifiers(tags, "#");
        buffer.AddIdentifiers(entries);
        return false;
    }

    private static void AddProperties(SuggestionBuffer buffer, ref CommandReader reader, IReadOnlyList<BlockPropertyDefinition> properties)
    {
        var unused = properties.ToDictionary(static property => property.Name, StringComparer.Ordinal);
        bool canClose = true;
        reader.SkipWhitespace();
        while (!reader.Next(']'))
        {
            reader.SkipWhitespace();
            SuggestionBuffer atName = buffer.At(reader.Cursor);
            if (!reader.ReadString(out string name) || !unused.Remove(name, out BlockPropertyDefinition? property))
            {
                if (canClose)
                    atName.AddIfEmpty("]");

                foreach (string candidate in unused.Keys)
                    if (candidate.StartsWith(atName.Remaining, StringComparison.OrdinalIgnoreCase))
                        atName.Add(candidate + "=");

                return;
            }

            if (!reader.TakeToken('='))
            {
                buffer.At(reader.Cursor).AddIfEmpty("=");
                return;
            }

            reader.SkipWhitespace();
            SuggestionBuffer atValue = buffer.At(reader.Cursor);
            if (!reader.ReadString(out string value) || !property.Values.Contains(value, StringComparer.Ordinal))
            {
                // Vanilla offers every value here, whatever is typed.
                foreach (string candidate in property.Values)
                    atValue.Add(candidate);

                return;
            }

            reader.SkipWhitespace();
            if (!reader.CanRead)
            {
                SuggestionBuffer atEnd = buffer.At(reader.Cursor);
                atEnd.Add("]");
                if (unused.Count > 0)
                    atEnd.Add(",");

                return;
            }

            if (!reader.TryTake(','))
            {
                if (!reader.Next(']'))
                    return;

                break;
            }

            canClose = false;
        }

        // Only a block entity can take the data that may follow.
        reader.Cursor++;
        if (!reader.CanRead)
            buffer.AskServer();
    }
}
