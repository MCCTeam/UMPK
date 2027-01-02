using System.Text;
using Umpk.Auth;
using Umpk.Auth.Session;
using Umpk.Client;
using Umpk.Client.Events;
using Umpk.Data.Java;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Packets;
using Umpk.Text;
using Xunit;
using Xunit.Abstractions;

namespace Umpk.IntegrationTests;

/// <summary>Encrypted online-mode logins against real vanilla servers that run with <c>online-mode=true</c>. <see cref="StubMinecraftServices"/> plays the session and services hosts for both peers, so no account and no external host is involved.</summary>
/// <remarks>The rows cross the change of the login handshake: 26.2 and 26.3 encrypt an AES secret with the server's RSA key, 26.4 and 26.4.1 agree on one key per direction with X25519.</remarks>
[Collection(LiveServerCollection.Name)]
public sealed class OnlineModeLoginLiveTests(ITestOutputHelper output)
{
    private const int ServerPort = 25630;

    private const int RconPort = 25631;

    private const int StubPort = 25640;

    private const string Player = "UmpkOnline";

    private const string SecondPlayer = "UmpkOnlineTwo";

    private const string UnsignedPlayer = "UmpkUnsigned";

    private const string ForgedPlayer = "UmpkForged";

    private static readonly ServerEndpoint Endpoint = new("127.0.0.1", ServerPort);

    /// <summary>The fixed head of an X25519 SubjectPublicKeyInfo. The 32 key bytes follow it.</summary>
    private static readonly byte[] X25519KeyHead = Convert.FromHexString("302A300506032B656E032100");

    public static TheoryData<string, int> Versions => new()
    {
        { "26.2", 776 },
        { "26.3", 777 },
        { "26.4", 778 },
        { "26.4.1", 779 },
    };

    public static TheoryData<string, int> KeyAgreementVersions => new()
    {
        { "26.4", 778 },
        { "26.4.1", 779 },
    };

    /// <summary>The whole session: the server verifies the join at the stub, encrypts and compresses the connection, and then serves an ordinary play session.</summary>
    [NightlyTheory]
    [MemberData(nameof(Versions))]
    public async Task OnlineMode_VerifiedLogin_ServesAnEncryptedPlaySession(string versionName, int protocol)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        await using StubMinecraftServices stub = StubMinecraftServices.Start(StubPort);
        await using LocalServer server = await StartServerAsync(stub, versionName, protocol, cts.Token);
        GameProfile account = stub.AddAccount(Player);
        await using Peer peer = await Peer.CreateAsync(stub, protocol, Player, signsChat: false, cts.Token);

        await peer.Client.ConnectAsync(Endpoint, cts.Token);
        DateTime connectedAt = DateTime.UtcNow;
        Assert.Equal(ClientStatus.Playing, peer.Client.Status);
        Assert.True(peer.Client.Session!.IsAuthenticated);
        Assert.Equal(account.Id, peer.Client.Session.Profile.Id);

        // The server asked about exactly the join this client made. Its authlib names the game version from 26.4 on.
        StubMinecraftServices.Join join = Assert.Single(stub.Joins);
        StubMinecraftServices.Verification verification = Assert.Single(stub.Verifications);
        Assert.Equal(new StubMinecraftServices.Verification(Player, join.ServerId, protocol >= 778 ? versionName : null, Matched: true), verification);
        await AssertLoggedAsync(server, $"UUID of player {Player} is {account.Id:D}", cts.Token);

        // The verified profile, with its signed textures, comes back through the tab list.
        GameProfile? listed = null;
        Assert.True(
            await WaitUntilAsync(
                async () => (listed = await peer.Client.InvokeAsync(
                    c => c.State.TabList.Entries.SingleOrDefault(e => e.Uuid == account.Id)?.Profile, cts.Token)) is not null,
                TimeSpan.FromSeconds(15), cts.Token),
            $"{versionName}: the verified profile never reached the tab list.");
        Assert.Equal(Player, listed!.Name);
        Assert.Equal(account.Properties, listed.Properties);

