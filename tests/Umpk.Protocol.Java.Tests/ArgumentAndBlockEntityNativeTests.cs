using System.Buffers;
using System.Text.Json;
using Umpk.Data.Java;
using Umpk.Game.Registries;
using Umpk.Geometry;
using Umpk.Nbt;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Umpk.Protocol.Java.Tests.Support;
using Umpk.TestKit;
using Umpk.Text;
using Xunit;

namespace Umpk.Protocol.Java.Tests;

/// <summary>Numeric translation arguments, object contents and the types of block entities against frames that vanilla's own codecs wrote (<c>Fixtures/ArgumentsAndBlockEntities.native.json</c>).</summary>
public sealed class ArgumentAndBlockEntityNativeTests
{
    private static readonly Lazy<Dictionary<string, (string Text, byte[] Body)>> Cases = new(ReadCases);

    public static TheoryData<int, string> ChatCases()
    {
        var data = new TheoryData<int, string>();
        foreach (int protocol in new[] { 777, 778, 779 })
            foreach (string name in new[] { "one-int", "ints", "bytes", "longs", "reals", "mixed" })
                data.Add(protocol, name);

        return data;
    }

    [Theory]
    [MemberData(nameof(ChatCases))]
    public void Arguments_Keep_Their_Number_Type(int protocol, string name)
    {
        (string text, byte[] body) = Cases.Value[name];

        var packet = Assert.IsType<ClientboundSystemChatPacket>(Decode(protocol, "minecraft:system_chat", body));
        byte[] again = Encode(protocol, "minecraft:system_chat", packet);

        // The members of a compound have no order on the wire, and vanilla writes "with" first.
        Assert.Equal(body.Length, again.Length);
        Assert.True(Arguments(body).Equals(Arguments(again)));
        IReadOnlyList<Component> args = Assert.IsType<TranslatableContent>(packet.Content.Content).Args;
        string[] expected = name == "mixed" ? ["3", "x", "y", "-300"] : text.Trim('[', ']').Split(", ");
        Assert.Equal(expected, args.Select(static arg => arg.ToPlainText()));
        Assert.Equal(name == "mixed" ? 2 : expected.Length, args.Count(static arg => arg.Content is TextContent { Number: not null }));
    }

    [Theory]
    [InlineData(777, "sprite")]
    [InlineData(777, "sprite-of-atlas")]
    [InlineData(777, "player-head")]
    [InlineData(778, "sprite")]
    [InlineData(778, "sprite-of-atlas")]
    [InlineData(778, "player-head")]
    [InlineData(779, "sprite")]
    [InlineData(779, "sprite-of-atlas")]
    [InlineData(779, "player-head")]
    public void Object_Contents_And_The_Shadow_Color_Survive(int protocol, string name)
    {
        (string text, byte[] body) = Cases.Value[name];

        Component content = Assert.IsType<ClientboundSystemChatPacket>(Decode(protocol, "minecraft:system_chat", body)).Content;
        byte[] again = Encode(protocol, "minecraft:system_chat", new ClientboundSystemChatPacket(content, false));

        Assert.Equal(text, content.ToPlainText());
        Assert.Equal(name == "sprite" ? unchecked((int)0x80FF4000) : null, content.Style.ShadowColor);
        Assert.Equal(body.Length, again.Length);
        Assert.True(Root(body).Equals(Root(again)));
    }

    [Theory]
    [InlineData(777)]
    [InlineData(778)]
    [InlineData(779)]
    public void The_Block_Entity_Packet_Names_Its_Type(int protocol)
    {
        byte[] body = Cases.Value["block-entity"].Body;

        var packet = Assert.IsType<ClientboundBlockEntityDataPacket>(Decode(protocol, "minecraft:block_entity_data", body));

        Assert.Equal(Identifier.Minecraft("barrel"), TypeName(protocol, packet.BlockEntityType));
        Assert.Equal("box", Assert.IsType<NbtCompound>(packet.Nbt).GetString("custom_name"));
        Assert.Equal(body, Encode(protocol, "minecraft:block_entity_data", packet));
    }

    [Theory]
    [InlineData(777, "chunk-block-entities-26.3")]
    [InlineData(778, "chunk-block-entities-26.4")]
    [InlineData(779, "chunk-block-entities-26.4")]
    public void A_Chunk_Keeps_The_Type_Of_A_Block_Entity_Without_Data(int protocol, string name)
    {
        byte[] body = Cases.Value[name].Body;

        var packet = Assert.IsType<ClientboundLevelChunkPacket>(Decode(protocol, "minecraft:level_chunk_with_light", body));

        Assert.Equal(2, packet.BlockEntities.Count);
        Assert.Equal(Identifier.Minecraft("bell"), TypeName(protocol, packet.BlockEntities[0].BlockEntityType));
        Assert.Equal(new BlockPos(53, -60, -57), packet.BlockEntities[0].Position);
        Assert.Empty(Assert.IsType<NbtCompound>(packet.BlockEntities[0].Nbt));
        Assert.Equal(Identifier.Minecraft("barrel"), TypeName(protocol, packet.BlockEntities[1].BlockEntityType));
        Assert.Equal(new BlockPos(63, 300, -64), packet.BlockEntities[1].Position);
        Assert.Equal("box", Assert.IsType<NbtCompound>(packet.BlockEntities[1].Nbt).GetString("custom_name"));
        Assert.Equal(body, Encode(protocol, "minecraft:level_chunk_with_light", packet));
    }

    private static NbtCompound Root(byte[] body)
    {
        var reader = new PacketReader(body);
        return Assert.IsType<NbtCompound>(reader.ReadNbt(NbtWireFormat.JavaRootTagOrString));
    }

    private static NbtTag Arguments(byte[] body)
    {
        NbtCompound root = Root(body);
        Assert.Equal("umpk.vector", root.GetString("translate"));
        Assert.True(root.TryGet("with", out NbtTag? with));
        return with;
    }

    private static Identifier TypeName(int protocol, int? type)
    {
        Assert.True(JavaGameData.Registries(protocol).TryGetRegistry(Identifier.Minecraft("block_entity_type"), out IRegistry types));
        Assert.True(types.TryGetKey(Assert.NotNull(type), out Identifier name));
        return name;
    }

    private static object Decode(int protocol, string packet, byte[] body) =>
        BoundCodec.At(protocol, PacketFlow.Clientbound, packet).Decode(body, Context(protocol));

    private static byte[] Encode(int protocol, string id, object packet)
    {
        var buffer = new ArrayBufferWriter<byte>();
        var writer = new PacketWriter(buffer);
        BoundCodec.At(protocol, PacketFlow.Clientbound, id).Encode(ref writer, packet, Context(protocol));
        return buffer.WrittenSpan.ToArray();
    }

    private static PacketCodecContext Context(int protocol) => new(JavaGameData.Registries(protocol), IConnectionCodecState.Empty);

    private static Dictionary<string, (string Text, byte[] Body)> ReadCases()
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(FixturePaths.RepoRoot(), "tests", "Umpk.Protocol.Java.Tests", "Fixtures", "ArgumentsAndBlockEntities.native.json")));
        return document.RootElement.GetProperty("cases").EnumerateArray().ToDictionary(
            static row => row.GetProperty("name").GetString()!,
            static row => (row.GetProperty("text").GetString()!, Convert.FromHexString(row.GetProperty("body_hex").GetString()!)),
            StringComparer.Ordinal);
    }
}
