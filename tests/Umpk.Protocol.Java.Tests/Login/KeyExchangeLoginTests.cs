using System.Net;
using System.Security.Cryptography;
using Umpk.Protocol.Java.Crypto;
using Umpk.Protocol.Java.Packets;
using Umpk.Protocol.Java.Tests.Support;
using Umpk.Protocol.Java.Transport;
using Umpk.TestKit.Server;
using Xunit;

namespace Umpk.Protocol.Java.Tests.Login;

/// <summary>The 26.4 login sequence: the X25519 key exchange, and the option flags that say when encryption and compression start.</summary>
public sealed class KeyExchangeLoginTests
{
    private const string Username = "ExchangeTest";

    private static readonly string[] Serverbound = ["hello", "key", "login_acknowledged", "options_applied"];

    private static readonly string[] Clientbound = ["login_disconnect", "key", "login_finished", "setup_compression", "apply_options"];

    private static readonly string[] ConfigurationServerbound = ["client_information", "custom_payload", "finish_configuration", "select_known_packs"];

    private static readonly string[] ConfigurationClientbound = ["custom_payload", "disconnect", "finish_configuration", "select_known_packs"];

    [Theory]
    [InlineData(778, true, 3)]
    [InlineData(778, false, 0)]
    [InlineData(778, false, 3)]
    [InlineData(779, true, 3)]
    [InlineData(779, false, 0)]
    public async Task EncryptionStartsBehindApplyOptionsAndCompressionBehindLoginFinished(int protocol, bool authenticate, int configured)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        CancellationToken ct = cts.Token;
        await using FakeJavaServer server = FakeJavaServer.Create();
        JavaVersion version = Version(protocol);
        // Like a real server connection, this one decodes what it reads, so its read loop parks at each switch and cannot read a frame before the options that apply to it.
        server.ServerConnection.BindCodec(new DescriptorFrameCodecBinding(version.Protocol), PacketFlow.Serverbound);
        server.ServerConnection.SetDecodeFilter(PacketDecodeFilter.All);
        await using JavaConnection client = Connect(server.ClientPipe, version, PacketFlow.Clientbound);
        var auth = new RecordingAuthenticator();
        JavaLoginOptions options = Options(configured, auth);
        Task<LoginResult> login = JavaClientLogin.LoginAsync(client, version, options, ct);
        await ReceiveStartAsync(server, login, ct);

        LoginSessionKeys keys = await ExchangeKeysAsync(server, login, protocol, authenticate, ct);
        Assert.Equal(authenticate ? 1 : 0, auth.Calls);
        if (authenticate)
        {
            Assert.Equal(keys.SessionServerId, auth.Hash);
            Assert.Same(options.Credentials, auth.Credentials);
        }

        Assert.False(client.IsEncrypted);
        var connectionSwitch = new LoginConnectionSwitch();
        connectionSwitch.SetKeys(keys);

        // Neither announcement changes the bytes that follow it. Both the acknowledgement and the frames before it stay in the clear.
        await SendAsync(server, protocol, "setup_compression", new ClientboundSetupCompressionPacket(0), ct);
        connectionSwitch.SetCompressionThreshold(0);
        await SendAsync(server, protocol, "apply_options", new ClientboundApplyOptionsPacket(LoginConnectionOptions.Encryption), ct);
        InboundFrame applied = await NextAsync(server, login, ct);
        Assert.Equal(Array.IndexOf(Serverbound, "options_applied"), applied.WireId);
        Assert.Equal(0, applied.Payload.Length);
        connectionSwitch.ApplyServer(server.ServerConnection, LoginConnectionOptions.Encryption);
        server.ServerConnection.ReleaseEncryptionGate();

        await SendAsync(server, protocol, "login_finished", Finished(LoginConnectionOptions.Compression), ct);
        InboundFrame acknowledged = await NextAsync(server, login, ct);
        Assert.Equal(Array.IndexOf(Serverbound, "login_acknowledged"), acknowledged.WireId);
        Assert.True(client.IsEncrypted);
        connectionSwitch.ApplyServer(server.ServerConnection, LoginConnectionOptions.Compression);
        server.ServerConnection.SetPhase(ProtocolPhase.Configuration);