        Assert.True(
            await WaitUntilAsync(() => peer.Signals.ChunkLoads >= 9 && peer.Client.State.Self.HasSpawned, TimeSpan.FromSeconds(60), cts.Token),
            $"{versionName}: chunks={peer.Signals.ChunkLoads}, spawned={peer.Client.State.Self.HasSpawned}\n{peer.Logs.Dump()}");

        // A message shorter than the compression threshold would be readable on the wire without encryption.
        string token = NewToken();
        await peer.Client.Actions.Chat.SendChatAsync(token, cts.Token);
        Assert.True(await WaitUntilAsync(() => peer.Heard(token) is not null, TimeSpan.FromSeconds(15), cts.Token), $"{versionName}: no chat echo.\n{server.LogText}");
        await AssertLoggedAsync(server, $"<{Player}> {token}", cts.Token);
        await AssertEncryptedAsync(peer, server, token, cts.Token);

        await peer.Client.Actions.Chat.SendCommandAsync("list", cts.Token);
        Assert.True(
            await WaitUntilAsync(() => peer.HeardKey("commands.list.players"), TimeSpan.FromSeconds(15), cts.Token),
            $"{versionName}: no answer to /list.");

        await AssertCompressedAsync(peer, server, cts.Token);

        // The server drops a client that leaves one keep-alive unanswered for 15 seconds, so 35 seconds need two answers.
        TimeSpan rest = TimeSpan.FromSeconds(35) - (DateTime.UtcNow - connectedAt);
        if (rest > TimeSpan.Zero)
            await Task.Delay(rest, cts.Token);

        Assert.True(peer.KeepAlives >= 2, $"{versionName}: keepAlives={peer.KeepAlives}");
        Assert.Equal(ClientStatus.Playing, peer.Client.Status);
        Assert.DoesNotContain("lost connection", server.LogText, StringComparison.Ordinal);

