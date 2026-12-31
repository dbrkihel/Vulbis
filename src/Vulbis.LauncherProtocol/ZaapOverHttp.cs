using System.Net.Http.Headers;
using Thrift;
using Thrift.Protocol;
using Thrift.Transport.Client;
using Zaap;

namespace Vulbis.LauncherProtocol;

/// <summary>
/// The launcher service across the network. A client only looks for it on its own computer, and the account it asks
/// about is known by the server: the launcher answers the client there and passes each question on.
/// </summary>
/// <remarks>One question and its answer travel in one HTTP request, in the encoding the client itself uses.</remarks>
public static class ZaapOverHttp
{
    public const string Path = "/api/zaap", ContentType = "application/x-thrift";

    /// <summary>The server's side: the answer to one question.</summary>
    public static async Task<byte[]> AnswerAsync(ZaapService.IAsync answers, byte[] question, CancellationToken cancel = default)
    {
        using var input = new TMemoryBufferTransport(question, new TConfiguration());
        using var output = new TMemoryBufferTransport(new TConfiguration());
        await new ZaapService.AsyncProcessor(answers).ProcessAsync(new TBinaryProtocol(input), new TBinaryProtocol(output), cancel);
        return output.GetBuffer();
    }

    /// <summary>The launcher's side.</summary>
    /// <param name="api">The server's HTTP API, without the final slash.</param>
    public sealed class Relay(HttpClient http, string api) : ZaapService.IAsync
    {
        public Task<string> connect(string gameName, string releaseName, int instanceId, string hash, CancellationToken cancel = default)
            => AskAsync(server => server.connect(gameName, releaseName, instanceId, hash, cancel), cancel);

        public Task<string> auth_getGameToken(string gameSession, int gameId, CancellationToken cancel = default)
            => AskAsync(server => server.auth_getGameToken(gameSession, gameId, cancel), cancel);

        public Task<string> settings_get(string gameSession, string key, CancellationToken cancel = default)
            => AskAsync(server => server.settings_get(gameSession, key, cancel), cancel);

        public Task<string> userInfo_get(string gameSession, CancellationToken cancel = default)
            => AskAsync(server => server.userInfo_get(gameSession, cancel), cancel);

        public Task<bool> updater_isUpdateAvailable(string gameSession, CancellationToken cancel = default)
            => AskAsync(server => server.updater_isUpdateAvailable(gameSession, cancel), cancel);

        private async Task<T> AskAsync<T>(Func<ZaapService.IAsync, Task<T>> question, CancellationToken cancel)
        {
            using var transport = new Exchange(http, api + Path);
            using var protocol = new TBinaryProtocol(transport);
            return await question(new ZaapService.Client(protocol));
        }
    }

    /// <summary>Gathers what is written, sends it when it is complete and gives back what came.</summary>
    private sealed class Exchange(HttpClient http, string url) : Thrift.Transport.TEndpointTransport(new TConfiguration())
    {
        private readonly MemoryStream _question = new();
        private byte[] _answer = [];
        private int _read;

        public override bool IsOpen => true;
        public override Task OpenAsync(CancellationToken cancel) => Task.CompletedTask;
        public override void Close() { }

        public override ValueTask<int> ReadAsync(byte[] buffer, int offset, int length, CancellationToken cancel)
        {
            int count = Math.Min(length, _answer.Length - _read);
            Array.Copy(_answer, _read, buffer, offset, count);
            _read += count;
            return ValueTask.FromResult(count);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int length, CancellationToken cancel)
        {
            _question.Write(buffer, offset, length);
            return Task.CompletedTask;
        }

        public override async Task FlushAsync(CancellationToken cancel)
        {
            using var body = new ByteArrayContent(_question.ToArray());
            _question.SetLength(0);
            body.Headers.ContentType = new MediaTypeHeaderValue(ContentType);
            using var answer = await http.PostAsync(url, body, cancel);
            answer.EnsureSuccessStatusCode();
            _answer = await answer.Content.ReadAsByteArrayAsync(cancel);
            _read = 0;
            ResetMessageSizeAndConsumedBytes();
        }

        protected override void Dispose(bool disposing) { if (disposing) _question.Dispose(); }
    }
}
