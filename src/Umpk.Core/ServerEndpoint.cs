using System.Net;

namespace Umpk;

/// <summary>A server address as the user expressed it: host name (or IP literal) plus port. SRV resolution and DNS happen later, behind <c>IServerAddressResolver</c> in the protocol package.</summary>
public sealed record ServerEndpoint(string Host, ushort Port = ServerEndpoint.DefaultJavaPort)
{
    private const string ConnectionIdKey = "_id";
    private const string OriginAddressKey = "_o";

    /// <summary>Connection properties to present to the server in the handshake address. Only Java 26.4 and later can carry them: a login on an earlier version ignores them, and a status ping, which does not know the version, sends them when they are set. Null means none.</summary>
    public IReadOnlyDictionary<string, string>? Properties { get; init; }

    /// <summary>The default Java Edition server port.</summary>
    public const ushort DefaultJavaPort = 25565;

    /// <summary>Parses <c>"host"</c>, <c>"host:port"</c>, <c>"[ipv6]"</c> or <c>"[ipv6]:port"</c>, each with an optional <c>user@</c> in front and an optional <c>?key=value&amp;key=value</c> behind, as vanilla does from 26.4.</summary>
    /// <remarks>The text after the last question mark becomes <see cref="Properties"/>, with URL escapes decoded. The user becomes the <c>_id</c> property, which a 26.4 server can check against its <c>allowed-connection-ids</c> setting.</remarks>
    /// <exception cref="FormatException">The input is not a valid endpoint.</exception>
    public static ServerEndpoint Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return TryParse(value, out var endpoint)
            ? endpoint
            : throw new FormatException($"Invalid server endpoint '{value}'.");
    }

    /// <summary>Attempts to parse an endpoint; see <see cref="Parse"/> for the accepted forms.</summary>
    public static bool TryParse(string? value, out ServerEndpoint endpoint)
    {
        endpoint = null!;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        value = value.Trim();
        if (!TryTakeProperties(ref value, out IReadOnlyDictionary<string, string>? properties))
            return false;

        string host;
        string? portPart = null;

        if (value.StartsWith('['))
        {
            int close = value.IndexOf(']', StringComparison.Ordinal);
            if (close < 0)
                return false;

            host = value[1..close];
            string rest = value[(close + 1)..];
            if (rest.Length > 0)
            {
                if (!rest.StartsWith(':'))
                    return false;

                portPart = rest[1..];
            }
        }
        else
        {
            int colon = value.IndexOf(':', StringComparison.Ordinal);
            if (colon >= 0 && value.IndexOf(':', colon + 1) >= 0)
            {
                // Bare IPv6 literal without brackets: treat the whole string as the host.
                host = value;
            }
            else if (colon >= 0)
            {
                host = value[..colon];
                portPart = value[(colon + 1)..];
            }
            else
                host = value;

        }

        if (host.Length == 0)
            return false;

        ushort port = DefaultJavaPort;
        if (portPart is not null && !ushort.TryParse(portPart, System.Globalization.CultureInfo.InvariantCulture, out port))
            return false;

        endpoint = new ServerEndpoint(host, port) { Properties = properties };
        return true;
    }

    /// <summary>The address to present after this one was resolved to <paramref name="resolved"/>: the resolved host and port with the properties of this endpoint. When the two addresses differ, the <c>_o</c> property names this one. An <c>_o</c> property that this endpoint already had, for example from a transfer, is never kept. Vanilla 26.4 <c>ServerConnectionDetails.remoteConnection</c> does the same.</summary>
    public ServerEndpoint ResolvedTo(ServerEndpoint resolved)
    {
        ArgumentNullException.ThrowIfNull(resolved);

        var properties = new OrderedDictionary<string, string>(StringComparer.Ordinal);
        foreach ((string key, string value) in Properties ?? new Dictionary<string, string>())
            if (key != OriginAddressKey)
                properties[key] = value;

        if (Port != resolved.Port || !string.Equals(Host, resolved.Host, StringComparison.Ordinal))
            properties[OriginAddressKey] = $"{Host}:{Port}";

        return new ServerEndpoint(resolved.Host, resolved.Port) { Properties = properties.Count == 0 ? null : properties };
    }

    /// <summary>Cuts the query and the user off an address and returns them as properties. False when an escape in the query is malformed.</summary>
    private static bool TryTakeProperties(ref string address, out IReadOnlyDictionary<string, string>? properties)
    {
        properties = null;
        var parsed = new OrderedDictionary<string, string>(StringComparer.Ordinal);

        int query = address.LastIndexOf('?');
        if (query >= 0)
        {
            string flat = address[(query + 1)..];
            address = address[..query];
            foreach (string property in flat.Length == 0 ? [] : flat.Split('&'))
            {
                int separator = property.IndexOf('=', StringComparison.Ordinal);
                string key = separator < 0 ? property : property[..separator];
                string value = separator < 0 ? string.Empty : property[(separator + 1)..];
                if (!HasValidEscapes(key) || !HasValidEscapes(value))
                    return false;

                PutLast(parsed, WebUtility.UrlDecode(key), WebUtility.UrlDecode(value));
            }
        }

        int user = address.IndexOf('@', StringComparison.Ordinal);
        if (user >= 0)
        {
            PutLast(parsed, ConnectionIdKey, address[..user]);
            address = address[(user + 1)..];
        }

        if (parsed.Count != 0)
            properties = parsed;

        return true;
    }

    /// <summary>A repeated key keeps its last value, at the position of that value.</summary>
    private static void PutLast(OrderedDictionary<string, string> properties, string key, string value)
    {
        properties.Remove(key);
        properties.Add(key, value);
    }

    private static bool HasValidEscapes(string text)
    {
        for (int i = text.IndexOf('%', StringComparison.Ordinal); i >= 0; i = text.IndexOf('%', i + 1))
            if (i + 2 >= text.Length || !char.IsAsciiHexDigit(text[i + 1]) || !char.IsAsciiHexDigit(text[i + 2]))
                return false;

        return true;
    }

    public override string ToString() =>
        Host.Contains(':', StringComparison.Ordinal) ? $"[{Host}]:{Port}" : $"{Host}:{Port}";
}
