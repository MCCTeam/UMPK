using Umpk.Client.Commands;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.Client.Tests.Commands;

/// <summary>Checks how much text each argument type takes. Every case is the command <c>c &lt;argument&gt; hi there</c> over a tree in which a signed message follows the argument: the span is right only when the parser stopped exactly where vanilla's does, and there is no span when vanilla rejects the argument.</summary>
public sealed class CommandArgumentExtentTests
{
    private const string Id = "minecraft:a/b.c-d_e";

    // One accepted sample per argument type of every era. An era without a sample fails EveryRegisteredType_HasASample.
    private static readonly Dictionary<string, string> Samples = new(StringComparer.Ordinal)
    {
        ["brigadier:bool"] = "true",
        ["brigadier:float"] = "-1.5",
        ["brigadier:double"] = ".5",
        ["brigadier:integer"] = "-12",
        ["brigadier:long"] = "9999999999",
        ["brigadier:string"] = "a_b-c.d+e",
        ["minecraft:bool"] = "false",
        ["minecraft:float"] = "1.",
        ["minecraft:double"] = "1.5",
        ["minecraft:integer"] = "0",
        ["minecraft:long"] = "-1",
        ["minecraft:word"] = "word",
        ["minecraft:quoted_string"] = "\"a \\\"b\\\" c\"",
        ["minecraft:pattern"] = "abc",
        ["minecraft:entity"] = "@e[type=!#minecraft:raiders, nbt={a:\"] x\"} , limit=2]",
        ["minecraft:game_profile"] = "@a[name=\"x y\"]",
        ["minecraft:score_holder"] = "#total",
        ["minecraft:block_pos"] = "~ ~-1 5",
        ["minecraft:column_pos"] = "~ 12",
        ["minecraft:vec3"] = "^ ^1 ^-.5",
        ["minecraft:vec2"] = "1.5 ~",
        ["minecraft:rotation"] = "~ 90",
        ["minecraft:angle"] = "~-45",
        ["minecraft:block_state"] = "minecraft:chest[facing=north, type = \"left\"]{a:[1,2]}",
        ["minecraft:block_predicate"] = "#minecraft:wool[a=b]",
        ["minecraft:item_stack"] = "minecraft:stone",
        ["minecraft:item_predicate"] = "minecraft:stone",
        ["minecraft:color"] = "dark_red",
        ["minecraft:team_color"] = "dark_red",
        ["minecraft:hex_color"] = "a0B1c2",
        ["minecraft:component"] = "{\"text\":\"a b\"}",
        ["minecraft:style"] = "{\"color\":\"red\"}",
        ["minecraft:nbt_compound_tag"] = "{a: 'x y', b: [I; 1, 2]}",
        ["minecraft:nbt_tag"] = "[{a:1b}, {}]",
        ["minecraft:nbt_path"] = "{a:1}.b[0][{c:\"d e\"}].\"f g\"[]",
        ["minecraft:objective"] = "deaths",
        ["minecraft:objective_criteria"] = "minecraft.mined:minecraft.stone",
        ["minecraft:operation"] = "+=",
        ["minecraft:particle"] = "minecraft:flame",
        ["minecraft:scoreboard_slot"] = "sidebar.team.red",
        ["minecraft:swizzle"] = "zx",
        ["minecraft:team"] = "red",
        ["minecraft:item_slot"] = "armor.head",
        ["minecraft:item_slots"] = "container.*",
        ["minecraft:resource_location"] = Id,
        ["minecraft:function"] = "#" + Id,
        ["minecraft:entity_anchor"] = "eyes",
        ["minecraft:int_range"] = "-5..7",
        ["minecraft:float_range"] = "..1.5",
        ["minecraft:dimension"] = "the_nether",
        ["minecraft:gamemode"] = "creative",
        ["minecraft:time"] = "1.5d",
        ["minecraft:resource_or_tag"] = "#" + Id,
        ["minecraft:resource_or_tag_key"] = "#" + Id,
        ["minecraft:resource"] = Id,
        ["minecraft:resource_key"] = Id,
        ["minecraft:resource_selector"] = "minecraft:*_a?",
        ["minecraft:mob_effect"] = Id,
        ["minecraft:entity_summon"] = Id,
        ["minecraft:item_enchantment"] = Id,
        ["minecraft:template_mirror"] = "left_right",
        ["minecraft:template_rotation"] = "clockwise_90",
        ["minecraft:heightmap"] = "motion_blocking",
        ["minecraft:swing_animation"] = "whack",
        ["minecraft:uuid"] = "dd12be42-52a9-4a91-a8a1-11c01849e498",
        ["minecraft:loot_table"] = Id,
        ["minecraft:loot_predicate"] = "{condition:\"a b\"}",
        ["minecraft:loot_modifier"] = "[{function:\"a b\"}]",
        ["minecraft:dialog"] = "{type: \"minecraft:notice\", title: \"a b\"}",
        ["minecraft:feature"] = Id,
        ["minecraft:context_int_provider"] = "5",
        ["minecraft:context_float_provider"] = "{type:\"a b\"}",
        ["minecraft:slot_source"] = "container.*",
    };

