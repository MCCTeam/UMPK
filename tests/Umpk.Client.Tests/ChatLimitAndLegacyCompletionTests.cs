using Microsoft.Extensions.Logging.Abstractions;
using Umpk.Client.Actions;
using Umpk.Client.Commands;
using Umpk.Client.Internal;
using Umpk.Client.Tests.Support;
using Umpk.Commands;
using Umpk.Data.Java;
using Umpk.Game.Players;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Packets;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>The chat behaviour that differs on the oldest versions: the length of one message, and completion by the server without a command tree.</summary>
public sealed class ChatLimitAndLegacyCompletionTests
{
    public static TheoryData<int, int> ChatLimits => new()
    {
        { 47, 100 }, { 107, 100 }, { 210, 100 }, { 315, 256 }, { 340, 256 }, { 393, 256 }, { 758, 256 }, { 759, 256 }, { 765, 256 }, { 779, 256 },
    };

    [Theory]
    [MemberData(nameof(ChatLimits))]
    public async Task ALongMessage_IsSplitAtTheLimitOfTheVersion(int protocol, int limit)
    {
        var sink = new RecordingSink();
        string message = string.Concat(Enumerable.Range(0, 200).Select(static i => (i % 1000).ToString("D3", System.Globalization.CultureInfo.InvariantCulture)));

        await Chat(protocol, sink).SendChatAsync(message);

        string[] parts = [.. sink.Packets.Select(static packet => packet is ServerboundLegacyChatPacket legacy ? legacy.Message : ((ServerboundSignedChatPacket)packet).Message)];
        Assert.Equal(message, string.Concat(parts));
        Assert.All(parts[..^1], part => Assert.Equal(limit, part.Length));
        Assert.InRange(parts[^1].Length, 1, limit);
    }

    [Theory]
    [InlineData(47, "/gamem", new[] { "/gamemode", "/gamerule", "" }, 0, new[] { "/gamemode", "/gamerule" })]
    [InlineData(340, "/gamemode creative St", new[] { "Steve", "Stella" }, 19, new[] { "Stella", "Steve" })]
    [InlineData(340, "/gamemode ", new[] { "survival" }, 10, new[] { "survival" })]
    [InlineData(107, "hello St", new[] { "Steve" }, 6, new[] { "Steve" })]
    [InlineData(47, "/x y", new string[0], 0, new string[0])]
    public async Task BeforeTheCommandTree_TheServerCompletesTheLastWord(int protocol, string input, string[] matches, int start, string[] expected)
    {
        var sink = new RecordingSink();
        var completion = new CommandCompletionService(sink);

        Task<CompletionResult> pending = Chat(protocol, sink, completion).CompleteAsync(input + " tail", input.Length);
        while (sink.Packets.Count == 0 && !pending.IsCompleted)
            await Task.Delay(1);

        var request = Assert.IsType<ServerboundLegacyTabCompletePacket>(Assert.Single(sink.Packets));
        Assert.Equal(input, request.Text);
        Assert.Null(request.LookedAtBlock);
        Assert.False(request.AssumeCommand);

        completion.Complete(new ClientboundLegacyTabCompletePacket(matches));
        CompletionResult result = await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(expected, result.Suggestions.Select(static suggestion => suggestion.Text));
        Assert.All(result.Suggestions, suggestion => Assert.Equal((start, input.Length), (suggestion.StartIndex, suggestion.EndIndex)));
    }

    [Theory]
    [InlineData(47, "")]
    [InlineData(393, "/gamem")]
    [InlineData(779, "hello St")]
    public async Task NothingIsRequested_ForEmptyText_OrWithoutATreeOnLaterVersions(int protocol, string input)
    {
        var sink = new RecordingSink();

        Assert.Empty((await Chat(protocol, sink).CompleteAsync(input, input.Length).WaitAsync(TimeSpan.FromSeconds(5))).Suggestions);
        Assert.Empty(sink.Packets);
    }

    [Theory]
    [InlineData(47)]
    [InlineData(340)]
    public async Task TheLegacyResponse_ReachesThePendingRequest(int protocol)
    {
        var harness = new ApplierHarness(Version(protocol));
        Task<CompletionResult> pending = harness.Completions.RequestLegacyAsync("/he", lookedAtBlock: null, CancellationToken.None);

        await harness.ApplyAsync(new ClientboundLegacyTabCompletePacket(["/help"]));

        CompletionSuggestion suggestion = Assert.Single((await pending.WaitAsync(TimeSpan.FromSeconds(5))).Suggestions);
        Assert.Equal(new CompletionSuggestion("/help", 0, 3, null), suggestion);
    }

    private static JavaVersion Version(int protocol)
    {
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion version));
        return version;
    }

    private static ChatActions Chat(int protocol, RecordingSink sink, CommandCompletionService? completion = null)
    {
        JavaVersion version = Version(protocol);
        var services = new ClientSessionServices
        {
            Version = version,
            Options = new ClientOptions { ChatCooldown = TimeSpan.Zero },
            Policies = new ClientPolicies(),
            State = new ClientState(new ClientFeatures().Normalized()),
            Wire = new WireIndex(version),
            Logger = NullLogger.Instance,
            Scheduler = new Umpk.Hosting.ChannelSessionScheduler(),
        };
        UmpkClient client = new UmpkClientBuilder().UseVersion(version).UseProfile(new GameProfile(Guid.NewGuid(), "Chatter")).Build();
        var source = new ClientCommandSource(client, static (_, _) => ValueTask.CompletedTask);
        return new ChatActions(sink, services, completion ?? new CommandCompletionService(sink), new CommandService<ClientCommandSource>(), () => source, static (send, ct) => send(null, ct));
    }
}
