using Umpk.Client.Commands;
using Umpk.Client.Internal;
using Umpk.Commands;
using Umpk.Data.Java;
using Umpk.Game.Entities;
using Umpk.Game.Players;
using Umpk.Game.Scoreboard;
using Umpk.Game.World;
using Umpk.Geometry;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.Client.Tests.Commands;

/// <summary>The suggestions that the vanilla client computes without the server, per argument type and per version where they changed.</summary>
public sealed class ClientSuggestionTests
{
    private static readonly Identifier EntityType = Identifier.Minecraft("entity_type");
    private static readonly Identifier Block = Identifier.Minecraft("block");
    private static readonly Identifier Item = Identifier.Minecraft("item");

    [Theory]
    [InlineData(779, "minecraft:entity_anchor", "", "eyes feet")]
    [InlineData(779, "minecraft:entity_anchor", "e", "eyes")]
    [InlineData(779, "minecraft:entity_anchor", "eyes", "")]
    [InlineData(754, "minecraft:color", "DARK_R", "dark_red")]
    [InlineData(754, "minecraft:color", "re", "dark_red red reset")]
    [InlineData(779, "minecraft:team_color", "re", "dark_red red")]
    [InlineData(779, "minecraft:hex_color", "", "F00 FF0000")]
    [InlineData(779, "minecraft:operation", "", "%= *= += -= /= < = > ><")]
    [InlineData(779, "minecraft:gamemode", "s", "spectator survival")]
    [InlineData(779, "minecraft:swing_animation", "", "none stab whack")]
    [InlineData(779, "minecraft:template_mirror", "b", "front_back")]
    [InlineData(779, "minecraft:template_mirror", "right", "left_right")]
    [InlineData(779, "minecraft:template_rotation", "", "180 clockwise_90 counterclockwise_90 none")]
    [InlineData(779, "minecraft:heightmap", "ocean", "ocean_floor")]
    [InlineData(763, "minecraft:scoreboard_slot", "bel", "belowName")]
    [InlineData(764, "minecraft:scoreboard_slot", "bel", "below_name")]
    [InlineData(754, "minecraft:scoreboard_slot", "sidebar.team.re", "sidebar.team.red")]
    [InlineData(765, "minecraft:item_slot", "horse.s", "horse.saddle")]
    [InlineData(769, "minecraft:item_slot", "horse.s", "horse.saddle")]
    [InlineData(770, "minecraft:item_slot", "sad", "saddle")]
    [InlineData(774, "minecraft:item_slot", "villager.7", "")]
    [InlineData(774, "minecraft:item_slot", "villager.", "villager.0 villager.1 villager.2 villager.3 villager.4 villager.5 villager.6 villager.7")]
    [InlineData(775, "minecraft:item_slots", "mob.inventory.", "mob.inventory.* mob.inventory.0 mob.inventory.1 mob.inventory.2 mob.inventory.3 mob.inventory.4 mob.inventory.5 mob.inventory.6 mob.inventory.7")]
    [InlineData(779, "brigadier:bool", "t", "true")]
    [InlineData(779, "brigadier:bool", "", "false true")]
    [InlineData(779, "minecraft:time", "5", "5d 5s 5t")]
    [InlineData(779, "minecraft:time", "", "")]
    [InlineData(779, "minecraft:time", "1.5s", "")]
    [InlineData(779, "minecraft:swizzle", "", "")]
    [InlineData(779, "minecraft:message", "@", "")]
    [InlineData(779, "minecraft:rotation", "", "")]
    [InlineData(779, "minecraft:score_holder", "", "")]
    [InlineData(765, "minecraft:component", "", "")]
    [InlineData(765, "minecraft:nbt_compound_tag", "", "")]
    [InlineData(779, "minecraft:resource_location", "a", "")]
    public void AFixedOrFreeValue_IsCompletedWithoutTheServer(int protocol, string parser, string typed, string expected) =>
        AssertSuggests(Operator(protocol), parser, typed, expected);

