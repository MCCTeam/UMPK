using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Umpk.Auth;

namespace Umpk.IntegrationTests;

/// <summary>An in-process replacement for the discovery, session and Minecraft services hosts, bound to 127.0.0.1. A vanilla server and a UMPK client can complete an online-mode login against it without a real account.</summary>
/// <remarks>The client side uses the authlib-injector layout (<c>authserver/</c>, <c>sessionserver/</c>, <c>minecraftservices/</c>), and the server side is pointed at the same paths. Every signing key is created here and exists only for the lifetime of the instance.</remarks>
internal sealed class StubMinecraftServices : IAuthInteraction, IAsyncDisposable
{
    private readonly HttpListener _listener = new();
    private readonly RSA _profilePropertyKey = RSA.Create(4096);
    private readonly RSA _playerCertificateKey = RSA.Create(4096);
    private readonly RSA _unknownKey = RSA.Create(4096);
    private readonly Dictionary<string, Account> _accounts = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private readonly List<Join> _joins = [];
    private readonly List<Verification> _verifications = [];
    private readonly List<string> _unexpected = [];
    private readonly Task _loop;
    private string _nextLogin = string.Empty;

    private StubMinecraftServices(int port)
    {
        Root = new Uri($"http://127.0.0.1:{port}/");
        _listener.Prefixes.Add(Root.AbsoluteUri);
        _listener.Start();
        _loop = Task.Run(ServeAsync);
    }

    /// <summary>One accepted client join.</summary>
    public sealed record Join(string Name, string ServerId);

    /// <summary>One vanilla server verification, with the client-version header it carried.</summary>
    public sealed record Verification(string Name, string ServerId, string? ClientVersion, bool Matched);

    /// <summary>What the stub does with the next logins.</summary>
    public enum Mode
    {
        /// <summary>Joins are recorded and verified.</summary>
        Normal,

        /// <summary>The client's join is answered with success but not recorded, so the verification finds nothing.</summary>
        ForgetJoin,

        /// <summary>The client's join is refused.</summary>
        RefuseJoin,

        /// <summary>The verification endpoint answers with a server error.</summary>
        VerificationUnavailable,
    }

    private sealed record Account(GameProfile Profile, string Password, string AccessToken, string Textures, string TexturesSignature);

    /// <summary>The provider root, with a trailing slash.</summary>
    public Uri Root { get; }

    /// <summary>The current behavior of the session endpoints.</summary>
    public Mode Behavior { get; set; } = Mode.Normal;

    /// <summary>Signs issued player certificates with a key the public-keys endpoint does not publish.</summary>
    public bool SignCertificatesWithUnknownKey { get; set; }

    /// <summary>The joins recorded so far.</summary>
    public IReadOnlyList<Join> Joins
    {
        get
        {
            lock (_gate)
                return [.. _joins];
        }
    }

    /// <summary>The verifications answered so far.</summary>
    public IReadOnlyList<Verification> Verifications
    {
        get
        {
            lock (_gate)
                return [.. _verifications];
        }
    }

    /// <summary>Requests that no endpoint here answers.</summary>
    public IReadOnlyList<string> UnexpectedRequests
    {
        get
        {
            lock (_gate)
                return [.. _unexpected];
        }
    }

    public static StubMinecraftServices Start(int port) => new(port);

    /// <summary>The JVM arguments that point every authlib of 26.2 and later at this stub.</summary>
    /// <remarks>
    /// <para>authlib 9 (26.2) reads the session, services and profiles hosts and ignores them unless all three are set. authlib 10 (26.3) and 13 (26.4) read only the discovery address and take every other address from its answer. Each version ignores the properties it does not know, and falls back to the production hosts when its own are missing.</para>
    /// <para>The hosts file leaves the JVM with no name resolution except localhost, so a wrong property can only fail and never reach a public service.</para>
    /// </remarks>
    public IReadOnlyList<string> JvmArguments =>
    [
        $"-Djdk.net.hosts.file={HostsFileName}",
        $"-Dminecraft.api.session.host={Root}sessionserver",
        $"-Dminecraft.api.services.host={Root}minecraftservices",
        $"-Dminecraft.api.profiles.host={Root}profiles",
        $"-Dminecraft.api.discovery.host={Root}discovery",
    ];

    private const string HostsFileName = "stub-hosts";

    /// <summary>Writes the hosts file named by <see cref="JvmArguments"/> into the server's working directory.</summary>
    public static void WriteHostsFile(string workDirectory) =>
        File.WriteAllText(Path.Combine(workDirectory, HostsFileName), "127.0.0.1 localhost\n");

