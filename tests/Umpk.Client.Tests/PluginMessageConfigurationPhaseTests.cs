using System.IO.Pipelines;
using System.Text;
using Umpk.Client.Events;
using Umpk.Client.Plugins;
using Umpk.Client.Tests.Support;
using Umpk.Data.Java;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Umpk.Protocol.Java.Transport;
using Umpk.TestKit.Server;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>Play-phase plugin messages around a play-to-configuration switch. A server that has read the configuration acknowledgement decodes with the configuration packet table, so a play frame written after it ends the session.</summary>
public sealed class PluginMessageConfigurationPhaseTests
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(30);
    private static readonly Identifier Channel = new("voicechat", "request");
    private static readonly Identifier CustomPayload = Identifier.Minecraft("custom_payload");

    /// <summary>The connection is in the configuration phase when the host sends.</summary>
    [Theory]
    [InlineData(764)]
    [InlineData(777)]
    [InlineData(778)]
    [InlineData(779)]
    public async Task SendDuringConfiguration_ThrowsAndWritesNothing(int protocol)
    {
        await using Session session = await Session.StartAsync(protocol);
        await session.StartConfigurationAsync();
        await session.SendConfigurationKeepAliveAsync();

        Assert.IsType<ProtocolViolationException>(await session.TrySendAsync());

        Assert.Equal([ConfigurationPackets.Serverbound.FinishConfiguration.Id], await session.FinishConfigurationAsync());

        // The refusal ends with the switch: the session is still up and the next send goes out.
        await session.WaitForPlayAsync();
        Assert.Null(await session.TrySendAsync());
        Assert.Equal(CustomPayload, await session.NextIdAsync(ProtocolPhase.Play));
    }

    /// <summary>The event is published after the acknowledgement was written and before the configuration driver starts.</summary>
    [Theory]
    [InlineData(764)]
    [InlineData(777)]
    [InlineData(778)]
    [InlineData(779)]
    public async Task SendRightAfterTheAcknowledgement_ThrowsAndWritesNothing(int protocol)
    {
        await using Session session = await Session.StartAsync(protocol);
        var sent = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Client.Events.Subscribe<PhaseChanged>(async e =>
        {
            if (e.Phase != ProtocolPhase.Configuration)
                return;

            sent.TrySetResult(await session.TrySendAsync());
        });

        await session.StartConfigurationAsync();
        Assert.IsType<ProtocolViolationException>(await sent.Task.WaitAsync(session.Token));

        Assert.Equal([ConfigurationPackets.Serverbound.FinishConfiguration.Id], await session.FinishConfigurationAsync());
    }

    /// <summary>The register convention is a play-phase one. A change made during configuration waits, and only the net difference is announced when play returns.</summary>
    [Theory]
    [InlineData(764)]
    [InlineData(777)]
    [InlineData(778)]
    [InlineData(779)]
    public async Task RegistrationsChangedDuringConfiguration_AreAnnouncedWhenPlayReturns(int protocol)
    {
        await using Session session = await Session.StartAsync(protocol);
        PluginChannelRegistration removed = session.Client.Channels.RegisterPlay(new Identifier("test", "removed"), _ => { });
        using PluginChannelRegistration kept = session.Client.Channels.RegisterPlay(new Identifier("test", "kept"), _ => { });
        Assert.Equal("minecraft:register test:removed", await session.NextPayloadAsync());
        Assert.Equal("minecraft:register test:kept", await session.NextPayloadAsync());

        await session.StartConfigurationAsync();
        await session.SendConfigurationKeepAliveAsync();
        removed.Dispose();
        session.Client.Channels.RegisterPlay(new Identifier("test", "brief"), _ => { }).Dispose();
        using PluginChannelRegistration added = session.Client.Channels.RegisterPlay(new Identifier("test", "added"), _ => { });

        Assert.Equal([ConfigurationPackets.Serverbound.FinishConfiguration.Id], await session.FinishConfigurationAsync());
        Assert.Equal("minecraft:register test:added", await session.NextPayloadAsync());
        Assert.Equal("minecraft:unregister test:removed", await session.NextPayloadAsync());
        await session.TrySendAsync();
        Assert.StartsWith("voicechat:request", await session.NextPayloadAsync(), StringComparison.Ordinal);
    }

    /// <summary>Host threads send without a pause while the server switches the client back and forth. Each frame must come from the packet table that the server uses at that point, so nothing may slip in after the acknowledgement or before the finish acknowledgement.</summary>
    [Fact]
    public async Task ConcurrentSendsAcrossRepeatedSwitches_NeverUseTheWrongPacketTable()
    {
        await using Session session = await Session.StartAsync(777);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(session.Token);
        Task<int>[] senders = [.. Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
        {
            int delivered = 0;
            while (!stop.IsCancellationRequested)
            {
                Exception? refused = await session.TrySendAsync();
                if (refused is null)
                    delivered++;
                else
                    Assert.IsType<ProtocolViolationException>(refused);

                await Task.Yield();
            }

            return delivered;
        }))];

        for (int i = 0; i < 100; i++)
        {
            // Reads play frames up to the acknowledgement, so an id outside the play table would show up in the next line.
            await session.StartConfigurationAsync();
            Assert.Equal([ConfigurationPackets.Serverbound.FinishConfiguration.Id], await session.FinishConfigurationAsync());
            Assert.Equal(CustomPayload, await session.NextIdAsync(ProtocolPhase.Play));
        }

        Task drain = session.DrainAsync(stop.Token);
        await stop.CancelAsync();
        Assert.All(await Task.WhenAll(senders), delivered => Assert.NotEqual(0, delivered));
        await drain;
    }

    private sealed class Session : IAsyncDisposable
    {
        private readonly CancellationTokenSource _cts = new(Budget);
        private readonly FakeJavaServer _server = FakeJavaServer.Create();
        private readonly JavaVersion _version;

        private Session(JavaVersion version)
        {
            _version = version;
            Client = new UmpkClientBuilder()
                .UseVersion(version)
                .UseProfile(new GameProfile(Guid.NewGuid(), "Tester"))
                .UseConnectionFactory(new PipeConnectionFactory(_server.ClientPipe))
                .UseStaticRegistries(JavaGameData.Registries(version.Version.Protocol))
                .ConfigureFeatures(features =>
                {
                    features.Physics = false;
                    features.Pathfinding = false;
                })
                .Build();
        }

        public UmpkClient Client { get; }

        public CancellationToken Token => _cts.Token;

        public static async Task<Session> StartAsync(int protocol)
        {
            Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion version));
            var session = new Session(version);
            Task connect = session.Client.ConnectAsync(new ServerEndpoint("test", 25565), session.Token);
            await ScriptedServer.DriveToPlayAsync(session._server, version, session.Token);
            await connect.WaitAsync(session.Token);
            return session;
        }

        /// <summary>Sends a play plugin message and returns the exception, if any.</summary>
        public Task<Exception?> TrySendAsync() =>
            Record.ExceptionAsync(() => Client.Channels.SendAsync(Channel, new byte[] { 1, 2, 3 }, Token).AsTask());

        /// <summary>Starts the switch and reads up to the acknowledgement, where a vanilla server changes its packet table.</summary>
        public async Task StartConfigurationAsync()
        {
            await ScriptedServer.SendAsync(_server, _version.Protocol, ProtocolPhase.Play, new ClientboundStartConfigurationPacket(), Token);
            while (await NextIdAsync(ProtocolPhase.Play) != PlayPackets.Serverbound.ConfigurationAcknowledged.Id)
            {
            }

            _server.ServerConnection.SetPhase(ProtocolPhase.Configuration);
        }

        /// <summary>A round trip that proves the client is inside the configuration driver.</summary>
        public async Task SendConfigurationKeepAliveAsync()
        {
            await ScriptedServer.SendAsync(_server, _version.Protocol, ProtocolPhase.Configuration, new ClientboundConfigKeepAlivePacket(7), Token);
            Assert.Equal(ConfigurationPackets.Serverbound.KeepAlive.Id, await NextIdAsync(ProtocolPhase.Configuration));
        }

        /// <summary>Ends the switch and returns every packet the client wrote, up to and including the finish acknowledgement.</summary>
        public async Task<List<Identifier>> FinishConfigurationAsync()
        {
            await ScriptedServer.SendAsync(_server, _version.Protocol, ProtocolPhase.Configuration, new ClientboundFinishConfigurationPacket(), Token);
            var ids = new List<Identifier>();
            do
                ids.Add(await NextIdAsync(ProtocolPhase.Configuration));
            while (ids[^1] != ConfigurationPackets.Serverbound.FinishConfiguration.Id);
            _server.ServerConnection.SetPhase(ProtocolPhase.Play);
            return ids;
        }

        /// <summary>Resolves the next frame with the packet table of <paramref name="phase"/>, as the server does. An id that the table does not have is reported by number.</summary>
        public async Task<Identifier> NextIdAsync(ProtocolPhase phase)
        {
            InboundFrame frame = await _server.NextFrameAsync(Token);
            Assert.True(_version.Protocol.TryGetRegistry(phase, PacketFlow.Serverbound, out PhaseRegistry registry));
            foreach ((int wireId, PacketType type) in registry.Packets)
                if (wireId == frame.WireId)
                    return type.Id;

            return new Identifier("unknown", $"id_{frame.WireId}");
        }

        /// <summary>The next custom payload as "channel body", with the body read as UTF-8.</summary>
        public async Task<string> NextPayloadAsync()
        {
            InboundFrame frame = await _server.NextFrameAsync(Token);
            Assert.True(_version.Protocol.TryGetRegistry(ProtocolPhase.Play, PacketFlow.Serverbound, out PhaseRegistry registry));
            Assert.Equal(CustomPayload, registry.Packets.Single(p => p.WireId == frame.WireId).Type.Id);
            var reader = new PacketReader(frame.Payload);
            return $"{reader.ReadString()} {Encoding.UTF8.GetString(reader.ReadRemaining())}";
        }

        public async Task WaitForPlayAsync()
        {
            while (Client.Status != ClientStatus.Playing)
                await Task.Delay(5, Token);
        }

        /// <summary>Reads and discards, so senders blocked on a full pipe can finish.</summary>
        public async Task DrainAsync(CancellationToken ct)
        {
            try
            {
                while (true)
                    await _server.NextFrameAsync(ct);
            }
            catch (OperationCanceledException)
            {
            }
        }

        public async ValueTask DisposeAsync()
        {
            await Client.DisposeAsync();
            await _server.DisposeAsync();
            _cts.Dispose();
        }
    }

    private sealed class PipeConnectionFactory(IDuplexPipe pipe) : IConnectionFactory
    {
        public ValueTask<IDuplexPipe> ConnectAsync(ServerEndpoint endpoint, CancellationToken ct) => ValueTask.FromResult(pipe);
    }
}