    [Theory]
    [InlineData("minecraft:block_pos", "", "~|~ ~|~ ~ ~")]
    [InlineData("minecraft:block_pos", "1", "1 ~|1 ~ ~")]
    [InlineData("minecraft:block_pos", "1 ", "1 ~|1 ~ ~")]
    [InlineData("minecraft:block_pos", "1 2", "1 2 ~")]
    [InlineData("minecraft:block_pos", "1 2 3", "")]
    [InlineData("minecraft:block_pos", " ", "")]
    [InlineData("minecraft:block_pos", "^", "^ ^|^ ^ ^")]
    [InlineData("minecraft:block_pos", "1.5", "")]
    [InlineData("minecraft:vec3", "1.5", "1.5 ~|1.5 ~ ~")]
    [InlineData("minecraft:vec3", "x", "")]
    [InlineData("minecraft:column_pos", "", "~|~ ~")]
    [InlineData("minecraft:vec2", "~1", "~1 ~")]
    public void AMissingCoordinate_IsRelative_WithoutABlockAtTheCrosshair(string parser, string typed, string expected) =>
        AssertSuggests(Operator(779), parser, typed, expected, '|');

    [Theory]
    [InlineData("minecraft:block_pos", "", "-4|-4 64|-4 64 7")]
    [InlineData("minecraft:block_pos", "1", "1 64|1 64 7")]
    [InlineData("minecraft:column_pos", "", "-4|-4 7")]
    [InlineData("minecraft:vec3", "", "-3.13|-3.13 64.50|-3.13 64.50 7.01")]
    [InlineData("minecraft:vec2", "", "-3.13|-3.13 7.01")]
    [InlineData("minecraft:block_pos", "^", "^ ^|^ ^ ^")]
    public void ACoordinate_ComesFromTheBlockAtTheCrosshair(string parser, string typed, string expected)
    {
        Session client = Operator(779);
        LookAt(client, new InteractionPickResult(
            InteractionPickKind.Block,
            BlockHitResult.FromHit(new BlockPos(-4, 64, 7), Direction.Up, new Vec3d(-3.125, 64.5, 7.005), 3)));

        AssertSuggests(client, parser, typed, expected, '|');
    }

    [Theory]
    [InlineData("minecraft:entity", false, true)]
    [InlineData("minecraft:entity", true, false)]
    [InlineData("minecraft:game_profile", false, false)]
    public void TheEntityAtTheCrosshair_IsOfferedWhereAnEntityIsAccepted(string parser, bool playersOnly, bool expected)
    {
        Session client = Operator(779);
        var uuid = Guid.Parse("01234567-89ab-cdef-0123-456789abcdef");
        client.State.Entities.Add(new Entity(9, uuid, client.State.Registries!.EntityTypes[Identifier.Minecraft("pig")]));
        LookAt(client, new InteractionPickResult(InteractionPickKind.Entity, EntityId: 9));

        Assert.Equal(expected, Texts(client, parser, "", properties: new EntityArgumentProperties(SingleTarget: false, playersOnly)).Contains(uuid.ToString()));
    }

    [Theory]
    [InlineData(774, "")]
    [InlineData(778, "^ ^")]
    public void LocalHorizontalCoordinates_NeedAParserThatAcceptsThem(int protocol, string expected)
    {
        AssertSuggests(Operator(protocol), "minecraft:vec2", "^", expected, '|');
        AssertSuggests(Operator(protocol), "minecraft:column_pos", "^", expected, '|');
    }

