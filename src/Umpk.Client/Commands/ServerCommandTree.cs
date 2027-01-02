using System.Collections.Immutable;
using Umpk.Client.Commands.Parsing;
using Umpk.Commands;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Client.Commands;

/// <summary>A reconstructed server command tree: the typed, cycle-safe graph the vanilla client builds from a <see cref="CommandTreeData"/>, joined with an <see cref="ArgumentTypeRegistry"/> so argument nodes carry resolved parser names. It supports a local completion walk (literals plus locally resolvable argument types), ask-server detection (custom-suggestion providers or argument types needing live server data), and signed-argument span extraction for secure chat.</summary>
public sealed class ServerCommandTree
{
    private readonly CommandNodeView[] _nodes;
    private readonly CommandSyntax _syntax;

    private ServerCommandTree(CommandNodeView root, CommandNodeView[] nodes, CommandSyntax syntax)
    {
        Root = root;
        _nodes = nodes;
        _syntax = syntax;
    }

    /// <summary>The root node of the reconstructed tree.</summary>
    public CommandNodeView Root { get; }

    /// <summary>Every reconstructed node, indexed by wire index.</summary>
    public IReadOnlyList<CommandNodeView> Nodes => _nodes;

    /// <summary>The client-side facts that parsing and signing depend on.</summary>
    internal CommandClientProfile Profile { get; set; } = CommandClientProfile.Unrestricted;

    private CommandSyntax CurrentSyntax => _syntax with { AllowsSelectors = Profile.AllowsSelectors(), IsEntityType = Profile.IsEntityType };

    /// <summary>Reconstructs a typed tree from the wire node graph. Nodes are created first, then children and redirects are wired by index, so cycles (a redirect pointing back at an ancestor) are safe. The registry resolves parser names on argument nodes; the wire data already carries the resolved name from decode, so this is a straight lift.</summary>
    public static ServerCommandTree Build(CommandTreeData wire, ArgumentTypeRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(wire);
        ArgumentNullException.ThrowIfNull(registry);

        int count = wire.Nodes.Length;
        var nodes = new CommandNodeView[count];
        for (int i = 0; i < count; i++)
        {
            CommandNodeData data = wire.Nodes[i];
            nodes[i] = new CommandNodeView(i, data.Kind, data.Name, data.Argument, data.IsExecutable, data.IsRestricted);
        }

        for (int i = 0; i < count; i++)
        {
            CommandNodeData data = wire.Nodes[i];
            var children = new CommandNodeView[data.Children.Length];
            for (int c = 0; c < data.Children.Length; c++)
            {
                int childIndex = data.Children[c];
                if (childIndex < 0 || childIndex >= count)
                    throw new ArgumentException($"Command node {i} references out-of-range child {childIndex}.", nameof(wire));

                children[c] = nodes[childIndex];
            }

            nodes[i].SetChildren(children);

            if (data.HasRedirect)
            {
                if (data.RedirectIndex < 0 || data.RedirectIndex >= count)
                    throw new ArgumentException($"Command node {i} redirects to out-of-range index {data.RedirectIndex}.", nameof(wire));

                nodes[i].SetRedirect(nodes[data.RedirectIndex]);
            }
        }

        return new ServerCommandTree(nodes[wire.RootIndex], nodes, CommandSyntax.From(registry, nodes));
    }

    /// <summary>Computes local completions at the cursor: literal children whose text extends the token under the cursor, and the fixed suggestions that an argument with a <c>minecraft:literal</c> provider (26.4+) carries in the tree. Other argument tokens contribute nothing here; nodes needing server data are handled by <see cref="NeedsServerCompletion"/> and the client's TabComplete round trip.</summary>
    /// <remarks>A RESTRICTED node (<c>FLAG_RESTRICTED = 32</c>, 1.21.6 onward) remains eligible for completion. The flag marks commands that require elevation; it does not state that the current player lacks permission. Permission confirmation occurs when the command is sent, not while completing it.</remarks>
    public CompletionResult CompleteLocally(string input, int cursor)
    {
        (CommandNodeView parent, int tokenStart) = FindCompletionPoint(input, cursor);
        string prefix = input[tokenStart..cursor];

        var builder = ImmutableArray.CreateBuilder<CompletionSuggestion>();
        foreach (CommandNodeView child in parent.Children)
        {
            if (child.Kind == CommandNodeKind.Literal && child.Name is { } name && name.StartsWith(prefix, StringComparison.Ordinal))
                builder.Add(new CompletionSuggestion(name, tokenStart, cursor, null));

            if (child.Argument?.SuggestionLiterals is not { } literals)
                continue;

            foreach (string literal in literals)
                if (MatchesAnyWord(literal, prefix) && !string.Equals(literal, prefix, StringComparison.Ordinal))
                    builder.Add(new CompletionSuggestion(literal, tokenStart, cursor, null));
        }

        return builder.Count == 0
            ? CompletionResult.Empty
            : new CompletionResult(tokenStart, cursor, builder.ToImmutable());
    }