    // These take the rest of the command, so nothing can follow them.
    private static readonly HashSet<string> Greedy = ["minecraft:message", "minecraft:greedy_string"];

    private static readonly Dictionary<string, ArgumentTypeRegistry> Registries = new(StringComparer.Ordinal)
    {
        ["1.19"] = ArgumentTypeRegistry.V759,
        ["1.19.3"] = ArgumentTypeRegistry.V761,
        ["1.20.2"] = ArgumentTypeRegistry.V764,
        ["1.20.3"] = ArgumentTypeRegistry.V765,
        ["1.20.5"] = ArgumentTypeRegistry.V766,
        ["1.21.5"] = ArgumentTypeRegistry.V1_21_5,
        ["1.21.6"] = ArgumentTypeRegistry.V1_21_6,
        ["26.2"] = ArgumentTypeRegistry.V26_2,
        ["26.3"] = ArgumentTypeRegistry.V26_3,
        ["26.4"] = ArgumentTypeRegistry.V26_4,
    };

    public static TheoryData<string> Eras => [.. Registries.Keys];

    [Theory]
    [MemberData(nameof(Eras))]
    public void EveryRegisteredType_HasASample_ThatEndsAtTheNextArgument(string era)
    {
        ArgumentTypeRegistry registry = Registries[era];
        for (int id = 0; id < registry.Count; id++)
        {
            string parser = registry.NameFromId(id)!;
            if (Greedy.Contains(parser))
                continue;

            Assert.True(Samples.TryGetValue(parser, out string? sample), $"{era}: no sample for {parser}");

            // Before 1.20.5 a JSON component runs one character too far, so nothing can follow it: see AComponent_BeforeItemComponents_MustEndTheCommand.
            if (parser is "minecraft:component" or "minecraft:style" && registry.IdFromName("minecraft:loot_table") < 0)
                continue;

            ArgumentParserProperties properties = parser == "minecraft:pattern" ? new PatternArgumentProperties("[a-c]+", null) : ArgumentParserProperties.Empty;
            AssertExtent(era, parser, properties, sample!, accepted: true);
        }
    }

