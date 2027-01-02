using Umpk.Nbt;
using Umpk.Text;
using Umpk.Text.Serialization;
using Xunit;

namespace Umpk.Text.Tests;

/// <summary>The object contents of 1.21.9, the shadow color of 1.21.4 and the plain flag of 26.1, in the spelling that vanilla writes.</summary>
public sealed class PictureAndShadowTests
{
    [Fact]
    public void A_Sprite_Keeps_Its_Atlas_And_Fallback()
    {
        NbtCompound plain = Compound(("sprite", new NbtString("minecraft:block/stone")));
        NbtCompound full = Compound(("atlas", new NbtString("minecraft:items")), ("sprite", new NbtString("umpk:gem")), ("fallback", new NbtString("gem")));

        Component stone = RoundTrip(plain);
        Component gem = RoundTrip(full);

        Assert.Equal(new ObjectContent(new AtlasSpritePicture("minecraft:block/stone")), stone.Content);
        Assert.Equal("[block/stone]", stone.ToPlainText());
        Assert.Equal(new ObjectContent(new AtlasSpritePicture("umpk:gem", "minecraft:items"), Component.Text("gem")), gem.Content);
        Assert.Equal("gem", gem.ToPlainText());
        Assert.Equal("[umpk:gem@items]", ((ObjectContent)gem.Content).Picture.Description);
    }

    [Fact]
    public void A_Player_Head_Keeps_Its_Profile_And_Hat()
    {
        NbtCompound profile = Compound(("name", new NbtString("Steve")), ("id", new NbtIntArray([1, 2, 3, 4])));
        NbtCompound named = Compound(("player", profile), ("hat", new NbtByte(0)));
        NbtCompound unnamed = Compound(("player", Compound(("id", new NbtIntArray([1, 2, 3, 4])))));

        Component steve = RoundTrip(named);
        Component unknown = RoundTrip(unnamed);

        var head = Assert.IsType<PlayerHeadPicture>(Assert.IsType<ObjectContent>(steve.Content).Picture);
        Assert.False(head.Hat);
        Assert.Equal("[Steve head]", steve.ToPlainText());
        Assert.Equal("[unknown player head]", unknown.ToPlainText());
        Assert.True(Assert.IsType<PlayerHeadPicture>(Assert.IsType<ObjectContent>(unknown.Content).Picture).Hat);
        Assert.Equal("[Steve head]", new PlayerHeadPicture(new NbtString("Steve")).Description);
    }

    [Fact]
    public void A_Shadow_Color_Is_A_Number_Or_Four_Channels()
    {
        NbtCompound packed = Compound(("text", new NbtString("x")), ("shadow_color", new NbtInt(unchecked((int)0x80FF4000))));
        var channels = new NbtList { new NbtFloat(1f), new NbtFloat(0.25f), new NbtFloat(0f), new NbtFloat(0.5f) };

        Assert.Equal(unchecked((int)0x80FF4000), RoundTrip(packed).Style.ShadowColor);
        Assert.Equal(0x7FFF3F00, ComponentNbt.From(Compound(("text", new NbtString("x")), ("shadow_color", channels))).Style.ShadowColor);
        Assert.Throws<ComponentFormatException>(() => ComponentNbt.From(Compound(("text", new NbtString("x")), ("shadow_color", new NbtString("red")))));
    }

    // A list whose numbers all have one integer type arrives as an array tag, and vanilla reads every array tag as a list of numbers.
    [Fact]
    public void Whole_Shadow_Channels_May_Arrive_As_An_Array()
    {
        NbtTag[] channels = [new NbtIntArray([1, 0, 1, 1]), new NbtByteArray([1, 0, 1, 1]), new NbtLongArray([1, 0, 1, 1]), new NbtList { new NbtInt(1), new NbtInt(0), new NbtInt(1), new NbtInt(1) }];

        foreach (NbtTag tag in channels)
            Assert.Equal(unchecked((int)0xFFFF00FF), ComponentNbt.From(Compound(("text", new NbtString("x")), ("shadow_color", tag))).Style.ShadowColor);

        Assert.Equal(unchecked((int)0xFFFF00FF), ComponentJson.Parse("{\"text\":\"x\",\"shadow_color\":[1,0,1,1]}").Style.ShadowColor);
        Assert.Equal(0x7FFF3F00, ComponentJson.Parse("{\"text\":\"x\",\"shadow_color\":[1,0.25,0,0.5]}").Style.ShadowColor);
        Assert.Throws<ComponentFormatException>(() => ComponentNbt.From(Compound(("text", new NbtString("x")), ("shadow_color", new NbtIntArray([1, 0, 1])))));
        Assert.Throws<ComponentFormatException>(() => ComponentJson.Parse("{\"text\":\"x\",\"shadow_color\":[1,0,1,1,1]}"));
    }

