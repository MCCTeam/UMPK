using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Umpk.Client;
using Umpk.Client.Events;
using Umpk.Data.Java;
using Umpk.Game.Registries;
using Umpk.Nbt;
using Umpk.Nbt.Snbt;
using Umpk.Protocol.Java;
using Umpk.Protocol.Java.Codecs;
using Xunit;
using Xunit.Abstractions;

namespace Umpk.IntegrationTests;

/// <summary>One sweep leg: an isolated flat-world server, one operator client, and a ledger of everything that went wrong. A step that fails is recorded and the next step runs on a fresh connection if the old one died, so one defect does not hide the others. <see cref="Finish"/> fails the test when the ledger is not empty.</summary>
/// <remarks>Every clientbound frame is checked three ways: it must decode, its codec must not leave bytes, and encoding the decoded packet again must give the same bytes. The members of an NBT compound have no order, so a frame that only differs in the order of its bytes is counted and not a problem.</remarks>
internal sealed class ServerContentSweep : IAsyncDisposable
{
    public const string Username = "UmpkSweep";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    /// <summary>Clientbound packets seen by any leg of this process, per protocol.</summary>
    private static readonly ConcurrentDictionary<int, ConcurrentDictionary<string, int>> SeenByProtocol = new();

    private readonly ITestOutputHelper _output;
    private readonly JavaVersion _version;
    private readonly string _leg;
    private readonly object _gate = new();
    private readonly List<string> _problems = [];
    private readonly Dictionary<string, int> _problemCounts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _seen = new(StringComparer.Ordinal);
    private readonly Dictionary<string, object> _last = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _reordered = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _barriers = new(StringComparer.Ordinal);
    private readonly ArrayBufferWriter<byte> _encoded = new();
    private RegistryAccess? _registries;
    private string _step = "connect";
    private int _barrier;
    private int _disconnects;
    private bool _reported;
    private UmpkClient? _client;

    private ServerContentSweep(ITestOutputHelper output, LocalServer server, VanillaReports reports, JavaVersion version, string leg)
    {
        _output = output;
        Server = server;
        Reports = reports;
        _version = version;
        _leg = leg;
    }

    public LocalServer Server { get; }

    public VanillaReports Reports { get; }

    public int Protocol => _version.Version.Protocol;

    public UmpkClient Client => _client ?? throw new InvalidOperationException("The sweep client is not connected.");

    /// <summary>The code of conduct that the client accepted to join, or null when the server had none.</summary>
    public string? AcceptedConduct { get; private set; }

    public static Guid PlayerId { get; } = OfflineId(Username);

    /// <summary>Boots the server of one leg and joins it. <paramref name="datapack"/> adds files below <c>data/sweep/</c> of a datapack that loads before the client joins.</summary>
    public static async Task<ServerContentSweep> StartAsync(
        ITestOutputHelper output, string versionName, int protocol, int leg, string legName, CancellationToken ct,
        Func<VanillaReports, IReadOnlyDictionary<string, string>>? datapack = null, Action<string>? prepare = null)
    {
        string source = IntegrationConfig.ServerDir(versionName);
        Assert.True(Directory.Exists(source), $"Server directory for {versionName} not provisioned ({source}). Set UMPK_SERVER_ROOT.");
        Assert.True(JavaVersions.TryGetByProtocol(protocol, out JavaVersion? version));
        string java = JavaRuntimes.ForProtocol(protocol);
        VanillaReports reports = await VanillaReports.LoadAsync(versionName, source, java, ct);

        int port = 25_650 + ((protocol - 777) * 10) + leg;
        LocalServer server = await LocalServer.StartAsync(
            source, java, TimeSpan.FromSeconds(180), ct, port, port + 1_000,
            directory =>
            {
                File.AppendAllText(
                    Path.Combine(directory, "server.properties"),
                    $"\nlevel-type=minecraft\\:flat\nlevel-seed=umpk\ngenerate-structures=false\ngamemode=creative\nenable-command-block=true\nop-permission-level=4\nfunction-permission-level=4\n");
                File.WriteAllText(
                    Path.Combine(directory, "ops.json"),
                    $"[{{\"uuid\":\"{PlayerId}\",\"name\":\"{Username}\",\"level\":4,\"bypassesPlayerLimit\":true}}]");
                prepare?.Invoke(directory);
            });
        var sweep = new ServerContentSweep(output, server, reports, version!, legName);
        try
        {
            if (datapack is not null)
                await sweep.InstallDatapackAsync(datapack(reports), ct);

            await sweep.JoinAsync(ct);
            await sweep.CommandAsync("gamerule minecraft:random_tick_speed 0", ct);
            await sweep.CommandAsync("gamerule minecraft:spawn_mobs false", ct);
            await sweep.CommandAsync("gamerule minecraft:advance_time false", ct);
            await sweep.CommandAsync("gamerule minecraft:advance_weather false", ct);
            return sweep;
        }
        catch
        {
            output.WriteLine($"[{protocol}/{legName}] the server log ends with\n{sweep.ServerError()}");
            await sweep.DisposeAsync();
            throw;
        }
    }

