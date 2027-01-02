using Umpk.Protocol.Java.Packets;

namespace Umpk.Client.Commands.Parsing;

/// <summary>Finds how much text one command argument takes, with the syntax rules of the vanilla parser for its type. Checks that need a registry or the world, such as whether an item exists, are left out, except for the entity types in selectors. An unknown parser rejects everything, so no command parses past it.</summary>
internal sealed class ArgumentSyntax(CommandSyntax syntax)
{
    private const int MaxMessageLength = 256;

    private readonly PatternSyntax _patterns = new();

    /// <summary>Moves the cursor past the argument, or returns false when vanilla rejects the text.</summary>
    public bool Skip(ref CommandReader reader, CommandArgumentData argument)
    {
        switch (argument.ParserName)
        {
            case "brigadier:bool" or "minecraft:bool":
                return reader.ReadBoolean();

            case "brigadier:integer" or "minecraft:integer":
                return reader.ReadInt(out int integer)
                    && (argument.Properties is not IntegerArgumentProperties integers || (integer >= integers.Min && integer <= integers.Max));

            case "brigadier:long" or "minecraft:long":
                return reader.ReadLong(out long whole)
                    && (argument.Properties is not LongArgumentProperties longs || (whole >= longs.Min && whole <= longs.Max));

            case "brigadier:float" or "minecraft:float":
                return reader.ReadFloat(out float single)
                    && (argument.Properties is not FloatArgumentProperties floats || (single >= floats.Min && single <= floats.Max));

            case "brigadier:double" or "minecraft:double":
                return reader.ReadDouble(out double real)
                    && (argument.Properties is not DoubleArgumentProperties doubles || (real >= doubles.Min && real <= doubles.Max));

            case "brigadier:string":
                return SkipString(ref reader, argument.Properties is StringArgumentProperties text ? text.Kind : BrigadierStringKind.SingleWord);

            case "minecraft:word":
                return SkipString(ref reader, BrigadierStringKind.SingleWord);

            case "minecraft:quoted_string":
                return SkipString(ref reader, BrigadierStringKind.QuotablePhrase);

            case "minecraft:greedy_string":
                return SkipString(ref reader, BrigadierStringKind.GreedyPhrase);

            case "minecraft:message":
                return (!syntax.ItemComponents || reader.Remaining.Length <= MaxMessageLength) && EntitySelectorSyntax.SkipMessage(ref reader, syntax);

            case "minecraft:entity":
                return EntitySelectorSyntax.Read(ref reader, syntax, out EntitySelectorSyntax.Selection entity)
                    && (argument.Properties is not EntityArgumentProperties target
                        || ((entity.Single || !target.SingleTarget) && (!entity.IncludesEntities || entity.IsSelf || !target.PlayersOnly)));

            case "minecraft:game_profile":
                return SkipNameOrSelector(ref reader, out EntitySelectorSyntax.Selection? profile) && profile is not { IncludesEntities: true };

            case "minecraft:score_holder":
                return SkipNameOrSelector(ref reader, out EntitySelectorSyntax.Selection? holder)
                    && (holder is not { Single: false } || argument.Properties is not ScoreHolderArgumentProperties { AllowsMultiple: false });

            case "minecraft:block_pos":
                return CoordinateSyntax.SkipPosition(ref reader, whole: true);

            case "minecraft:vec3":
                return CoordinateSyntax.SkipPosition(ref reader, whole: false);

            case "minecraft:column_pos":
                return CoordinateSyntax.SkipHorizontal(ref reader, whole: true, syntax.LocalHorizontalCoordinates);

            case "minecraft:vec2":
                return CoordinateSyntax.SkipHorizontal(ref reader, whole: false, syntax.LocalHorizontalCoordinates);

            case "minecraft:rotation":
                return CoordinateSyntax.SkipHorizontal(ref reader, whole: false, allowLocal: false);

            case "minecraft:angle":
                return CoordinateSyntax.SkipAngle(ref reader);

            case "minecraft:swizzle":
                string axes = reader.ReadUntilSpace();
                return axes.All(static c => c is 'x' or 'y' or 'z') && axes.Distinct().Count() == axes.Length;

            case "minecraft:int_range":
                return EntitySelectorSyntax.ReadRange(ref reader, whole: true, ordered: true, minimum: double.NegativeInfinity);

            case "minecraft:float_range":
                return EntitySelectorSyntax.ReadRange(ref reader, whole: false, ordered: true, minimum: double.NegativeInfinity);

            case "minecraft:time":
                return SkipTime(ref reader, argument.Properties as TimeArgumentProperties);

            case "minecraft:uuid":
                return EntitySelectorSyntax.IsUuid(reader.ReadWhile(static c => c == '-' || char.IsAsciiHexDigit(c)));

            case "minecraft:color" or "minecraft:team_color" or "minecraft:team" or "minecraft:objective" or "minecraft:gamemode"
                or "minecraft:scoreboard_slot" or "minecraft:heightmap" or "minecraft:template_mirror"
                or "minecraft:template_rotation" or "minecraft:swing_animation":
                reader.ReadUnquoted();
                return true;

            case "minecraft:entity_anchor":
                return reader.ReadUnquoted() is "eyes" or "feet";

            case "minecraft:hex_color":
                string hex = reader.ReadUnquoted();
                return hex.Length is 3 or 6 && hex.All(char.IsAsciiHexDigit);

            case "minecraft:operation" or "minecraft:objective_criteria" or "minecraft:item_slots":
                return reader.ReadUntilSpace().Length > 0;

            case "minecraft:item_slot":
                return (syntax.ItemComponents ? reader.ReadUntilSpace() : reader.ReadUnquoted()).Length > 0;

            case "minecraft:resource_location" or "minecraft:dimension" or "minecraft:resource_key":
                return reader.ReadIdentifier(out _);

            case "minecraft:resource" or "minecraft:mob_effect" or "minecraft:entity_summon" or "minecraft:item_enchantment":
                return reader.ReadRegisteredName(out _);

            case "minecraft:function" or "minecraft:resource_or_tag_key":
                reader.TryTake('#');
                return reader.ReadIdentifier(out _);

            case "minecraft:resource_or_tag":
                reader.TryTake('#');
                return reader.ReadRegisteredName(out _);

            case "minecraft:resource_selector":
                return reader.ReadWhile(static c => CommandReader.IsIdentifierCharacter(c) || c is '*' or '?').Length > 0;

            case "minecraft:block_state":
                return ItemAndBlockSyntax.SkipBlock(ref reader, syntax, allowTag: false);

            case "minecraft:block_predicate":
                return ItemAndBlockSyntax.SkipBlock(ref reader, syntax, allowTag: true);

            case "minecraft:item_stack":
                return ItemAndBlockSyntax.SkipItem(ref reader, syntax);

            case "minecraft:item_predicate":
                return ItemAndBlockSyntax.SkipItemPredicate(ref reader, syntax);

            case "minecraft:particle":
                return ItemAndBlockSyntax.SkipParticle(ref reader, syntax);

            case "minecraft:nbt_compound_tag":
                return SnbtSyntax.SkipCompound(ref reader, syntax.SnbtGrammar);

            case "minecraft:nbt_tag" or "minecraft:nbt":
                return SnbtSyntax.SkipValue(ref reader, syntax.SnbtGrammar);

            case "minecraft:nbt_path":
                return SkipNbtPath(ref reader);

            case "minecraft:component" or "minecraft:style":
                return SkipComponent(ref reader);

            case "minecraft:loot_table" or "minecraft:loot_predicate" or "minecraft:loot_modifier" or "minecraft:dialog" or "minecraft:feature"
                or "minecraft:context_int_provider" or "minecraft:context_float_provider":
                return SkipIdentifierOrInline(ref reader);

            case "minecraft:slot_source":
                // A slot range such as container.* has characters that an identifier cannot hold, and every other slot name also reads as an identifier.
                CommandReader range = reader;
                if (range.ReadWhile(static c => CommandReader.IsIdentifierCharacter(c) || c == '*').Length > 0 && AtArgumentEnd(range))
                {
                    reader = range;
                    return true;
                }

                return SkipIdentifierOrInline(ref reader);

            case "minecraft:pattern":
                return argument.Properties is PatternArgumentProperties pattern && _patterns.Skip(ref reader, pattern.Pattern);

            default:
                return false;
        }
    }