        await peer.Client.DisconnectAsync(cts.Token);
        await AssertLoggedAsync(server, $"{Player} left the game", cts.Token);
        Assert.Empty(stub.UnexpectedRequests);
        output.WriteLine($"[{versionName}/{protocol}] serverId={join.ServerId} clientVersion={verification.ClientVersion ?? "-"} chunks={peer.Signals.ChunkLoads} keepAlives={peer.KeepAlives} inboundWire={peer.Wire.Inbound.Length} inboundDecoded={peer.InboundPayloadBytes}");
    }

    /// <summary>The three ways the session service can fail a login, followed by a good login of the same player on the same server.</summary>
    [NightlyTheory]
    [MemberData(nameof(Versions))]
    public async Task OnlineMode_FailedVerification_ReportsTheVanillaReason(string versionName, int protocol)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        await using StubMinecraftServices stub = StubMinecraftServices.Start(StubPort);
        await using LocalServer server = await StartServerAsync(stub, versionName, protocol, cts.Token);
        stub.AddAccount(Player);

        stub.Behavior = StubMinecraftServices.Mode.ForgetJoin;
        await AssertKickedAtLoginAsync("multiplayer.disconnect.unverified_username");
        await AssertLoggedAsync(server, $"Username '{Player}' tried to join with an invalid session", cts.Token);

        stub.Behavior = StubMinecraftServices.Mode.VerificationUnavailable;
        await AssertKickedAtLoginAsync("multiplayer.disconnect.authservers_down");
        await AssertLoggedAsync(server, "Couldn't verify username because servers are unavailable", cts.Token);

        // A refused join ends the login on the client's side, before the key response: the server has nothing to verify.
        stub.Behavior = StubMinecraftServices.Mode.RefuseJoin;
        int verifications = stub.Verifications.Count;
        await using (Peer refused = await Peer.CreateAsync(stub, protocol, Player, signsChat: false, cts.Token))
        {
            AuthServiceException failure = await Assert.ThrowsAsync<AuthServiceException>(() => refused.Client.ConnectAsync(Endpoint, cts.Token));
            Assert.Equal(403, failure.StatusCode);
            Assert.Equal(ClientStatus.Disconnected, refused.Client.Status);
            Assert.Same(failure, refused.Client.LastDisconnect!.Fault);
        }

        Assert.Equal(verifications, stub.Verifications.Count);

        stub.Behavior = StubMinecraftServices.Mode.Normal;
        await using Peer accepted = await Peer.CreateAsync(stub, protocol, Player, signsChat: false, cts.Token);
        await accepted.Client.ConnectAsync(Endpoint, cts.Token);
        Assert.Equal(ClientStatus.Playing, accepted.Client.Status);
        Assert.True(accepted.Client.Session!.IsAuthenticated);

        async Task AssertKickedAtLoginAsync(string key)
        {
            await using Peer peer = await Peer.CreateAsync(stub, protocol, Player, signsChat: false, cts.Token);
            ConnectionClosedException kick = await Assert.ThrowsAsync<ConnectionClosedException>(() => peer.Client.ConnectAsync(Endpoint, cts.Token));
            Assert.Equal(CloseReason.DisconnectMessage, kick.Reason);
            Assert.Equal(key, TranslationKey(kick.Disconnect));
            Assert.Equal(ClientStatus.Disconnected, peer.Client.Status);
            Assert.Equal(DisconnectKind.Kick, peer.Client.LastDisconnect!.Kind);
            output.WriteLine($"[{versionName}/{protocol}] {key}: \"{kick.Message}\", LastDisconnect.Message={peer.Client.LastDisconnect.Message?.ToPlainText() ?? "null"}");
        }
    }

    /// <summary>Simultaneous, repeated and transferred logins in one process. Each one must agree on fresh keys.</summary>
    [NightlyTheory]
    [MemberData(nameof(KeyAgreementVersions))]
    public async Task OnlineMode_EveryConnection_UsesAFreshKey(string versionName, int protocol)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        await using StubMinecraftServices stub = StubMinecraftServices.Start(StubPort);
        await using LocalServer server = await StartServerAsync(
            stub, versionName, protocol, cts.Token, new Dictionary<string, string> { ["accepts-transfers"] = "true" });
        stub.AddAccount(Player);
        stub.AddAccount(SecondPlayer);
        var clientKeys = new List<string>();

        await using Peer first = await Peer.CreateAsync(stub, protocol, Player, signsChat: false, cts.Token);
        await using Peer second = await Peer.CreateAsync(stub, protocol, SecondPlayer, signsChat: false, cts.Token);
        await Task.WhenAll(first.Client.ConnectAsync(Endpoint, cts.Token), second.Client.ConnectAsync(Endpoint, cts.Token));
        clientKeys.Add(SentKey(first));
        clientKeys.Add(SentKey(second));

        string token = NewToken();
        await first.Client.Actions.Chat.SendChatAsync(token, cts.Token);
        Assert.True(await WaitUntilAsync(() => second.Heard(token) is not null, TimeSpan.FromSeconds(15), cts.Token), "The second session never heard the first.");
        await AssertEncryptedAsync(first, server, token, cts.Token);

        // The same client instance again.
        await first.Client.DisconnectAsync(cts.Token);
        await first.Client.ConnectAsync(Endpoint, cts.Token);
        clientKeys.Add(SentKey(first));
        token = NewToken();
        await second.Client.Actions.Chat.SendChatAsync(token, cts.Token);
        Assert.True(await WaitUntilAsync(() => first.Heard(token) is not null, TimeSpan.FromSeconds(15), cts.Token), "The reconnected session never heard the second.");
        await AssertEncryptedAsync(second, server, token, cts.Token);
        await first.Client.DisconnectAsync(cts.Token);

        // A transfer back to this server, followed by the supervisor with a new client.
        var transferred = new List<Peer>();
        var factory = new DelegateClientSessionFactory(async (attempt, ct) =>
        {
            Peer peer = await Peer.CreateAsync(stub, protocol, Player, signsChat: false, ct);
            lock (transferred)
                transferred.Add(peer);

            return peer.Client;
        });
        await using (var supervisor = new UmpkClientSupervisor(factory, new ClientSupervisorOptions { FollowServerTransfers = true }))
        {
            await supervisor.StartAsync(Endpoint, cts.Token);
            Assert.True(await WaitUntilAsync(() => supervisor.Status == ClientStatus.Playing, TimeSpan.FromSeconds(30), cts.Token), "The supervised session never started.");
            await server.SendConsoleAsync($"transfer 127.0.0.1 {ServerPort} {Player}", cts.Token);
            Assert.True(
                await WaitUntilAsync(
                    () => transferred.Count == 2 && transferred[1].Client.Status == ClientStatus.Playing,
                    TimeSpan.FromSeconds(30), cts.Token),
                $"The transfer was not followed: {supervisor.LastDisconnect}\n{server.LogText}");
            clientKeys.Add(SentKey(transferred[0]));
            clientKeys.Add(SentKey(transferred[1]));

            token = NewToken();
            await transferred[1].Client.Actions.Chat.SendChatAsync(token, cts.Token);
            Assert.True(await WaitUntilAsync(() => second.Heard(token) is not null, TimeSpan.FromSeconds(15), cts.Token), "The transferred session never spoke.");
            await AssertEncryptedAsync(transferred[1], server, token, cts.Token);
            await supervisor.StopAsync(cts.Token);
        }

        foreach (Peer peer in transferred)
            await peer.DisposeAsync();

        Assert.Equal(5, stub.Joins.Count);
        Assert.Equal(5, stub.Joins.Select(j => j.ServerId).Distinct().Count());
        Assert.All(stub.Verifications, v => Assert.True(v.Matched));
        Assert.Equal(5, clientKeys.Distinct().Count());
        Assert.Equal(ClientStatus.Playing, second.Client.Status);
        output.WriteLine($"[{versionName}/{protocol}] client keys: {string.Join(' ', clientKeys.Select(k => k[..12]))}");
    }

    /// <summary>Chat signed with a certificate of the stub, on a server that enforces secure profiles, with a second client as the verifying receiver. A client without a certificate and a client with a forged one are the controls.</summary>
    [NightlyTheory]
    [MemberData(nameof(Versions))]
    public async Task OnlineMode_SecureProfile_AcceptsSignedChatOnly(string versionName, int protocol)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        await using StubMinecraftServices stub = StubMinecraftServices.Start(StubPort);
        await using LocalServer server = await StartServerAsync(
            stub, versionName, protocol, cts.Token, new Dictionary<string, string> { ["enforce-secure-profile"] = "true" });
        GameProfile account = stub.AddAccount(Player);
        stub.AddAccount(SecondPlayer);
        stub.AddAccount(UnsignedPlayer);
        stub.AddAccount(ForgedPlayer);

        await using Peer sender = await Peer.CreateAsync(stub, protocol, Player, signsChat: true, cts.Token);
        await using Peer receiver = await Peer.CreateAsync(stub, protocol, SecondPlayer, signsChat: true, cts.Token);
        await sender.Client.ConnectAsync(Endpoint, cts.Token);
        await receiver.Client.ConnectAsync(Endpoint, cts.Token);
        Assert.True(
            await WaitUntilAsync(() => sender.Client.State.Self.HasSpawned && receiver.Client.State.Self.HasSpawned, TimeSpan.FromSeconds(60), cts.Token),
            $"{versionName}: the clients never spawned.");

        // Several messages, because each signature also covers the position in the chain and the messages seen before it.
        for (int i = 0; i < 3; i++)
            await AssertVerifiedAsync(sender, receiver, text => sender.Client.Actions.Chat.SendChatAsync(text, cts.Token), t => $"<{Player}> {t}");

        await AssertVerifiedAsync(receiver, sender, text => receiver.Client.Actions.Chat.SendChatAsync(text, cts.Token), t => $"<{SecondPlayer}> {t}");

        // The argument of /me is signable, so an enforcing server refuses the unsigned form of the command.
        await AssertVerifiedAsync(sender, receiver, text => sender.Client.Actions.Chat.SendCommandAsync("me " + text, cts.Token), t => $"* {Player} {t}");

        await using (Peer unsigned = await Peer.CreateAsync(stub, protocol, UnsignedPlayer, signsChat: false, cts.Token))
        {
            await unsigned.Client.ConnectAsync(Endpoint, cts.Token);
            string refused = NewToken();
            await unsigned.Client.Actions.Chat.SendChatAsync(refused, cts.Token);
            Assert.True(
                await WaitUntilAsync(() => unsigned.HeardKey("chat.disabled.missingProfileKey"), TimeSpan.FromSeconds(15), cts.Token),
                $"{versionName}: the server did not refuse unsigned chat.\n{server.LogText}");
            Assert.Null(receiver.Heard(refused));
        }

        stub.SignCertificatesWithUnknownKey = true;
        await using (Peer forged = await Peer.CreateAsync(stub, protocol, ForgedPlayer, signsChat: true, cts.Token))
        {
            await forged.Client.ConnectAsync(Endpoint, cts.Token);
            Assert.True(
                await WaitUntilAsync(() => forged.Client.Status == ClientStatus.Disconnected, TimeSpan.FromSeconds(15), cts.Token),
                $"{versionName}: the server accepted a forged certificate.");
            Assert.Equal("multiplayer.disconnect.invalid_public_key_signature", TranslationKey(forged.Client.LastDisconnect!.Message));
        }

        Assert.Equal(ClientStatus.Playing, sender.Client.Status);
        Assert.Equal(ClientStatus.Playing, receiver.Client.Status);

        async Task AssertVerifiedAsync(Peer from, Peer to, Func<string, Task> send, Func<string, string> logLine)
        {
            string token = NewToken();
            await send(token);
            Assert.True(
                await WaitUntilAsync(() => to.Heard(token) is not null, TimeSpan.FromSeconds(15), cts.Token),
                $"{versionName}: {token} never arrived.\n{server.LogText}\n{from.Logs.Dump()}");
            ChatMessageReceived heard = to.Heard(token)!;
            Assert.Equal(ChatCategory.Player, heard.Category);
            Assert.Equal(ChatVerification.Verified, heard.Verification);
            Assert.Equal(from.Client.Session!.Profile.Id, heard.SenderId);

            // The server tags every line it does not trust with "[Not Secure]" in front of this text.
            await AssertLoggedAsync(server, "]: " + logLine(token), cts.Token);
            output.WriteLine($"[{versionName}/{protocol}] {logLine(token)}: {heard.Verification}");
        }
    }

    private static async Task<LocalServer> StartServerAsync(
        StubMinecraftServices stub, string versionName, int protocol, CancellationToken ct, IReadOnlyDictionary<string, string>? extra = null)
    {
        string serverDir = IntegrationConfig.ServerDir(versionName);
        Assert.True(Directory.Exists(serverDir), $"Server directory for {versionName} not provisioned ({serverDir}). Set UMPK_SERVER_ROOT.");
        var properties = new Dictionary<string, string>
        {
            ["online-mode"] = "true",
            ["enforce-secure-profile"] = "false",
            ["network-compression-threshold"] = "256",
        };
        foreach ((string key, string value) in extra ?? new Dictionary<string, string>())
            properties[key] = value;

        LocalServer server = await LocalServer.StartAsync(
            serverDir, JavaRuntimes.ForProtocol(protocol), TimeSpan.FromSeconds(180), ct, ServerPort, RconPort,
            StubMinecraftServices.WriteHostsFile, properties, stub.JvmArguments);
        Assert.Contains("name=properties", server.LogText, StringComparison.Ordinal);
        return server;
    }

    /// <summary>Proves encryption in both directions: a text that crossed in a frame too small for compression is not on the wire.</summary>
    /// <param name="sent">A text the client has already sent to the server.</param>
    private static async Task AssertEncryptedAsync(Peer peer, LocalServer server, string sent, CancellationToken ct)
    {
        // The recording does see plaintext: the login start names the player before encryption begins.
        Assert.True(peer.Wire.Outbound.Contains(Encoding.UTF8.GetBytes(peer.Name)));
        Assert.True(peer.OutboundFrameCarried(Encoding.UTF8.GetBytes(sent)), "The client never sent the text in a small frame.");
        Assert.False(peer.Wire.Outbound.Contains(Encoding.UTF8.GetBytes(sent)), "The client sent the text unencrypted.");

        // A relayed chat message carries a player name component and is large enough for compression, a system message is not.
        string received = NewToken();
        await server.SendConsoleAsync($"tellraw {peer.Name} \"{received}\"", ct);
        Assert.True(await WaitUntilAsync(() => peer.Heard(received) is not null, TimeSpan.FromSeconds(15), ct), "The system message never arrived.");
        Assert.True(peer.InboundFrameCarried(Encoding.UTF8.GetBytes(received)), "The server never sent the text in a small frame.");
        Assert.False(peer.Wire.Inbound.Contains(Encoding.UTF8.GetBytes(received)), "The server sent the text unencrypted.");
    }

    /// <summary>Proves compression in both directions by size, because the compressed bytes themselves are encrypted.</summary>
    private static async Task AssertCompressedAsync(Peer peer, LocalServer server, CancellationToken ct)
    {
        Assert.True(
            peer.InboundPayloadBytes > 2 * peer.Wire.Inbound.Length,
            $"inbound: {peer.InboundPayloadBytes} decoded bytes in {peer.Wire.Inbound.Length} wire bytes");

        // 256 equal characters make a packet above the threshold that compresses to a few dozen bytes.
        string repetitive = new('z', 256);
        long before = peer.Wire.Outbound.Length;
        await peer.Client.Actions.Chat.SendChatAsync(repetitive, ct);
        long sent = peer.Wire.Outbound.Length - before;
        Assert.True(sent < 200, $"outbound: a 256-character message took {sent} wire bytes");
        await AssertLoggedAsync(server, repetitive, ct);
    }

    /// <summary>Waits for a server log line. The server often logs an event just after it sends the packet that reports it.</summary>
    private static async Task AssertLoggedAsync(LocalServer server, string text, CancellationToken ct) =>
        Assert.True(
            await WaitUntilAsync(() => server.LogText.Contains(text, StringComparison.Ordinal), TimeSpan.FromSeconds(15), ct),
            $"The server never logged \"{text}\".\n{server.LogText}");

    private static string SentKey(Peer peer)
    {
        byte[] sent = peer.Wire.Outbound.ToArray();
        int at = sent.AsSpan().IndexOf(X25519KeyHead);
        Assert.True(at >= 0, "The client sent no X25519 key.");
        return Convert.ToHexString(sent.AsSpan(at + X25519KeyHead.Length, 32));
    }

    private static string NewToken() => "umpk-" + Guid.NewGuid().ToString("N");

    private static string? TranslationKey(Component? component) => (component?.Content as TranslatableContent)?.Key;

    private static Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan timeout, CancellationToken ct) =>
        WaitUntilAsync(() => Task.FromResult(condition()), timeout, ct);

    private static async Task<bool> WaitUntilAsync(Func<Task<bool>> condition, TimeSpan timeout, CancellationToken ct)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (await condition())
                return true;

            await Task.Delay(100, ct);
        }

        return await condition();
    }

    /// <summary>One signed-in client with everything the assertions read: its socket bytes, its decoded frames and the chat it heard.</summary>
    private sealed class Peer : IAsyncDisposable
    {
        private readonly MinecraftAuthFlow _flow;
        private readonly YggdrasilSessionService _sessions;
        private readonly List<ChatMessageReceived> _chat = [];
        private readonly List<byte[]> _smallInbound = [];
        private readonly List<byte[]> _smallOutbound = [];
        private long _inboundPayloadBytes;
        private int _keepAlives;

        private Peer(string name, MinecraftAuthFlow flow, YggdrasilSessionService sessions, UmpkClientBuilder builder)
        {
            Name = name;
            _flow = flow;
            _sessions = sessions;
            Client = builder.UseConnectionFactory(Wire).UseLoggerFactory(Logs).Build();
            Signals.Attach(Client);
            Client.PacketFrameObserved += OnFrame;
            Client.Events.Subscribe<ChatMessageReceived>(message =>
            {
                lock (_chat)
                    _chat.Add(message);
            });
        }

        public string Name { get; }

        public UmpkClient Client { get; }

        public WireTapConnectionFactory Wire { get; } = new();

        public CapturingLoggerFactory Logs { get; } = new();

        public LegSignals Signals { get; } = new();

        public long InboundPayloadBytes => Interlocked.Read(ref _inboundPayloadBytes);

        public int KeepAlives => Volatile.Read(ref _keepAlives);

        public static async Task<Peer> CreateAsync(StubMinecraftServices stub, int protocol, string name, bool signsChat, CancellationToken ct)
        {
            Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
            MinecraftAuthFlow flow = stub.CreateFlow();
            JavaSession session = await stub.SignInAsync(flow, name, ct);
            var sessions = new YggdrasilSessionService(new SessionServiceOptions { BaseUrl = YggdrasilEndpoints.SessionServer(stub.Root) });
            UmpkClientBuilder builder = new UmpkClientBuilder()
                .UseVersion(version!)
                .UseProfile(session.Profile)
                .UseAuthenticator(sessions, new ProfileCredentials(session.Profile, session.AccessToken))
                .UseStaticRegistries(JavaGameData.Registries(protocol))
                .ConfigureFeatures(f => { f.Physics = false; f.Pathfinding = false; })
                .ConfigureOptions(o => o.AutoSendPosition = false);
            if (signsChat)
                builder.UseChatSigning(new AuthFlowCertificateProvider(flow, session));

            return new Peer(name, flow, sessions, builder);
        }

        public ChatMessageReceived? Heard(string text)
        {
            lock (_chat)
                return _chat.Find(m => m.Message.ToPlainText().Contains(text, StringComparison.Ordinal) || m.Body.ToPlainText().Contains(text, StringComparison.Ordinal));
        }

        public bool HeardKey(string key)
        {
            lock (_chat)
                return _chat.Exists(m => TranslationKey(m.Message) == key);
        }

        public bool InboundFrameCarried(byte[] text) => Carried(_smallInbound, text);

        public bool OutboundFrameCarried(byte[] text) => Carried(_smallOutbound, text);

        private static bool Carried(List<byte[]> frames, byte[] text)
        {
            lock (frames)
                return frames.Exists(f => f.AsSpan().IndexOf(text) >= 0);
        }

        /// <summary>Keeps the frames below the compression threshold, whose bytes only encryption can hide.</summary>
        private void OnFrame(PacketObservation frame)
        {
            bool inbound = frame.Flow == PacketFlow.Clientbound;
            if (inbound)
            {
                Interlocked.Add(ref _inboundPayloadBytes, frame.PayloadLength);
                if (frame.DecodedPacket is ClientboundPlayKeepAlivePacket)
                    Interlocked.Increment(ref _keepAlives);
            }

            if (frame.PayloadLength >= 250)
                return;

            List<byte[]> frames = inbound ? _smallInbound : _smallOutbound;
            lock (frames)
                frames.Add(frame.CopyPayload());
        }

        public async ValueTask DisposeAsync()
        {
            await Client.DisposeAsync();
            _sessions.Dispose();
            _flow.Dispose();
        }
    }
}