    [Theory]
    // Strings.
    [InlineData("brigadier:string", "\"a b\"", false)]
    [InlineData("minecraft:word", "\"a b\"", false)]
    [InlineData("minecraft:quoted_string", "'a \"b\" c'", true)]
    [InlineData("minecraft:quoted_string", "\"a \\n b\"", false)]
    [InlineData("minecraft:quoted_string", "\"a b", false)]
    [InlineData("minecraft:bool", "yes", false)]
    [InlineData("minecraft:integer", "1.5", false)]
    // Coordinates.
    [InlineData("minecraft:vec3", "~ ~ ~", true)]
    [InlineData("minecraft:vec3", "~ ~", false)]
    [InlineData("minecraft:vec3", "~ ^ ~", false)]
    [InlineData("minecraft:block_pos", "1.5 2 3", false)]
    [InlineData("minecraft:block_pos", "~1.5 2 3", true)]
    [InlineData("minecraft:vec2", "^ ^", true)]
    [InlineData("minecraft:rotation", "^ ^", false)]
    [InlineData("minecraft:swizzle", "xx", false)]
    // Selectors.
    [InlineData("minecraft:entity", "Steve", true)]
    [InlineData("minecraft:entity", "\"Steve\"", true)]
    [InlineData("minecraft:entity", "ANameLongerThan16", false)]
    [InlineData("minecraft:entity", "0-0-0-0-1", true)]
    [InlineData("minecraft:entity", "@x", false)]
    [InlineData("minecraft:entity", "@a[ name = ! \"x ] y\" , distance = ..5.5 ]", true)]
    [InlineData("minecraft:entity", "@a[scores={a=1.., b = ..2},level=3..4]", true)]
    [InlineData("minecraft:entity", "@a[advancements={story/a=true,story/b={c=false , d=true}}]", true)]
    [InlineData("minecraft:entity", "@e[x=1,y=-2.5,z=3,dx=1,dy=1,dz=1,x_rotation=-90..90,tag=!,team=,predicate=!a:b]", true)]
    [InlineData("minecraft:entity", "@e[type=player,type=pig]", false)]
    [InlineData("minecraft:entity", "@e[type=!player,type=!pig,type=#a:b]", true)]
    [InlineData("minecraft:entity", "@e[limit=0]", false)]
    [InlineData("minecraft:entity", "@e[limit=1,limit=2]", false)]
    [InlineData("minecraft:entity", "@s[limit=1]", false)]
    [InlineData("minecraft:entity", "@e[distance=5..1]", false)]
    [InlineData("minecraft:entity", "@e[distance=-1..]", false)]
    [InlineData("minecraft:entity", "@e[sort=closest]", false)]
    [InlineData("minecraft:entity", "@e[colour=red]", false)]
    [InlineData("minecraft:entity", "@e[name=a", false)]
    [InlineData("minecraft:game_profile", "@e", false)]
    [InlineData("minecraft:game_profile", "@e[type=player]", true)]
    [InlineData("minecraft:game_profile", "%any-text%", true)]
    // Ranges, times and identifiers.
    [InlineData("minecraft:int_range", "..", false)]
    [InlineData("minecraft:int_range", "5..1", false)]
    [InlineData("minecraft:float_range", "1.5..2.5", true)]
    [InlineData("minecraft:time", "5x", false)]
    [InlineData("minecraft:resource_location", "a:b:c", false)]
    [InlineData("minecraft:resource_location", "Upper", false)]
    [InlineData("minecraft:uuid", "dd12be42-52a9-4a91-a8a1", false)]
    // Items.
    [InlineData("minecraft:item_stack", "stone[custom_name=\"a b\", !lore , damage = 5]", true)]
    [InlineData("minecraft:item_stack", "stone{a:1}", false)]
    [InlineData("minecraft:item_predicate", "*[damage~{max:5},!custom_name|lore=[\"a b\"] ]", true)]
    [InlineData("minecraft:item_predicate", "#a:b[ ]", true)]
    [InlineData("minecraft:item_predicate", "*[damage~]", false)]
    [InlineData("minecraft:particle", "dust{color:[1.0, 0.0, 0.0], scale:1}", true)]
    // SNBT.
    [InlineData("minecraft:nbt_tag", "{a: 0x1F, b: 0b101, c: 1_000ul, d: 1.5e3f, e: -.5, f: bool(1), g: uuid('a b')}", true)]
    [InlineData("minecraft:nbt_tag", "\"a \\x41 \\u0041 \\N{LATIN SMALL LETTER A} b\"", true)]
    [InlineData("minecraft:nbt_tag", "{a: 012}", false)]
    [InlineData("minecraft:nbt_tag", "{a: 1__0, b: 1_}", false)]
    [InlineData("minecraft:nbt_tag", "{a: nothing(1)}", false)]
    [InlineData("minecraft:nbt_tag", "{'': 1}", false)]
    [InlineData("minecraft:nbt_tag", "[1, 2,]", true)]
    [InlineData("minecraft:nbt_tag", "{a: [1, 2}", false)]
    [InlineData("minecraft:nbt_path", "a.b{c:1}[-1]", true)]
    [InlineData("minecraft:nbt_path", "a{b:1}{c:1}", false)]
    [InlineData("minecraft:nbt_path", "a]", false)]
    [InlineData("minecraft:component", "[a, {text: 'b c'}]", true)]
    public void AnArgument_TakesWhatTheVanillaParserTakes_In26_4(string parser, string text, bool accepted) =>
        AssertExtent("26.4", parser, ArgumentParserProperties.Empty, text, accepted);

