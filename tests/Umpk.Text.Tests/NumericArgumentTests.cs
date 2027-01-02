using Umpk.Nbt;
using Umpk.Text.Serialization;
using Xunit;

namespace Umpk.Text.Tests;

/// <summary>Numeric translation arguments keep their number type on the wire, as vanilla's <c>TranslatableContents.ARG_CODEC</c> does.</summary>
public sealed class NumericArgumentTests
{
    private static NbtCompound Translation(NbtTag with)
    {
        var tag = new NbtCompound();
        tag.PutString("translate", "commands.time.set");
        tag.Put("with", with);
        return tag;
    }

    private static NbtList List(params NbtTag[] tags)
    {
        var list = new NbtList();
        foreach (NbtTag tag in tags)
            list.Add(tag);

        return list;
    }

    public static TheoryData<NbtNumeric, string> Numbers => new()
    {
        { new NbtByte(1), "1" },
        { new NbtShort(-300), "-300" },
        { new NbtInt(1000), "1000" },
        { new NbtLong(9007199254740993), "9007199254740993" },
        { new NbtFloat(0.1f), "0.1" },
        { new NbtFloat(3.4028235E38f), "3.4028235E38" },
        { new NbtDouble(5), "5.0" },
        { new NbtDouble(-12.5), "-12.5" },
        { new NbtDouble(0), "0.0" },
        { new NbtDouble(0.001), "0.001" },
        { new NbtDouble(0.00025), "2.5E-4" },
        { new NbtDouble(1234567), "1234567.0" },
        { new NbtDouble(9999999.5), "9999999.5" },
        { new NbtDouble(10000000), "1.0E7" },
        { new NbtDouble(1.5E300), "1.5E300" },
        { new NbtDouble(double.NegativeInfinity), "-Infinity" },
        { new NbtDouble(double.NaN), "NaN" },
    };

    [Theory]
    [MemberData(nameof(Numbers))]
    public void A_Number_Keeps_Its_Type_And_Shows_Javas_Text(NbtNumeric number, string text)
    {
        NbtCompound wire = Translation(List(number, new NbtString("x")));

        Component decoded = ComponentNbt.From(wire);

        var content = Assert.IsType<TranslatableContent>(decoded.Content);
        var argument = Assert.IsType<TextContent>(content.Args[0].Content);
        Assert.Equal(text, argument.Text);
        Assert.Equal(number, argument.Number);
        Assert.Null(Assert.IsType<TextContent>(content.Args[1].Content).Number);
        Assert.Equal(wire, ComponentNbt.To(decoded));
    }

    [Fact]
    public void Before_1_21_5_Arguments_Of_One_Integer_Type_Travel_As_An_Array()
    {
        NbtTag[] arrays = [new NbtByteArray([1, -2]), new NbtIntArray([5, 1000]), new NbtLongArray([7, long.MinValue])];
        string[][] texts = [["1", "-2"], ["5", "1000"], ["7", "-9223372036854775808"]];
        for (int i = 0; i < arrays.Length; i++)
        {
            NbtCompound wire = Translation(arrays[i]);

            Component decoded = ComponentNbt.From(wire, ComponentWireEra.Legacy);

            Assert.Equal(texts[i], Assert.IsType<TranslatableContent>(decoded.Content).Args.Select(static arg => arg.ToPlainText()));
            Assert.Equal(wire, ComponentNbt.To(decoded, ComponentWireEra.Legacy));
        }
    }

    [Fact]
    public void From_1_21_5_Arguments_Of_One_Integer_Type_Travel_As_A_List()
    {
        NbtCompound wire = Translation(List(new NbtInt(5), new NbtInt(1000)));

        Assert.Equal(wire, ComponentNbt.To(ComponentNbt.From(wire)));
    }

    [Fact]
    public void Mixed_Arguments_Stay_A_List_On_Both_Wire_Forms()
    {
        NbtCompound wire = Translation(List(new NbtInt(5), new NbtString("x")));

        foreach (ComponentWireEra era in new[] { ComponentWireEra.Legacy, ComponentWireEra.Modern })
            Assert.Equal(wire, ComponentNbt.To(ComponentNbt.From(wire, era), era));

    }

    /// <summary>Vanilla accepts a bare number only as an argument, so a number elsewhere is written as its text.</summary>
    [Fact]
    public void A_Number_Outside_The_Arguments_Is_Written_As_Text()
    {
        var number = new Component(TextContent.FromNumber(new NbtInt(5)));

        Assert.Equal(new NbtString("5"), ComponentNbt.To(number));
    }
}