    [Theory]
    [InlineData(404, "minecraft:item_stack", "minecraft:diamond_sw", "minecraft:diamond_sword")]
    [InlineData(404, "minecraft:item_stack", "diamond_sw", "minecraft:diamond_sword")]
    [InlineData(404, "minecraft:item_stack", "sword", "")]
    [InlineData(754, "minecraft:item_stack", "diamond_sword", "diamond_sword{")]
    [InlineData(779, "minecraft:item_stack", "diamond_sword", "diamond_sword[")]
    [InlineData(779, "minecraft:item_stack", "minecraft:dia", "minecraft:diamond minecraft:diamond_axe minecraft:diamond_block minecraft:diamond_boots minecraft:diamond_chestplate minecraft:diamond_helmet minecraft:diamond_hoe minecraft:diamond_horse_armor minecraft:diamond_leggings minecraft:diamond_nautilus_armor minecraft:diamond_ore minecraft:diamond_pickaxe minecraft:diamond_shovel minecraft:diamond_spear minecraft:diamond_sword")]
    [InlineData(754, "minecraft:item_predicate", "#", "#minecraft:logs #minecraft:planks")]
    [InlineData(765, "minecraft:item_predicate", "#", "#minecraft:logs #minecraft:planks")]
    [InlineData(765, "minecraft:item_predicate", "#pl", "#minecraft:planks")]
    [InlineData(779, "minecraft:item_predicate", "#", "#minecraft:logs #minecraft:planks")]
    [InlineData(779, "minecraft:item_predicate", "#logs", "#logs[")]
    [InlineData(779, "minecraft:item_predicate", "*", "*[")]
    [InlineData(765, "minecraft:item_predicate", "#logs", "#logs{")]
    [InlineData(779, "minecraft:block_state", "minecraft:oak_fe", "minecraft:oak_fence minecraft:oak_fence_gate")]
    [InlineData(779, "minecraft:block_predicate", "#", "#minecraft:logs #minecraft:planks")]
    [InlineData(779, "minecraft:block_state", "#", "")]
    public void AnItemOrBlock_ComesFromTheRegistry(int protocol, string parser, string typed, string expected) =>
        AssertSuggests(Operator(protocol), parser, typed, expected);

    [Fact]
    public void AnItemPredicate_StartsWithAnItem_ATagSign_OrAnyItem()
    {
        string[] texts = Texts(Operator(779), "minecraft:item_predicate", "");
        Assert.Contains("#", texts);
        Assert.Contains("*", texts);
        Assert.Contains("minecraft:stone", texts);
        Assert.DoesNotContain("#minecraft:logs", texts);

        texts = Texts(Operator(765), "minecraft:item_predicate", "");
        Assert.Contains("#minecraft:logs", texts);
        Assert.Contains("minecraft:stone", texts);
        Assert.DoesNotContain("*", texts);
    }

    [Theory]
    [InlineData("oak_stairs[", "oak_stairs[] oak_stairs[facing= oak_stairs[half= oak_stairs[shape= oak_stairs[waterlogged=")]
    [InlineData("oak_stairs[HA", "oak_stairs[half=")]
    [InlineData("oak_stairs[half", "oak_stairs[half=")]
    [InlineData("oak_stairs[half=", "oak_stairs[half=bottom oak_stairs[half=top")]
    [InlineData("oak_stairs[half=to", "oak_stairs[half=bottom oak_stairs[half=top")]
    [InlineData("oak_stairs[half=top", "oak_stairs[half=top, oak_stairs[half=top]")]
    [InlineData("oak_stairs[half=top,", "oak_stairs[half=top,facing= oak_stairs[half=top,shape= oak_stairs[half=top,waterlogged=")]
    [InlineData("oak_stairs[half=top,half", "")]
    public void ABlockProperty_IsCompletedFromTheBlock(string typed, string expected) =>
        AssertSuggests(Operator(779), "minecraft:block_state", typed, expected);

    [Theory]
    [InlineData(779, "minecraft:block_state", "oak_stairs")]
    [InlineData(779, "minecraft:block_state", "oak_stairs[half=top]")]
    [InlineData(779, "minecraft:block_predicate", "#logs[")]
    [InlineData(779, "minecraft:item_stack", "stone[")]
    [InlineData(779, "minecraft:item_predicate", "stone[")]
    [InlineData(779, "minecraft:objective", "")]
    [InlineData(779, "minecraft:particle", "")]
    [InlineData(779, "minecraft:loot_table", "")]
    [InlineData(779, "minecraft:component", "")]
    [InlineData(779, "minecraft:nbt_compound_tag", "{")]
    public void WhatTheClientHasNoDataFor_IsLeftToTheServer(int protocol, string parser, string typed)
    {
        Session client = Operator(protocol);
        Install(client, parser);

        Assert.True(client.State.ServerCommands.Tree!.NeedsServerCompletion("x " + typed, 2 + typed.Length));
    }

