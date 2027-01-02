using Umpk.Protocol.Java.Packets;

namespace Umpk.Client.Commands.Parsing;

/// <summary>The command argument syntax that one server version uses, read off the argument types it registers. Each change below shipped with a parser that the earlier versions do not have.</summary>
/// <param name="IsStringKeyed">Before 1.19 the tree names its parsers with strings and the client has no numeric parser registry.</param>
/// <param name="ItemComponents">1.20.5 and later: items take <c>[component=value]</c> instead of a trailing compound, particles take a compound, messages are limited to 256 characters, and a JSON component ends where its text ends.</param>
/// <param name="SnbtGrammar">1.21.5 and later: SNBT follows the extended grammar and text components are SNBT instead of JSON.</param>
/// <param name="ExclusiveTypeTags">26.2 and later: <c>type=#tag</c> in a selector excludes a later exact type, and a player selector accepts the <c>type</c> option.</param>
/// <param name="LocalHorizontalCoordinates">26.4 and later: two-part coordinates accept the local <c>^ ^</c> form.</param>
internal readonly record struct CommandSyntax(bool IsStringKeyed, bool ItemComponents, bool SnbtGrammar, bool ExclusiveTypeTags, bool LocalHorizontalCoordinates)
{
    /// <summary>Whether the player may use <c>@</c> selectors.</summary>
    public bool AllowsSelectors { get; init; } = true;

    /// <summary>Whether an entity type is registered. Null accepts every type.</summary>
    public Func<string, bool>? IsEntityType { get; init; }

    public static CommandSyntax From(ArgumentTypeRegistry registry, IEnumerable<CommandNodeView> nodes)
    {
        // A string-keyed tree carries no parser ids, and the registry that the session holds then belongs to another era.
        if (nodes.Any(static node => node.Argument is { ParserId: < 0 }))
            return new CommandSyntax(IsStringKeyed: true, ItemComponents: false, SnbtGrammar: false, ExclusiveTypeTags: false, LocalHorizontalCoordinates: false);

        return new CommandSyntax(
            IsStringKeyed: false,
            ItemComponents: registry.IdFromName("minecraft:loot_table") >= 0,
            SnbtGrammar: registry.IdFromName("minecraft:resource_selector") >= 0,
            ExclusiveTypeTags: registry.IdFromName("minecraft:team_color") >= 0,
            LocalHorizontalCoordinates: registry.IdFromName("minecraft:word") >= 0);
    }
}
