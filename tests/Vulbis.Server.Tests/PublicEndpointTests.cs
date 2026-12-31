using Xunit;
using System.Net;
using Vulbis.Server.Network;

namespace Vulbis.Server.Tests;

/// <summary>What a player on another computer is told to connect to.</summary>
public sealed class PublicEndpointTests
{
    [Fact]
    public void With_nothing_set_only_this_machine_plays()
    {
        Assert.Equal("127.0.0.1", PublicEndpoint.HostOf(""));
        Assert.True(PublicEndpoint.IsLoopback("127.0.0.1"));
        Assert.True(PublicEndpoint.IsLoopback("localhost"));
        Assert.Equal("http://127.0.0.1:8888", PublicEndpoint.ApiUrlOf("", "127.0.0.1", 8888));
    }

    [Theory]
    [InlineData("play.example.org")]
    [InlineData("203.0.113.7")]
    [InlineData("2001:db8::7")]
    public void A_name_or_an_address_opens_the_server_to_other_machines(string host)
    {
        Assert.Equal(host, PublicEndpoint.HostOf(host));
        Assert.False(PublicEndpoint.IsLoopback(host));
    }

    // The usual slips when filling the field in: the client would be sent somewhere that does not exist.
    [Theory]
    [InlineData("https://play.example.org")]
    [InlineData("play.example.org:5555")]
    [InlineData("play example")]
    public void An_address_that_is_not_one_stops_the_start(string host)
        => Assert.Throws<InvalidDataException>(() => PublicEndpoint.HostOf(host));

    [Fact]
    public void The_api_answers_where_the_operator_says()
    {
        Assert.Equal("http://play.example.org:8888", PublicEndpoint.ApiUrlOf("", "play.example.org", 8888));
        Assert.Equal("http://[2001:db8::7]:8888", PublicEndpoint.ApiUrlOf("", "2001:db8::7", 8888));
        Assert.Equal("https://play.example.org", PublicEndpoint.ApiUrlOf("https://play.example.org/", "203.0.113.7", 8888));
        Assert.Throws<InvalidDataException>(() => PublicEndpoint.ApiUrlOf("play.example.org", "play.example.org", 8888));
    }

    // The limits on attempts go by address: behind the proxy everybody would share its own, and a header
    // written by the caller would let them pass for somebody else.
    [Fact]
    public void Behind_the_proxy_the_caller_is_the_address_the_proxy_wrote()
    {
        Assert.Equal("198.51.100.4", PublicEndpoint.CallerOf(IPAddress.Loopback, "1.2.3.4, 198.51.100.4", behindProxy: true));
        Assert.Equal("127.0.0.1", PublicEndpoint.CallerOf(IPAddress.Loopback, null, behindProxy: true));
        Assert.Equal("127.0.0.1", PublicEndpoint.CallerOf(IPAddress.Loopback, "nobody", behindProxy: true));
    }

    [Fact]
    public void Without_a_proxy_nobody_chooses_their_own_address()
    {
        var peer = IPAddress.Parse("198.51.100.4");
        Assert.Equal("198.51.100.4", PublicEndpoint.CallerOf(peer, "10.0.0.1", behindProxy: false));
        Assert.Equal("198.51.100.4", PublicEndpoint.CallerOf(peer, "10.0.0.1", behindProxy: true));
    }
}