    [Fact]
    public void TagsThatTheServerHasNotSent_AreAskedFor()
    {
        Session client = Client(779);
        Install(client, "minecraft:block_predicate");

        Assert.True(client.State.ServerCommands.Tree!.NeedsServerCompletion("x ", 2));
    }

    [Theory]
    [InlineData(754, "minecraft:entity", 4, "", "@a @e @p @r @s Alex Steve")]
    [InlineData(754, "minecraft:entity", 0, "", "Alex Steve")]
    [InlineData(754, "minecraft:entity", 0, "@", "")]
    [InlineData(754, "minecraft:game_profile", 0, "", "@a @e @p @r @s Alex Steve")]
    [InlineData(779, "minecraft:entity", 4, "", "@a @e @n @p @r @s Alex Steve")]
    [InlineData(779, "minecraft:entity", 0, "", "Alex Steve")]
    [InlineData(772, "minecraft:entity", 0, "", "@a @e @n @p @r @s Alex Steve")]
    [InlineData(779, "minecraft:entity", 4, "st", "Steve")]
    [InlineData(779, "minecraft:entity", 4, "@", "@a @e @n @p @r @s")]
    [InlineData(779, "minecraft:entity", 4, "@e", "@e[")]
    [InlineData(779, "minecraft:entity", 4, "@e[", "@e[advancements= @e[distance= @e[dx= @e[dy= @e[dz= @e[gamemode= @e[level= @e[limit= @e[name= @e[nbt= @e[predicate= @e[scores= @e[sort= @e[tag= @e[team= @e[type= @e[x= @e[x_rotation= @e[y= @e[y_rotation= @e[z=")]
    [InlineData(498, "minecraft:entity", 4, "@e[p", "")]
    [InlineData(573, "minecraft:entity", 4, "@e[p", "@e[predicate=")]
    [InlineData(779, "minecraft:entity", 4, "@s[l", "@s[level=")]
    [InlineData(779, "minecraft:entity", 4, "@e[l", "@e[level= @e[limit=")]
    [InlineData(779, "minecraft:entity", 4, "@e[limit", "@e[limit=")]
    [InlineData(779, "minecraft:entity", 4, "@e[limit=", "")]
    [InlineData(779, "minecraft:entity", 4, "@e[limit=1", "@e[limit=1, @e[limit=1]")]
    [InlineData(779, "minecraft:entity", 4, "@e[limit=1,l", "@e[limit=1,level=")]
    [InlineData(779, "minecraft:entity", 4, "@e[limit=1]", "")]
    [InlineData(779, "minecraft:entity", 4, "@e[sort=", "@e[sort=arbitrary @e[sort=furthest @e[sort=nearest @e[sort=random")]
    [InlineData(779, "minecraft:entity", 4, "@e[sort=ne", "@e[sort=nearest")]
    [InlineData(779, "minecraft:entity", 4, "@a[gamemode=s", "@a[gamemode=spectator @a[gamemode=survival")]
    [InlineData(779, "minecraft:entity", 4, "@a[gamemode=!s", "@a[gamemode=!spectator @a[gamemode=!survival")]
    [InlineData(779, "minecraft:entity", 4, "@a[gamemode=!creative,gamemode=s", "")]
    [InlineData(779, "minecraft:entity", 4, "@a[gamemode=!creative,gamemode=", "@a[gamemode=!creative,gamemode=!adventure @a[gamemode=!creative,gamemode=!creative @a[gamemode=!creative,gamemode=!spectator @a[gamemode=!creative,gamemode=!survival")]
    [InlineData(779, "minecraft:entity", 4, "@e[type=sheep,g", "@e[type=sheep,gamemode=")]
    [InlineData(779, "minecraft:entity", 4, "@e[type=minecraft:creep", "@e[type=minecraft:creeper")]
    [InlineData(779, "minecraft:entity", 4, "@e[type=!creep", "@e[type=!minecraft:creeper")]
    [InlineData(754, "minecraft:entity", 4, "@a[ty", "")]
    [InlineData(779, "minecraft:entity", 4, "@a[ty", "@a[type=")]
    [InlineData(779, "minecraft:entity", 4, "msg", "")]
    public void AnEntity_IsAPlayerName_OrASelector(int protocol, string parser, int level, string typed, string expected)
    {
        Session client = Operator(protocol);
        client.State.Self.PermissionLevel = level;
        foreach (string name in (string[])["Steve", "Alex"])
            client.State.TabList.Upsert(new TabListEntry(new GameProfile(Guid.NewGuid(), name)));

        AssertSuggests(client, parser, typed, expected);
    }

