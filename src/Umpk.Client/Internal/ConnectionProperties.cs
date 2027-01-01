namespace Umpk.Client.Internal;

/// <summary>The connection properties a 26.4+ client puts in its handshake address.</summary>
internal static class ConnectionProperties
{
    private const string OriginAddressKey = "_o";

    /// <summary>The properties for an endpoint after address resolution: the caller's own, plus the address the user typed when an SRV record redirected it. Vanilla <c>ServerConnectionDetails.remoteConnection</c> does the same and replaces an origin address that came with a transfer.</summary>
    public static IReadOnlyDictionary<string, string>? ForResolved(ServerEndpoint original, ServerEndpoint resolved)
    {
        bool redirected = original.Port != resolved.Port || !string.Equals(original.Host, resolved.Host, StringComparison.Ordinal);
        bool hasOrigin = original.Properties?.ContainsKey(OriginAddressKey) ?? false;
        if (!redirected && !hasOrigin)
            return original.Properties;

        var properties = new OrderedDictionary<string, string>(StringComparer.Ordinal);
        foreach ((string key, string value) in original.Properties ?? new Dictionary<string, string>())
            if (key != OriginAddressKey)
                properties[key] = value;

        if (redirected)
            properties[OriginAddressKey] = $"{original.Host}:{original.Port}";

        return properties;
    }
}
