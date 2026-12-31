using System.Net;
using System.Net.Sockets;
using Thrift;
using Thrift.Protocol;
using Thrift.Transport.Client;
using Vulbis.LauncherProtocol;
using Xunit;
using Zaap;

namespace Vulbis.Launcher.Tests;

/// <summary>
/// A client asks its launcher on its own computer, over TCP, and the server that knows the account is on another one.
/// </summary>
public sealed class ZaapRelayTests : IDisposable
{
    private readonly HttpListener _server = new();
    private readonly HttpClient _http = new();
    private readonly string _api;

    public ZaapRelayTests()
    {
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            _api = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}";
        }
        _server.Prefixes.Add(_api + "/");
        _server.Start();
        _ = Task.Run(async () =>
        {
            while (_server.IsListening)
            {
                var context = await _server.GetContextAsync();
                using var body = new MemoryStream();
                await context.Request.InputStream.CopyToAsync(body);
                byte[] answer = context.Request.Url!.AbsolutePath == ZaapOverHttp.Path ? await ZaapOverHttp.AnswerAsync(new Answers(), body.ToArray()) : [];
                context.Response.OutputStream.Write(answer);
                context.Response.Close();
            }
        });
    }

    public void Dispose()
    {
        ZaapServer.Stop();
        _server.Close();
        _http.Dispose();
    }

    [Fact]
    public async Task The_game_gets_from_its_own_computer_what_the_far_server_answers()
    {
        int port = ZaapServer.Start(0, () => new ZaapOverHttp.Relay(_http, _api));
        using var socket = new TcpClient("127.0.0.1", port);
        var stream = socket.GetStream();
        var game = new ZaapService.Client(new TBinaryProtocol(new TStreamTransport(stream, stream, new TConfiguration())));

        string session = await game.connect("dofus", "dofus3", 7, "hash");
        Assert.Equal("session of 7 hash", session);
        Assert.Equal("token of " + session, await game.auth_getGameToken(session, 1));
        Assert.Contains("ção", await game.userInfo_get(session));
        Assert.False(await game.updater_isUpdateAvailable(session));
        // A refusal is an answer too, and the game keeps asking on the same connection.
        await Assert.ThrowsAsync<TApplicationException>(() => game.settings_get(session, "unknown"));
        Assert.Equal("0", await game.settings_get(session, "autoConnectType"));
    }

    private sealed class Answers : ZaapService.IAsync
    {
        public Task<string> connect(string gameName, string releaseName, int instanceId, string hash, CancellationToken cancel) => Task.FromResult($"session of {instanceId} {hash}");
        public Task<string> auth_getGameToken(string gameSession, int gameId, CancellationToken cancel) => Task.FromResult("token of " + gameSession);
        public Task<string> settings_get(string gameSession, string key, CancellationToken cancel) => key == "autoConnectType"
            ? Task.FromResult("0") : throw new TApplicationException(TApplicationException.ExceptionType.MissingResult, "Setting not found");
        public Task<string> userInfo_get(string gameSession, CancellationToken cancel) => Task.FromResult("{\"nickname\":\"Reconstrução\"}");
        public Task<bool> updater_isUpdateAvailable(string gameSession, CancellationToken cancel) => Task.FromResult(false);
    }
}
