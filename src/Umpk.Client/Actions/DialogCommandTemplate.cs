using System.Text;

namespace Umpk.Client.Actions;

/// <summary>The command of a <c>dynamic/run_command</c> dialog action, in which <c>$(key)</c> stands for the value of an input.</summary>
internal static class DialogCommandTemplate
{
    /// <summary>Inserts the input values. Returns null for a template that vanilla rejects: one without a variable, with an unclosed one, or with a name that is not made of letters, digits and underscores.</summary>
    /// <param name="template">The template.</param>
    /// <param name="valueOf">Gives the text of a variable. A variable that names no input stands for nothing.</param>
    public static string? Expand(string template, Func<string, string?> valueOf)
    {
        var command = new StringBuilder(template.Length);
        int copied = 0;
        for (int start = template.IndexOf("$(", StringComparison.Ordinal); start >= 0; start = template.IndexOf("$(", copied, StringComparison.Ordinal))
        {
            int end = template.IndexOf(')', start);
            if (end < 0)
                return null;

            string name = template[(start + 2)..end];
            if (!name.All(static c => char.IsLetterOrDigit(c) || c == '_'))
                return null;

            command.Append(template, copied, start - copied).Append(valueOf(name));
            copied = end + 1;
        }

        return copied == 0 ? null : command.Append(template, copied, template.Length - copied).ToString();
    }
}
