using System.Runtime.CompilerServices;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Client.Commands.Parsing;

/// <summary>Parses a command against the server tree with the algorithm of Brigadier's <c>CommandDispatcher.parseNodes</c>: every argument child is tried, the result that reads the whole command wins, and a redirect starts a new context at its target.</summary>
internal sealed class CommandParser
{
    private readonly string _command;
    private readonly ArgumentSyntax _arguments;

    // The outcome of parsing a node's children at a position does not depend on how the parse got there. Keeping it makes a tree with many overlapping arguments cost one visit per node and position instead of one per path.
    private readonly Dictionary<(int Node, int Position), Outcome> _outcomes = [];

    private CommandParser(string command, CommandSyntax syntax)
    {
        _command = command;
        _arguments = new ArgumentSyntax(syntax);
    }

    /// <summary>Parses <paramref name="command"/> from <paramref name="root"/> and returns the contexts from the outermost to the innermost. There is always at least one.</summary>
    public static IReadOnlyList<Context> Parse(CommandNodeView root, string command, CommandSyntax syntax)
    {
        var parser = new CommandParser(command, syntax);
        var contexts = new List<Context> { new(root, 0) };
        Outcome outcome = parser.ParseChildren(root, 0);
        while (outcome.Step is { } step)
        {
            contexts[^1].Nodes.Add(new ParsedNode(step.Node, step.Start, step.End));
            if (step.Redirected)
                contexts.Add(new Context(step.Node.Redirect!, step.End + 1));

            outcome = step.Rest;
        }

        return contexts;
    }

    private Outcome ParseChildren(CommandNodeView node, int position)
    {
        if (_outcomes.TryGetValue((node.Index, position), out Outcome? known))
            return known;

        // A parse deeper than the stack allows counts as rejected text.
        Outcome outcome = RuntimeHelpers.TryEnsureSufficientExecutionStack()
            ? ParseChildrenCore(node, position)
            : new Outcome(null, position, HasErrors: true);
        _outcomes[(node.Index, position)] = outcome;
        return outcome;
    }

    private Outcome ParseChildrenCore(CommandNodeView node, int position)
    {
        Outcome? best = null;
        bool anyFailed = false;
        foreach (CommandNodeView child in RelevantChildren(node, position))
        {
            var reader = new CommandReader(_command, position);
            if (!SkipNode(ref reader, child) || (reader.CanRead && !reader.Next(' ')))
            {
                anyFailed = true;
                continue;
            }

            int end = reader.Cursor;
            bool continues = end + (child.Redirect is null ? 2 : 1) <= _command.Length;
            Outcome rest = continues
                ? ParseChildren(child.Redirect ?? child, end + 1)
                : new Outcome(null, end, HasErrors: false);
            bool redirected = continues && child.Redirect is not null;
            var outcome = new Outcome(new Step(child, position, end, redirected, rest), rest.Cursor, rest.HasErrors);

            // Vanilla does not compare the siblings of a redirect that it has followed.
            if (redirected)
                return outcome;

            if (best is null || IsBetter(outcome, best))
                best = outcome;
        }

        return best ?? new Outcome(null, position, anyFailed);
    }

    // A literal that equals the next word hides the arguments beside it.
    private IEnumerable<CommandNodeView> RelevantChildren(CommandNodeView node, int position)
    {
        int space = _command.IndexOf(' ', position);
        ReadOnlySpan<char> word = _command.AsSpan(position, (space < 0 ? _command.Length : space) - position);
        foreach (CommandNodeView child in node.Children)
            if (child.Kind == CommandNodeKind.Literal && word.SequenceEqual(child.Name))
                return [child];

        return node.Children.Where(static child => child.Kind == CommandNodeKind.Argument);
    }

    private bool SkipNode(ref CommandReader reader, CommandNodeView node)
    {
        if (node.Kind == CommandNodeKind.Argument)
            return node.Argument is { } argument && _arguments.Skip(ref reader, argument);

        reader.Cursor += node.Name!.Length;
        return true;
    }

    private bool IsBetter(Outcome candidate, Outcome best)
    {
        bool candidateEnds = candidate.Cursor >= _command.Length;
        bool bestEnds = best.Cursor >= _command.Length;
        return candidateEnds != bestEnds ? candidateEnds : !candidate.HasErrors && best.HasErrors;
    }

    /// <summary>The nodes matched below one root: the tree root, or the target of a redirect.</summary>
    /// <param name="Root">The node whose children the context starts with.</param>
    /// <param name="Start">The position where the context starts.</param>
    internal sealed record Context(CommandNodeView Root, int Start)
    {
        public List<ParsedNode> Nodes { get; } = [];

        public int End => Nodes.Count == 0 ? Start : Nodes[^1].End;
    }

    /// <summary>A matched node and the text it took.</summary>
    internal readonly record struct ParsedNode(CommandNodeView Node, int Start, int End);

    private sealed record Step(CommandNodeView Node, int Start, int End, bool Redirected, Outcome Rest);

    // Cursor is where the parse stopped.
    private sealed record Outcome(Step? Step, int Cursor, bool HasErrors);
}
