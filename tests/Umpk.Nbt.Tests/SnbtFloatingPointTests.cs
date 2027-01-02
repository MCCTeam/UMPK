using Umpk.Nbt.Snbt;
using Xunit;

namespace Umpk.Nbt.Tests;

/// <summary>The text of float and double tags. The expected texts are what <c>StringTagVisitor</c> of the 26.4.1 server wrote for the same bits.</summary>
public class SnbtFloatingPointTests
{
    [Theory]
    [InlineData(0x00000000u, "0.0f")]
    [InlineData(0x80000000u, "0.0f")]
    [InlineData(0x3F800000u, "1.0f")]
    [InlineData(0xBF800000u, "-1.0f")]
    [InlineData(0x3DCCCCCDu, "0.1f")]
    [InlineData(0x3A83126Fu, "0.001f")]
    [InlineData(0x3A831219u, "9.9999E-4f")]
    [InlineData(0x3A6BEDFAu, "9.0E-4f")]
    [InlineData(0x38D1B717u, "1.0E-4f")]
    [InlineData(0xB751B717u, "-1.25E-5f")]
    [InlineData(0x4B18967Fu, "9999999.0f")]
    [InlineData(0x4B189680u, "1.0E7f")]
    [InlineData(0xCB3C614Eu, "-1.2345678E7f")]
    [InlineData(0x4CBEBC20u, "1.0E8f")]
    [InlineData(0x501502F9u, "1.0E10f")]
    [InlineData(0x58635FA9u, "1.0E15f")]
    [InlineData(0x5A0E1BCAu, "1.0E16f")]
    [InlineData(0x7F7FFFFFu, "3.4028235E38f")]
    [InlineData(0x00800000u, "1.1754944E-38f")]
    [InlineData(0x00000001u, "1.4E-45f")]
    [InlineData(0x00000002u, "2.8E-45f")]
    [InlineData(0x00000003u, "4.2E-45f")]
    [InlineData(0x3B03126Fu, "0.002f")]
    [InlineData(0x3CA3D70Au, "0.02f")]
    [InlineData(0x63E3F419u, "8.41E21f")]
    [InlineData(0x4EEE6B28u, "2.0E9f")]
    [InlineData(0x4B800000u, "1.6777216E7f")]
    [InlineData(0x4C000000u, "3.3554432E7f")]
    [InlineData(0x3A83126Eu, "9.999999E-4f")]
    [InlineData(0x65A96816u, "1.0E23f")]
    [InlineData(0x7FC00000u, "NaNf")]
    [InlineData(0x7F800000u, "Infinityf")]
    [InlineData(0xFF800000u, "-Infinityf")]
    public void Float_PrintsAsVanilla(uint bits, string expected)
    {
        float value = BitConverter.UInt32BitsToSingle(bits);

        Assert.Equal(expected, SnbtPrinter.Print(new NbtFloat(value)));
        if (float.IsFinite(value))
            Assert.Equal(value, Assert.IsType<NbtFloat>(SnbtParser.ParseValue(expected)).Value);

    }

    [Theory]
    [InlineData(0x0000000000000000ul, "0.0d")]
    [InlineData(0x8000000000000000ul, "0.0d")]
    [InlineData(0x3FF0000000000000ul, "1.0d")]
    [InlineData(0xBFF0000000000000ul, "-1.0d")]
    [InlineData(0x3FB999999999999Aul, "0.1d")]
    [InlineData(0x3F50624DD2F1A9FCul, "0.001d")]
    [InlineData(0x3F50624DD2F1A9FBul, "9.999999999999998E-4d")]
    [InlineData(0x3F1A36E2EB1C432Dul, "1.0E-4d")]
    [InlineData(0xBEEA36E2EB1C432Dul, "-1.25E-5d")]
    [InlineData(0x416312CFE0000000ul, "9999999.0d")]
    [InlineData(0x416312CFFFFFFFFFul, "9999999.999999998d")]
    [InlineData(0x416312D000000000ul, "1.0E7d")]
    [InlineData(0xC1678C29C0000000ul, "-1.2345678E7d")]
    [InlineData(0x430C6BF526340000ul, "1.0E15d")]
    [InlineData(0x4341C37937E08000ul, "1.0E16d")]
    [InlineData(0x437B69B4BA630F35ul, "1.2345678901234568E17d")]
    [InlineData(0x444B1AE4D6E2EF50ul, "1.0E21d")]
    [InlineData(0x4480F0CF064DD592ul, "1.0E22d")]
    [InlineData(0x44B52D02C7E14AF6ul, "1.0E23d")]
    [InlineData(0x44C52D02C7E14AF6ul, "2.0E23d")]
    [InlineData(0x7FEFFFFFFFFFFFFFul, "1.7976931348623157E308d")]
    [InlineData(0x0010000000000000ul, "2.2250738585072014E-308d")]
    [InlineData(0x0000000000000001ul, "4.9E-324d")]
    [InlineData(0x0000000000000002ul, "9.9E-324d")]
    [InlineData(0x0000000000000003ul, "1.5E-323d")]
    [InlineData(0x0000000000000004ul, "2.0E-323d")]
    [InlineData(0x3F60624DD2F1A9FCul, "0.002d")]
    [InlineData(0x3F947AE147AE147Bul, "0.02d")]
    [InlineData(0x4340000000000000ul, "9.007199254740992E15d")]
    [InlineData(0x43E0000000000000ul, "9.223372036854776E18d")]
    [InlineData(0x4011666666666666ul, "4.35d")]
    [InlineData(0x000000000000002Dul, "2.2E-322d")]
    [InlineData(0x7FF8000000000000ul, "NaNd")]
    [InlineData(0x7FF0000000000000ul, "Infinityd")]
    [InlineData(0xFFF0000000000000ul, "-Infinityd")]
    public void Double_PrintsAsVanilla(ulong bits, string expected)
    {
        double value = BitConverter.UInt64BitsToDouble(bits);

        Assert.Equal(expected, SnbtPrinter.Print(new NbtDouble(value)));
        if (double.IsFinite(value))
            Assert.Equal(value, Assert.IsType<NbtDouble>(SnbtParser.ParseValue(expected)).Value);

    }
}
