using Umpk.Client.Commands.Parsing;
using Umpk.Game.Registries;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Client.Commands.Suggestions;

/// <summary>Suggests the values of one argument the way the vanilla client does: from the built-in provider that the tree names, or else from the argument type. Where the client lacks the data, the buffer asks for the server, which completes every argument type itself.</summary>
/// <param name="syntax">The argument syntax of the version.</param>
/// <param name="rules">The suggestion rules of the version.</param>
/// <param name="session">The session, or null for a tree without one.</param>
internal sealed class ArgumentSuggestions(CommandSyntax syntax, SuggestionRules rules, SuggestionSession? session)
{
    private static readonly Identifier SoundEvent = Identifier.Minecraft("sound_event");
    private static readonly Identifier Potion = Identifier.Minecraft("potion");
    private static readonly Identifier[] NeverSummonable = [Identifier.Minecraft("player"), Identifier.Minecraft("fishing_bobber")];
    private static readonly Identifier Lightning = Identifier.Minecraft("lightning_bolt");
    private static readonly Identifier[] VanillaLevels = [Identifier.Minecraft("overworld"), Identifier.Minecraft("the_nether"), Identifier.Minecraft("the_end")];

    public void Add(SuggestionBuffer buffer, CommandArgumentData argument)
    {
        // A provider replaces the suggestions of the argument type.
        if (argument.SuggestionLiterals is { } literals)
            buffer.AddMatching(literals);
        else if (argument.SuggestionProvider is { } provider)
            AddFromProvider(buffer, provider);
        else if (FixedSuggestions.For(argument.ParserName, rules) is { } values)
            buffer.AddMatching(values);
        else
            AddFromType(buffer, argument);
    }

    private void AddFromProvider(SuggestionBuffer buffer, Identifier provider)
    {
        switch (provider.IsMinecraft ? provider.Path : null)
        {
            case "available_sounds":
                AddEntries(buffer, session?.Entries(SoundEvent));
                break;

            case "available_biomes":
                AddEntries(buffer, session?.Entries(RegistryIds.Biome));
                break;

            case "summonable_entities":
                AddEntries(buffer, EnabledEntries(RegistryIds.EntityType)?.Where(id => !NeverSummonable.Contains(id) && !(rules.LightningIsNotSummonable && id == Lightning)));
                break;

            default:
                buffer.AskServer();
                break;
        }
    }

    private void AddFromType(SuggestionBuffer buffer, CommandArgumentData argument)
    {
        switch (argument.ParserName)
        {
            case "brigadier:bool" or "minecraft:bool":
                foreach (string value in (string[])["true", "false"])
                    if (value.StartsWith(buffer.Remaining, StringComparison.OrdinalIgnoreCase))
                        buffer.Add(value);

                break;

            case "minecraft:time":
                var reader = new CommandReader(buffer.Input, buffer.Start);
                if (reader.ReadFloat(out _))
                    buffer.At(reader.Cursor).AddMatching(FixedSuggestions.TimeUnits);

                break;

            case "minecraft:block_pos" or "minecraft:column_pos" or "minecraft:vec3" or "minecraft:vec2":
                CoordinateSuggestions.Add(buffer, argument, new ArgumentSyntax(syntax), session);
                break;

            case "minecraft:dimension":
                AddEntries(buffer, rules.SendsLevels ? session?.Levels : VanillaLevels);
                break;

            case "minecraft:resource" or "minecraft:resource_key" or "minecraft:resource_selector":
                AddEntries(buffer, RegistryOf(argument) is { } registry ? EnabledEntries(registry) : null);
                break;

            case "minecraft:resource_or_tag" or "minecraft:resource_or_tag_key":
                AddEntriesAndTags(buffer, RegistryOf(argument));
                break;

            case "minecraft:item_enchantment":
                AddEntries(buffer, session?.Entries(RegistryIds.Enchantment));
                break;

            case "minecraft:mob_effect":
                AddEntries(buffer, session?.Entries(RegistryIds.MobEffect));
                break;

            case "minecraft:entity" or "minecraft:game_profile" or "minecraft:team" or "minecraft:item_stack" or "minecraft:item_predicate"
                or "minecraft:block_state" or "minecraft:block_predicate":
                if (session is null)
                    buffer.AskServer();
                else
                    AddFromSession(buffer, argument, session);

                break;

            // The client has no objectives by name alone, no statistics, no particle registry and no data pack files.
            case "minecraft:objective" or "minecraft:objective_criteria" or "minecraft:particle" or "minecraft:loot_table" or "minecraft:loot_predicate"
                or "minecraft:loot_modifier" or "minecraft:dialog" or "minecraft:feature" or "minecraft:context_int_provider"
                or "minecraft:context_float_provider" or "minecraft:slot_source":
                buffer.AskServer();
                break;

            // The parsers of the extended SNBT grammar suggest what can come next.
            case "minecraft:component" or "minecraft:style" or "minecraft:nbt_compound_tag" or "minecraft:nbt_tag" when syntax.SnbtGrammar:
                buffer.AskServer();
                break;
        }
    }

    private void AddFromSession(SuggestionBuffer buffer, CommandArgumentData argument, SuggestionSession live)
    {
        switch (argument.ParserName)
        {
            case "minecraft:entity":
                IEnumerable<string> names = argument.Properties is not EntityArgumentProperties { PlayersOnly: true } && live.SelectedEntity is { } uuid ? live.PlayerNames.Append(uuid) : live.PlayerNames;
                CommandSyntax offered = rules.EntitySelectorsNeedPermission ? syntax with { AllowsSelectors = live.IsOperator } : syntax;
                SelectorSuggestions.Add(buffer, names, offered, rules, live);
                break;

            case "minecraft:game_profile":
                SelectorSuggestions.Add(buffer, live.PlayerNames, syntax, rules, live);
                break;

            case "minecraft:team":
                buffer.AddMatching(live.TeamNames);
                break;

            case "minecraft:item_stack" or "minecraft:item_predicate":
                ItemAndBlockSuggestions.AddItem(buffer, argument.ParserName == "minecraft:item_predicate", syntax, rules, live);
                break;

            default:
                ItemAndBlockSuggestions.AddBlock(buffer, argument.ParserName == "minecraft:block_predicate", rules, live);
                break;
        }
    }

    private void AddEntriesAndTags(SuggestionBuffer buffer, Identifier? registry)
    {
        AddEntries(buffer, registry is { } entries ? EnabledEntries(entries) : null);
        if (registry is { } tagged && session?.Tags(tagged) is { } tags)
            buffer.AddIdentifiers(tags, "#");
        else
            buffer.AskServer();
    }

    private static void AddEntries(SuggestionBuffer buffer, IEnumerable<Identifier>? entries)
    {
        if (entries is null)
            buffer.AskServer();
        else
            buffer.AddIdentifiers(entries);
    }

    /// <summary>The entries of a registry that the enabled features allow, or null when the client cannot tell.</summary>
    private IEnumerable<Identifier>? EnabledEntries(Identifier registry)
    {
        if (registry == RegistryIds.Item)
            return session?.EnabledItems;

        if (registry == RegistryIds.Block)
            return session?.EnabledBlocks;

        bool isFiltered = registry == RegistryIds.EntityType || registry == RegistryIds.Menu || registry == RegistryIds.MobEffect || registry == Potion;
        return isFiltered && rules.HasExperimentalEntries ? null : session?.Entries(registry);
    }

    private static Identifier? RegistryOf(CommandArgumentData argument) => (argument.Properties as RegistryArgumentProperties)?.Registry;
}