    /// <summary>Creates an account whose UUID differs from the offline UUID of its name, so the UUID shows whether a server used the verified profile.</summary>
    public GameProfile AddAccount(string name)
    {
        var profile = new GameProfile(Guid.NewGuid(), name);
        string textures = Convert.ToBase64String(Encoding.UTF8.GetBytes(new JsonObject
        {
            ["timestamp"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            ["profileId"] = profile.Id.ToString("N"),
            ["profileName"] = name,
            ["textures"] = new JsonObject { ["SKIN"] = new JsonObject { ["url"] = $"{Root}texture/{name}" } },
        }.ToJsonString()));
        string signature = Convert.ToBase64String(
            _profilePropertyKey.SignData(Encoding.UTF8.GetBytes(textures), HashAlgorithmName.SHA1, RSASignaturePadding.Pkcs1));
        lock (_gate)
            _accounts.Add(name, new Account(
                profile,
                Convert.ToHexString(RandomNumberGenerator.GetBytes(16)),
                Convert.ToHexString(RandomNumberGenerator.GetBytes(32)),
                textures,
                signature));

        return profile with { Properties = [new ProfileProperty("textures", textures, signature)] };
    }

    /// <summary>Signs in to an account of this stub through the library's own Yggdrasil flow.</summary>
    public async Task<JavaSession> SignInAsync(MinecraftAuthFlow flow, string name, CancellationToken ct)
    {
        _nextLogin = name;
        return await flow.LoginAsync(this, ct).ConfigureAwait(false);
    }

    /// <summary>Creates an auth flow for this stub. Nothing is persisted.</summary>
    public MinecraftAuthFlow CreateFlow() => new(new MinecraftAuthOptions
    {
        FlowKind = AuthFlowKind.Yggdrasil,
        YggdrasilBaseUrl = Root,
        TokenStore = new InMemoryTokenStore(),
    });

    Task IAuthInteraction.ShowDeviceCodeAsync(DeviceCodePrompt prompt, CancellationToken ct) => throw new NotSupportedException();

    Task<string> IAuthInteraction.GetBrowserAuthCodeAsync(Uri signInUrl, CancellationToken ct) => throw new NotSupportedException();

    Task<YggdrasilCredentials> IAuthInteraction.GetYggdrasilCredentialsAsync(CancellationToken ct)
    {
        lock (_gate)
            return Task.FromResult(new YggdrasilCredentials(_nextLogin, _accounts[_nextLogin].Password));
    }

    private async Task ServeAsync()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
            {
                return;
            }

            try
            {
                using var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8);
                string body = await reader.ReadToEndAsync().ConfigureAwait(false);
                (int status, JsonNode? answer) = Answer(context.Request, body);
                context.Response.StatusCode = status;
                if (answer is not null)
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(answer.ToJsonString());
                    context.Response.ContentType = "application/json";
                    context.Response.ContentLength64 = bytes.Length;
                    await context.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
                }

