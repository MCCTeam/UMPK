using System.IO.Pipelines;
using System.Net.Sockets;
using Umpk.Protocol.Java.Transport;

namespace Umpk.IntegrationTests;

/// <summary>Opens ordinary TCP connections and keeps a copy of every byte that crosses the socket, below framing, compression and encryption. One instance records one connection at a time; a new connection starts a new recording.</summary>
internal sealed class WireTapConnectionFactory : IConnectionFactory
{
    /// <summary>The bytes the server sent on the current connection.</summary>
    public ByteRecording Inbound { get; private set; } = new();

    /// <summary>The bytes the client sent on the current connection.</summary>
    public ByteRecording Outbound { get; private set; } = new();

    public async ValueTask<IDuplexPipe> ConnectAsync(ServerEndpoint endpoint, CancellationToken ct)
    {
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(endpoint.Host, endpoint.Port, ct).ConfigureAwait(false);
        }
        catch
        {
            socket.Dispose();
            throw;
        }

        Inbound = new ByteRecording();
        Outbound = new ByteRecording();
        return new TappedPipe(new TapStream(new NetworkStream(socket, ownsSocket: true), Inbound, Outbound));
    }

    /// <summary>A thread-safe, append-only byte log.</summary>
    internal sealed class ByteRecording
    {
        private readonly MemoryStream _bytes = new();

        public long Length
        {
            get
            {
                lock (_bytes)
                    return _bytes.Length;
            }
        }

        public void Append(ReadOnlySpan<byte> bytes)
        {
            lock (_bytes)
                _bytes.Write(bytes);
        }

        public byte[] ToArray()
        {
            lock (_bytes)
                return _bytes.ToArray();
        }

        public bool Contains(ReadOnlySpan<byte> needle) => ToArray().AsSpan().IndexOf(needle) >= 0;
    }

    private sealed class TappedPipe(Stream stream) : IDuplexPipe, IAsyncDisposable
    {
        public PipeReader Input { get; } = PipeReader.Create(stream, new StreamPipeReaderOptions(leaveOpen: true));

        public PipeWriter Output { get; } = PipeWriter.Create(stream, new StreamPipeWriterOptions(leaveOpen: true));

        public ValueTask DisposeAsync() => stream.DisposeAsync();
    }

    private sealed class TapStream(Stream inner, ByteRecording inbound, ByteRecording outbound) : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            int read = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            inbound.Append(buffer.Span[..read]);
            return read;
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            outbound.Append(buffer.Span);
            await inner.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
        }

        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);

        public override void Flush() => inner.Flush();

        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = inner.Read(buffer, offset, count);
            inbound.Append(buffer.AsSpan(offset, read));
            return read;
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            outbound.Append(buffer.AsSpan(offset, count));
            inner.Write(buffer, offset, count);
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                inner.Dispose();

            base.Dispose(disposing);
        }
    }
}
