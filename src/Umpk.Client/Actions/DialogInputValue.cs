using System.Globalization;
using System.Text;
using Umpk.Game.Dialogs;
using Umpk.Nbt;

namespace Umpk.Client.Actions;

/// <summary>The value of one dialog input in the two forms that vanilla's input controls give it.</summary>
/// <param name="Tag">What a <c>dynamic/custom</c> action sends.</param>
/// <param name="Substitution">What a <c>dynamic/run_command</c> template inserts.</param>
internal readonly record struct DialogInputValue(NbtTag Tag, string Substitution)
{
    /// <summary>Reads <paramref name="text"/> as a value of <paramref name="input"/>.</summary>
    /// <exception cref="ArgumentException">The control of this input cannot hold the value.</exception>
    public static DialogInputValue For(DialogInput input, string text)
    {
        switch (input.Kind)
        {
            case DialogInputKind.Boolean:
                bool selected = text == input.OnTrue || (text != input.OnFalse && (bool.TryParse(text, out bool parsed) ? parsed : throw Invalid(input, text)));
                return new DialogInputValue(new NbtByte(selected), selected ? input.OnTrue : input.OnFalse);

            case DialogInputKind.NumberRange:
                if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) || !float.IsFinite(number))
                    throw Invalid(input, text);

                return new DialogInputValue(new NbtFloat(number), Print(number));

            case DialogInputKind.SingleOption:
                return new DialogInputValue(new NbtString(text), text);

            default:
                return FromText(text);
        }
    }

    /// <summary>The value of a text field.</summary>
    public static DialogInputValue FromText(string text) => new(new NbtString(text), Escape(text));

    private static ArgumentException Invalid(DialogInput input, string text) =>
        new($"The dialog input '{input.Key}' of kind {input.Kind} cannot hold the value '{text}'.");

    // A whole number that fits an int has no fraction. Any other number has the form of Java's Float.toString: the shortest digits, with an exponent below 0.001 and from 10,000,000.
    private static string Print(float number)
    {
        int whole = int.CreateSaturating(number);
        if (whole == number)
            return whole.ToString(CultureInfo.InvariantCulture);

        double shortest = double.Parse(number.ToString("R", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        return shortest.ToString(Math.Abs(number) is >= 1e-3f and < 1e7f ? "0.0########" : "0.0########E0", CultureInfo.InvariantCulture);
    }

    // StringTag.escapeWithoutQuotes: the text can stand inside a quoted SNBT string of either kind.
    private static string Escape(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (char c in text)
            _ = c switch
            {
                '"' or '\'' or '\\' => builder.Append('\\').Append(c),
                '\b' => builder.Append("\\b"),
                '\t' => builder.Append("\\t"),
                '\n' => builder.Append("\\n"),
                '\f' => builder.Append("\\f"),
                '\r' => builder.Append("\\r"),
                < ' ' => builder.Append(CultureInfo.InvariantCulture, $"\\x{(int)c:X2}"),
                _ => builder.Append(c),
            };

        return builder.ToString();
    }
}
