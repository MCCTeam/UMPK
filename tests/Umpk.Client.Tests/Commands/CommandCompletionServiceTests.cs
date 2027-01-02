using System.Collections.Immutable;
using Umpk.Client.Commands;
using Umpk.Client.Internal;
using Umpk.Client.Tests.Support;
using Umpk.Commands;
using Umpk.Protocol.Java.Packets;
using Umpk.Text;
using Xunit;

namespace Umpk.Client.Tests.Commands;

/// <summary>Tests the server tab-complete round trip correlator: a request allocates a transaction id and sends a <c>command_suggestion</c> packet; the matching <c>command_suggestions</c> response resolves the pending request. A response with a mismatched transaction id is ignored.</summary>
public sealed class CommandCompletionServiceTests
{
    [Fact]
    public async Task RequestAsync_CorrelatesResponseByTransactionId()
    {
        var sink = new RecordingSink();
        var service = new CommandCompletionService(sink);

        Task<CompletionResult> pending = service.RequestAsync("/msg Ste", CancellationToken.None);

        // The request was sent; extract its transaction id.
        var request = Assert.IsType<ServerboundCommandSuggestionPacket>(Assert.Single(sink.Packets));
        Assert.Equal("/msg Ste", request.Command);

        // Feed the matching response.
        var response = new ClientboundCommandSuggestionsPacket(
            request.TransactionId, 5, 3,
            [new CommandSuggestion("Steve", Component.Text("player")), new CommandSuggestion("Stella", null)]);
        service.Complete(response);

        CompletionResult result = await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(5, result.RangeStart);
        Assert.Equal(8, result.RangeEnd);
        Assert.Collection(result.Suggestions,
            s => Assert.Equal("Steve", s.Text),
            s => Assert.Equal("Stella", s.Text));
    }

    [Fact]
    public async Task Complete_WithUnknownTransaction_IsIgnored()
    {
        var sink = new RecordingSink();
        var service = new CommandCompletionService(sink);

        Task<CompletionResult> pending = service.RequestAsync("/x", CancellationToken.None);
        var request = Assert.IsType<ServerboundCommandSuggestionPacket>(Assert.Single(sink.Packets));

        // A response for a different transaction must not resolve the pending request.
        service.Complete(new ClientboundCommandSuggestionsPacket(
            request.TransactionId + 999, 0, 0, ImmutableArray<CommandSuggestion>.Empty.ToArray()));
        Assert.False(pending.IsCompleted);

        // The correct one resolves it.
        service.Complete(new ClientboundCommandSuggestionsPacket(
            request.TransactionId, 0, 0, ImmutableArray<CommandSuggestion>.Empty.ToArray()));
        CompletionResult result = await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(result.Suggestions);
    }

    [Fact]
    public async Task RequestAsync_CancelsTheRequestItReplaces_AndIgnoresItsLateResponse()
    {
        var sink = new RecordingSink();
        var service = new CommandCompletionService(sink);

        Task<CompletionResult> older = service.RequestAsync("/m", CancellationToken.None);
        Task<CompletionResult> newer = service.RequestAsync("/ms", CancellationToken.None);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => older.WaitAsync(TimeSpan.FromSeconds(5)));
        int[] ids = [.. sink.Packets.Cast<ServerboundCommandSuggestionPacket>().Select(packet => packet.TransactionId)];
        Assert.Equal(2, ids.Distinct().Count());

        // Servers before 26.3 still answer the replaced request.
        service.Complete(new ClientboundCommandSuggestionsPacket(ids[0], 1, 1, [new CommandSuggestion("me", null)]));
        Assert.False(newer.IsCompleted);

        service.Complete(new ClientboundCommandSuggestionsPacket(ids[1], 1, 2, [new CommandSuggestion("msg", null)]));
        CompletionResult result = await newer.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("msg", Assert.Single(result.Suggestions).Text);
    }

    [Fact]
    public async Task RequestAsync_SendsTheNewestRequestLast_WhenSendsAreSlow()
    {
        var sink = new GatedSink();
        var service = new CommandCompletionService(sink);

        Task<CompletionResult> first = service.RequestAsync("/a", CancellationToken.None);
        Task<CompletionResult> second = service.RequestAsync("/b", CancellationToken.None);
        Task<CompletionResult> third = service.RequestAsync("/c", CancellationToken.None);
        sink.Open();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(TimeSpan.FromSeconds(5)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.WaitAsync(TimeSpan.FromSeconds(5)));
        ServerboundCommandSuggestionPacket newest = await sink.Newest.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("/c", sink.Sent[^1]);
        Assert.DoesNotContain("/b", sink.Sent);

        service.Complete(new ClientboundCommandSuggestionsPacket(newest.TransactionId, 0, 0, []));
        Assert.Empty((await third.WaitAsync(TimeSpan.FromSeconds(5))).Suggestions);
    }

    [Fact]
    public async Task RequestAsync_CancelledByItsCaller_LeavesTheNextRequestAlone()
    {
        var sink = new RecordingSink();
        var service = new CommandCompletionService(sink);
        using var cancellation = new CancellationTokenSource();

        Task<CompletionResult> cancelled = service.RequestAsync("/a", cancellation.Token);
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.WaitAsync(TimeSpan.FromSeconds(5)));

        Task<CompletionResult> next = service.RequestAsync("/b", CancellationToken.None);
        int id = ((ServerboundCommandSuggestionPacket)sink.Packets[^1]).TransactionId;
        service.Complete(new ClientboundCommandSuggestionsPacket(id, 0, 0, []));

        Assert.Empty((await next.WaitAsync(TimeSpan.FromSeconds(5))).Suggestions);
    }

    /// <summary>A sink whose sends do not finish until it is opened.</summary>
    private sealed class GatedSink : IPacketSink
    {
        private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<ServerboundCommandSuggestionPacket> _newest = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public List<string> Sent { get; } = [];

        public void Open() => _gate.SetResult();

        public Task<ServerboundCommandSuggestionPacket> Newest => _newest.Task;

        public async ValueTask SendAsync(object packet, CancellationToken ct)
        {
            await _gate.Task.WaitAsync(ct);
            var request = (ServerboundCommandSuggestionPacket)packet;
            lock (Sent)
                Sent.Add(request.Command);

            if (request.Command == "/c")
                _newest.TrySetResult(request);
        }

        public ValueTask SendFrameAsync(int wireId, ReadOnlyMemory<byte> payload, CancellationToken ct) => ValueTask.CompletedTask;
    }
}
