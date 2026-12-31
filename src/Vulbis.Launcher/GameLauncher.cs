using System.Diagnostics;
using System.Globalization;
using Vulbis.LauncherProtocol;

namespace Vulbis.Launcher;

/// <summary>Opens the game on a server and stays between the two while it is open.</summary>
public sealed class GameLauncher(HttpClient http, ServerApi api, Texts texts)
{
    private readonly Dictionary<string, LocalApi> _local = [];
    private string _server = "";
    private int _open;

    /// <summary>How many games opened from here are still running.</summary>
    public int Open => _open;

    /// <summary>The last game closed.</summary>
    public event Action? AllClosed;

    public async Task StartAsync(GameServer server, Session session, ClientFolder client)
    {
        // It stays while the launcher does: an open game may still ask through it.
        if (!_local.TryGetValue(server.Api, out var local)) _local[server.Api] = local = new LocalApi(http, server.Api);
        client.PointTo(local.Address);
        _server = server.Api;
        int signIn = await api.SignInPortAsync(server);
        // Any free port will do: the game is told which one.
        int zaap = ZaapServer.Start(0, () => new ZaapOverHttp.Relay(http, _server));
        var launch = await api.AnnounceAsync(server, session);

        var process = new Process { StartInfo = StartInfo(client, launch, zaap, signIn, texts.GameLanguage), EnableRaisingEvents = true };
        process.Exited += (_, _) => _ = EndedAsync(server, session, launch, process);
        Interlocked.Increment(ref _open);
        try { process.Start(); }
        catch (Exception ex)
        {
            await EndedAsync(server, session, launch, process);
            throw new LauncherException($"{texts.GameNotOpened} {ex.Message}");
        }
    }

    /// <summary>The arguments and the environment a client gets from its launcher.</summary>
    internal static ProcessStartInfo StartInfo(ClientFolder client, Launch launch, int zaap, int signIn, string language)
    {
        string instance = launch.Instance.ToString(CultureInfo.InvariantCulture), port = zaap.ToString(CultureInfo.InvariantCulture);
        var start = new ProcessStartInfo(client.Executable) { WorkingDirectory = client.Path, UseShellExecute = false };
        foreach (var (name, value) in new[]
        {
            ("ZAAP_PORT", port), ("ZAAP_HASH", launch.Hash), ("ZAAP_GAME", "dofus"), ("ZAAP_RELEASE", "dofus3"),
            ("ZAAP_INSTANCE_ID", instance), ("ZAAP_CAN_AUTH", "true"),
        }) start.Environment[name] = value;
        foreach (string argument in new[]
        {
            "--port", port, "--gameName", "dofus", "--gameRelease", "dofus3", "--instanceId", instance, "--hash", launch.Hash, "--canLogin", "true",
            "--langCode", language, "--autoConnectType", "1", "--connectionPort", signIn.ToString(CultureInfo.InvariantCulture),
        }) start.ArgumentList.Add(argument);
        return start;
    }

    private async Task EndedAsync(GameServer server, Session session, Launch launch, Process process)
    {
        process.Dispose();
        // Not told, the server frees the account by itself after a while.
        try { await api.EndAsync(server, session, launch); }
        catch (LauncherException) { }
        if (Interlocked.Decrement(ref _open) == 0) AllClosed?.Invoke();
    }
}
