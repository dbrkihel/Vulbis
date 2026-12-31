using System.Net;
using System.Text;
using Xunit;

namespace Vulbis.Launcher.Tests;

/// <summary>A launcher and a server only go together when they are for the same version of the game.</summary>
public sealed class LauncherStateTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    public void Dispose() => _root.Delete(recursive: true);

    private static LauncherState State(string answer) => new(new Preferences(),
        new ServerApi(new HttpClient(new Always(answer)), Texts.For("en")), Texts.For("en"), new GameClient("1.2.3.4", []));

    [Fact]
    public async Task A_server_for_another_version_of_the_game_is_refused()
    {
        var state = State("""{"enLinea":true,"protocolo":"1.2.3.5"}""");
        await state.ConnectAsync("http://play.example.org");
        Assert.Null(state.Server);
        Assert.Contains("1.2.3.5", state.ServerProblem);
        Assert.Contains("1.2.3.4", state.ServerProblem);
    }

    [Fact]
    public async Task Without_an_address_there_is_nothing_to_complain_about()
    {
        var state = State("");
        await state.ConnectAsync("");
        Assert.Null(state.Server);
        Assert.Equal("", state.ServerProblem);
    }

    [Theory]
    [InlineData("""{ "server": " play.example.org " }""", "play.example.org")]
    [InlineData("{}", "")]
    [InlineData("not json", "")]
    [InlineData(null, "")]
    public void Whoever_runs_a_server_can_hand_out_a_launcher_that_knows_it(string? file, string expected)
    {
        if (file != null) File.WriteAllText(Path.Combine(_root.FullName, "vulbis.json"), file);
        Assert.Equal(expected, Preferences.GivenServer(_root.FullName));
    }

    private sealed class Always(string answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer, Encoding.UTF8, "application/json") });
    }
}
