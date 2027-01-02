using System.Globalization;
using System.Text;
using Umpk.Text.Serialization;

namespace Umpk.Protocol.Java.Codecs;

/// <summary>Plain text in the JSON component form the 1.8 server reads for sign lines and for the pages of a book that is being signed.</summary>
internal static class LegacyTextJson
{
    /// <summary>Writes an unstyled text as the vanilla 1.8 client does: one JSON string, with Gson's HTML-safe escapes.</summary>
    internal static string FromPlain(string text)
    {
        var json = new StringBuilder(text.Length + 2).Append('"');
        foreach (char c in text)
            _ = c switch
            {
                '"' => json.Append("\\\""),
                '\\' => json.Append("\\\\"),
                '\t' => json.Append("\\t"),
                '\b' => json.Append("\\b"),
                '\n' => json.Append("\\n"),
                '\r' => json.Append("\\r"),
                '\f' => json.Append("\\f"),
                < ' ' or '<' or '>' or '&' or '=' or '\'' or '\u2028' or '\u2029' => json.Append(CultureInfo.InvariantCulture, $"\\u{(int)c:x4}"),
                _ => json.Append(c),
            };

        return json.Append('"').ToString();
    }

    /// <summary>Reads a JSON component as its plain text. Styles have no place in the plain form and are dropped.</summary>
    /// <exception cref="ProtocolViolationException">The text is not a JSON component.</exception>
    internal static string ToPlain(string json)
    {
        try
        {
            return ComponentJson.Parse(json, ComponentWireEra.Legacy).ToPlainText();
        }
        catch (ComponentFormatException ex)
        {
            throw new ProtocolViolationException("The text is not a JSON component.", ex);
        }
    }
}
