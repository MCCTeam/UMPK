using System.Buffers;
using System.Text.Json;
using Umpk.Data.Java;
using Umpk.Game.Items.Components;
using Umpk.Protocol.Java.Codecs;
using Umpk.TestKit;
using Xunit;

namespace Umpk.Protocol.Java.Tests.Item;

/// <summary>Lore with numeric translation arguments against the component hashes that vanilla's own codecs gave (<c>Fixtures/LoreArguments.native.json</c>).</summary>
public sealed class LoreArgumentNativeTests
{
    private static readonly Lazy<JsonElement> Fixture = new(ReadFixture);

    public static TheoryData<int, string> Hashed() => Rows(static row => row.TryGetProperty("hash", out _));

    public static TheoryData<int, string> Rejected() => Rows(static row => row.TryGetProperty("rejected", out _));

    [Theory]
    [MemberData(nameof(Hashed))]
    public void Lore_Hashes_As_Vanilla_Hashes_It(int protocol, string name)
    {
        JsonElement row = Row(name);
        byte[] wire = Convert.FromHexString(row.GetProperty("lore_hex").GetString()!);
        PacketCodecContext context = Context(protocol);

        LoreComponent lore = Decode(wire, context);

        Assert.True(ItemComponentCodecs.IsLoreIdentityComplete(lore));
        Assert.Equal(row.GetProperty("hash").GetInt32(), ItemComponentCodecs.Lore.Hash(new HashOps { WritesHoverCountOfOne = protocol < 775 }, lore, context));
        Assert.Equal(wire, Encode(lore, context));
    }

    /// <summary>The model alone keeps the number types, so a copy without its received bytes hashes the same.</summary>
    [Theory]
    [InlineData("byte")]
    [InlineData("bytes")]
    [InlineData("short")]
    [InlineData("ints")]
    [InlineData("long")]
    [InlineData("float")]
    [InlineData("doubles")]
    [InlineData("number-string-and-component")]
    [InlineData("argument-of-an-argument")]
    [InlineData("child")]
    [InlineData("hovered-text")]
    [InlineData("byte-array")]
    [InlineData("long-array")]
    public void The_Text_Model_Keeps_What_The_Hash_Needs(string name)
    {
        JsonElement row = Row(name);
        PacketCodecContext context = Context(779);
        LoreComponent lore = Decode(Convert.FromHexString(row.GetProperty("lore_hex").GetString()!), context);

        var copy = new LoreComponent([.. lore.Lines.Select(static line => line with { })]);

        Assert.Equal(row.GetProperty("hash").GetInt32(), ItemComponentCodecs.Lore.Hash(new HashOps(), copy, context));
    }

    [Theory]
    [MemberData(nameof(Rejected))]
    public void A_Number_In_Place_Of_A_Text_Has_No_Hash(int protocol, string name)
    {
        PacketCodecContext context = Context(protocol);
        LoreComponent lore = Decode(Convert.FromHexString(Row(name).GetProperty("lore_hex").GetString()!), context);

        Assert.False(ItemComponentCodecs.IsLoreIdentityComplete(lore));
        Assert.Throws<ComponentHashUnavailableException>(() => ItemComponentCodecs.Lore.Hash(new HashOps(), lore, context));
    }

    [Fact]
    public void Lines_Are_Equal_Exactly_When_Vanilla_Calls_Them_Equal()
    {
        PacketCodecContext context = Context(779);
        foreach (JsonElement pair in Fixture.Value.GetProperty("equality").EnumerateArray())
        {
            LoreComponent first = Decode(Convert.FromHexString(Row(pair.GetProperty("first").GetString()!).GetProperty("lore_hex").GetString()!), context);
            LoreComponent second = Decode(Convert.FromHexString(Row(pair.GetProperty("second").GetString()!).GetProperty("lore_hex").GetString()!), context);

            Assert.Equal(pair.GetProperty("equal").GetBoolean(), first.Lines.SequenceEqual(second.Lines));
        }
    }

    private static JsonElement ReadFixture()
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(FixturePaths.RepoRoot(), "tests", "Umpk.Protocol.Java.Tests", "Fixtures", "LoreArguments.native.json")));
        return document.RootElement.Clone();
    }

    private static TheoryData<int, string> Rows(Func<JsonElement, bool> select)
    {
        var data = new TheoryData<int, string>();
        foreach (int protocol in new[] { 770, 774, 777, 778, 779 })
            foreach (JsonElement row in Fixture.Value.GetProperty("rows").EnumerateArray().Where(select))
                data.Add(protocol, row.GetProperty("name").GetString()!);

        return data;
    }

    private static JsonElement Row(string name) =>
        Fixture.Value.GetProperty("rows").EnumerateArray().Single(row => row.GetProperty("name").GetString() == name);

    private static PacketCodecContext Context(int protocol) => new(JavaGameData.Registries(protocol), IConnectionCodecState.Empty);

    private static LoreComponent Decode(byte[] wire, PacketCodecContext context)
    {
        var reader = new PacketReader(wire);
        LoreComponent lore = Assert.IsType<LoreComponent>(ItemComponentCodecs.Lore.Decode(ref reader, context));
        Assert.Equal(0, reader.Remaining);
        return lore;
    }

    private static byte[] Encode(LoreComponent lore, PacketCodecContext context)
    {
        var output = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(output);
        ItemComponentCodecs.Lore.Encode(ref writer, lore, context);
        return output.WrittenSpan.ToArray();
    }
}
