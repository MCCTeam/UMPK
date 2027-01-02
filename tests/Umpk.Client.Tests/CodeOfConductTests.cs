using Umpk.Client;
using Umpk.Client.Tests.Support;
using Umpk.Data.Java;
using Umpk.Hosting;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Codecs;
using Umpk.Protocol.Java.Packets;
using Umpk.TestKit.Server;
using Xunit;

namespace Umpk.Client.Tests;

/// <summary>The code of conduct a 1.21.9+ server can require in configuration: <c>ServerConfigurationPacketListenerImpl</c> holds the join until the client accepts it, and <c>ClientConfigurationPacketListenerImpl.handleCodeOfConduct</c> shows it to the player.</summary>
public sealed class CodeOfConductTests
{
    private const string Text = "Be kind.\nNo griefing.";

    private static readonly ServerEndpoint Endpoint = new("test");

    [Fact]
    public void BothPacketsAreBoundFromVersion1Point21Point9()
    {
        foreach (JavaVersion version in JavaVersions.All.Where(version => version.Features.ConfigurationPhase))
        {
            bool expected = version.Version.Protocol >= 773;
            Assert.Equal(expected, IsBound(version, ConfigurationPackets.Clientbound.CodeOfConduct));
            Assert.Equal(expected, IsBound(version, ConfigurationPackets.Serverbound.AcceptCodeOfConduct));
        }
    }

    [Theory]
    [InlineData(773)]
    [InlineData(774)]
    [InlineData(775)]
    [InlineData(776)]
    [InlineData(777)]
    [InlineData(778)]
    [InlineData(779)]
    public async Task AcceptedTextLetsTheJoinFinish(int protocol)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        JavaVersion version = Version(protocol);
        await using FakeJavaServer server = FakeJavaServer.Create();
        string? shown = null;
        await using UmpkClient client = ScriptedServer.BuildClient(server, version: version, policies: policies => policies.CodeOfConduct = new((text, _) =>
        {
            shown = text;
            return ValueTask.FromResult(true);
        }));

        Task connect = client.ConnectAsync(Endpoint, cts.Token);
        await EnterConfigurationAsync(server, version, cts.Token);
        await AskAsync(server, version, cts.Token);
        InboundFrame accept = await NextAsync(server, version, ConfigurationPackets.Serverbound.AcceptCodeOfConduct, cts.Token);
        await FinishAsync(server, version, cts.Token);
        await ScriptedServer.SendPlayReadinessFrameAsync(server, version.Protocol, cts.Token);
        await connect.WaitAsync(cts.Token);

        Assert.Equal(Text, shown);
        Assert.True(accept.Payload.IsEmpty);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnacceptedTextEndsTheLoginAndReachesTheCaller(bool hostDeclines)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        JavaVersion version = Version(778);
        await using FakeJavaServer server = FakeJavaServer.Create();
        await using UmpkClient client = ScriptedServer.BuildClient(server, version: version, policies: policies =>
        {
            if (hostDeclines)
                policies.CodeOfConduct = new(static (_, _) => ValueTask.FromResult(false));
        });

        Task connect = client.ConnectAsync(Endpoint, cts.Token);
        await EnterConfigurationAsync(server, version, cts.Token);
        await AskAsync(server, version, cts.Token);

        ConnectionClosedException refused = await Assert.ThrowsAsync<ConnectionClosedException>(() => connect.WaitAsync(cts.Token));
        Assert.Equal(CloseReason.Local, refused.Reason);
        Assert.Equal(Text, refused.CodeOfConduct);
        Assert.Contains("code of conduct", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task KeepAlivesAreAnsweredWhileTheHostDecides()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        JavaVersion version = Version(778);
        await using FakeJavaServer server = FakeJavaServer.Create();
        var decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using UmpkClient client = ScriptedServer.BuildClient(server, version: version, policies: policies => policies.CodeOfConduct = new((_, _) => new(decision.Task)));

        Task connect = client.ConnectAsync(Endpoint, cts.Token);
        await EnterConfigurationAsync(server, version, cts.Token);
        await AskAsync(server, version, cts.Token);
        await ScriptedServer.SendAsync(server, version.Protocol, ProtocolPhase.Configuration, new ClientboundConfigKeepAlivePacket(42), cts.Token);
        await NextAsync(server, version, ConfigurationPackets.Serverbound.KeepAlive, cts.Token);
        decision.SetResult(true);
        await NextAsync(server, version, ConfigurationPackets.Serverbound.AcceptCodeOfConduct, cts.Token);
        await FinishAsync(server, version, cts.Token);
        await ScriptedServer.SendPlayReadinessFrameAsync(server, version.Protocol, cts.Token);
        await connect.WaitAsync(cts.Token);
    }

