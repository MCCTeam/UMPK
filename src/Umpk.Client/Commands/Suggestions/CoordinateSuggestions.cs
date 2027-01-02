using System.Globalization;
using Umpk.Client.Commands.Parsing;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Client.Commands.Suggestions;

/// <summary>Suggests the parts of a position that are still missing, from the block at the crosshair or else relative ones.</summary>
internal static class CoordinateSuggestions
{
    /// <param name="buffer">The suggestions, from the start of the argument.</param>
    /// <param name="argument">The coordinate argument.</param>
    /// <param name="parser">The parser, which has to accept the completed position.</param>
    /// <param name="session">The session, or null without one.</param>
    public static void Add(SuggestionBuffer buffer, CommandArgumentData argument, ArgumentSyntax parser, SuggestionSession? session)
    {
        bool isHorizontal = argument.ParserName is "minecraft:column_pos" or "minecraft:vec2";
        string[] target = Target(buffer, argument.ParserName is "minecraft:block_pos" or "minecraft:column_pos", session);
        string[] missing = isHorizontal ? [target[0], target[2]] : target;

        // Java's split drops the empty parts at the end, and a lone space has no parts at all.
        string[] typed = buffer.Remaining.Split(' ');
        int count = Array.FindLastIndex(typed, static part => part.Length > 0) + 1;
        if (count >= missing.Length || (count == 0 && buffer.Remaining.Length > 0))
            return;

        string[] parts = [.. typed.Take(count), .. missing.Skip(count)];
        var reader = new CommandReader(string.Join(' ', parts), 0);
        if (parser.Skip(ref reader, argument))
            buffer.AddMatching(Enumerable.Range(count + 1, parts.Length - count).Select(length => string.Join(' ', parts.Take(length))));
    }

    private static string[] Target(SuggestionBuffer buffer, bool whole, SuggestionSession? session)
    {
        if (buffer.Remaining.StartsWith('^'))
            return ["^", "^", "^"];

        if (session?.SelectedBlock is not { } hit)
            return ["~", "~", "~"];

        return whole
            ? [Print(hit.BlockPos.X), Print(hit.BlockPos.Y), Print(hit.BlockPos.Z)]
            : [Print(hit.Point.X), Print(hit.Point.Y), Print(hit.Point.Z)];
    }

    private static string Print(int value) => value.ToString(CultureInfo.InvariantCulture);

    // Java's %.2f rounds the shortest decimal form of the value half up.
    private static string Print(double value) =>
        Math.Round(decimal.Parse(value.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture), 2, MidpointRounding.AwayFromZero)
            .ToString("F2", CultureInfo.InvariantCulture);
}
