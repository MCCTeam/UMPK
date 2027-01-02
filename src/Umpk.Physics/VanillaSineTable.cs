namespace Umpk.Physics;

/// <summary>How an angle selects an entry of the sine table.</summary>
internal enum SineIndex
{
    /// <summary>Protocols through 773: a single-precision index, cut to an integer.</summary>
    Single,

    /// <summary>Protocols 774 through 777: a double-precision index, cut to an integer.</summary>
    Double,

    /// <summary>Protocols 778+: a double-precision index, rounded, and the same size for an angle and its negative.</summary>
    Rounded,
}

/// <summary>The game's table of 65536 sines. Movement and look directions read it, so an exact sine differs from the game by up to 0.0001.</summary>
internal static class VanillaSineTable
{
    private const double Scale = 10430.378350470453;
    private const double QuarterTurn = 16384.0;

    private static readonly float[] Values = Create();

    public static SineIndex IndexFor(int protocol) => protocol switch
    {
        < 774 => SineIndex.Single,
        < 778 => SineIndex.Double,
        _ => SineIndex.Rounded,
    };

    public static (float Sin, float Cos) SinCos(float radians, SineIndex index)
    {
        switch (index)
        {
            case SineIndex.Single:
                float single = radians * (float)Scale;
                return (At(JavaInt(single)), At(JavaInt(single + (float)QuarterTurn)));
            case SineIndex.Double:
                double exact = radians * Scale;
                return (At(JavaLong(exact)), At(JavaLong(exact + QuarterTurn)));
            default:
                double size = Math.Abs(radians * Scale);
                float sine = At(JavaLong(size + 0.5));
                return (radians >= 0F ? sine : -sine, At(JavaLong(size + QuarterTurn + 0.5)));
        }
    }

    private static float At(long index) => Values[(int)(index & 65535)];

    private static int JavaInt(float value)
        => float.IsNaN(value) ? 0 : value >= 2147483648.0F ? int.MaxValue : value <= -2147483648.0F ? int.MinValue : (int)value;

    private static long JavaLong(double value)
        => double.IsNaN(value) ? 0 : value >= 9223372036854775808.0 ? long.MaxValue : value <= -9223372036854775808.0 ? long.MinValue : (long)value;

    private static float[] Create()
    {
        var values = new float[65536];
        for (int index = 0; index < values.Length; index++)
            values[index] = (float)Math.Sin(index * Math.PI * 2.0 / 65536.0);
        return values;
    }
}