    // Vanilla reads an entity UUID as a string or as four numbers in any list or array form.
    [Fact]
    public void A_Hovered_Entity_Id_May_Be_Four_Numbers()
    {
        var expected = new Guid("00000001-ffff-fffe-0000-000300000004");
        NbtTag[] ids = [new NbtIntArray([1, -2, 3, 4]), new NbtLongArray([1, -2, 3, 4]), new NbtByteArray([1, -2, 3, 4]), new NbtList { new NbtInt(1), new NbtInt(-2), new NbtInt(3), new NbtInt(4) }, new NbtString(expected.ToString())];

        foreach (NbtTag id in ids)
        {
            NbtCompound modern = Compound(("text", new NbtString("x")), ("hover_event", Compound(("action", new NbtString("show_entity")), ("id", new NbtString("minecraft:pig")), ("uuid", id))));
            NbtCompound legacy = Compound(("text", new NbtString("x")), ("hoverEvent", Compound(("action", new NbtString("show_entity")), ("contents", Compound(("type", new NbtString("minecraft:pig")), ("id", id))))));

            Assert.Equal(expected, Assert.IsType<HoverShowEntity>(ComponentNbt.From(modern).Style.HoverEvent).Id);
            Assert.Equal(expected, Assert.IsType<HoverShowEntity>(ComponentNbt.From(legacy, ComponentWireEra.Legacy).Style.HoverEvent).Id);
        }

        foreach (string json in new[]
        {
            "{\"text\":\"x\",\"hover_event\":{\"action\":\"show_entity\",\"id\":\"minecraft:pig\",\"uuid\":[1,-2,3,4]}}",
            "{\"text\":\"x\",\"hoverEvent\":{\"action\":\"show_entity\",\"contents\":{\"type\":\"minecraft:pig\",\"id\":[1,-2,3,4]}}}",
        })
            Assert.Equal(expected, Assert.IsType<HoverShowEntity>(ComponentJson.Parse(json).Style.HoverEvent).Id);
    }

    [Fact]
    public void A_Shadow_Color_Is_Inherited()
    {
        var child = new Style { Bold = true };

        Assert.Equal(5, child.ApplyTo(new Style { ShadowColor = 5 }).ShadowColor);
        Assert.False(new Style { ShadowColor = 0 }.IsEmpty);
    }

    [Fact]
    public void An_Nbt_Content_Keeps_The_Plain_Flag()
    {
        NbtCompound wire = Compound(("nbt", new NbtString("Items")), ("plain", new NbtByte(1)), ("storage", new NbtString("umpk:x")));

        Assert.True(Assert.IsType<NbtContent>(RoundTrip(wire).Content).Plain);
    }

    [Theory]
    [InlineData("{\"sprite\":\"minecraft:block/stone\"}")]
    [InlineData("{\"atlas\":\"minecraft:items\",\"sprite\":\"umpk:gem\",\"fallback\":{\"text\":\"gem\",\"color\":\"red\"}}")]
    [InlineData("{\"player\":{\"name\":\"Steve\",\"id\":[1,-2,3,4],\"properties\":[{\"name\":\"textures\",\"value\":\"e30=\"}]},\"hat\":false}")]
    [InlineData("{\"player\":\"Steve\"}")]
    [InlineData("{\"text\":\"x\",\"shadow_color\":-16777216}")]
    [InlineData("{\"nbt\":\"Items\",\"plain\":true,\"entity\":\"@s\"}")]
    [InlineData("{\"translate\":\"k\",\"fallback\":\"f\"}")]
    public void The_Json_Form_Is_Lossless(string json)
    {
        Component decoded = ComponentJson.Parse(json);

        Assert.Equal(json, ComponentJson.ToJsonString(decoded));
        Assert.Equal(decoded, ComponentNbt.From(ComponentNbt.To(decoded)));
    }

    [Fact]
    public void A_Visitor_Without_Object_Support_Gets_The_Stand_In()
    {
        IComponentContentVisitor<string> visitor = new TextVisitor();

        Assert.Equal("[block/stone]", new ObjectContent(new AtlasSpritePicture("minecraft:block/stone")).Accept(visitor));
        Assert.Equal("gem", new ObjectContent(new AtlasSpritePicture("umpk:gem"), Component.Text("gem")).Accept(visitor));
    }

    private static Component RoundTrip(NbtCompound wire)
    {
        Component decoded = ComponentNbt.From(wire);
        Assert.True(wire.Equals(ComponentNbt.To(decoded)));
        return decoded;
    }

    private static NbtCompound Compound(params (string Name, NbtTag Value)[] members)
    {
        var compound = new NbtCompound();
        foreach ((string name, NbtTag value) in members)
            compound.Put(name, value);

        return compound;
    }

    private sealed class TextVisitor : IComponentContentVisitor<string>
    {
        public string VisitText(TextContent content) => content.Text;

        public string VisitTranslatable(TranslatableContent content) => string.Empty;

        public string VisitScore(ScoreContent content) => string.Empty;

        public string VisitSelector(SelectorContent content) => string.Empty;

        public string VisitKeybind(KeybindContent content) => string.Empty;

        public string VisitNbt(NbtContent content) => string.Empty;
    }
}
