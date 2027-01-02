using Umpk.Client.Commands;
using Umpk.Commands;
using Umpk.Data.Java;
using Umpk.Game.Players;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.Client.Tests.Commands;

/// <summary>Parses commands against the trees that vanilla servers sent to an operator, and against small trees for the cases that vanilla's tree does not reach.</summary>
public sealed class CommandParsingTests
{
    public static TheoryData<int> CapturedProtocols => [759, 760, 761, 762, 763, 768, 769, 778];

    [Theory]
    [MemberData(nameof(CapturedProtocols))]
    public void Message_AfterASelector_IsSignedOverItsOwnText(int protocol)
    {
        ServerCommandTree tree = VanillaTree(protocol);

        AssertSigned(tree, "msg @a[name=\"x y\"] hi there", "hi there");
        AssertSigned(tree, "tell @a[nbt={a:\"] b\"}, limit = 2] hi there", "hi there");
        AssertSigned(tree, "msg Steve @a  two  spaces ", "@a  two  spaces ");
        AssertSigned(tree, "say hi there", "hi there");
        AssertSigned(tree, "me waves at @s", "waves at @s");
        AssertSigned(tree, "teammsg [a] {b}", "[a] {b}");
    }

    [Theory]
    [MemberData(nameof(CapturedProtocols))]
    public void Command_WithoutAMessage_OrWithARejectedArgument_SignsNothing(int protocol)
    {
        ServerCommandTree tree = VanillaTree(protocol);

        foreach (string command in (string[])
        [
            "tellraw @s {\"text\":\"a b\"}",
            "msg",
            "msg Steve",
            "msg Steve ",
            "msg  Steve hi",
            "msg @e hi",
            "msg @a[name=x hi",
            "msg @x hi",
            "nothing @s hi",
            "setblock ~ ~ ~ chest[facing=north]{a:\"b c\"} replace",
        ])
            Assert.Empty(tree.GetSignedArguments(command));
    }

    [Theory]
    [MemberData(nameof(CapturedProtocols))]
    public void ExecuteRun_IsSignedOnlyWhereVanillaSignsTheInnermostCommand(int protocol)
    {
        ServerCommandTree tree = VanillaTree(protocol);

        foreach (string prefix in (string[])
        [
            "execute run ",
            "execute positioned ~ ~ ~ run ",
            "execute as @a[name=\"x y\"] at @s rotated ~ 0 if block ~ ~-1 ~ stone[a=b] run ",
            "execute store result score @s deaths run execute in the_nether run ",
        ])
        {
            string command = prefix + "say hi there";
            if (protocol == 759)
                Assert.Equal([new SignedArgumentSpan("message", "hi there", command.Length - 8, 8)], tree.GetSignedArguments(command));
            else
                Assert.Empty(tree.GetSignedArguments(command));

            Assert.Contains(tree.CompleteLocally(prefix + "sa", prefix.Length + 2).Suggestions, suggestion => suggestion.Text == "say");
        }
    }

    [Theory]
    [MemberData(nameof(CapturedProtocols))]
    public void Completion_ContinuesAfterMultiTokenArguments(int protocol)
    {
        ServerCommandTree tree = VanillaTree(protocol);

        AssertCompletes(tree, "execute positioned ~ ~ ~ ru", "run");
        AssertCompletes(tree, "execute as @a[name=\"x y\"] a", "at");
        AssertCompletes(tree, "setblock ~ ~ ~ stone{a:\"b c\"} re", "replace");
        AssertCompletes(tree, "execute facing entity @e[limit=1] e", "eyes");
        AssertCompletes(tree, "msg @a[na", "name=");
        AssertCompletes(tree, "execute positioned ~ ~ ~ as ", "@e");
        Assert.False(tree.NeedsServerCompletion("msg @a[na", 9));
        Assert.False(tree.NeedsServerCompletion("execute positioned ~ ~ ~ ", 25));
    }

    [Theory]
    [MemberData(nameof(CapturedProtocols))]
    public void Completion_AtACursorInsideTheText_ReplacesFromTheStartOfThatNode(int protocol)
    {
        CompletionResult result = VanillaTree(protocol).CompleteLocally("execute positioned ~ ~ ~ run say hi", 12);

        Assert.Equal(8, result.RangeStart);
        Assert.Equal(12, result.RangeEnd);
        Assert.Contains(result.Suggestions, suggestion => suggestion.Text == "positioned");
    }

