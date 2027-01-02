using Umpk.Commands;

namespace Umpk.Client.Commands.Suggestions;

/// <summary>Collects the suggestions for the text before the cursor, with the filters of vanilla's <c>SharedSuggestionProvider</c> on top of Brigadier's <c>SuggestionsBuilder</c>.</summary>
internal sealed class SuggestionBuffer
{
    private readonly SuggestionRules _rules;
    private readonly State _state;

    public SuggestionBuffer(string input, int start, SuggestionRules rules)
        : this(input, start, rules, new State())
    {
    }

    private SuggestionBuffer(string input, int start, SuggestionRules rules, State state)
    {
        Input = input;
        Start = start;
        Remaining = input[start..];
        _rules = rules;
        _state = state;
    }

    /// <summary>The whole text before the cursor.</summary>
    public string Input { get; }

    /// <summary>Where the suggested text starts.</summary>
    public int Start { get; }

    /// <summary>The typed text that a suggestion replaces.</summary>
    public string Remaining { get; }

    public IReadOnlyList<CompletionSuggestion> Suggestions => _state.Suggestions;

    /// <summary>Whether the client lacks the data for some of the suggestions here.</summary>
    public bool NeedsServer => _state.NeedsServer;

    /// <summary>A view that suggests from another position into the same collection.</summary>
    public SuggestionBuffer At(int start) => new(Input, start, _rules, _state);

    public void AskServer() => _state.NeedsServer = true;

    /// <summary>Adds a suggestion, unless it is what the user typed already.</summary>
    public void Add(string text, string? tooltip = null)
    {
        if (!string.Equals(text, Remaining, StringComparison.Ordinal))
            _state.Suggestions.Add(new CompletionSuggestion(text, Start, Input.Length, tooltip));
    }

    /// <summary>Adds the text when nothing is typed after the start.</summary>
    public void AddIfEmpty(string text)
    {
        if (Remaining.Length == 0)
            Add(text);
    }

    public void AddMatching(IEnumerable<string> texts)
    {
        foreach (string text in texts)
            if (Matches(text, Remaining))
                Add(text);
    }

    /// <summary>Adds the identifiers that match, each after <paramref name="prefix"/>. Typed text has to start like the prefix.</summary>
    public void AddIdentifiers(IEnumerable<Identifier> ids, string prefix = "")
    {
        int shared = Remaining.AsSpan().CommonPrefixLength(prefix);
        if (prefix.Length > 0 && Remaining.Length > 0 && shared == 0)
            return;

        string typed = Remaining[shared..];
        foreach (Identifier id in ids)
            if (MatchesIdentifier(id, typed))
                Add(prefix + id);
    }

    private bool MatchesIdentifier(Identifier id, string typed) => typed.Contains(':')
        ? Matches(id.ToString(), typed)
        : Matches(id.Namespace, typed) || ((_rules.MatchesEveryPath || id.IsMinecraft) && Matches(id.Path, typed));

    private bool Matches(string text, string typed)
    {
        for (int index = 0; ; index++)
        {
            if (text.AsSpan(index).StartsWith(typed, StringComparison.OrdinalIgnoreCase))
                return true;

            int separator = text.AsSpan(index).IndexOfAny(_rules.WordSeparators);
            if (separator < 0)
                return false;

            index += separator;
        }
    }

    private sealed class State
    {
        public List<CompletionSuggestion> Suggestions { get; } = [];

        public bool NeedsServer { get; set; }
    }
}