    [Theory]
    [InlineData("1.19", "minecraft:item_stack", "stone{display:{Name:'{\"text\":\"a b\"}'}}", true)]
    [InlineData("1.19", "minecraft:item_stack", "stone[a=1]", false)]
    [InlineData("1.20.3", "minecraft:item_predicate", "#a:b{c:\"d e\"}", true)]
    [InlineData("1.20.5", "minecraft:item_stack", "stone[custom_name='\"a b\"']", true)]
    [InlineData("1.20.5", "minecraft:item_predicate", "stone[damage=5|damage=6, !lore]", true)]
    [InlineData("1.19", "minecraft:particle", "dust 1 0.5 0 1", true)]
    [InlineData("1.19", "minecraft:particle", "dust_color_transition 1 0 0 1 0 0 1", true)]
    [InlineData("1.19", "minecraft:particle", "block stone[a=b]", true)]
    [InlineData("1.19", "minecraft:particle", "item stone{a:\"b c\"}", true)]
    [InlineData("1.19", "minecraft:particle", "vibration 1 2 3 20", true)]
    [InlineData("1.19", "minecraft:particle", "dust 1 0.5 0", false)]
    [InlineData("1.19", "minecraft:nbt_tag", "{a : [B; 1b, 2b,], b: \"c \\\" d\"}", true)]
    [InlineData("1.21.5", "minecraft:nbt_tag", "{a:\"b\\nc d\"}", true)]
    [InlineData("1.20.5", "minecraft:nbt_tag", "{a:\"b\\nc d\"}", false)]
    [InlineData("1.20.5", "minecraft:component", "{\"text\": \"a \\u0041 b\", \"extra\": [1.5e3, true, null]}", true)]
    [InlineData("1.20.5", "minecraft:component", "{text:\"a b\"}", false)]
    [InlineData("1.20.5", "minecraft:component", "[\"a b\",]", false)]
    [InlineData("1.21.5", "minecraft:component", "{text:\"a b\"}", true)]
    [InlineData("1.20.3", "minecraft:entity", "@n", false)]
    [InlineData("1.21.5", "minecraft:entity", "@n", true)]
    [InlineData("26.4", "minecraft:entity_anchor", "feet", true)]
    [InlineData("26.4", "minecraft:entity_anchor", "feel", false)]
    [InlineData("26.4", "minecraft:resource_location", "", true)]
    [InlineData("26.4", "minecraft:resource", "", false)]
    [InlineData("26.3", "minecraft:vec2", "^ ^", false)]
    [InlineData("26.3", "minecraft:column_pos", "^ ^", false)]
    [InlineData("1.21.6", "minecraft:entity", "@a[type=player]", false)]
    [InlineData("26.2", "minecraft:entity", "@a[type=player]", true)]
    [InlineData("1.21.6", "minecraft:entity", "@e[type=#a:b,type=pig]", true)]
    [InlineData("26.2", "minecraft:entity", "@e[type=#a:b,type=pig]", false)]
    public void AnArgument_FollowsTheSyntaxOfItsVersion(string era, string parser, string text, bool accepted) =>
        AssertExtent(era, parser, ArgumentParserProperties.Empty, text, accepted);

