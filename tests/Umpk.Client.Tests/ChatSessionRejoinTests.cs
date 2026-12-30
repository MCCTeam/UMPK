using System.IO.Pipelines;
using System.Security.Cryptography;
using Umpk.Client.Events;
using Umpk.Client.Internal;
using Umpk.Client.Tests.Support;
using Umpk.Data.Java;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Umpk.Protocol.Java.Signing;
using Umpk.Protocol.Java.Transport;
using Umpk.TestKit.Server;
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
        private readonly FakeJavaServer _server;
        private readonly JavaVersion _version;
        private int _joins;
        private int _sentJoins;

        private RejoinSession(JavaVersion version)
        {
            _version = version;
            _server = FakeJavaServer.Create();
            Client = new UmpkClientBuilder()
                .UseVersion(version)
                .UseProfile(new GameProfile(Player, "Tester"))
                .UseConnectionFactory(new PipeConnectionFactory(_server.ClientPipe))
                .UseStaticRegistries(JavaGameData.Registries(version.Version.Protocol))
                .UseChatSigning(Provider)
                .ConfigureOptions(options => options.ChatCooldown = TimeSpan.Zero)
                .ConfigureFeatures(features =>
                {
                    features.Physics = false;
                    features.Pathfinding = false;
                })
                .Build();
            Client.Events.Subscribe<JoinedGame>(_ => Interlocked.Increment(ref _joins));
        }

        public CountingProvider Provider { get; } = new();

        public UmpkClient Client { get; }

        public CancellationToken Token => _cts.Token;

        public static async Task<RejoinSession> StartAsync(int protocol)
        {
            Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion version));
            var session = new RejoinSession(version);
            Task connect = session.Client.ConnectAsync(new ServerEndpoint("test", 25565), session.Token);
            await session.DriveLoginAsync();
            await connect.WaitAsync(Budget, session.Token);
            return session;
        }

        public async Task SendJoinAsync(bool onlineMode)
        {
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
            await _server.DisposeAsync();
            _cts.Dispose();
        }

        private Task DriveLoginAsync() => ScriptedServer.DriveToPlayAsync(_server, _version, Token, Player);
    }

    private sealed class CountingProvider : IChatSigningProvider
    {
        public PlayerCertificates Certificates { get; } = CreateCertificates();

        public int Calls { get; private set; }

        public ValueTask<PlayerCertificates?> GetCertificatesAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return ValueTask.FromResult<PlayerCertificates?>(Certificates);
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

    private sealed class PipeConnectionFactory(IDuplexPipe pipe) : IConnectionFactory
    {
        public ValueTask<IDuplexPipe> ConnectAsync(ServerEndpoint endpoint, CancellationToken ct)
            => ValueTask.FromResult(pipe);
    }
}