    [Fact]
    public async Task TheTimeOfTheDecisionDoesNotCountAsConnectTime()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        JavaVersion version = Version(778);
        await using FakeJavaServer server = FakeJavaServer.Create();
        var decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        TimeSpan connectTimeout = TimeSpan.FromSeconds(3);
        await using UmpkClient client = ScriptedServer.BuildClient(server, version: version, connectTimeout: connectTimeout, policies: policies => policies.CodeOfConduct = new((_, _) =>
        {
            asked.SetResult();
            return new(decision.Task);
        }));

        Task connect = client.ConnectAsync(Endpoint, cts.Token);
        await EnterConfigurationAsync(server, version, cts.Token);
        await AskAsync(server, version, cts.Token);
        await asked.Task.WaitAsync(cts.Token);
        await Task.Delay(connectTimeout + TimeSpan.FromSeconds(1), cts.Token);
        Assert.False(connect.IsCompleted);
        decision.SetResult(true);
        await NextAsync(server, version, ConfigurationPackets.Serverbound.AcceptCodeOfConduct, cts.Token);

        // The limit applies again after the answer: this server never ends the phase.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connect.WaitAsync(connectTimeout + TimeSpan.FromSeconds(10), cts.Token));
    }

    [Fact]
    public async Task AServerThatLeavesCancelsAnOpenDecision()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        JavaVersion version = Version(778);
        await using FakeJavaServer server = FakeJavaServer.Create();
        var asked = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using UmpkClient client = ScriptedServer.BuildClient(server, version: version, policies: policies => policies.CodeOfConduct = new(async (_, token) =>
        {
            asked.SetResult(token);
            await Task.Delay(Timeout.Infinite, token);
            return true;
        }));

        Task connect = client.ConnectAsync(Endpoint, cts.Token);
        await EnterConfigurationAsync(server, version, cts.Token);
        await AskAsync(server, version, cts.Token);
        CancellationToken token = await asked.Task.WaitAsync(cts.Token);
        await server.DisposeAsync();

        ConnectionClosedException closed = await Assert.ThrowsAsync<ConnectionClosedException>(() => connect.WaitAsync(cts.Token));
        Assert.Null(closed.CodeOfConduct);
        Assert.True(token.IsCancellationRequested);
    }

    [Fact]
    public async Task ASecondTextInOnePhaseIsAProtocolViolation()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        JavaVersion version = Version(778);
        await using FakeJavaServer server = FakeJavaServer.Create();
        await using UmpkClient client = ScriptedServer.BuildClient(server, version: version, policies: static policies => policies.CodeOfConduct = new(static (_, _) => ValueTask.FromResult(true)));

        Task connect = client.ConnectAsync(Endpoint, cts.Token);
        await EnterConfigurationAsync(server, version, cts.Token);
        await AskAsync(server, version, cts.Token);
        await AskAsync(server, version, cts.Token);

        await Assert.ThrowsAsync<ProtocolViolationException>(() => connect.WaitAsync(cts.Token));
    }

    [Fact]
    public async Task TheTextIsAnsweredAgainInALaterConfigurationPhase()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        JavaVersion version = Version(778);
        await using FakeJavaServer server = FakeJavaServer.Create();
        await using UmpkClient client = ScriptedServer.BuildClient(server, version: version, policies: static policies => policies.CodeOfConduct = new(static (_, _) => ValueTask.FromResult(true)));
        Task drive = ScriptedServer.DriveToPlayAsync(server, version, cts.Token);
        await client.ConnectAsync(Endpoint, cts.Token);
        await drive;

        await ScriptedServer.SendAsync(server, version.Protocol, ProtocolPhase.Play, new ClientboundStartConfigurationPacket(), cts.Token);
        await server.NextFrameAsync(cts.Token); // configuration_acknowledged
        server.ServerConnection.SetPhase(ProtocolPhase.Configuration);
        await AskAsync(server, version, cts.Token);
        await NextAsync(server, version, ConfigurationPackets.Serverbound.AcceptCodeOfConduct, cts.Token);
        await FinishAsync(server, version, cts.Token);
    }

    [Fact]
    public async Task TheSupervisorReportsARefusalAsARejectedLogin()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        JavaVersion version = Version(778);
        await using FakeJavaServer server = FakeJavaServer.Create();
        var factory = new DelegateClientSessionFactory((_, _) => ValueTask.FromResult(ScriptedServer.BuildClient(server, version: version)));
        await using var supervisor = new UmpkClientSupervisor(factory);

        Task start = supervisor.StartAsync(Endpoint, cts.Token);
        await EnterConfigurationAsync(server, version, cts.Token);
        await AskAsync(server, version, cts.Token);

        LoginRejectedException rejected = await Assert.ThrowsAsync<LoginRejectedException>(() => start.WaitAsync(cts.Token));
        Assert.Equal(Text, Assert.IsType<ConnectionClosedException>(rejected.InnerException).CodeOfConduct);
    }

    private static JavaVersion Version(int protocol)
    {
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
        return version!;
    }

    private static bool IsBound(JavaVersion version, PacketType type)
    {
        PhaseRegistry registry = version.Protocol.GetRegistry(type.Phase, type.Flow);
        return registry.Packets.Any(packet => packet.Item2.Id == type.Id && registry.TryGetInbound(packet.Item1, out BoundPacketCodec codec) && codec.IsImplemented);
    }

    private static async Task EnterConfigurationAsync(FakeJavaServer server, JavaVersion version, CancellationToken ct)
    {
        await server.NextFrameAsync(ct); // handshake
        server.ServerConnection.SetPhase(ProtocolPhase.Login);
        await server.NextFrameAsync(ct); // hello
        await ScriptedServer.SendAsync(server, version.Protocol, ProtocolPhase.Login, new ClientboundLoginFinishedPacket(Guid.NewGuid(), "Tester", [], null), ct);
        await server.NextFrameAsync(ct); // login_acknowledged
        server.ServerConnection.SetPhase(ProtocolPhase.Configuration);
    }

    private static Task AskAsync(FakeJavaServer server, JavaVersion version, CancellationToken ct)
        => ScriptedServer.SendAsync(server, version.Protocol, ProtocolPhase.Configuration, new ClientboundCodeOfConductPacket(Text), ct);

    /// <summary>Reads to the next frame of <paramref name="type"/>, past the announcements of a first configuration phase.</summary>
    private static async Task<InboundFrame> NextAsync(FakeJavaServer server, JavaVersion version, PacketType type, CancellationToken ct)
    {
        int wireId = ScriptedServer.ServerboundId(version.Protocol, ProtocolPhase.Configuration, type);
        while (true)
        {
            InboundFrame frame = await server.NextFrameAsync(ct);
            if (frame.WireId == wireId)
                return frame;
        }
    }

    private static async Task FinishAsync(FakeJavaServer server, JavaVersion version, CancellationToken ct)
    {
        await ScriptedServer.SendAsync(server, version.Protocol, ProtocolPhase.Configuration, new ClientboundFinishConfigurationPacket(), ct);
        await NextAsync(server, version, ConfigurationPackets.Serverbound.FinishConfiguration, ct);
        server.ServerConnection.SetPhase(ProtocolPhase.Play);
    }
}
