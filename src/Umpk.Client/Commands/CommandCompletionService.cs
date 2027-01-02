using System.Collections.Immutable;
using Umpk.Client.Internal;
using Umpk.Commands;
using Umpk.Geometry;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Client.Commands;

/// <summary>The server tab-complete round trip: correlates a <c>command_suggestion</c> request with its <c>command_suggestions</c> response by transaction id, as the vanilla client does. Before 1.13 neither packet carries an id, so a response belongs to the pending request. A completion request allocates a transaction id, sends the request, and awaits the matching response; the applier for the response packet resolves the pending request. Owned by the session; there is one per <see cref="UmpkClient"/>, so no statics.</summary>
/// <remarks>Only the newest request is pending. From 26.3 the server answers no older one, and the vanilla client of every version cancels the older one itself.</remarks>
internal sealed class CommandCompletionService
{
    private readonly IPacketSink _sink;

    // Held while a request is sent, so the newest request is also the last one the server receives.
    private readonly SemaphoreSlim _sendGate = new(1, 1);
    private PendingRequest? _pending;
    private int _nextTransactionId;
    private int _unansweredLegacy;

    public CommandCompletionService(IPacketSink sink) => _sink = sink;

    /// <summary>Forgets the requests of an earlier session, whose responses never arrive.</summary>
    public void ResetSession() => Interlocked.Exchange(ref _unansweredLegacy, 0);

    /// <summary>Sends a server tab-complete request for the input at the cursor and awaits the response. The vanilla client sends the whole command (with the leading slash) as the request text. Returns the server's suggestions mapped to <see cref="CompletionResult"/>.</summary>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled, or a later request replaced this one.</exception>
    public Task<CompletionResult> RequestAsync(string requestText, CancellationToken ct) =>
        RequestAsync(requestText, request => new ServerboundCommandSuggestionPacket(request.TransactionId, requestText), ct);

    /// <summary>The form of the request before 1.13, where the server completes the last word of any chat text and there is no command tree.</summary>
    /// <param name="requestText">The text before the cursor, with the leading slash of a command.</param>
    /// <param name="lookedAtBlock">The block at the crosshair, which the server offers as coordinates.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled, or a later request replaced this one.</exception>
    public Task<CompletionResult> RequestLegacyAsync(string requestText, BlockPos? lookedAtBlock, CancellationToken ct) =>
        RequestAsync(
            requestText,
            request =>
            {
                request.OlderReplies = Interlocked.Increment(ref _unansweredLegacy) - 1;
                return new ServerboundLegacyTabCompletePacket(requestText, lookedAtBlock, AssumeCommand: false);
            },
            ct);

    private async Task<CompletionResult> RequestAsync(string requestText, Func<PendingRequest, object> createPacket, CancellationToken ct)
    {
        var request = new PendingRequest(Interlocked.Increment(ref _nextTransactionId) & 0x7FFFFFFF, requestText);
        Interlocked.Exchange(ref _pending, request)?.Result.TrySetCanceled(CancellationToken.None);

        try
        {
            await _sendGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (ReferenceEquals(Volatile.Read(ref _pending), request))
                    await _sink.SendAsync(createPacket(request), ct).ConfigureAwait(false);
            }
            finally
            {
                _sendGate.Release();
            }

            return await request.Result.Task.WaitAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.CompareExchange(ref _pending, null, request);
        }
    }

    /// <summary>Resolves the pending request that matches a server response, if any.</summary>
    public void Complete(ClientboundCommandSuggestionsPacket response)
    {
        PendingRequest? request = Volatile.Read(ref _pending);
        if (request is null || request.TransactionId != response.TransactionId)
            return;

        var builder = ImmutableArray.CreateBuilder<CompletionSuggestion>(response.Suggestions.Count);
        int end = response.RangeStart + response.RangeLength;
        foreach (CommandSuggestion s in response.Suggestions)
        {
            // ToPlainText, not ToString: Component is a record, so ToString renders the C# object graph ("Component { Content = TextContent { Text = Nearest player, ... } }") and THAT string was what a host put in its suggestion popup. ToPlainText is the flattening that mirrors vanilla plain-text rendering, which is what a tooltip actually is.
            builder.Add(new CompletionSuggestion(s.Text, response.RangeStart, end, s.Tooltip?.ToPlainText()));
        }

        request.Result.TrySetResult(new CompletionResult(response.RangeStart, end, builder.ToImmutable()));
    }

    /// <summary>Resolves the pending request with a response from before 1.13. Each match replaces the word before the cursor, and a match for the first word of a command has its slash.</summary>
    /// <remarks>The response has no id, so the answer to a replaced request can arrive first. The server only offers text that starts with the typed word, which tells the two apart. Counting alone would fail after a proxy that swallowed one response.</remarks>
    public void Complete(ClientboundLegacyTabCompletePacket response)
    {
        if (Interlocked.Decrement(ref _unansweredLegacy) < 0)
            Interlocked.Exchange(ref _unansweredLegacy, 0);
        if (Volatile.Read(ref _pending) is not { } request)
            return;

        int start = request.Text.LastIndexOf(' ') + 1;
        int end = request.Text.Length;
        IEnumerable<string> matches = response.Matches.Where(static match => match.Length > 0);
        if (request.OlderReplies > 0)
        {
            string[] fitting = [.. matches.Where(match => match.AsSpan().StartsWith(request.Text.AsSpan(start), StringComparison.OrdinalIgnoreCase))];
            if (fitting.Length == 0)
            {
                request.OlderReplies--;
                return;
            }

            matches = fitting;
        }

        ImmutableArray<CompletionSuggestion> suggestions =
            [.. matches.Select(match => new CompletionSuggestion(match, start, end, Tooltip: null))];
        request.Result.TrySetResult(new CompletionResult(start, end, suggestions));
    }

    private sealed class PendingRequest(int transactionId, string text)
    {
        public int TransactionId => transactionId;

        public string Text => text;

        /// <summary>How many responses to earlier requests can still arrive before this one's.</summary>
        public int OlderReplies { get; set; }

        public TaskCompletionSource<CompletionResult> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