    [Theory]
    [MemberData(nameof(CapturedProtocols))]
    public void AMessage_WithAMalformedSelector_IsRejected_AndAPlainAtSignIsText(int protocol)
    {
        ServerCommandTree tree = VanillaTree(protocol);

        AssertSigned(tree, "say mail me@sample.com @ or @x", "mail me@sample.com @ or @x");
        AssertSigned(tree, "msg Steve @e[type=pig, limit=2] and @everyone", "@e[type=pig, limit=2] and @everyone");
        Assert.Empty(tree.GetSignedArguments("msg Steve look at @e[limit"));
        Assert.Empty(tree.GetSignedArguments("say @a[colour=red]"));
    }

    [Theory]
    [MemberData(nameof(CapturedProtocols))]
    public void AnEntityType_MustBeRegistered_ButATagNeedNotExist(int protocol)
    {
        ServerCommandTree tree = VanillaTree(protocol);

        foreach (string option in (string[])["pig", "!pig", "minecraft:pig", "#minecraft:raiders", "!#plyer", "#a:b"])
            AssertSigned(tree, $"say hi @e[type={option}]", $"hi @e[type={option}]");

        foreach (string option in (string[])["plyer", "!plyer", "a:pig", "minecraft:plyer", ""])
            Assert.Empty(tree.GetSignedArguments($"say hi @e[type={option}]"));

        Assert.Empty(tree.GetSignedArguments("msg @a[type=plyer] hi"));
    }

    [Theory]
    [InlineData(759, false)]
    [InlineData(763, false)]
    [InlineData(765, false)]
    [InlineData(766, false)]
    [InlineData(767, true)]
    [InlineData(768, true)]
    [InlineData(769, true)]
    [InlineData(770, true)]
    [InlineData(771, false)]
    [InlineData(772, false)]
    [InlineData(773, false)]
    [InlineData(774, true)]
    [InlineData(775, true)]
    [InlineData(776, true)]
    [InlineData(777, true)]
    [InlineData(778, true)]
    [InlineData(779, true)]
    public void SelectorPermission_IsCheckedOnlyWhereTheVanillaClientChecksIt(int protocol, bool isChecked)
    {
        UmpkClient client = Client(protocol);
        client.State.ServerCommands.Update(Tree(
            Node(CommandNodeKind.Root, null, null, [1, 4]),
            Node(CommandNodeKind.Literal, "msg", null, [2]),
            Node(CommandNodeKind.Argument, "targets", "minecraft:entity", [3]),
            Node(CommandNodeKind.Argument, "message", "minecraft:message", []),
            Node(CommandNodeKind.Literal, "kick", null, [5]),
            Node(CommandNodeKind.Argument, "targets", "minecraft:game_profile", [3])));
        ServerCommandTree tree = client.State.ServerCommands.Tree!;

        // The level can change while the tree stays the same.
        foreach (int level in (int[])[0, 1, 2, 4, 0])
        {
            client.State.Self.PermissionLevel = level;
            bool allowed = !isChecked || level >= 2;
            foreach (string command in (string[])["msg @a hi", "kick @a hi"])
                if (allowed)
                    AssertSigned(tree, command, "hi");
                else
                    Assert.Empty(tree.GetSignedArguments(command));

            AssertSigned(tree, "msg Steve hi @a", "hi @a");

            // Without the permission a selector inside a message is plain text, so it cannot be malformed.
            if (allowed)
                Assert.Empty(tree.GetSignedArguments("msg Steve look at @e[limit"));
            else
                AssertSigned(tree, "msg Steve look at @e[limit", "look at @e[limit");
        }
    }

    [Fact]
    public void AMessageLongerThan256Characters_IsSignedOnlyBeforeItemComponents()
    {
        string command = "say " + new string('a', 257);

        Assert.Single(VanillaTree(763).GetSignedArguments(command));
        Assert.Empty(VanillaTree(769).GetSignedArguments(command));
        Assert.Single(VanillaTree(769).GetSignedArguments(command[..^1]));
    }

    [Fact]
    public void SiblingArguments_AreAllTried_AndTheOneThatReadsTheCommandWins()
    {
        // c <amount> | c <message>, and c <target> <message>.
        ServerCommandTree tree = Tree(
            Node(CommandNodeKind.Root, null, null, [1]),
            Node(CommandNodeKind.Literal, "c", null, [2, 3]),
            Node(CommandNodeKind.Argument, "amount", "minecraft:integer", []),
            Node(CommandNodeKind.Argument, "position", "minecraft:block_pos", [4]),
            Node(CommandNodeKind.Argument, "message", "minecraft:message", []));

        Assert.Empty(tree.GetSignedArguments("c 5"));
        Assert.Equal("hi", Assert.Single(tree.GetSignedArguments("c 5 6 7 hi")).Value);
    }

