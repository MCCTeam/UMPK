using Umpk.Client.Commands.Parsing;
using Umpk.Game.Registries;
using Umpk.Text;

namespace Umpk.Client.Commands.Suggestions;

/// <summary>The suggestions of vanilla's <c>EntitySelectorParser</c> and <c>EntitySelectorOptions</c>.</summary>
internal static class SelectorSuggestions
{
    private static readonly (string Selector, string Name)[] Selectors =
        [("@p", "nearestPlayer"), ("@a", "allPlayers"), ("@r", "randomPlayer"), ("@s", "self"), ("@e", "allEntities")];

    private static readonly string[] Options =
    [
        "name", "distance", "level", "x", "y", "z", "dx", "dy", "dz", "x_rotation", "y_rotation", "limit", "sort",
        "gamemode", "team", "type", "tag", "nbt", "scores", "advancements", "predicate",
    ];

    /// <param name="buffer">The suggestions, from the start of the argument.</param>
    /// <param name="names">The names that stand for one entity.</param>
    /// <param name="syntax">The syntax of the version. It says whether the player is offered selectors.</param>
    /// <param name="rules">The suggestion rules of the version.</param>
    /// <param name="session">The session.</param>
    public static void Add(SuggestionBuffer buffer, IEnumerable<string> names, in CommandSyntax syntax, SuggestionRules rules, SuggestionSession session)
    {
        if (!buffer.Remaining.StartsWith('@'))
        {
            buffer.AddMatching(names);
            if (buffer.Remaining.Length == 0 && syntax.AllowsSelectors)
                AddSelectors(buffer, rules);

            return;
        }

        if (!syntax.AllowsSelectors)
            return;

        EntitySelectorSyntax.Expectation expected = EntitySelectorSyntax.FindExpectation(buffer.Input, buffer.Start, syntax);
        SuggestionBuffer at = buffer.At(expected.Position);
        switch (expected.Part)
        {
            case EntitySelectorSyntax.SelectorPart.Type:
                AddSelectors(buffer, rules);
                break;

            case EntitySelectorSyntax.SelectorPart.OpenOptions:
                at.Add("[");
                break;

            case EntitySelectorSyntax.SelectorPart.OptionName:
                foreach (string option in Options)
                    if ((option != "predicate" || rules.PredicateOption) && expected.Options!.CanUse(option) && option.StartsWith(at.Remaining, StringComparison.OrdinalIgnoreCase))
                        at.Add(option + "=", Describe($"argument.entity.options.{option}.description"));

                break;

            case EntitySelectorSyntax.SelectorPart.OptionValue:
                AddValues(at, expected.OptionName!, expected.Options!, syntax, session);
                break;

            case EntitySelectorSyntax.SelectorPart.NextOption:
                at.Add(",");
                at.Add("]");
                break;
        }
    }

    private static void AddSelectors(SuggestionBuffer buffer, SuggestionRules rules)
    {
        foreach ((string selector, string name) in Selectors)
            buffer.Add(selector, Describe($"argument.entity.selector.{name}"));

        if (rules.NearestEntitySelector)
            buffer.Add("@n", Describe("argument.entity.selector.nearestEntity"));
    }

    private static void AddValues(SuggestionBuffer buffer, string option, EntitySelectorSyntax.Options options, in CommandSyntax syntax, SuggestionSession session)
    {
        switch (option)
        {
            case "sort":
                buffer.AddMatching(["nearest", "furthest", "random", "arbitrary"]);
                break;

            case "gamemode":
                bool inverted = buffer.Remaining.StartsWith('!');
                string typed = inverted ? buffer.Remaining[1..] : buffer.Remaining;
                foreach (string mode in FixedSuggestions.GameModes)
                {
                    if (!mode.StartsWith(typed, StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (inverted || typed.Length == 0)
                        buffer.Add("!" + mode);

                    if (!inverted && options.CanBeExact(option))
                        buffer.Add(mode);
                }

                break;

            case "type":
                AddTypes(buffer, options, syntax, session);
                break;
        }
    }

    private static void AddTypes(SuggestionBuffer buffer, EntitySelectorSyntax.Options options, in CommandSyntax syntax, SuggestionSession session)
    {
        bool canBeExact = options.CanBeExact("type");
        if (session.Entries(RegistryIds.EntityType) is { } types)
        {
            buffer.AddIdentifiers(types, "!");
            if (canBeExact)
                buffer.AddIdentifiers(types);
        }
        else
            buffer.AskServer();

        if (session.Tags(RegistryIds.EntityType) is not { } tags)
        {
            buffer.AskServer();
            return;
        }

        // From 26.2 a tag can be given once, and it can follow an excluded type.
        Identifier[] unused = [.. tags.Where(tag => !options.HasTypeTag(tag))];
        buffer.AddIdentifiers(unused, "!#");
        if (canBeExact || syntax.ExclusiveTypeTags)
            buffer.AddIdentifiers(unused, "#");
    }

    private static string Describe(string key) => Component.Translatable(key).ToPlainText();
}
