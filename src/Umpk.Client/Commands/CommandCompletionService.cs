using System.Collections.Immutable;
using Umpk.Client.Internal;
using Umpk.Commands;
using Umpk.Protocol.Java.Packets;

namespace Umpk.Client.Commands;

/// <summary>The server tab-complete round trip: correlates a <c>command_suggestion</c> request with its <c>command_suggestions</c> response by transaction id, as the vanilla client does. A completion request allocates a transaction id, sends the request, and awaits the matching response; the applier for the response packet resolves the pending request. Owned by the session; there is one per <see cref="UmpkClient"/>, so no statics.</summary>
/// <remarks>Only the newest request is pending. From 26.3 the server answers no older one, and the vanilla client of every version cancels the older one itself.</remarks>
internal sealed class CommandCompletionService
{
    private readonly IPacketSink _sink;

    // Held while a request is sent, so the newest request is also the last one the server receives.
    private readonly SemaphoreSlim _sendGate = new(1, 1);
    private PendingRequest? _pending;
    private int _nextTransactionId;

    public CommandCompletionService(IPacketSink sink) => _sink = sink;

    /// <summary>Sends a server tab-complete request for the input at the cursor and awaits the response. The vanilla client sends the whole command (with the leading slash) as the request text. Returns the server's suggestions mapped to <see cref="CompletionResult"/>.</summary>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled, or a later request replaced this one.</exception>
    public async Task<CompletionResult> RequestAsync(string requestText, CancellationToken ct)
    {
        var request = new PendingRequest(Interlocked.Increment(ref _nextTransactionId) & 0x7FFFFFFF);
        Interlocked.Exchange(ref _pending, request)?.Result.TrySetCanceled(CancellationToken.None);

        try
        {
            await _sendGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (ReferenceEquals(Volatile.Read(ref _pending), request))
                    await _sink.SendAsync(new ServerboundCommandSuggestionPacket(request.TransactionId, requestText), ct).ConfigureAwait(false);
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

    private sealed record PendingRequest(int TransactionId)
    {
        public TaskCompletionSource<CompletionResult> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
