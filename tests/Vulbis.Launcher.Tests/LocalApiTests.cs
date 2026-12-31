using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Vulbis.Launcher.Tests;

/// <summary>The game only speaks plain HTTP to its own computer, so everything it asks has to go through there.</summary>
public sealed class LocalApiTests : IDisposable
{
    private readonly HttpClient _http = new();
    private readonly Far _server = new();
    private readonly LocalApi _local;

    public LocalApiTests() => _local = new(new HttpClient(_server), "http://play.example.org:8888");

    public void Dispose()
    {
        _local.Dispose();
        _http.Dispose();
    }

    [Fact]
    public async Task The_configuration_keeps_the_game_on_the_server_and_brings_the_api_here()
    {
        _server.Answer = """
            {"connectionHosts": ["JMBouftou:play.example.org:5555"], "chatServerHost": "play.example.org",
             "haapiAnkamaUrl": "http://play.example.org:8888/json/Ankama/v5/", "haapiDofusUrl": "http://play.example.org:8888/json/Dofus/v3/",
             "shopiDofusUrl": "http://play.example.org:8888/json/Shop/v1"}
            """;
        using var config = JsonDocument.Parse(await _http.GetStringAsync(_local.Address + "/config/dofus3.json"));
        string Of(string name) => config.RootElement.GetProperty(name).GetString()!;
        Assert.Equal(_local.Address + "/json/Ankama/v5/", Of("haapiAnkamaUrl"));
        Assert.Equal(_local.Address + "/json/Dofus/v3/", Of("haapiDofusUrl"));
        Assert.Equal(_local.Address + "/json/Shop/v1", Of("shopiDofusUrl"));
        Assert.Equal("play.example.org", Of("chatServerHost"));
        Assert.Equal("JMBouftou:play.example.org:5555", config.RootElement.GetProperty("connectionHosts")[0].GetString());
    }

    [Fact]
    public async Task What_the_game_asks_arrives_whole_and_so_does_the_answer()
    {
        _server.Answer = "{\"ok\":\"sim, ção\"}";
        _server.Status = HttpStatusCode.Forbidden;
        using var request = new HttpRequestMessage(HttpMethod.Post, _local.Address + "/json/Shop/v1/Buy?article=5&lang=pt")
        {
            Content = new StringContent("quantity=2", Encoding.UTF8, "application/x-www-form-urlencoded"),
        };
        request.Headers.Add("apikey", "the account's");
        using var answer = await _http.SendAsync(request);

        Assert.Equal("POST http://play.example.org:8888/json/Shop/v1/Buy?article=5&lang=pt | the account's | quantity=2 | application/x-www-form-urlencoded; charset=utf-8", _server.Asked);
        Assert.Equal(HttpStatusCode.Forbidden, answer.StatusCode);
        Assert.Equal(_server.Answer, await answer.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_server_that_went_away_is_an_error_and_not_a_wait()
    {
        _server.Down = true;
        using var answer = await _http.GetAsync(_local.Address + "/anything");
        Assert.Equal(HttpStatusCode.BadGateway, answer.StatusCode);
    }

    private sealed class Far : HttpMessageHandler
    {
        public string Answer = "{}", Asked = "";
        public HttpStatusCode Status = HttpStatusCode.OK;
        public bool Down;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            if (Down) throw new HttpRequestException("refused");
            string body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancel);
            string key = request.Headers.TryGetValues("apikey", out var keys) ? keys.Single() : "";
            Asked = $"{request.Method} {request.RequestUri} | {key} | {body} | {request.Content?.Headers.ContentType}";
            return new(Status) { Content = new StringContent(Answer, Encoding.UTF8, "application/json") };
        }
    }
}