    private static bool AtArgumentEnd(in CommandReader reader) => !reader.CanRead || reader.Next(' ');

    private static bool SkipString(ref CommandReader reader, BrigadierStringKind kind)
    {
        switch (kind)
        {
            case BrigadierStringKind.GreedyPhrase:
                reader.Cursor = reader.Text.Length;
                return true;

            case BrigadierStringKind.QuotablePhrase:
                return reader.ReadString(out _);

            default:
                reader.ReadUnquoted();
                return true;
        }
    }

    // A name here is any text up to the next space, such as the score holders "*" and "#total".
    private bool SkipNameOrSelector(ref CommandReader reader, out EntitySelectorSyntax.Selection? selection)
    {
        selection = null;
        if (!reader.Next('@'))
        {
            reader.ReadUntilSpace();
            return true;
        }

        if (!EntitySelectorSyntax.Read(ref reader, syntax, out EntitySelectorSyntax.Selection selected))
            return false;

        selection = selected;
        return true;
    }

    private static bool SkipTime(ref CommandReader reader, TimeArgumentProperties? bounds)
    {
        if (!reader.ReadFloat(out float amount))
            return false;

        int ticksPerUnit = reader.ReadUnquoted() switch
        {
            "" or "t" => 1,
            "s" => 20,
            "d" => 24000,
            _ => 0,
        };
        double ticks = Math.Floor((amount * ticksPerUnit) + 0.5);
        return ticksPerUnit != 0 && ticks >= (bounds?.Min ?? 0) && ticks <= (bounds?.Max ?? int.MaxValue);
    }

