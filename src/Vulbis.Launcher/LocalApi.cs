using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Vulbis.Launcher;

/// <summary>
/// The server's HTTP API, answered on this computer. The game refuses plain HTTP to any other one («Insecure
/// connection not allowed»), and a server among friends may have no certificate.
/// </summary>
public sealed class LocalApi : IDisposable
{
    private static readonly string[] Passed = ["Authorization", "apikey", "Accept", "Accept-Language"];
    private const string AccountApi = "/json/Ankama/v5/";

    private readonly HttpClient _http;
    private readonly string _server;
    private readonly HttpListener _listener;

    /// <summary>Its address, without the final slash.</summary>
    public string Address { get; }

    /// <param name="server">The server's API, without the final slash.</param>
    public LocalApi(HttpClient http, string server)
    {
        _http = http;
        _server = server;
        (_listener, Address) = Listen();
        _ = AcceptAsync();
    }

    public void Dispose() => _listener.Close();

    /// <summary>HttpListener does not choose a port: a free one is looked for, and another when somebody took it meanwhile.</summary>
    private static (HttpListener, string) Listen()
    {
        for (int attempt = 1; ; attempt++)
        {
            int port;
            using (var probe = new TcpListener(IPAddress.Loopback, 0))
            {
                probe.Start();
                port = ((IPEndPoint)probe.LocalEndpoint).Port;
            }
            var listener = new HttpListener();
            string address = $"http://127.0.0.1:{port}";
            listener.Prefixes.Add(address + "/");
            try
            {
                listener.Start();
                return (listener, address);
            }
            catch (HttpListenerException) when (attempt < 5) { listener.Close(); }
        }
    }

    private async Task AcceptAsync()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try { context = await _listener.GetContextAsync(); }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException) { return; }
            _ = PassAsync(context);
        }
    }

    private async Task PassAsync(HttpListenerContext context)
    {
        try
        {
            using var request = new HttpRequestMessage(new HttpMethod(context.Request.HttpMethod), _server + context.Request.RawUrl);
            if (context.Request.HasEntityBody)
            {
                using var body = new MemoryStream();
                await context.Request.InputStream.CopyToAsync(body);
                request.Content = new ByteArrayContent(body.ToArray());
                if (context.Request.ContentType is { } type) request.Content.Headers.TryAddWithoutValidation("Content-Type", type);
            }
            foreach (string name in Passed)
                if (context.Request.Headers[name] is { } value) request.Headers.TryAddWithoutValidation(name, value);

            using var answer = await _http.SendAsync(request);
            byte[] content = await answer.Content.ReadAsByteArrayAsync();
            if (context.Request.Url?.AbsolutePath == ClientFolder.ConfigPath && answer.IsSuccessStatusCode)
                content = Encoding.UTF8.GetBytes(PointHere(Encoding.UTF8.GetString(content), Address));
            context.Response.StatusCode = (int)answer.StatusCode;
            context.Response.ContentType = answer.Content.Headers.ContentType?.ToString() ?? "application/json";
            context.Response.ContentLength64 = content.Length;
            await context.Response.OutputStream.WriteAsync(content);
            context.Response.Close();
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or HttpListenerException or ObjectDisposedException or IOException or JsonException)
        {
            try
            {
                context.Response.StatusCode = (int)HttpStatusCode.BadGateway;
                context.Response.Close();
            }
            catch (Exception closed) when (closed is HttpListenerException or ObjectDisposedException or InvalidOperationException) { }
        }
    }

    /// <summary>The configuration of the client, with the server's own API replaced by this one. The game and the chat stay as they are.</summary>
    internal static string PointHere(string config, string address)
    {
        using var read = JsonDocument.Parse(config);
        if (!read.RootElement.TryGetProperty("haapiAnkamaUrl", out var api) || api.GetString() is not { } url
            || !url.EndsWith(AccountApi, StringComparison.Ordinal)) return config;
        return config.Replace(url[..^(AccountApi.Length - 1)], address + "/", StringComparison.Ordinal);
    }
}