    [Theory]
    [InlineData(754, "@e[type=!#minecraft:raiders,type=", false, true)]
    [InlineData(779, "@e[type=#minecraft:raiders,type=", false, false)]
    [InlineData(779, "@e[type=!pig,type=", true, true)]
    [InlineData(754, "@e[type=", true, true)]
    public void AnEntityTypeTag_IsOfferedWhereItCanStillBeUsed(int protocol, string typed, bool plainTag, bool invertedTag)
    {
        string[] texts = Texts(Operator(protocol), "minecraft:entity", typed);

        Assert.Equal(plainTag, texts.Contains(typed + "#minecraft:raiders"));
        Assert.Equal(invertedTag, texts.Contains(typed + "!#minecraft:raiders"));
        Assert.Contains(typed + "!minecraft:pig", texts);
        Assert.Equal(typed == "@e[type=", texts.Contains(typed + "minecraft:pig"));
    }

    [Fact]
    public void ASelector_IsDescribed()
    {
        Session client = Operator(779);
        Install(client, "minecraft:entity");

        Assert.Equal(
            "argument.entity.selector.self",
            Assert.Single(client.State.ServerCommands.Tree!.CompleteLocally("x @", 3).Suggestions, static suggestion => suggestion.Text == "@s").Tooltip);
    }

    [Theory]
    [InlineData(578, "dragon", "minecraft:dragon_fireball")]
    [InlineData(735, "dragon", "minecraft:dragon_fireball minecraft:ender_dragon")]
    [InlineData(779, "minecraft:ender_d", "minecraft:ender_dragon")]
    [InlineData(779, "minecraft:dragon", "minecraft:dragon_fireball")]
    public void WordsAfterAnUnderscore_MatchFrom1_16(int protocol, string typed, string expected) =>
        AssertSuggests(Operator(protocol), "minecraft:resource_location", typed, expected, provider: "summonable_entities");

    [Theory]
    [InlineData(498, false)]
    [InlineData(754, true)]
    [InlineData(779, true)]
    public void TheSummonableEntities_LeaveOutWhatVanillaCannotSummon(int protocol, bool lightning)
    {
        string[] texts = Texts(Operator(protocol), "minecraft:resource_location", "", "summonable_entities");

        Assert.Contains("minecraft:pig", texts);
        Assert.DoesNotContain("minecraft:player", texts);
        Assert.DoesNotContain("minecraft:fishing_bobber", texts);
        Assert.Equal(lightning, texts.Contains("minecraft:lightning_bolt"));
    }

    [Theory]
    [InlineData(761)]
    [InlineData(766)]
    [InlineData(768)]
    public void EntitiesBehindAFeatureFlag_AreLeftToTheServer(int protocol)
    {
        Session client = Operator(protocol);
        Install(client, "minecraft:resource_location", "summonable_entities");

        Assert.True(client.State.ServerCommands.Tree!.NeedsServerCompletion("x ", 2));
    }

    [Theory]
    [InlineData("ask_server")]
    [InlineData("unknown_to_this_client")]
    public void AProviderOfTheServer_IsNotGuessed(string provider)
    {
        Session client = Operator(779);
        Install(client, "minecraft:item_stack", provider);

        Assert.Empty(client.State.ServerCommands.Tree!.CompleteLocally("x dia", 5).Suggestions);
        Assert.True(client.State.ServerCommands.Tree!.NeedsServerCompletion("x dia", 5));
    }

