using Xunit;

namespace Umpk.Tests;

public class ServerEndpointTests
{
    [Theory]
    [InlineData("example.com", "example.com", 25565)]
    [InlineData("example.com:25566", "example.com", 25566)]
    [InlineData("192.168.1.10:1234", "192.168.1.10", 1234)]
    [InlineData("[::1]", "::1", 25565)]
    [InlineData("[2001:db8::1]:19132", "2001:db8::1", 19132)]
    [InlineData("2001:db8::1", "2001:db8::1", 25565)]
    [InlineData("  example.com  ", "example.com", 25565)]
    public void Parse_AcceptsValidForms(string input, string host, int port)
    {
        var endpoint = ServerEndpoint.Parse(input);
        Assert.Equal(host, endpoint.Host);
        Assert.Equal((ushort)port, endpoint.Port);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(":25565")]
    [InlineData("host:notaport")]
    [InlineData("host:70000")]
    [InlineData("[::1")]
    [InlineData("[::1]x")]
    public void Parse_RejectsInvalidForms(string input)
    {
        Assert.Throws<FormatException>(() => ServerEndpoint.Parse(input));
        Assert.False(ServerEndpoint.TryParse(input, out _));
    }

    [Fact]
    public void ResolvedTo_NamesTheTypedAddressOnlyAfterARedirect()
    {
        var typed = new ServerEndpoint("play.example.test", 25565) { Properties = new Dictionary<string, string> { ["token"] = "abc", ["_o"] = "old:1" } };

        ServerEndpoint redirected = typed.ResolvedTo(new ServerEndpoint("node.example.test", 25570));
        ServerEndpoint direct = typed.ResolvedTo(typed);

        Assert.Equal(("node.example.test", (ushort)25570), (redirected.Host, redirected.Port));
        Assert.Equal(new Dictionary<string, string> { ["token"] = "abc", ["_o"] = "play.example.test:25565" }, redirected.Properties);
        Assert.Equal(new Dictionary<string, string> { ["token"] = "abc" }, direct.Properties);
        Assert.Null(new ServerEndpoint("plain", 1).ResolvedTo(new ServerEndpoint("plain", 1)).Properties);
    }

    [Fact]
    public void ToString_BracketsIpv6()
    {
        Assert.Equal("example.com:25565", new ServerEndpoint("example.com").ToString());
        Assert.Equal("[::1]:25565", new ServerEndpoint("::1").ToString());
    }

    // The expected values come from vanilla 26.4 ServerAddress.parseString and QueryProperties. Properties print as key=value pairs in map order.
    [Theory]
    [InlineData("alice@play.example.test:25570?key=value", "play.example.test", 25570, "key=value|_id=alice")]
    [InlineData("alice@play.example.test", "play.example.test", 25565, "_id=alice")]
    [InlineData("alice@[::1]:25570?x=y", "::1", 25570, "x=y|_id=alice")]
    [InlineData("alice@host?_id=bob&x=y", "host", 25565, "x=y|_id=alice")]
    [InlineData("a@b@host", "b@host", 25565, "_id=a")]
    [InlineData("@host", "host", 25565, "_id=")]
    [InlineData("host:1234?a=1&b", "host", 1234, "a=1|b=")]
    [InlineData("host?a=1?b=2", "host?a=1", 25565, "b=2")]
    [InlineData("host?a=x@y", "host", 25565, "a=x@y")]
    [InlineData("host?k=a+b%26c%C3%A9&a=b=c", "host", 25565, "k=a b&c\u00e9|a=b=c")]
    [InlineData("host?a=1&b=2&a=3", "host", 25565, "b=2|a=3")]
    public void Parse_ReadsTheConnectionProperties(string input, string host, int port, string properties)
    {
        ServerEndpoint endpoint = ServerEndpoint.Parse(input);

        Assert.Equal(host, endpoint.Host);
        Assert.Equal((ushort)port, endpoint.Port);
        Assert.Equal(properties, string.Join('|', endpoint.Properties!.Select(static pair => $"{pair.Key}={pair.Value}")));
    }

    [Theory]
    [InlineData("host")]
    [InlineData("host:1234")]
    [InlineData("host?")]
    public void Parse_WithoutPropertiesLeavesThemNull(string input)
    {
        ServerEndpoint endpoint = ServerEndpoint.Parse(input);

        Assert.Equal("host", endpoint.Host);
        Assert.Null(endpoint.Properties);
    }

    [Theory]
    [InlineData("alice@")]
    [InlineData("?a=b")]
    [InlineData("alice@:25565?a=b")]
    [InlineData("host?a=%zz")]
    [InlineData("host?a=%4")]
    public void Parse_RejectsMalformedPropertiesAndEmptyHosts(string input)
        => Assert.False(ServerEndpoint.TryParse(input, out _));
}