    /// <summary>Whether completion at the cursor requires the server round trip: the token under the cursor falls on an argument node whose suggestions are server-provided (an <c>ask_server</c> custom suggestion provider, or an argument type whose values only the server knows).</summary>
    /// <remarks>Restricted argument nodes count too, for the same reason <see cref="CompleteLocally"/> offers restricted literals: the flag marks a command as needing elevation, not as forbidden to this session, and vanilla's suggestion source holds the permission that satisfies it. Skipping them stopped the round trip from ever being made under an elevated command, which is indistinguishable from a server that answered nothing.</remarks>
    public bool NeedsServerCompletion(string input, int cursor) =>
        FindCompletionPoint(input, cursor).Parent.Children.Any(static child => child.Kind == CommandNodeKind.Argument && ArgumentNeedsServer(child));

    /// <summary>Extracts the argument spans of <paramref name="command"/> that must be signed: the values of argument nodes whose parser is a signed argument (<c>minecraft:message</c>). The command is the text without a leading slash. Returns spans in left-to-right order, and none when the command does not parse.</summary>
    /// <remarks>From 1.19.1 vanilla signs nothing behind a redirect to the root, so <c>execute ... run say hi</c> has no signed argument.</remarks>
    public IReadOnlyList<SignedArgumentSpan> GetSignedArguments(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        IReadOnlyList<CommandParser.Context> contexts = CommandParser.Parse(Root, command, CurrentSyntax);
        IEnumerable<CommandParser.Context> signed = Profile.SignsInnermostCommand
            ? [contexts[^1]]
            : contexts.Take(1).Concat(contexts.Skip(1).TakeWhile(context => context.Root != Root));

        var result = new List<SignedArgumentSpan>();
        foreach (CommandParser.Context context in signed)
            foreach ((CommandNodeView node, int start, int end) in context.Nodes)
                if (node is { Kind: CommandNodeKind.Argument, ParserName: { } parser, Name: { } name } && IsSignedArgument(parser))
                    result.Add(new SignedArgumentSpan(name, command[start..end], start, end - start));

        return result;
    }

    private static bool IsSignedArgument(string parserName) =>
        string.Equals(parserName, "minecraft:message", StringComparison.Ordinal);

    private static bool ArgumentNeedsServer(CommandNodeView argument)
    {
        // The tree already holds every suggestion of a minecraft:literal provider, and a provider replaces the suggestions of the argument type.
        if (argument.Argument?.SuggestionLiterals is not null)
            return false;

        // A custom suggestion provider is by definition server-driven unless it is a known local one. Vanilla's local providers are ask_server (round trip), summonable entities, and available sounds/biomes; only the ask_server provider needs the live exchange, and unknown providers default to ask_server. All of these need the server, so any custom suggestion provider marks the node as server-completed.
        if (argument.Argument?.SuggestionProvider is not null)
            return true;

        // Argument types whose value space only the live server knows (selectors, world coordinates, block/item registry entries). Locally resolvable types (bool, plain strings, numbers) do not.
        return argument.ParserName switch
        {
            "minecraft:entity" or "minecraft:game_profile" or "minecraft:score_holder"
                or "minecraft:objective" or "minecraft:team" or "minecraft:message" => true,
            _ => false,
        };
    }

    /// <summary>Finds the node whose children complete the token under the cursor, and where that token starts, the way Brigadier's <c>CommandContextBuilder.findSuggestionContext</c> does.</summary>
    private (CommandNodeView Parent, int TokenStart) FindCompletionPoint(string input, int cursor)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (cursor < 0 || cursor > input.Length)
            throw new ArgumentOutOfRangeException(nameof(cursor));

        IReadOnlyList<CommandParser.Context> contexts = CommandParser.Parse(Root, input, CurrentSyntax);
        int depth = 0;
        while (depth < contexts.Count - 1 && contexts[depth].End < cursor)
            depth++;

        CommandParser.Context context = contexts[depth];
        if (context.End < cursor && context.Nodes.Count > 0)
            return (context.Nodes[^1].Node, context.End + 1);

        CommandNodeView parent = context.Root;
        foreach ((CommandNodeView node, int start, int end) in context.Nodes)
        {
            if (start <= cursor && cursor <= end)
                return (parent, start);

            parent = node;
        }

        return (parent, Math.Min(context.Start, cursor));
    }

    // SuggestionContext.matchesSubStr: the prefix matches at the start of the text or after a separator, in any case.
    private static bool MatchesAnyWord(string text, string prefix)
    {
        for (int index = 0; index >= 0;)
        {
            if (text.AsSpan(index).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return true;

            int separator = text.AsSpan(index).IndexOfAny('.', '_', '/');
            index = separator < 0 ? -1 : index + separator + 1;
        }

        return false;
    }
}