    [Fact]
    public void AvailableSounds_ComeFromTheSoundRegistry() =>
        Assert.Contains("minecraft:entity.pig.ambient", Texts(Operator(779), "minecraft:resource_location", "pig.am", "available_sounds"));

    [Theory]
    [InlineData(774, "minecraft:resource", "mob_effect", "haste", "minecraft:haste")]
    [InlineData(765, "minecraft:resource_key", "enchantment", "sharp", "minecraft:sharpness")]
    [InlineData(774, "minecraft:resource_or_tag_key", "entity_type", "#rai", "#minecraft:raiders")]
    public void ARegistryEntry_ComesFromTheRegistryThatTheArgumentNames(int protocol, string parser, string registry, string typed, string expected) =>
        AssertSuggests(Operator(protocol), parser, typed, expected, registry: registry);

    [Fact]
    public void ARegistryThatTheClientDoesNotHave_IsLeftToTheServer()
    {
        Session client = Operator(774);
        Install(client, "minecraft:resource_key", registry: "worldgen/structure");

        Assert.True(client.State.ServerCommands.Tree!.NeedsServerCompletion("x ", 2));
    }

    [Fact]
    public void Dimensions_AreTheOnesThatTheJoinPacketNamed()
    {
        AssertSuggests(Operator(578), "minecraft:dimension", "", "minecraft:overworld minecraft:the_end minecraft:the_nether");

        Session client = Operator(779);
        Install(client, "minecraft:dimension");
        Assert.True(client.State.ServerCommands.Tree!.NeedsServerCompletion("x ", 2));

        client.State.Levels = [Identifier.Minecraft("overworld"), Identifier.Parse("a:mine")];
        AssertSuggests(client, "minecraft:dimension", "", "a:mine minecraft:overworld");
        AssertSuggests(client, "minecraft:dimension", "mi", "a:mine minecraft:overworld");
    }

    [Fact]
    public void Teams_ComeFromTheScoreboard()
    {
        Session client = Operator(779);
        client.State.Scoreboard.PutTeam(new Team("Reds"));

        AssertSuggests(client, "minecraft:team", "re", "Reds");
    }

    [Fact]
    public async Task CompleteAsync_MergesLiteralsAndArguments_InTheOrderOfVanilla()
    {
        Session client = Operator(779);
        client.State.ServerCommands.Update(ServerCommandTree.Build(
            new CommandTreeData(
                [
                    Node(CommandNodeKind.Root, null, null, [1]),
                    Node(CommandNodeKind.Literal, "x", null, [2, 3, 4]),
                    Node(CommandNodeKind.Literal, "Entity", null, []),
                    Node(CommandNodeKind.Argument, "a", "minecraft:entity_anchor", []),
                    Node(CommandNodeKind.Argument, "b", "minecraft:entity_anchor", []),
                ],
                0),
            ArgumentTypeRegistry.V26_4));

        CompletionResult result = await client.Client.Actions.Chat.CompleteAsync("/x ", 3);

        Assert.Equal(["Entity", "eyes", "feet"], result.Suggestions.Select(static suggestion => suggestion.Text));
        Assert.Equal((3, 3), (result.RangeStart, result.RangeEnd));
    }

    [Theory]
    [InlineData(765)]
    [InlineData(766)]
    [InlineData(768)]
    [InlineData(779)]
    public void TagsOfTheConfigurationPhase_NeedNoServer(int protocol)
    {
        Session client = Operator(protocol);
        var tags = client.State.RegistryTags;
        tags.Clear();
        tags.BeginConfiguration();
        tags.RecordConfigurationContents();
        tags.StageConfiguration([new TagRegistry(EntityType, [new TagEntry(Identifier.Minecraft("raiders"), [1])]), new TagRegistry(Item, [])], protocol);
        tags.CommitConfiguration(protocol);

        Assert.Equal([Identifier.Minecraft("raiders")], tags.TagsOf(EntityType)!);

        // Contents without tags rebuild the registries, and the old tags are gone.
        if (protocol < 766)
            return;

        tags.RecordConfigurationContents();
        tags.CommitConfiguration(protocol);
        Assert.Null(tags.TagsOf(EntityType));
    }