    /// <summary>Records a problem. Repeats of the same key only raise its count.</summary>
    public void Problem(string key, string detail)
    {
        lock (_gate)
        {
            int count = _problemCounts.GetValueOrDefault(key);
            _problemCounts[key] = count + 1;
            if (count == 0)
                _problems.Add($"[{key}] in step '{_step}': {(detail.Length > 4_000 ? detail[..4_000] + " ..." : detail)}");

        }
    }

    public void Note(string text) => _output.WriteLine($"[{Protocol}/{_leg}] {text}");

    public void Check(bool condition, string key, Func<string> detail)
    {
        if (!condition)
            Problem(key, detail());

    }

    public void CheckEqual<T>(T expected, T actual, string key)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            Problem(key, $"server {expected}, client {actual}");

    }

    /// <summary>Runs one step. An exception or a lost connection becomes a problem, never an aborted sweep.</summary>
    public async Task StepAsync(string name, Func<Task> body, CancellationToken ct)
    {
        _step = name;
        try
        {
            if (_client is null || _client.Status != ClientStatus.Playing)
                await ReconnectAsync(ct);

            await body();
        }
        catch (Exception ex)
        {
            if (ct.IsCancellationRequested)
            {
                Problem("out of time", name);
                throw;
            }

            Problem(name, $"{ex.GetType().Name}: {ex.Message}\n{ex.StackTrace?.Split('\n').FirstOrDefault(static l => l.Contains("SweepLive", StringComparison.Ordinal))?.Trim()}");
        }
    }

    /// <summary>Sends one console command and waits until the client has received everything the server sent for it, including what the server only flushes at the end of its tick. Returns the console output of the command.</summary>
    public async Task<string> CommandAsync(string command, CancellationToken ct)
    {
        int start = Server.LogText.Length;
        string next = Invariant($"[Server] #sweep-{Volatile.Read(ref _barrier) + 1}#");
        await Server.SendConsoleAsync(command, ct);
        await BarrierAsync(ct);

        // The client can receive the marker before the console reader has the line.
        string log = Server.LogText[start..];
        for (int i = 0; i < 50 && !log.Contains(next, StringComparison.Ordinal); i++)
        {
            await Task.Delay(100, ct);
            log = Server.LogText[start..];
        }

        int end = log.IndexOf(next, StringComparison.Ordinal);
        return end < 0 ? log : log[..end];
    }

    /// <summary>Like <see cref="CommandAsync"/>, and records a problem when the output lacks <paramref name="expected"/>, so a command the server rejected cannot pass as covered.</summary>
    public async Task<string> ExpectAsync(string command, string expected, CancellationToken ct)
    {
        string log = await CommandAsync(command, ct);
        Check(log.Contains(expected, StringComparison.Ordinal), "command rejected: " + command[..Math.Min(command.Length, 110)], () => $"wanted '{expected}', got: {log}");
        return log;
    }

    /// <summary>Sends many commands and waits once.</summary>
    public async Task<string> CommandsAsync(IEnumerable<string> commands, CancellationToken ct)
    {
        int start = Server.LogText.Length;
        foreach (string command in commands)
            await Server.SendConsoleAsync(command, ct);

        await BarrierAsync(ct);
        return Server.LogText[start..];
    }

    /// <summary>Two chat round trips. The second one runs in a later server tick than the first, so the end-of-tick broadcasts of everything before the barrier are on the wire ahead of it.</summary>
    public async Task BarrierAsync(CancellationToken ct)
    {
        for (int i = 0; i < 2; i++)
        {
            string marker = Invariant($"#sweep-{Interlocked.Increment(ref _barrier)}#");
            TaskCompletionSource reached = _barriers.GetOrAdd(marker, static _ => new(TaskCreationOptions.RunContinuationsAsynchronously));
            await Server.SendConsoleAsync("say " + marker, ct);
            DateTime deadline = DateTime.UtcNow + Patience + TimeSpan.FromSeconds(40);
            while (!reached.Task.IsCompleted)
            {
                if (Client.Status != ClientStatus.Playing)
                    throw new InvalidOperationException($"The client left play: {Client.LastDisconnect?.Reason} {Client.LastDisconnect?.Fault?.Message}");

                if (DateTime.UtcNow > deadline)
                    throw new TimeoutException($"The marker {marker} did not arrive.\n{Tail()}");

                await Task.WhenAny(reached.Task, Task.Delay(200, ct));
            }

            _barriers.TryRemove(marker, out _);
        }
    }

    /// <summary>Reads the value behind a <c>data get</c> path.</summary>
    public async Task<NbtTag?> DataGetAsync(string target, CancellationToken ct) =>
        await DataGetTextAsync(target, ct) is { } value ? SnbtParser.ParseValue(value) : null;

    /// <summary>Reads the text behind a <c>data get</c> path, or null when the path has no value.</summary>
    public async Task<string?> DataGetTextAsync(string target, CancellationToken ct)
    {
        string log = await CommandAsync("data get " + target, ct);
        foreach (string marker in new[] { "has the following entity data: ", "has the following block data: ", "has the following contents: " })
        {
            int at = log.IndexOf(marker, StringComparison.Ordinal);
            if (at < 0)
                continue;

            string value = log[(at + marker.Length)..];
            int line = value.IndexOf('\n', StringComparison.Ordinal);
            return (line < 0 ? value : value[..line]).TrimEnd();
        }

        return null;
    }

    public Task<T> ReadAsync<T>(Func<ClientState, T> read, CancellationToken ct) => Client.InvokeAsync(c => read(c.State), ct);

    /// <summary>Waits until the condition holds on the session loop.</summary>
    public async Task<bool> UntilAsync(Func<ClientState, bool> condition, CancellationToken ct, double seconds = 10)
    {
        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(seconds);
        while (!await ReadAsync(condition, ct))
        {
            if (DateTime.UtcNow > deadline)
                return false;

            await Task.Delay(50, ct);
        }

        return true;
    }

    public async Task ReconnectAsync(CancellationToken ct)
    {
        if (_client is { } old)
        {
            _client = null;
            try
            {
                await old.DisconnectAsync(CancellationToken.None);
            }
            finally
            {
                await old.DisposeAsync();
            }

            await Task.Delay(500, ct);
        }

        try
        {
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(ct);
            patience.CancelAfter(TimeSpan.FromSeconds(40));
            await ConnectAsync(patience.Token);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // The saved player can carry what broke the client, such as an item the client cannot read. Without it the next steps can go on.
            Problem("join with the saved player", $"{ex.GetType().Name}: {ex.Message}; client status {_client?.Status}, {_client?.LastDisconnect?.Reason} {_client?.LastDisconnect?.Fault?.Message}");
            if (_client is { } stuck)
            {
                _client = null;
                await stuck.DisposeAsync();
            }

            await Task.Delay(2_000, ct);
            foreach (string file in Directory.EnumerateFiles(Path.Combine(Server.WorkDirectory, "world"), PlayerId + ".dat*", SearchOption.AllDirectories))
                File.Delete(file);

            await ConnectAsync(ct);
        }
    }

    public T? Last<T>(string packet)
        where T : class
    {
        lock (_gate)
            return _last.GetValueOrDefault(packet) as T;

    }

    public int SeenCount(string packet)
    {
        lock (_gate)
            return _seen.GetValueOrDefault(packet);

    }

    /// <summary>Prints the packet ledger and fails when anything was recorded.</summary>
    /// <param name="allowed">Picks the problems a test caused on purpose, such as the disconnect of a kick.</param>
    public void Finish(Func<string, bool>? allowed = null)
    {
        lock (_gate)
            _problems.RemoveAll(p => allowed?.Invoke(p) == true);

        string[] problems = Report();
        Assert.True(problems.Length == 0, $"{problems.Length} distinct problem(s) on protocol {Protocol}:\n{string.Join("\n\n", problems)}");
    }

    private string[] Report()
    {
        _reported = true;
        ConcurrentDictionary<string, int> all = SeenByProtocol.GetOrAdd(Protocol, static _ => new(StringComparer.Ordinal));
        string[] problems;
        lock (_gate)
        {
            foreach ((string packet, int count) in _seen)
                all.AddOrUpdate(packet, count, (_, before) => before + count);

            problems = [.. _problems.Select((p, i) => $"{i + 1}. {p}")];
            Note($"frames={_seen.Values.Sum()} packet types={_seen.Count} seen={string.Join(' ', _seen.OrderBy(static s => s.Key, StringComparer.Ordinal).Select(static s => Invariant($"{s.Key}:{s.Value}")))}");
            Note($"compound members in another order after the round trip: {string.Join(' ', _reordered.OrderBy(static r => r.Key, StringComparer.Ordinal).Select(static r => Invariant($"{r.Key}:{r.Value}")))}");
            foreach ((string key, int count) in _problemCounts)
                if (count > 1)
                    Note($"problem '{key}' occurred {count} times");

        }

        string[] never = [.. Clientbound().Where(name => !all.ContainsKey(name)).Order(StringComparer.Ordinal)];
        Note($"clientbound types not received by any leg of this process yet ({never.Length}): {string.Join(' ', never)}");
        if (Environment.GetEnvironmentVariable("UMPK_SWEEP_RESULTS") is { Length: > 0 } results)
        {
            Directory.CreateDirectory(results);
            File.WriteAllText(
                Path.Combine(results, $"{Protocol}-{_leg}.txt"),
                string.Join('\n', (string[])[.. all.Keys.Order(StringComparer.Ordinal).Select(static k => "seen " + k), .. never.Select(static k => "never " + k), .. problems]) + "\n");
        }

        foreach (string problem in problems)
            Note("PROBLEM " + problem);

        return problems;
    }

    public async ValueTask DisposeAsync()
    {
        // A sweep that ran out of time still shows what it found.
        if (!_reported)
            Report();

        if (_client is not null)
            await _client.DisposeAsync();

        await Server.DisposeAsync();
    }

    /// <summary>The last error of the server with its stack trace, or the end of the log.</summary>
    private string ServerError()
    {
        string log = Server.LogText;
        int error = log.LastIndexOf("/ERROR]", StringComparison.Ordinal);
        return error < 0 ? Tail() : log.Substring(error, Math.Min(3_000, log.Length - error));
    }

    public string Tail() => Server.LogText[^Math.Min(1_500, Server.LogText.Length)..];

    public static string Invariant(FormattableString text) => FormattableString.Invariant(text);

    private IEnumerable<string> Clientbound()
    {
        foreach (ProtocolPhase phase in new[] { ProtocolPhase.Login, ProtocolPhase.Configuration, ProtocolPhase.Play })
            foreach ((int _, PacketType type) in _version.Protocol.GetRegistry(phase, PacketFlow.Clientbound).Packets)
                yield return Name(phase, type.Id);

    }

    private static string Name(ProtocolPhase phase, Identifier packet) => $"{(phase == ProtocolPhase.Play ? "play" : phase == ProtocolPhase.Login ? "login" : "configuration")}/{packet.Path}";

    private async Task InstallDatapackAsync(IReadOnlyDictionary<string, string> files, CancellationToken ct)
    {
        string root = Path.Combine(Server.WorkDirectory, "world", "datapacks", "sweep");
        (int major, int minor) = Reports.DataPackFormat;
        foreach ((string name, string content) in files)
        {
            string path = Path.Combine(root, "data", "sweep", name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, content, ct);
        }

        await File.WriteAllTextAsync(
            Path.Combine(root, "pack.mcmeta"),
            Invariant($"{{\"pack\":{{\"description\":\"sweep\",\"min_format\":[{major},{minor}],\"max_format\":[{major},{minor}]}}}}"),
            ct);
        await Server.SendConsoleAsync("reload", ct);
        await Server.SendConsoleAsync("datapack list enabled", ct);
        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(60);
        while (!Server.LogText.Contains("[file/sweep", StringComparison.Ordinal))
        {
            Assert.True(DateTime.UtcNow < deadline, $"The sweep datapack did not load.\n{Tail()}");
            await Task.Delay(500, ct);
            await Server.SendConsoleAsync("datapack list enabled", ct);
        }

        Assert.DoesNotContain("Failed to load function sweep", Server.LogText, StringComparison.Ordinal);
    }

    /// <summary>Joins a second player whose packets are not checked, for the events that only another player causes.</summary>
    public async Task<UmpkClient> JoinAnotherPlayerAsync(string name, CancellationToken ct)
    {
        UmpkClient other = new UmpkClientBuilder()
            .UseVersion(_version)
            .UseProfile(new GameProfile(OfflineId(name), name))
            .UseStaticRegistries(JavaGameData.Registries(Protocol))
            .UseBlockShapes(JavaGameData.BlockShapes(Protocol))
            .ConfigureOptions(static o => o.LoopStallThreshold = TimeSpan.Zero)
            .Build();
        Assert.True(await other.ConnectAndWaitForSpawnAsync(new ServerEndpoint("127.0.0.1", (ushort)Server.ServerPort), ct), $"The second player did not spawn.\n{Tail()}");
        return other;
    }

    private async Task ConnectAsync(CancellationToken ct)
    {
        _registries = null;
        UmpkClient client = new UmpkClientBuilder()
            .UseVersion(_version)
            .UseProfile(new GameProfile(PlayerId, Username))
            .UseStaticRegistries(JavaGameData.Registries(Protocol))
            .UseBlockShapes(JavaGameData.BlockShapes(Protocol))
            .UseLoggerFactory(new ProblemLoggerFactory(this))
            .ConfigureFeatures(f => { f.Physics = false; f.Pathfinding = false; })
            .ConfigureOptions(o =>
            {
                o.AutoSendPosition = false;
                // A slow test machine is not a protocol problem.
                o.LoopStallThreshold = TimeSpan.Zero;
                o.ChatCooldown = TimeSpan.Zero;
            })
            .ConfigurePolicies(p => p.CodeOfConduct = new CodeOfConductPolicy((text, _) =>
            {
                AcceptedConduct = text;
                return ValueTask.FromResult(true);
            }))
            .Build();
        client.PacketFrameObserved += OnFrame;
        client.PacketDecodeFailed += failure => Problem(
            $"decode {failure.PacketId?.Path ?? failure.WireId.ToString(CultureInfo.InvariantCulture)}",
            $"{failure.Exception.GetType().Name}: {failure.Exception.Message} (codec {failure.CodecIdentity}, {failure.PayloadLength} bytes, {Convert.ToHexString(failure.Evidence.Span)})");
        client.Events.Subscribe<ChatMessageReceived>(chat =>
        {
            string text = chat.Body.ToPlainText();
            if (text.Contains("#sweep-", StringComparison.Ordinal) && _barriers.TryGetValue(text[text.IndexOf("#sweep-", StringComparison.Ordinal)..], out TaskCompletionSource? reached))
                reached.TrySetResult();

        });
        client.Events.Subscribe<Disconnected>(d =>
        {
            if (d.Info.Reason != CloseReason.Local)
                Problem(Invariant($"disconnect {Interlocked.Increment(ref _disconnects)}"), $"{d.Info.Reason}: {d.Info.Fault?.Message} {d.Info.Message?.ToPlainText()}");

        });
        _client = client;
        Assert.True(await client.ConnectAndWaitForSpawnAsync(new ServerEndpoint("127.0.0.1", (ushort)Server.ServerPort), ct), $"The client did not spawn.\n{Tail()}");
        _registries = client.State.Registries;
        await WaitForTerrainAsync(ct);
    }

    /// <summary>Joins for the first time. Below 26.4 the server handles the acceptance of its code of conduct on the network thread (<c>ServerConfigurationPacketListenerImpl.handleAcceptCodeOfConduct</c>), so looking for a spawn can fail there and end the connection. 26.4 moved it to the server thread. That failure is the server's, so the join is tried again.</summary>
    private async Task JoinAsync(CancellationToken ct)
    {
        for (int attempt = 1; ; attempt++)
            try
            {
                await ConnectAsync(ct);
                return;
            }
            catch (ConnectionClosedException closed) when (
                Protocol < 778 && attempt < 4 && AcceptedConduct is not null
                && closed.Message.Contains("multiplayer.disconnect.configuration_error", StringComparison.Ordinal)
                && Server.LogText.Contains("Failed to start configuration task", StringComparison.Ordinal))
            {
                Note($"the server failed to start a configuration task, attempt {attempt}: {ServerError()}");
                await _client!.DisposeAsync();
                lock (_gate)
                {
                    _problems.Clear();
                    _problemCounts.Clear();
                }
            }

    }

    /// <summary>Done when no chunk has arrived for a second after the first view.</summary>
    public async Task WaitForTerrainAsync(CancellationToken ct)
    {
        int last = -1;
        DateTime quietSince = DateTime.UtcNow;
        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(90);
        while (DateTime.UtcNow < deadline)
        {
            int loaded = Client.State.HasWorld ? Client.State.World.LoadedColumns.Count : 0;
            if (loaded != last)
                (last, quietSince) = (loaded, DateTime.UtcNow);

            if (loaded >= 80 && DateTime.UtcNow - quietSince > TimeSpan.FromSeconds(1))
                return;

            await Task.Delay(100, ct);
        }

        throw new TimeoutException($"Only {last} chunks arrived; status {Client.Status}.");
    }

    // Runs on the connection's read loop, one frame at a time.
    private void OnFrame(PacketObservation frame)
    {
        if (frame.Flow != PacketFlow.Clientbound)
            return;

        PhaseRegistry registry = _version.Protocol.GetRegistry(frame.Phase, PacketFlow.Clientbound);
        if (!registry.TryGetInbound(frame.WireId, out BoundPacketCodec codec))
        {
            Problem($"unmapped wire id 0x{frame.WireId:X2}", $"phase {frame.Phase}, {frame.PayloadLength} bytes");
            return;
        }

        string name = Name(frame.Phase, codec.Type.Id);
        lock (_gate)
            _seen[name] = _seen.GetValueOrDefault(name) + 1;

        // The play registries are complete as soon as the first play frame arrives; before that no codec needs them.
        PacketCodecContext context = frame.Phase == ProtocolPhase.Play
            ? new PacketCodecContext(_registries ?? _client?.State.Registries ?? JavaGameData.Registries(Protocol), IConnectionCodecState.Empty)
            : PacketCodecContext.Registryless;
        object? packet = frame.DecodedPacket;
        try
        {
            if (!codec.IsImplemented)
            {
                Problem("no codec for " + name, $"{frame.PayloadLength} bytes");
                return;
            }

            // The login and configuration driver reads raw frames, and a play frame without a packet was dropped.
            if (packet is null)
                packet = codec.Decode(frame.RawPayload, context);

            if (frame.Phase == ProtocolPhase.Play && frame.DecodedPacket is null)
                Problem("dropped " + name, "the client delivered no packet for a frame that decodes");

            lock (_gate)
                _last[name] = packet;

        }
        catch (Exception ex)
        {
            Problem($"undecodable {name}: {(ex is UnmodeledItemComponentException unmodeled ? unmodeled.ComponentId.ToString() : ex.GetType().Name)}", $"{ex.Message} | {Hex(frame.RawPayload)}");
            return;
        }

        try
        {
            _encoded.ResetWrittenCount();
            var writer = new PacketWriter(_encoded);
            codec.Encode(ref writer, packet, context);
            if (_encoded.WrittenSpan.SequenceEqual(frame.RawPayload))
                return;

            if (SameBytesInAnotherOrder(_encoded.WrittenSpan, frame.RawPayload))
            {
                lock (_gate)
                    _reordered[name] = _reordered.GetValueOrDefault(name) + 1;

            }
            else
            {
                int at = _encoded.WrittenSpan.CommonPrefixLength(frame.RawPayload);
                int from = Math.Max(0, at - 24);
                Problem(
                    "round trip of " + name,
                    Invariant($"differs at byte {at} (server {frame.PayloadLength} bytes, again {_encoded.WrittenCount}): server ..{Hex(frame.RawPayload[from..])} again ..{Hex(_encoded.WrittenSpan[from..])}"));
            }
        }
        catch (Exception ex)
        {
            Problem("encode of " + name, $"{ex.GetType().Name}: {ex.Message} | {Hex(frame.RawPayload)}");
        }
    }

    private static bool SameBytesInAnotherOrder(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right)
    {
        if (left.Length != right.Length)
            return false;

        Span<int> counts = stackalloc int[256];
        counts.Clear();
        for (int i = 0; i < left.Length; i++)
        {
            counts[left[i]]++;
            counts[right[i]]--;
        }

        return counts.IndexOfAnyExcept(0) < 0;
    }

    private static string Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexString(bytes[..Math.Min(bytes.Length, 160)]);

    // An offline-mode server derives the id from the name: an MD5 (version 3) UUID of "OfflinePlayer:" and the name.
    public static Guid OfflineId(string name)
    {
#pragma warning disable CA5351 // Vanilla's offline id is defined as an MD5 digest.
        byte[] hash = MD5.HashData(Encoding.UTF8.GetBytes("OfflinePlayer:" + name));
#pragma warning restore CA5351
        hash[6] = (byte)((hash[6] & 0x0F) | 0x30);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return new Guid(hash, bigEndian: true);
    }

    /// <summary>Turns every warning or error the client logs into a problem.</summary>
    private sealed class ProblemLoggerFactory(ServerContentSweep sweep) : ILoggerFactory, ILogger
    {
        public ILogger CreateLogger(string categoryName) => this;

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public void Dispose()
        {
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;

            string message = formatter(state, exception);
            sweep.Problem("logged " + message[..Math.Min(message.Length, 90)], $"{message} {exception}");
        }
    }
}
