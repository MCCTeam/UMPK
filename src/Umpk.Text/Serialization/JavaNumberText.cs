using System.Globalization;
using Umpk.Nbt;

namespace Umpk.Text.Serialization;

/// <summary>The text that vanilla shows for a numeric translation argument: the result of Java's <c>toString()</c> on the boxed number.</summary>
internal static class JavaNumberText
{
    public static string Format(NbtNumeric number) => number switch
    {
        NbtFloat f => FormatReal(f.Value, f.Value.ToString("R", CultureInfo.InvariantCulture)),
        NbtDouble d => FormatReal(d.Value, d.Value.ToString("R", CultureInfo.InvariantCulture)),
        _ => number.AsLong.ToString(CultureInfo.InvariantCulture),
    };

    // Java writes a real number in plain form only from 10^-3 up to 10^7 and always keeps one digit after the decimal point.
    private static string FormatReal(double value, string shortest)
    {
        if (double.IsNaN(value))
            return "NaN";

        string sign = double.IsNegative(value) ? "-" : string.Empty;
        if (double.IsInfinity(value))
            return sign + "Infinity";

        if (value == 0)
            return sign + "0.0";

        string mantissa = shortest.TrimStart('-');
        int exponent = 0;
        int marker = mantissa.IndexOf('E', StringComparison.Ordinal);
        if (marker >= 0)
        {
            exponent = int.Parse(mantissa.AsSpan(marker + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            mantissa = mantissa[..marker];
        }

        int point = mantissa.IndexOf('.', StringComparison.Ordinal);
        int wholeDigits = point < 0 ? mantissa.Length : point;
        string padded = mantissa.Replace(".", string.Empty, StringComparison.Ordinal);
        string digits = padded.TrimStart('0');
        exponent += wholeDigits - (padded.Length - digits.Length) - 1;
        digits = digits.TrimEnd('0');

        if (exponent is < -3 or >= 7)
            return $"{sign}{digits[0]}.{Fraction(digits[1..])}E{exponent.ToString(CultureInfo.InvariantCulture)}";

        if (exponent < 0)
            return $"{sign}0.{new string('0', -exponent - 1)}{digits}";

        string whole = digits.PadRight(exponent + 1, '0');
        return $"{sign}{whole[..(exponent + 1)]}.{Fraction(whole[(exponent + 1)..])}";
    }

    private static string Fraction(string digits) => digits.Length == 0 ? "0" : digits;
}
