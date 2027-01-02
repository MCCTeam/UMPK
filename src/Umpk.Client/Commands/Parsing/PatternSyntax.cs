using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Umpk.Client.Commands.Parsing;

/// <summary>Matches <c>minecraft:pattern</c> arguments. The server supplies these as Java regular expressions, so a pattern that .NET reads differently is rejected and the matching time is limited.</summary>
internal sealed class PatternSyntax
{
    // All patterns of one parse together get this much time.
    private TimeSpan _remainingTime = TimeSpan.FromMilliseconds(250);

    public bool Skip(ref CommandReader reader, string pattern)
    {
        if (_remainingTime <= TimeSpan.Zero || UsesJavaCharacterClass(pattern))
            return false;

        long start = Stopwatch.GetTimestamp();
        try
        {
            // Java anchors the match to the argument, not to the command, so the pattern sees only the remaining text.
            Match match = Regex.Match(reader.Remaining.ToString(), @"\A(?:" + pattern + ")", RegexOptions.CultureInvariant, _remainingTime);

            // \d, \w, \s and \b cover only ASCII in Java.
            if (!match.Success || (pattern.Contains('\\') && !System.Text.Ascii.IsValid(match.ValueSpan)))
                return false;

            reader.Cursor += match.Length;
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
        finally
        {
            _remainingTime -= Stopwatch.GetElapsedTime(start);
        }
    }

    // Java nests classes ([a-z[0-9]]) and intersects them ([a-z&&[^b]]). .NET gives the same text another meaning without an error.
    private static bool UsesJavaCharacterClass(string pattern)
    {
        bool inClass = false;
        for (int i = 0; i < pattern.Length; i++)
        {
            switch (pattern[i])
            {
                case '\\':
                    i++;
                    break;

                case '[' when inClass:
                    return true;

                case '[':
                    inClass = true;
                    break;

                case ']':
                    inClass = false;
                    break;

                case '&' when inClass && i + 1 < pattern.Length && pattern[i + 1] == '&':
                    return true;
            }
        }

        return false;
    }
}