    [Fact]
    public void ARedirectBelowTheRoot_KeepsItsMessageSigned()
    {
        // tell -> msg <message>, as vanilla's aliases do.
        ServerCommandTree tree = Tree(
            Node(CommandNodeKind.Root, null, null, [1, 2]),
            Node(CommandNodeKind.Literal, "msg", null, [3]),
            Node(CommandNodeKind.Literal, "tell", null, [], redirect: 1),
            Node(CommandNodeKind.Argument, "message", "minecraft:message", []));

        Assert.Equal(new SignedArgumentSpan("message", "hi", 5, 2), Assert.Single(tree.GetSignedArguments("tell hi")));
    }

    [Fact]
    public void AStringKeyedTree_UsesTheSyntaxFromBefore1_19_WhateverTheRegistry()
    {
        CommandNodeData item = Node(CommandNodeKind.Argument, "item", "minecraft:item_stack", [3]);
        ServerCommandTree tree = Tree(
            Node(CommandNodeKind.Root, null, null, [1]),
            Node(CommandNodeKind.Literal, "give", null, [2]),
            item with { Argument = item.Argument! with { ParserId = -1 } },
            Node(CommandNodeKind.Literal, "now", null, []));

        AssertCompletes(tree, "give stone{a:\"b c\"} n", "now");
        AssertCompletes(tree, "give stone[a=1] n", "now", expected: false);
    }

    [Fact]
    public void LiteralSuggestions_AreOfferedLocally_AndNeedNoServer()
    {
        CommandNodeData rule = Node(CommandNodeKind.Argument, "rule", "minecraft:word", [3]);
        CommandArgumentData argument = rule.Argument! with
        {
            SuggestionProvider = Identifier.Minecraft("literal"),
            SuggestionLiterals = ["fire_damage", "minecraft.Fire", "spawn_mobs", "fire"],
        };
        ServerCommandTree tree = Tree(
            Node(CommandNodeKind.Root, null, null, [1]),
            Node(CommandNodeKind.Literal, "rule", null, [2]),
            rule with { Argument = argument },
            Node(CommandNodeKind.Literal, "on", null, []));

        // The typed text matches at the start of a word in any case, and the text itself is not offered again.
        Assert.Equal(["fire_damage", "minecraft.Fire"], tree.CompleteLocally("rule fire", 9).Suggestions.Select(suggestion => suggestion.Text));
        Assert.Equal(["spawn_mobs"], tree.CompleteLocally("rule MOB", 8).Suggestions.Select(suggestion => suggestion.Text));
        Assert.Equal(4, tree.CompleteLocally("rule ", 5).Suggestions.Length);
        Assert.Equal((5, 9), (tree.CompleteLocally("rule fire", 9).RangeStart, tree.CompleteLocally("rule fire", 9).RangeEnd));
        Assert.False(tree.NeedsServerCompletion("rule fire", 9));
    }

    [Fact]
    public void LiteralSuggestions_ReplaceTheServerSuggestionsOfTheArgumentType()
    {
        CommandNodeData team = Node(CommandNodeKind.Argument, "team", "minecraft:team", []);
        ServerCommandTree tree = Tree(
            Node(CommandNodeKind.Root, null, null, [1]),
            team with { Argument = team.Argument! with { SuggestionProvider = Identifier.Minecraft("literal"), SuggestionLiterals = ["red"] } });

        AssertCompletes(tree, "r", "red");
        Assert.False(tree.NeedsServerCompletion("r", 1));
    }

    [Fact]
    public async Task ATreeOfMutuallyNestedArguments_DoesNotCostOneVisitPerPath()
    {
        // Every argument can follow every other one, so a command of n words has 24^n paths and none reaches a message.
        const int Count = 24;
        int[] all = [.. Enumerable.Range(1, Count)];
        ServerCommandTree tree = Tree(
            [Node(CommandNodeKind.Root, null, null, all), .. all.Select(index => Node(CommandNodeKind.Argument, "a" + index, "minecraft:word", all))]);
        string command = string.Join(' ', Enumerable.Repeat("x", 100)) + " !";

        Task<IReadOnlyList<SignedArgumentSpan>> parse = Task.Run(() => tree.GetSignedArguments(command));

        Assert.Empty(await parse.WaitAsync(TimeSpan.FromSeconds(20)));
    }

