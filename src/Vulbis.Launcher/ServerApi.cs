using System.Net.Http.Json;
using System.Text.Json;

namespace Vulbis.Launcher;

/// <param name="Api">The address of its HTTP API, without the final slash.</param>
/// <param name="Client">The version of the client it speaks to.</param>
public sealed record GameServer(string Api, string Name, string Client, bool Online, bool OpenRegistration);
public sealed record Session(string Token, string Nickname);
public sealed record Launch(int Instance, string Hash);

/// <summary>The server's side of the launcher: finding it, signing in and announcing a client.</summary>
public sealed class ServerApi(HttpClient http, Texts texts)
{
    /// <summary>How long the encrypted address may take after the other one has answered.</summary>
    private static readonly TimeSpan Preference = TimeSpan.FromSeconds(1.5);

    /// <summary>The address that answers as a Vulbis server; the encrypted one, when both do.</summary>
    public async Task<GameServer> FindAsync(string typed, CancellationToken cancel = default)
    {
        var candidates = ServerAddress.Candidates(typed);
        if (candidates.Count == 0) throw new LauncherException(texts.BadAddress);
        // At once: an address nobody listens at may take its whole time to say so.
        var asked = candidates.Select(api => AskAsync(api, cancel)).ToArray();
        var preferred = asked[0];
        if (asked.Length > 1 && await Task.WhenAny(asked) == preferred && await preferred is { } first) return first;
        if (asked.Length > 1 && await asked[1] is { } plain)
        {
            await Task.WhenAny(preferred, Task.Delay(Preference, cancel));
            return preferred.IsCompleted && await preferred is { } encrypted ? encrypted : plain;
        }
        if (await preferred is { } only) return only;
        throw new LauncherException(texts.NoAnswer);
    }

    /// <summary>Null: nobody there, or not a Vulbis server.</summary>
    private async Task<GameServer?> AskAsync(string api, CancellationToken cancel)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(TimeSpan.FromSeconds(6));
            using var answer = await http.PostAsJsonAsync(api + "/api/estado", new { }, limit.Token);
            if (!answer.IsSuccessStatusCode) return null;
            var body = await answer.Content.ReadFromJsonAsync<JsonElement>(limit.Token);
            return Text(body, "protocolo") is { Length: > 0 } client
                ? new(api, Text(body, "nombre"), client, Flag(body, "enLinea"), Flag(body, "registro"))
                : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException) { return null; }
    }

    public async Task<Session> SignInAsync(GameServer server, string login, string password)
    {
        var body = await SendAsync(server, "entrar", new { usuario = login, clave = password });
        return new(Text(body, "token"), Text(body, "apodo"));
    }

    public Task CreateAccountAsync(GameServer server, string login, string password)
        => SendAsync(server, "crear-cuenta", new { usuario = login, clave = password, apodo = login });

    public async Task<Launch> AnnounceAsync(GameServer server, Session session)
    {
        var body = await SendAsync(server, "lanzamiento", new { token = session.Token, idioma = texts.GameLanguage, portOffset = 0 });
        return new(body.GetProperty("instancia").GetInt32(), Text(body, "hash"));
    }

    public Task EndAsync(GameServer server, Session session, Launch launch)
        => SendAsync(server, "fin-de-lanzamiento", new { token = session.Token, instancia = launch.Instance, hash = launch.Hash });

    /// <summary>The port of the sign-in, as the server itself tells the client.</summary>
    public async Task<int> SignInPortAsync(GameServer server)
    {
        try
        {
            var config = await http.GetFromJsonAsync<JsonElement>(server.Api + ClientFolder.ConfigPath);
            return config.GetProperty("login").GetProperty("ports")[0].GetInt32();
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or KeyNotFoundException)
        {
            throw new LauncherException(texts.NoAnswer);
        }
    }

    private async Task<JsonElement> SendAsync(GameServer server, string verb, object request)
    {
        try
        {
            using var answer = await http.PostAsJsonAsync($"{server.Api}/api/{verb}", request);
            if (answer.StatusCode == System.Net.HttpStatusCode.Unauthorized) throw new LauncherException(texts.SessionOver);
            answer.EnsureSuccessStatusCode();
            var body = await answer.Content.ReadFromJsonAsync<JsonElement>();
            if (body.TryGetProperty("bien", out var good) && good.ValueKind == JsonValueKind.False)
                throw new LauncherException(texts.Reason(Text(body, "motivo")));
            return body;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException) { throw new LauncherException(texts.NoAnswer); }
    }

    private static string Text(JsonElement body, string name)
        => body.ValueKind == JsonValueKind.Object && body.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    private static bool Flag(JsonElement body, string name) => body.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
}