    [Fact]
    public void Properties_LimitWhatAnArgumentAccepts()
    {
        AssertExtent("26.4", "minecraft:integer", new IntegerArgumentProperties(1, 5), "5", accepted: true);
        AssertExtent("26.4", "minecraft:integer", new IntegerArgumentProperties(1, 5), "6", accepted: false);
        AssertExtent("26.4", "minecraft:time", new TimeArgumentProperties(20), "1s", accepted: true);
        AssertExtent("26.4", "minecraft:time", new TimeArgumentProperties(20), "19t", accepted: false);
        AssertExtent("26.4", "minecraft:score_holder", new ScoreHolderArgumentProperties(AllowsMultiple: false), "@a", accepted: false);
        AssertExtent("26.4", "minecraft:entity", new EntityArgumentProperties(SingleTarget: true, PlayersOnly: false), "@e", accepted: false);
        AssertExtent("26.4", "minecraft:entity", new EntityArgumentProperties(SingleTarget: true, PlayersOnly: false), "@e[limit=1]", accepted: true);
        AssertExtent("26.4", "minecraft:entity", new EntityArgumentProperties(SingleTarget: false, PlayersOnly: true), "@e", accepted: false);
        AssertExtent("26.4", "minecraft:entity", new EntityArgumentProperties(SingleTarget: false, PlayersOnly: true), "@s", accepted: true);
        AssertExtent("1.19", "brigadier:string", new StringArgumentProperties(BrigadierStringKind.QuotablePhrase), "\"a b\"", accepted: true);
        AssertExtent("26.4", "minecraft:pattern", new PatternArgumentProperties("[a-c]+ [0-9]", null), "abc 5", accepted: true);
        AssertExtent("26.4", "minecraft:pattern", new PatternArgumentProperties("[a-c]+", null), "xyz", accepted: false);
    }

    [Theory]
    [InlineData("[a-z&&[^b]]+", "a")]
    [InlineData("[a-z[0-9]]+", "a")]
    [InlineData("(", "a")]
    [InlineData("\\w+", "\u00e9")]
    public void APattern_ThatDotNetReadsDifferently_SignsNothing(string pattern, string text) =>
        AssertExtent("26.4", "minecraft:pattern", new PatternArgumentProperties(pattern, null), text, accepted: false);

    [Fact]
    public void AComponent_BeforeItemComponents_MustEndTheCommand()
    {
        AssertExtent("1.20.3", "minecraft:component", ArgumentParserProperties.Empty, "{\"text\":\"a b\"}", accepted: false);

        // The cursor lands on the second space, and the parse goes on from there.
        Assert.Equal("hi there", Assert.Single(Parse("1.20.3", "minecraft:component", ArgumentParserProperties.Empty, "{\"text\":\"a b\"} ")).Value);
    }

    [Fact]
    public void AnUnknownArgumentType_SignsNothing() =>
        AssertExtent("26.4", "example:custom", ArgumentParserProperties.Empty, "text", accepted: false);

    private static void AssertExtent(string era, string parser, ArgumentParserProperties properties, string text, bool accepted)
    {
        IReadOnlyList<SignedArgumentSpan> spans = Parse(era, parser, properties, text);
        string context = $"{era} {parser} '{text}'";
        if (!accepted)
        {
            Assert.True(spans.Count == 0, $"{context} was accepted");
            return;
        }

        Assert.True(spans.Count == 1, $"{context} was rejected");
        Assert.Equal(new SignedArgumentSpan("message", "hi there", "c ".Length + text.Length + 1, "hi there".Length), spans[0]);
    }

    private static IReadOnlyList<SignedArgumentSpan> Parse(string era, string parser, ArgumentParserProperties properties, string text)
    {
        var tree = new CommandTreeData(
        [
            new CommandNodeData(CommandNodeKind.Root, 0x00, [1], -1, null, null),
            new CommandNodeData(CommandNodeKind.Literal, 0x01, [2], -1, "c", null),
            new CommandNodeData(CommandNodeKind.Argument, 0x02, [3], -1, "value", new CommandArgumentData(0, parser, properties, null)),
            new CommandNodeData(CommandNodeKind.Argument, 0x06, [], -1, "message", new CommandArgumentData(0, "minecraft:message", ArgumentParserProperties.Empty, null)),
        ], 0);
        return ServerCommandTree.Build(tree, Registries[era]).GetSignedArguments($"c {text} hi there");
    }
}