    [Fact]
    public async Task APatternThatBacktracksWithoutEnd_IsAbandoned()
    {
        CommandNodeData text = Node(CommandNodeKind.Argument, "text", "minecraft:pattern", []);
        text = text with { Argument = text.Argument! with { Properties = new PatternArgumentProperties("(a+)+$", null) } };
        int[] all = [.. Enumerable.Range(1, 50)];
        ServerCommandTree tree = Tree([Node(CommandNodeKind.Root, null, null, all), .. all.Select(_ => text)]);

        Task<bool> parse = Task.Run(() => tree.NeedsServerCompletion(new string('a', 40) + "!", 41));

        Assert.False(await parse.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Theory]
    [InlineData("minecraft:nbt_tag", '[')]
    [InlineData("minecraft:component", '[')]
    [InlineData("minecraft:nbt_tag", 'a')]
    public void DeeplyNestedText_IsRejected(string parser, char kind)
    {
        ServerCommandTree tree = Tree(Node(CommandNodeKind.Root, null, null, [1]), Node(CommandNodeKind.Argument, "value", parser, []));
        string text = kind == 'a' ? string.Concat(Enumerable.Repeat("a(", 200_000)) : new string(kind, 200_000);

        Assert.Empty(tree.GetSignedArguments(text));
    }

    [Fact]
    public void AVeryLongCommand_DoesNotOverflowTheStack()
    {
        ServerCommandTree tree = Tree(Node(CommandNodeKind.Root, null, null, [1]), Node(CommandNodeKind.Literal, "a", null, [], redirect: 0));

        Assert.Empty(tree.GetSignedArguments(string.Join(' ', Enumerable.Repeat("a", 200_000))));
    }

    // Vanilla names the argument "message" in every command but /me, where it is "action".
    private static void AssertSigned(ServerCommandTree tree, string command, string message)
    {
        string name = command.StartsWith("me ", StringComparison.Ordinal) ? "action" : "message";
        Assert.Equal([new SignedArgumentSpan(name, message, command.Length - message.Length, message.Length)], tree.GetSignedArguments(command));
    }

    private static void AssertCompletes(ServerCommandTree tree, string input, string suggestion, bool expected = true) =>
        Assert.Equal(expected, tree.CompleteLocally(input, input.Length).Suggestions.Any(candidate => candidate.Text == suggestion));

    private static ServerCommandTree Tree(params CommandNodeData[] nodes) =>
        ServerCommandTree.Build(new CommandTreeData([.. nodes], 0), ArgumentTypeRegistry.V26_4);

    private static CommandNodeData Node(CommandNodeKind kind, string? name, string? parser, int[] children, int redirect = -1) =>
        new(
            kind,
            (byte)((byte)kind | (children.Length == 0 ? 0x04 : 0) | (redirect >= 0 ? 0x08 : 0)),
            [.. children],
            redirect,
            name,
            parser is null ? null : new CommandArgumentData(0, parser, ArgumentParserProperties.Empty, null));

    // The tree goes through the state of an operator's session, which knows how the version parses and signs commands.
    private static ServerCommandTree VanillaTree(int protocol)
    {
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
        ProtocolDescriptor descriptor = version!.Protocol;
        PhaseRegistry registry = descriptor.GetRegistry(ProtocolPhase.Play, PacketFlow.Clientbound);
        string directory = Path.Combine(RepoRoot(), "fixtures", "commands", protocol.ToString(System.Globalization.CultureInfo.InvariantCulture));
        byte[] body = File.ReadAllBytes(Directory.EnumerateFiles(directory, "*.bin").Single(path => !path.EndsWith("-default.bin", StringComparison.Ordinal)));
        int wireId = registry.Packets.Single(entry => entry.Type.Id == CommandsPackets.Clientbound.Commands.Id).WireId;
        Assert.True(registry.TryGetInbound(wireId, out BoundPacketCodec codec));
        var packet = (ClientboundCommandsPacket)codec.Decode(body, PacketCodecContext.Registryless);

        UmpkClient client = Client(protocol);
        client.State.Self.PermissionLevel = 4;
        client.State.ServerCommands.Update(ServerCommandTree.Build(packet.Tree, descriptor.Features.ArgumentTypes));
        return client.State.ServerCommands.Tree!;
    }

    private static UmpkClient Client(int protocol)
    {
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
        UmpkClient client = new UmpkClientBuilder().UseVersion(version!).UseProfile(new GameProfile(Guid.NewGuid(), "Parser")).Build();
        client.State.Registries = JavaGameData.Registries(protocol);
        return client;
    }

    private static string RepoRoot()
    {
        string directory = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(directory, "fixtures", "commands")))
            directory = Path.GetDirectoryName(directory)!;

        return directory;
    }
}