                context.Response.Close();
            }
            catch (Exception ex)
            {
                // The assertion on UnexpectedRequests reports it; one broken request must not stop the stub.
                lock (_gate)
                    _unexpected.Add($"{context.Request.HttpMethod} {context.Request.Url?.AbsolutePath}: {ex.GetType().Name}: {ex.Message}");

                context.Response.Abort();
            }
        }
    }

    private (int Status, JsonNode? Body) Answer(HttpListenerRequest request, string body)
    {
        lock (_gate)
            switch (request.HttpMethod + " " + request.Url!.AbsolutePath)
            {
                case "GET /discovery":
                    return (200, Discovery());
                case "GET /minecraftservices/publickeys":
                    return (200, new JsonObject
                    {
                        ["profilePropertyKeys"] = PublicKeys(_profilePropertyKey),
                        ["playerCertificateKeys"] = PublicKeys(_playerCertificateKey),
                    });
                case "POST /authserver/authenticate":
                    return Authenticate(JsonNode.Parse(body)!);
                case "POST /sessionserver/session/minecraft/join":
                    return RecordJoin(JsonNode.Parse(body)!);
                case "GET /sessionserver/session/minecraft/hasJoined":
                    return Verify(request);
                case "POST /minecraftservices/player/certificates":
                    return IssueCertificates(request);
                default:
                    _unexpected.Add($"{request.HttpMethod} {request.Url.PathAndQuery}");
                    return (404, null);
            }
    }

    private JsonObject Discovery()
    {
        static JsonObject Endpoints(params (string Key, string Uri)[] entries)
        {
            var endpoints = new JsonObject();
            foreach ((string key, string uri) in entries)
                endpoints[key] = new JsonObject { ["uri"] = uri };

            return new JsonObject { ["endpoints"] = endpoints };
        }

        return new JsonObject
        {
            ["environment"] = "stub",
            ["product"] = "minecraft",
            ["discovery"] = new JsonObject
            {
                ["product"] = "minecraft",
                ["authentication"] = Endpoints(("getPublicKeys", $"{Root}minecraftservices/publickeys")),
                ["session"] = Endpoints(
                    ("join", $"{Root}sessionserver/session/minecraft/join"),
                    ("verify", $"{Root}sessionserver/session/minecraft/hasJoined"),
                    ("getProfileById", $"{Root}sessionserver/session/minecraft/profile/{{profileId}}")),
                ["player"] = Endpoints(("getCertificates", $"{Root}minecraftservices/player/certificates")),
                ["profiles"] = Endpoints(
                    ("getByName", $"{Root}profiles/name/{{name}}"),
                    ("getManyByName", $"{Root}profiles/names"),
                    ("getTexture", $"{Root}texture/{{textureId}}")),
                ["telemetry"] = Endpoints(),
                ["signaling"] = Endpoints(),
            },
        };
    }

    private static JsonArray PublicKeys(RSA key) =>
        [new JsonObject { ["publicKey"] = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()) }];

    private (int, JsonNode?) Authenticate(JsonNode request)
    {
        if (!_accounts.TryGetValue((string)request["username"]!, out Account? account) || (string)request["password"]! != account.Password)
            return (403, Error("ForbiddenOperationException"));

        return (200, new JsonObject
        {
            ["accessToken"] = account.AccessToken,
            ["clientToken"] = (string)request["clientToken"]!,
            ["selectedProfile"] = new JsonObject { ["id"] = account.Profile.Id.ToString("N"), ["name"] = account.Profile.Name },
        });
    }

    private (int, JsonNode?) RecordJoin(JsonNode request)
    {
        Account? account = _accounts.Values.SingleOrDefault(a => a.AccessToken == (string)request["accessToken"]!);
        if (Behavior == Mode.RefuseJoin || account is null || (string)request["selectedProfile"]! != account.Profile.Id.ToString("N"))
            return (403, Error("ForbiddenOperationException"));

        if (Behavior != Mode.ForgetJoin)
            _joins.Add(new Join(account.Profile.Name, (string)request["serverId"]!));

        return (204, null);
    }

    private (int, JsonNode?) Verify(HttpListenerRequest request)
    {
        string name = request.QueryString["username"]!;
        string serverId = request.QueryString["serverId"]!;
        bool matched = Behavior != Mode.VerificationUnavailable && _joins.Contains(new Join(name, serverId));
        _verifications.Add(new Verification(name, serverId, request.Headers["X-Client-Version"], matched));
        if (Behavior == Mode.VerificationUnavailable)
            return (503, Error("ServiceUnavailableException"));

        if (!matched)
            return (204, null);

        Account account = _accounts[name];
        return (200, new JsonObject
        {
            ["id"] = account.Profile.Id.ToString("N"),
            ["name"] = name,
            ["properties"] = new JsonArray(new JsonObject
            {
                ["name"] = "textures",
                ["value"] = account.Textures,
                ["signature"] = account.TexturesSignature,
            }),
        });
    }

    private (int, JsonNode?) IssueCertificates(HttpListenerRequest request)
    {
        Account? account = _accounts.Values.SingleOrDefault(a => request.Headers["Authorization"] == "Bearer " + a.AccessToken);
        if (account is null)
            return (401, null);

        using RSA profileKey = RSA.Create(2048);
        byte[] publicKey = profileKey.ExportSubjectPublicKeyInfo();
        DateTimeOffset expiresAt = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.AddHours(48).ToUnixTimeMilliseconds());

        // The signed payload of ProfilePublicKey.Data: the profile id, the expiry in milliseconds, then the encoded key.
        byte[] payload = new byte[24 + publicKey.Length];
        account.Profile.Id.TryWriteBytes(payload, bigEndian: true, out _);
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(payload.AsSpan(16), expiresAt.ToUnixTimeMilliseconds());
        publicKey.CopyTo(payload, 24);
        string signature = Convert.ToBase64String(
            (SignCertificatesWithUnknownKey ? _unknownKey : _playerCertificateKey).SignData(payload, HashAlgorithmName.SHA1, RSASignaturePadding.Pkcs1));

        // The services label both keys as RSA keys although the bodies are SubjectPublicKeyInfo and PKCS#8.
        return (200, new JsonObject
        {
            ["keyPair"] = new JsonObject
            {
                ["privateKey"] = PemEncoding.WriteString("RSA PRIVATE KEY", profileKey.ExportPkcs8PrivateKey()),
                ["publicKey"] = PemEncoding.WriteString("RSA PUBLIC KEY", publicKey),
            },
            ["publicKeySignature"] = signature,
            ["publicKeySignatureV2"] = signature,
            ["expiresAt"] = expiresAt.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
            ["refreshedAfter"] = expiresAt.AddHours(-12).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
        });
    }

    private static JsonObject Error(string name) => new() { ["error"] = name, ["errorMessage"] = name };

    public async ValueTask DisposeAsync()
    {
        _listener.Close();
        await _loop.ConfigureAwait(false);
        _profilePropertyKey.Dispose();
        _playerCertificateKey.Dispose();
        _unknownKey.Dispose();
    }
}
