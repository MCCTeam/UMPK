using System.Collections.Immutable;
using Umpk.Commands;

namespace Umpk.Client.Commands;

/// <summary>Joins the completions of several sources with the rules of Brigadier's <c>Suggestions.merge</c>: every suggestion is widened to the common range, equal ones are offered once, and the order ignores case.</summary>
internal static class CompletionMerge
{
    public static CompletionResult Merge(string input, params ReadOnlySpan<CompletionResult> results)
    {
        var all = new List<CompletionSuggestion>();
        foreach (CompletionResult result in results)
            if (!result.Suggestions.IsDefaultOrEmpty)
                all.AddRange(result.Suggestions);

        if (all.Count == 0)
            return CompletionResult.Empty;

        int start = all.Min(static suggestion => suggestion.StartIndex);
        int end = all.Max(static suggestion => suggestion.EndIndex);
        ImmutableArray<CompletionSuggestion> merged =
        [
            .. all
                .Select(suggestion => Widen(suggestion, input, start, end))
                .GroupBy(static suggestion => suggestion.Text, StringComparer.Ordinal)
                .Select(static same => same.FirstOrDefault(static suggestion => suggestion.Tooltip is not null, same.First()))
                .OrderBy(static suggestion => suggestion.Text, Comparer<string>.Create(CompareIgnoringCase)),
        ];
        return new CompletionResult(start, end, merged);
    }

    private static CompletionSuggestion Widen(CompletionSuggestion suggestion, string input, int start, int end) => new(
        string.Concat(Slice(input, start, suggestion.StartIndex), suggestion.Text, Slice(input, suggestion.EndIndex, end)), start, end, suggestion.Tooltip);

    // A server chooses its range freely, so it can lie outside the input.
    private static ReadOnlySpan<char> Slice(string input, int start, int end)
    {
        int from = Math.Clamp(start, 0, input.Length);
        return input.AsSpan(from, Math.Clamp(end, from, input.Length) - from);
    }

    // Java's String.compareToIgnoreCase. .NET's ordinal comparison folds to upper case only and puts '_' after the letters.
    private static int CompareIgnoringCase(string left, string right)
    {
        for (int i = 0; i < Math.Min(left.Length, right.Length); i++)
        {
            int difference = char.ToLowerInvariant(char.ToUpperInvariant(left[i])) - char.ToLowerInvariant(char.ToUpperInvariant(right[i]));
            if (difference != 0)
                return difference;
        }

        return left.Length - right.Length;
    }
}
