using System.Net;
using System.Text;
using Xunit;

namespace Vulbis.Launcher.Tests;

/// <summary>From an address to a server, without the player knowing whether it is encrypted.</summary>
public sealed class ServerSearchTests
{
    private const string Encrypted = "https", Plain = "http";
    private const string Vulbis = """{"enLinea":true,"protocolo":"3.8.4.9","nombre":"Home","registro":true}""";

    [Theory]
    [InlineData(Vulbis, 0, Vulbis, 0, Encrypted)]
    [InlineData(Vulbis, 300, Vulbis, 0, Encrypted)]
    [InlineData(null, 0, Vulbis, 100, Plain)]
    [InlineData(Vulbis, 0, null, 0, Encrypted)]
    [InlineData("{}", 0, Vulbis, 0, Plain)]
    [InlineData("<html>", 0, Vulbis, 0, Plain)]
    [InlineData(null, 60_000, Vulbis, 0, Plain)]
    public async Task The_encrypted_address_wins_and_a_silent_one_does_not_hold_the_other(string? encrypted, int encryptedWait, string? plain, int plainWait, string expected)
    {
        using var http = new HttpClient(new Far(request => request.Scheme == Encrypted ? (encrypted, encryptedWait) : (plain, plainWait)));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var server = await new ServerApi(http, Texts.For("en")).FindAsync("play.example.org");
        Assert.StartsWith(expected + "://", server.Api);
        Assert.Equal(("Home", "3.8.4.9", true, true), (server.Name, server.Client, server.Online, server.OpenRegistration));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(4), $"It took {clock.Elapsed}.");
    }

    [Fact]
    public async Task Nobody_there_is_said_in_the_players_language()
    {
        using var http = new HttpClient(new Far(_ => (null, 0)));
        var error = await Assert.ThrowsAsync<LauncherException>(() => new ServerApi(http, Texts.For("pt")).FindAsync("play.example.org"));
        Assert.StartsWith("O servidor não respondeu", error.Message);
    }

    private sealed class Far(Func<Uri, (string? Answer, int Wait)> answers) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var (answer, wait) = answers(request.RequestUri!);
            await Task.Delay(wait, cancel);
            if (answer == null) throw new HttpRequestException("refused");
            return new(HttpStatusCode.OK) { Content = new StringContent(answer, Encoding.UTF8, "application/json") };
        }
    }
}