    [Fact]
    public async Task CompleteAsync_CanBeAwaitedOnTheSessionLoop()
    {
        Session client = Operator(779);
        Install(client, "minecraft:entity_anchor");

        CompletionResult result = await client.Client.InvokeAsync(
            static c => c.Actions.Chat.CompleteAsync("/x e", 4).WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult(), CancellationToken.None);

        Assert.Equal("eyes", Assert.Single(result.Suggestions).Text);
    }

    // The expected texts are the whole argument, because a suggestion can start inside it.
    private static void AssertSuggests(Session client, string parser, string typed, string expected, char separator = ' ', string? provider = null, string? registry = null)
    {
        string[] wanted = expected.Length == 0 ? [] : expected.Split(separator);

        Assert.Equal(wanted, Texts(client, parser, typed, provider, registry));
        Assert.False(client.State.ServerCommands.Tree!.NeedsServerCompletion("x " + typed, 2 + typed.Length));
    }

    private static string[] Texts(Session client, string parser, string typed, string? provider = null, string? registry = null, ArgumentParserProperties? properties = null)
    {
        Install(client, parser, provider, registry, properties);

        // Text after the cursor changes nothing.
        CompletionResult result = client.State.ServerCommands.Tree!.CompleteLocally($"x {typed}~ more", 2 + typed.Length);
        return [.. result.Suggestions.Select(suggestion => typed[..(suggestion.StartIndex - 2)] + suggestion.Text)];
    }

    private static void Install(Session client, string parser, string? provider = null, string? registry = null, ArgumentParserProperties? properties = null)
    {
        properties ??= registry is null ? ArgumentParserProperties.Empty : new RegistryArgumentProperties(Identifier.Minecraft(registry));
        CommandNodeData argument = Node(CommandNodeKind.Argument, "value", parser, []);
        argument = argument with
        {
            Argument = argument.Argument! with { ParserId = client.Version.Version.Protocol < 759 ? -1 : 0, Properties = properties, SuggestionProvider = provider is null ? null : Identifier.Minecraft(provider) },
        };
        client.State.ServerCommands.Update(ServerCommandTree.Build(
            new CommandTreeData([Node(CommandNodeKind.Root, null, null, [1]), Node(CommandNodeKind.Literal, "x", null, [2]), argument], 0),
            client.Version.Protocol.Features.ArgumentTypes));
    }

    private static void LookAt(Session client, InteractionPickResult pick) =>
        client.State.ServerCommands.Profile = CommandClientProfile.For(client.Version, client.State, () => pick);

    private static CommandNodeData Node(CommandNodeKind kind, string? name, string? parser, int[] children) => new(
        kind,
        (byte)((byte)kind | (children.Length == 0 ? 0x04 : 0)),
        [.. children],
        -1,
        name,
        parser is null ? null : new CommandArgumentData(0, parser, ArgumentParserProperties.Empty, null));

    private static Session Operator(int protocol)
    {
        Session client = Client(protocol);
        client.State.Self.PermissionLevel = 4;
        client.State.RegistryTags.Install(
        [
            new TagRegistry(EntityType, [new TagEntry(Identifier.Minecraft("raiders"), [1])]),
            new TagRegistry(Block, [new TagEntry(Identifier.Minecraft("logs"), [1]), new TagEntry(Identifier.Minecraft("planks"), [2])]),
            new TagRegistry(Item, [new TagEntry(Identifier.Minecraft("logs"), [1]), new TagEntry(Identifier.Minecraft("planks"), [2])]),
        ]);
        return client;
    }

    private static Session Client(int protocol)
    {
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
        var client = new Session(new UmpkClientBuilder().UseVersion(version!).UseProfile(new GameProfile(Guid.NewGuid(), "Suggester")).Build(), version!);
        client.State.Registries = JavaGameData.Registries(protocol);
        return client;
    }

    private sealed record Session(UmpkClient Client, JavaVersion Version)
    {
        public ClientState State => Client.State;
    }
}
