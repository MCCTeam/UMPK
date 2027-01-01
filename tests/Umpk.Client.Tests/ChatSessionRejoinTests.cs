using System.IO.Pipelines;
using System.Security.Cryptography;
using Umpk.Client.Events;
using Umpk.Client.Internal;
using Umpk.Client.Tests.Support;
using Umpk.Data.Java;
using Umpk.Hosting;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Umpk.Protocol.Java.Signing;
using Umpk.Protocol.Java.Transport;
using Umpk.TestKit.Server;
using Umpk.TestKit.Time;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>A second join packet on one connection, which is what a proxy produces when it moves the player to another backend server. The new backend has no chat session for the player, so the client has to start and announce a new one.</summary>
/// <remarks>From 1.19.4, vanilla's login handler clears the chat session, the last-seen tracker and the signature cache on every join packet, then announces a new session id with the key it already holds. 1.19.3 resets only the tracker and the cache. From 26.2 the join packet's online-mode flag decides whether a session is announced at all.</remarks>
public sealed class ChatSessionRejoinTests
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(30);

    private static readonly Guid Player = Guid.Parse("bd90c77b-03cb-394f-bdc0-e4ff70a95c6a");

    /// <summary>764 is the first protocol with a configuration phase, 775 the last one without the online-mode flag, 776 the first one with it, and 777 the reported version.</summary>
    [Theory]
    [InlineData(764)]
    [InlineData(766)]
    [InlineData(770)]
    [InlineData(774)]
    [InlineData(775)]
    [InlineData(776)]
    [InlineData(777)]
    [InlineData(778)]
    [InlineData(779)]
    public async Task ServerSwitch_AnnouncesANewSessionAndSignsFromIndexZero(int protocol)
    {
        await using RejoinSession session = await RejoinSession.StartAsync(protocol);
        ServerboundChatSessionUpdatePacket first = await session.JoinAsync(onlineMode: true);
        await session.Client.Actions.Chat.SendChatAsync("lobby one", session.Token);
        await session.Client.Actions.Chat.SendChatAsync("lobby two", session.Token);
        AssertSigned(session, await session.NextChatAsync(), first, index: 0);
        AssertSigned(session, await session.NextChatAsync(), first, index: 1);

        await session.SwitchServerAsync();
        ServerboundChatSessionUpdatePacket second = await session.JoinAsync(onlineMode: true);

        Assert.NotEqual(first.SessionId, second.SessionId);
        Assert.Equal(first.Key.KeyDer, second.Key.KeyDer);
        await session.Client.Actions.Chat.SendChatAsync("backend", session.Token);
        AssertSigned(session, await session.NextChatAsync(), second, index: 0);

        // The held key is still valid, so the switch must not cost another certificate request.
        Assert.Equal(1, session.Provider.Calls);
        Assert.Equal(0, session.Client.State.Chat.ProfileKeyRotations);
    }

    /// <summary>From 26.2 a join packet without the online-mode flag ends signing until the next one that carries it. Announcing anyway would offer an offline backend a key it cannot match to the player's id.</summary>
    [Theory]
    [InlineData(776)]
    [InlineData(777)]
    [InlineData(778)]
    [InlineData(779)]
    public async Task ServerSwitch_FollowsTheOnlineModeFlagOfEachJoin(int protocol)
    {
        await using RejoinSession session = await RejoinSession.StartAsync(protocol);
        ServerboundChatSessionUpdatePacket first = await session.JoinAsync(onlineMode: true);

        await session.SwitchServerAsync();
        await session.SendJoinAsync(onlineMode: false);
        await session.Client.Actions.Chat.SendChatAsync("offline backend", session.Token);

        // The chat frame is the next chat-related frame, so no announcement came before it.
        ServerboundSignedChatPacket unsigned = Assert.IsType<ServerboundSignedChatPacket>(await session.NextChatOrAnnouncementAsync());
        Assert.Null(unsigned.Signature);

        await session.SwitchServerAsync();
        ServerboundChatSessionUpdatePacket third = await session.JoinAsync(onlineMode: true);
        Assert.NotEqual(first.SessionId, third.SessionId);
        await session.Client.Actions.Chat.SendChatAsync("online backend", session.Token);
        AssertSigned(session, await session.NextChatAsync(), third, index: 0);
        Assert.Equal(1, session.Provider.Calls);
    }

    /// <summary>1.19.4 through 1.20.1 have no configuration phase: the second join packet arrives during play, and it restarts the session in the same way.</summary>
    [Theory]
    [InlineData(762)]
    [InlineData(763)]
    public async Task SecondJoinDuringPlay_AnnouncesANewSessionAndSignsFromIndexZero(int protocol)
    {
        await using RejoinSession session = await RejoinSession.StartAsync(protocol);
        ServerboundChatSessionUpdatePacket first = await session.JoinAsync(onlineMode: true);
        await session.Client.Actions.Chat.SendChatAsync("lobby", session.Token);
        AssertSigned(session, await session.NextChatAsync(), first, index: 0);

        ServerboundChatSessionUpdatePacket second = await session.JoinAsync(onlineMode: true);

        Assert.NotEqual(first.SessionId, second.SessionId);
        await session.Client.Actions.Chat.SendChatAsync("backend", session.Token);
        AssertSigned(session, await session.NextChatAsync(), second, index: 0);
        Assert.Equal(1, session.Provider.Calls);
    }

    /// <summary>The 1.19.3 login handler does not clear the chat session, and its key installation skips a key the session already uses. The session id and the message index therefore continue, and nothing is announced.</summary>
    [Fact]
    public async Task SecondJoinOn1_19_3_KeepsTheAnnouncedSession()
    {
        await using RejoinSession session = await RejoinSession.StartAsync(761);
        ServerboundChatSessionUpdatePacket first = await session.JoinAsync(onlineMode: true);
        await session.Client.Actions.Chat.SendChatAsync("before", session.Token);
        AssertSigned(session, await session.NextChatAsync(), first, index: 0);

        await session.SendJoinAsync(onlineMode: true);
        await session.Client.Actions.Chat.SendChatAsync("after", session.Token);

        AssertSigned(session, Assert.IsType<ServerboundSignedChatPacket>(await session.NextChatOrAnnouncementAsync()), first, index: 1);
    }

    /// <summary>1.19.1 and 1.19.2 announce the key in the login hello, and the signature chain belongs to the connection. A second join leaves the chain where it was.</summary>
    [Fact]
    public async Task SecondJoinOn1_19_1_ContinuesTheSignatureChain()
    {
        await using RejoinSession session = await RejoinSession.StartAsync(760);
        await session.SendJoinAsync(onlineMode: true);
        await session.Client.Actions.Chat.SendChatAsync("before", session.Token);
        ServerboundSignedChatPacket before = await session.NextChatAsync();

        await session.SendJoinAsync(onlineMode: true);
        await session.Client.Actions.Chat.SendChatAsync("after", session.Token);
        ServerboundSignedChatPacket after = await session.NextChatAsync();

        Assert.NotNull(before.Signature);
        Assert.NotNull(after.Signature);
        Assert.True(ChatSigningSession.Verify(
            session.Provider.Certificates.PublicKeyPem, after.Signature, ChatSignatureEra.V1_19_1,
            new ChatVerificationContext(
                Player, Guid.Empty, 0, after.Message, DateTimeOffset.FromUnixTimeMilliseconds(after.TimestampMillis),
                after.Salt, [], before.Signature)));
        Assert.Equal(1, session.Provider.Calls);
    }

    /// <summary>A client tick can run between the first play packet and the join packet. It must leave the hourly key request to the join: a request still open when the join arrives closes the throttle, and the join then has no key to announce.</summary>
    /// <remarks>The provider never answers a request that comes from work queued before the join was sent, so the outcome does not depend on timing.</remarks>
    [Theory]
    [InlineData(761)]
    [InlineData(763)]
    [InlineData(764)]
    [InlineData(776)]
    [InlineData(777)]
    [InlineData(778)]
    [InlineData(779)]
    public async Task TickBeforeTheFirstJoin_LeavesTheKeyRequestToTheJoin(int protocol)
    {
        await using RejoinSession session = await RejoinSession.StartAsync(protocol, manualTicks: true);
        await session.TickAsync();

        ServerboundChatSessionUpdatePacket announced = await session.JoinAsync(onlineMode: true);

        await session.Client.Actions.Chat.SendChatAsync("hello", session.Token);
        AssertSigned(session, await session.NextChatAsync(), announced, index: 0);
        Assert.Equal(1, session.Provider.Calls);
    }

    /// <summary>The client state keeps the previous session's world after a disconnect, so a reconnect of the same client must wait for its own join too.</summary>
    [Theory]
    [InlineData(763)]
    [InlineData(777)]
    [InlineData(778)]
    [InlineData(779)]
    public async Task TickBeforeTheFirstJoinAfterAReconnect_LeavesTheKeyRequestToTheJoin(int protocol)
    {
        await using RejoinSession session = await RejoinSession.StartAsync(protocol, manualTicks: true);
        ServerboundChatSessionUpdatePacket first = await session.JoinAsync(onlineMode: true);

        await session.ReconnectAsync();
        await session.TickAsync();
        ServerboundChatSessionUpdatePacket second = await session.JoinAsync(onlineMode: true);

        Assert.NotEqual(first.SessionId, second.SessionId);
        await session.Client.Actions.Chat.SendChatAsync("hello again", session.Token);
        AssertSigned(session, await session.NextChatAsync(), second, index: 0);
        Assert.Equal(2, session.Provider.Calls);
    }

    private static void AssertSigned(
        RejoinSession session, ServerboundSignedChatPacket chat, ServerboundChatSessionUpdatePacket announced, int index)
    {
        Assert.NotNull(chat.Signature);
        Assert.True(ChatSigningSession.Verify(
            session.Provider.Certificates.PublicKeyPem, chat.Signature, ChatSignatureEra.V1_19_3,
            new ChatVerificationContext(
                Player, announced.SessionId, index, chat.Message,
                DateTimeOffset.FromUnixTimeMilliseconds(chat.TimestampMillis), chat.Salt, [])));
    }

    /// <summary>A live client on a scripted server connection. The server side decodes the client's chat frames with the version's own codecs.</summary>
    private sealed class RejoinSession : IAsyncDisposable
    {
        private readonly CancellationTokenSource _cts = new(Budget);
        private readonly JavaVersion _version;
        private readonly TestTickSource? _ticks;
        private readonly JoinMarkingScheduler? _scheduler;
        private FakeJavaServer _server;
        private int _joins;
        private int _sentJoins;

        private RejoinSession(JavaVersion version, bool manualTicks)
        {
            _version = version;
            _server = FakeJavaServer.Create();
            UmpkClientBuilder builder = new UmpkClientBuilder()
                .UseVersion(version)
                .UseProfile(new GameProfile(Player, "Tester"))
                .UseConnectionFactory(new PipeConnectionFactory(() => _server.ClientPipe))
                .UseStaticRegistries(JavaGameData.Registries(version.Version.Protocol))
                .UseChatSigning(Provider)
                .ConfigureOptions(options => options.ChatCooldown = TimeSpan.Zero)
                .ConfigureFeatures(features =>
                {
                    features.Physics = false;
                    features.Pathfinding = false;
                });
            if (manualTicks)
            {
                _ticks = new TestTickSource();
                _scheduler = new JoinMarkingScheduler();
                Provider.Unanswered = () => _scheduler.InWorkQueuedBeforeJoin;
                builder.UseTickSource(_ticks).UseScheduler(_scheduler);
            }

            Client = builder.Build();
            Client.Events.Subscribe<JoinedGame>(_ => Interlocked.Increment(ref _joins));
        }

        public CountingProvider Provider { get; } = new();

        public UmpkClient Client { get; }

        public CancellationToken Token => _cts.Token;

        public static async Task<RejoinSession> StartAsync(int protocol, bool manualTicks = false)
        {
            Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion version));
            var session = new RejoinSession(version, manualTicks);
            await session.ConnectAsync();
            return session;
        }

        /// <summary>Ends the connection and connects the same client to a new server, up to the point before its first join packet.</summary>
        public async Task ReconnectAsync()
        {
            await Client.DisconnectAsync(Token);
            await _server.DisposeAsync();
            _server = FakeJavaServer.Create();
            await ConnectAsync();
        }

        /// <summary>Runs one client tick to its end. Needs a session with manual ticks.</summary>
        public async Task TickAsync()
        {
            long before = await Client.InvokeAsync(client => client.State.SessionTick, Token);
            _ticks!.Advance();
            while (await Client.InvokeAsync(client => client.State.SessionTick, Token) == before)
                await Task.Yield();
        }

        private async Task ConnectAsync()
        {
            if (_scheduler is not null)
                _scheduler.JoinSent = false;

            Task connect = Client.ConnectAsync(new ServerEndpoint("test", 25565), Token);
            await DriveLoginAsync();
            await connect.WaitAsync(Budget, Token);
        }

        public async Task SendJoinAsync(bool onlineMode)
        {
            if (_scheduler is not null)
                _scheduler.JoinSent = true;

            _sentJoins++;
            if (_version.Features.ConfigurationPhase)
                await SendBuiltJoinAsync(onlineMode);
            else
            {
                // Before 1.20.2 the join packet carries the registries, so the recorded frame is replayed.
                (int wireId, byte[] body) = ChatSessionAnnouncementOrderTests.RecordedJoinFrame(_version.Version.Protocol);
                await _server.SendFrameAsync(wireId, body, Token);
            }

            while (Volatile.Read(ref _joins) < _sentJoins)
                await Task.Delay(5, Token);
        }

        private Task SendBuiltJoinAsync(bool onlineMode)
        {
            var spawn = new CommonPlayerSpawnInfo(
                DimensionTypeId: 0, Dimension: "minecraft:overworld", Seed: 0, GameType: 0, PreviousGameType: -1,
                IsDebug: false, IsFlat: false, LastDeathDimensionAndPos: null, PortalCooldown: 0, SeaLevel: 63)
            {
                DimensionTypeName = "minecraft:overworld",
            };
            return ScriptedServer.SendAsync(_server, _version.Protocol, ProtocolPhase.Play, new ClientboundLoginPacket(
                PlayerId: _sentJoins, Hardcore: false, Dimensions: ["minecraft:overworld"], MaxPlayers: 20,
                ViewDistance: 8, SimulationDistance: 8, ReducedDebugInfo: false, ShowDeathScreen: true,
                DoLimitedCrafting: false, SpawnInfo: spawn, OnlineMode: onlineMode, EnforcesSecureChat: true, Legacy: null), Token);
        }

        public async Task<ServerboundChatSessionUpdatePacket> JoinAsync(bool onlineMode)
        {
            await SendJoinAsync(onlineMode);

            // JoinedGame is published after the announcement was written, so a missing announcement is caught by the chat probe instead of the test budget.
            await Client.Actions.Chat.SendCommandAsync("probe", Token);
            return Assert.IsType<ServerboundChatSessionUpdatePacket>(await NextChatOrAnnouncementAsync(includeCommands: true));
        }

        public async Task<ServerboundSignedChatPacket> NextChatAsync() =>
            Assert.IsType<ServerboundSignedChatPacket>(await NextChatOrAnnouncementAsync());

        /// <summary>The next announcement or chat frame. Tick traffic is skipped, and so is the command probe unless the caller asks for it.</summary>
        public async Task<object> NextChatOrAnnouncementAsync(bool includeCommands = false)
        {
            Assert.True(_version.Protocol.TryGetRegistry(ProtocolPhase.Play, PacketFlow.Serverbound, out PhaseRegistry registry));
            var types = registry.Packets.ToDictionary(p => p.WireId, p => p.Type.Id);
            while (true)
            {
                InboundFrame frame = await _server.NextFrameAsync(Token);
                Identifier id = types[frame.WireId];
                bool wanted = id == PlayPackets.Serverbound.ChatSessionUpdate.Id
                    || id == Identifier.Minecraft("chat")
                    || (includeCommands && id == Identifier.Minecraft("chat_command"));
                if (!wanted)
                    continue;

                Assert.True(registry.TryGetInbound(frame.WireId, out BoundPacketCodec codec));
                return codec.Decode(frame.Payload, PacketCodecContext.Registryless);
            }
        }

        public async Task SwitchServerAsync()
        {
            ProtocolDescriptor descriptor = _version.Protocol;
            await ScriptedServer.SendAsync(_server, descriptor, ProtocolPhase.Play, new ClientboundStartConfigurationPacket(), Token);
            int acknowledged = new WireIndex(_version).ServerboundPlay(PlayPackets.Serverbound.ConfigurationAcknowledged.Id);
            while ((await _server.NextFrameAsync(Token)).WireId != acknowledged)
            {
            }

            _server.ServerConnection.SetPhase(ProtocolPhase.Configuration);
            await ScriptedServer.SendAsync(_server, descriptor, ProtocolPhase.Configuration, new ClientboundFinishConfigurationPacket(), Token);
            await _server.NextFrameAsync(Token);
            _server.ServerConnection.SetPhase(ProtocolPhase.Play);
        }

        public async ValueTask DisposeAsync()
        {
            await Client.DisposeAsync();
            if (_scheduler is not null)
                await _scheduler.DisposeAsync();

            await _server.DisposeAsync();
            _cts.Dispose();
        }

        private Task DriveLoginAsync() => ScriptedServer.DriveToPlayAsync(_server, _version, Token, Player);
    }

    private sealed class CountingProvider : IChatSigningProvider
    {
        public PlayerCertificates Certificates { get; } = CreateCertificates();

        public int Calls { get; private set; }

        /// <summary>Asked once for each request. True leaves that request open until its caller cancels it.</summary>
        public Func<bool> Unanswered { get; set; } = () => false;

        public async ValueTask<PlayerCertificates?> GetCertificatesAsync(CancellationToken cancellationToken)
        {
            Calls++;
            if (Unanswered())
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);

            return Certificates;
        }

        private static PlayerCertificates CreateCertificates()
        {
            using RSA rsa = RSA.Create(2048);
            string signature = Convert.ToBase64String("rejoin.."u8);
            return new PlayerCertificates(
                rsa.ExportSubjectPublicKeyInfoPem(), rsa.ExportPkcs8PrivateKeyPem(), signature, signature,
                DateTimeOffset.UtcNow.AddDays(2), DateTimeOffset.UtcNow.AddDays(1));
        }
    }

    /// <summary>The default session loop, which also marks the work that was queued before the join packet was sent. The mark follows the work into the background tasks it starts, so the provider can tell a tick's request from the join's own.</summary>
    private sealed class JoinMarkingScheduler : ISessionScheduler
    {
        private readonly ChannelSessionScheduler _inner = new();
        private readonly AsyncLocal<bool> _queuedBeforeJoin = new();
        private volatile bool _joinSent;

        public bool JoinSent
        {
            set => _joinSent = value;
        }

        public bool InWorkQueuedBeforeJoin => _queuedBeforeJoin.Value;

        public bool IsCurrent => _inner.IsCurrent;

        public void Post(Action work) => _inner.Post(work);

        public Task InvokeAsync(Action work, CancellationToken cancellationToken) => _inner.InvokeAsync(work, cancellationToken);

        public Task<TResult> InvokeAsync<TResult>(Func<TResult> work, CancellationToken cancellationToken) =>
            _inner.InvokeAsync(work, cancellationToken);

        public Task InvokeAsync(Func<ValueTask> work, CancellationToken cancellationToken)
        {
            bool beforeJoin = !_joinSent;
            return _inner.InvokeAsync(async () =>
            {
                _queuedBeforeJoin.Value = beforeJoin;
                await work();
            }, cancellationToken);
        }

        public Task<TResult> InvokeAsync<TResult>(Func<ValueTask<TResult>> work, CancellationToken cancellationToken) =>
            _inner.InvokeAsync(work, cancellationToken);

        public ValueTask DisposeAsync() => _inner.DisposeAsync();
    }

    private sealed class PipeConnectionFactory(Func<IDuplexPipe> pipe) : IConnectionFactory
    {
        public ValueTask<IDuplexPipe> ConnectAsync(ServerEndpoint endpoint, CancellationToken ct)
            => ValueTask.FromResult(pipe());
    }
}