        // The client's information, brand and mod list arrive encrypted and compressed.
        Assert.Equal(0, (await NextAsync(server, login, ct)).WireId);
        await server.SendFrameAsync(Array.IndexOf(ConfigurationClientbound, "finish_configuration"), [], ct);
        InboundFrame finish;
        do
            finish = await NextAsync(server, login, ct);
        while (finish.WireId != Array.IndexOf(ConfigurationServerbound, "finish_configuration"));
        server.ServerConnection.SetPhase(ProtocolPhase.Play);

        LoginResult result = await login;
        Assert.Equal(ProtocolPhase.Play, result.Phase);
        Assert.Equal(authenticate, result.IsAuthenticated);
        Assert.True(client.CompressionEnabled);

        byte[] probe = RandomNumberGenerator.GetBytes(300);
        await server.SendFrameAsync(0x7F, probe, ct);
        Assert.Equal(probe, (await client.ReceiveAsync(ct)).Frame.Payload.ToArray());
        await client.SendFrameAsync(0x7E, probe, ct);
        Assert.Equal(probe, (await server.NextFrameAsync(ct)).Payload.ToArray());
    }

    [Fact]
    public async Task ApplyOptionsWithoutFlagsIsAcknowledgedInTheClear()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        CancellationToken ct = cts.Token;
        await using FakeJavaServer server = FakeJavaServer.Create();
        JavaVersion version = Version(778);
        await using JavaConnection client = Connect(server.ClientPipe, version, PacketFlow.Clientbound);
        Task<LoginResult> login = JavaClientLogin.LoginAsync(client, version, Options(0, new RecordingAuthenticator()), ct);
        await ReceiveStartAsync(server, login, ct);

        await SendAsync(server, 778, "apply_options", new ClientboundApplyOptionsPacket(LoginConnectionOptions.None), ct);
        Assert.Equal(Array.IndexOf(Serverbound, "options_applied"), (await NextAsync(server, login, ct)).WireId);
        await SendAsync(server, 778, "login_finished", Finished(LoginConnectionOptions.None), ct);
        Assert.Equal(Array.IndexOf(Serverbound, "login_acknowledged"), (await NextAsync(server, login, ct)).WireId);
        Assert.False(client.IsEncrypted);
        Assert.False(client.CompressionEnabled);
    }

    // Vanilla keeps the announced threshold in a field that starts at 0, and its compression option reads that field without a check. A negative threshold compresses every frame, as 0 does.
    [Theory]
    [InlineData(null)]
    [InlineData(-1)]
    public async Task TheCompressionOptionStartsCompressionWithoutAUsableThreshold(int? announced)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        CancellationToken ct = cts.Token;
        await using FakeJavaServer server = FakeJavaServer.Create();
        JavaVersion version = Version(778);
        server.ServerConnection.BindCodec(new DescriptorFrameCodecBinding(version.Protocol), PacketFlow.Serverbound);
        server.ServerConnection.SetDecodeFilter(PacketDecodeFilter.All);
        await using JavaConnection client = Connect(server.ClientPipe, version, PacketFlow.Clientbound);
        Task<LoginResult> login = JavaClientLogin.LoginAsync(client, version, Options(0, new RecordingAuthenticator()), ct);
        await ReceiveStartAsync(server, login, ct);
        if (announced is { } threshold)
            await SendAsync(server, 778, "setup_compression", new ClientboundSetupCompressionPacket(threshold), ct);

        await SendAsync(server, 778, "login_finished", Finished(LoginConnectionOptions.Compression), ct);
        Assert.Equal(Array.IndexOf(Serverbound, "login_acknowledged"), (await NextAsync(server, login, ct)).WireId);
        new LoginConnectionSwitch().ApplyServer(server.ServerConnection, LoginConnectionOptions.Compression);
        server.ServerConnection.SetPhase(ProtocolPhase.Configuration);

        Assert.Equal(0, (await NextAsync(server, login, ct)).WireId);
        Assert.True(client.CompressionEnabled);
    }

    [Fact]
    public async Task EncryptionWithoutAKeyExchangeFails()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using FakeJavaServer server = FakeJavaServer.Create();
        JavaVersion version = Version(778);
        await using JavaConnection client = Connect(server.ClientPipe, version, PacketFlow.Clientbound);
        Task<LoginResult> login = JavaClientLogin.LoginAsync(client, version, Options(0, new RecordingAuthenticator()), cts.Token);
        await ReceiveStartAsync(server, login, cts.Token);

        await SendAsync(server, 778, "apply_options", new ClientboundApplyOptionsPacket(LoginConnectionOptions.Encryption), cts.Token);

        await Assert.ThrowsAsync<ProtocolViolationException>(() => login);
        Assert.False(client.IsEncrypted);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task AuthenticationRequired_MissingCredentialsFails(int configured)
    {
        var auth = new RecordingAuthenticator();
        await Assert.ThrowsAsync<ProtocolViolationException>(() => RequestAuthenticationAsync(configured, auth));
        Assert.Equal(0, auth.Calls);
    }

    [Fact]
    public async Task SessionJoinRejection_FailsTheLogin()
    {
        var auth = new RecordingAuthenticator { Reject = true };
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => RequestAuthenticationAsync(3, auth));
        Assert.Equal(1, auth.Calls);
    }

    [Theory]
    [InlineData(778, true, 64)]
    [InlineData(778, true, -1)]
    [InlineData(778, false, 64)]
    [InlineData(779, true, 0)]
    public async Task ClientAndServerDriversCompleteTogether(int protocol, bool online, int threshold)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        CancellationToken ct = cts.Token;
        JavaVersion version = Version(protocol);
        DuplexPipePair pipes = DuplexPipePair.Create();
        await using JavaConnection server = Connect(pipes.Left, version, PacketFlow.Serverbound);
        await using JavaConnection client = Connect(pipes.Right, version, PacketFlow.Clientbound);
        using RSA rsa = RSA.Create(2048);
        var auth = new RecordingAuthenticator();
        var verifier = new RecordingVerifier();

        Task<ServerLoginResult> accept = JavaServerLogin.AcceptAsync(
            server, version, new JavaServerLoginOptions { KeyPair = rsa, Verifier = online ? verifier : null, CompressionThreshold = threshold }, ct);
        Task<LoginResult> login = JavaClientLogin.LoginAsync(client, version, Options(3, auth), ct);
        await await Task.WhenAny(accept, login);
        await Task.WhenAll(accept, login);

        Assert.Equal(online, (await accept).OnlineMode);
        Assert.Equal(online, (await login).IsAuthenticated);
        Assert.Equal(auth.Hash, verifier.Hash);
        Assert.Equal(online, client.IsEncrypted);
        Assert.Equal(online, server.IsEncrypted);
        Assert.Equal(threshold >= 0, client.CompressionEnabled);

        byte[] probe = RandomNumberGenerator.GetBytes(300);
        await server.SendFrameAsync(0x7F, probe, ct);
        Assert.Equal(probe, (await client.ReceiveAsync(ct)).Frame.Payload.ToArray());
        await client.SendFrameAsync(0x7E, probe, ct);
        Assert.Equal(probe, (await server.ReceiveAsync(ct)).Frame.Payload.ToArray());
    }

    [Fact]
    public async Task ServerRejectsAWrongKeySignature()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        CancellationToken ct = cts.Token;
        JavaVersion version = Version(778);
        DuplexPipePair pipes = DuplexPipePair.Create();
        await using JavaConnection server = Connect(pipes.Left, version, PacketFlow.Serverbound);
        await using JavaConnection client = Connect(pipes.Right, version, PacketFlow.Clientbound);
        using RSA rsa = RSA.Create(2048);
        var verifier = new RecordingVerifier();
        Task<ServerLoginResult> accept = JavaServerLogin.AcceptAsync(server, version, new JavaServerLoginOptions { KeyPair = rsa, Verifier = verifier }, ct);

        await client.SendFrameAsync(0, BoundCodec.At(778, ProtocolPhase.Handshake, PacketFlow.Serverbound, "minecraft:intention").Encode(new ServerboundHandshakePacket(778, "localhost", 25565, 2)), ct);
        client.SetPhase(ProtocolPhase.Login);
        await client.SendFrameAsync(0, BoundCodec.LoginAt(778, PacketFlow.Serverbound, "minecraft:hello").Encode(new ServerboundHelloPacket(Username, Guid.NewGuid())), ct);
        await client.ReceiveAsync(ct);
        byte[] publicKey = X25519.ExportSubjectPublicKeyInfo(X25519.GetPublicKey(X25519.GeneratePrivateKey()));
        await client.SendFrameAsync(Array.IndexOf(Serverbound, "key"), BoundCodec.LoginAt(778, PacketFlow.Serverbound, "minecraft:key").Encode(new ServerboundKeyExchangePacket(publicKey, new byte[LoginKeyExchange.SignatureSize])), ct);

        await Assert.ThrowsAsync<ProtocolViolationException>(() => accept);
        Assert.Null(verifier.Hash);
        Assert.False(server.IsEncrypted);
    }

    private static async Task RequestAuthenticationAsync(int configured, RecordingAuthenticator auth)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using FakeJavaServer server = FakeJavaServer.Create();
        JavaVersion version = Version(778);
        await using JavaConnection client = Connect(server.ClientPipe, version, PacketFlow.Clientbound);
        Task<LoginResult> login = JavaClientLogin.LoginAsync(client, version, Options(configured, auth), cts.Token);
        await ReceiveStartAsync(server, login, cts.Token);
        byte[] serverKey = X25519.ExportSubjectPublicKeyInfo(X25519.GetPublicKey(X25519.GeneratePrivateKey()));
        await SendAsync(server, 778, "key", new ClientboundKeyRequestPacket(1, LoginKeyExchange.ServerName, serverKey, ShouldAuthenticate: true), cts.Token);
        try
        {
            await login;
        }
        finally
        {
            Assert.False(client.IsEncrypted);
        }
    }

    private static async Task<LoginSessionKeys> ExchangeKeysAsync(FakeJavaServer server, Task login, int protocol, bool authenticate, CancellationToken ct)
    {
        byte[] privateKey = X25519.GeneratePrivateKey();
        byte[] serverKey = X25519.ExportSubjectPublicKeyInfo(X25519.GetPublicKey(privateKey));
        const long Salt = 0x0123456789ABCDEF;
        await SendAsync(server, protocol, "key", new ClientboundKeyRequestPacket(Salt, LoginKeyExchange.ServerName, serverKey, authenticate), ct);

        InboundFrame frame = await NextAsync(server, login, ct);
        Assert.Equal(Array.IndexOf(Serverbound, "key"), frame.WireId);
        var answer = Assert.IsType<ServerboundKeyExchangePacket>(BoundCodec.LoginAt(protocol, PacketFlow.Serverbound, "minecraft:key").DecodeFrame(frame.Payload.ToArray()));
        LoginSessionKeys keys = LoginKeyExchange.Derive(
            X25519.DeriveSharedSecret(privateKey, X25519.ImportSubjectPublicKeyInfo(answer.PublicKey)),
            protocol, Salt, authenticate, LoginKeyExchange.ServerName, serverKey, Username, answer.PublicKey);
        Assert.Equal(keys.Signature, answer.Signature);
        return keys;
    }

    private static async Task ReceiveStartAsync(FakeJavaServer server, Task login, CancellationToken ct)
    {
        Assert.Equal(0, (await NextAsync(server, login, ct)).WireId);
        server.ServerConnection.SetPhase(ProtocolPhase.Login);
        Assert.Equal(0, (await NextAsync(server, login, ct)).WireId);
    }

    // Surfaces a login fault at once, rather than as a timeout on the response it never sent.
    private static async Task<InboundFrame> NextAsync(FakeJavaServer server, Task login, CancellationToken ct)
    {
        Task<InboundFrame> next = server.NextFrameAsync(ct).AsTask();
        if (await Task.WhenAny(login, next) == login && login.IsFaulted)
            await login;

        return await next;
    }

    private static ValueTask SendAsync(FakeJavaServer server, int protocol, string name, object packet, CancellationToken ct) =>
        server.SendFrameAsync(Array.IndexOf(Clientbound, name), BoundCodec.LoginAt(protocol, PacketFlow.Clientbound, "minecraft:" + name).Encode(packet), ct);

    private static ClientboundLoginFinishedPacket Finished(LoginConnectionOptions options) =>
        new(Guid.NewGuid(), Username, [], Guid.NewGuid()) { Options = options };

    private static JavaVersion Version(int protocol)
    {
        var game = new GameVersion(GameEdition.Java, "test", protocol);
        var features = new ProtocolFeatures { ConfigurationPhase = true };
        var builder = new ProtocolDescriptorBuilder(game, features);
        Register(ProtocolPhase.Handshake, PacketFlow.Serverbound, ["intention"]);
        Register(ProtocolPhase.Login, PacketFlow.Serverbound, Serverbound);
        Register(ProtocolPhase.Login, PacketFlow.Clientbound, Clientbound);
        Register(ProtocolPhase.Configuration, PacketFlow.Serverbound, ConfigurationServerbound);
        Register(ProtocolPhase.Configuration, PacketFlow.Clientbound, ConfigurationClientbound);
        return new JavaVersion(game, builder.Build(), features);

        void Register(ProtocolPhase phase, PacketFlow flow, string[] names)
        {
            for (int id = 0; id < names.Length; id++)
                PacketRegistrar.Register(builder, phase, flow, id, "minecraft:" + names[id]);
        }
    }

    private static JavaConnection Connect(System.IO.Pipelines.IDuplexPipe pipe, JavaVersion version, PacketFlow inbound)
    {
        var connection = new JavaConnection(pipe, new JavaConnectionOptions
        {
            ReadIdleTimeout = TimeSpan.Zero,
            UnknownPacketPolicy = UnknownPacketPolicy.Preserve,
        });
        connection.BindCodec(new DescriptorFrameCodecBinding(version.Protocol), inbound);
        connection.Start();
        return connection;
    }

    private static JavaLoginOptions Options(int configured, RecordingAuthenticator auth) => new()
    {
        Username = Username,
        ServerHost = "localhost",
        ServerPort = 25565,
        Authenticator = (configured & 1) != 0 ? auth : null,
        Credentials = (configured & 2) != 0 ? new ProfileCredentials(new GameProfile(Guid.NewGuid(), Username), "test-token") : null,
    };

    private sealed class RecordingAuthenticator : ISessionAuthenticator
    {
        public int Calls { get; private set; }

        public string? Hash { get; private set; }

        public ProfileCredentials? Credentials { get; private set; }

        public bool Reject { get; init; }

        public ValueTask JoinServerAsync(string serverIdHash, ProfileCredentials credentials, CancellationToken ct)
        {
            Calls++;
            Hash = serverIdHash;
            Credentials = credentials;
            return Reject ? throw new UnauthorizedAccessException("Session join rejected.") : ValueTask.CompletedTask;
        }
    }

    private sealed class RecordingVerifier : IServerSessionVerifier
    {
        public string? Hash { get; private set; }

        public ValueTask<GameProfile?> VerifyJoinAsync(string username, string serverIdHash, IPAddress? clientIp, CancellationToken ct)
        {
            Hash = serverIdHash;
            return ValueTask.FromResult<GameProfile?>(new GameProfile(Guid.NewGuid(), username));
        }
    }
}
