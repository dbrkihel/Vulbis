using Xunit;

namespace Vulbis.Launcher.Tests;

/// <summary>A player only knows the address they were told, written in any of the usual ways.</summary>
public sealed class ServerAddressTests
{
    [Theory]
    [InlineData("play.example.org", "https://play.example.org", "http://play.example.org:8888")]
    [InlineData("  play.example.org/ ", "https://play.example.org", "http://play.example.org:8888")]
    [InlineData("192.168.0.10", "https://192.168.0.10", "http://192.168.0.10:8888")]
    [InlineData("192.168.0.10:9000", "https://192.168.0.10:9000", "http://192.168.0.10:9000")]
    [InlineData("[::1]", "https://[::1]", "http://[::1]:8888")]
    public void An_address_is_tried_encrypted_first(string typed, params string[] expected) => Assert.Equal(expected, ServerAddress.Candidates(typed));

    [Theory]
    [InlineData("https://play.example.org/", "https://play.example.org")]
    [InlineData("http://play.example.org:8888", "http://play.example.org:8888")]
    public void Whoever_writes_the_scheme_gets_that_one_only(string typed, string expected) => Assert.Equal([expected], ServerAddress.Candidates(typed));

    [Theory]
    [InlineData("")]
    [InlineData("two words")]
    [InlineData("someone@play.example.org")]
    public void What_is_not_an_address_is_not_tried(string typed) => Assert.Empty(ServerAddress.Candidates(typed));

    [Theory]
    [InlineData("http://play.example.org:8888", true)]
    [InlineData("https://play.example.org", false)]
    [InlineData("http://127.0.0.1:8888", false)]
    public void The_player_is_warned_when_the_password_can_be_read_on_the_way(string api, bool exposed) => Assert.Equal(exposed, ServerAddress.IsExposed(api));
}