    private bool SkipComponent(ref CommandReader reader)
    {
        if (syntax.SnbtGrammar)
            return SnbtSyntax.SkipValue(ref reader, grammar: true);

        if (!JsonSyntax.SkipValue(ref reader))
            return false;

        // Before 1.20.5 ParserUtils.parseJson leaves the cursor one character after the JSON text, so only a component at the end of the command parses.
        if (!syntax.ItemComponents && reader.CanRead)
            reader.Cursor++;

        return true;
    }

    private bool SkipIdentifierOrInline(ref CommandReader reader)
    {
        CommandReader attempt = reader;
        if (attempt.ReadRegisteredName(out _) && AtArgumentEnd(attempt))
        {
            reader = attempt;
            return true;
        }

        return SnbtSyntax.SkipValue(ref reader, syntax.SnbtGrammar);
    }

    private bool SkipNbtPath(ref CommandReader reader)
    {
        for (bool first = true; !AtArgumentEnd(reader); first = false)
        {
            if (!SkipNbtPathNode(ref reader, first))
                return false;

            if (reader.CanRead && reader.Text[reader.Cursor] is not (' ' or '[' or '{') && !reader.TryTake('.'))
                return false;
        }

        return true;
    }

    private bool SkipNbtPathNode(ref CommandReader reader, bool first)
    {
        if (reader.Next('{'))
            return first && SnbtSyntax.SkipCompound(ref reader, syntax.SnbtGrammar);

        if (reader.TryTake('['))
            return reader.TryTake(']') || ((reader.Next('{') ? SnbtSyntax.SkipCompound(ref reader, syntax.SnbtGrammar) : reader.ReadInt(out _)) && reader.TryTake(']'));

        string name;
        if (!reader.Next('"') && !reader.Next('\''))
            name = reader.ReadWhile(static c => c is not (' ' or '"' or '\'' or '[' or ']' or '.' or '{' or '}'));
        else if (!reader.ReadQuoted(out name))
            return false;

        return name.Length > 0 && (!reader.Next('{') || SnbtSyntax.SkipCompound(ref reader, syntax.SnbtGrammar));
    }
}
