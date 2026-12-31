namespace Vulbis.Launcher;

/// <summary>What the launcher knows: the server it found and the game it has ready. The views show it and ask for changes.</summary>
public sealed class LauncherState(Preferences preferences, ServerApi api, Texts texts, GameClient original)
{
    public Preferences Preferences => preferences;
    public GameServer? Server { get; private set; }
    public ClientFolder? Client { get; private set; } = Ready(original);
    public bool Searching { get; private set; }
    /// <summary>Why there is no server, for the player to read; empty when there is one or none was given.</summary>
    public string ServerProblem { get; private set; } = "";
    public string ClientProblem { get; private set; } = "";
    /// <summary>From 0 to 1 while the game is copied, or null.</summary>
    public double? Copying { get; private set; }

    /// <summary>It may come from any thread.</summary>
    public event Action? Changed;

    /// <summary>The installed game that can be copied without asking where it is, or null.</summary>
    public ClientFolder? Found
        => new[] { preferences.Source, ClientFolder.Usual.Path }.Where(path => path.Length > 0).Select(path => new ClientFolder(path))
            .FirstOrDefault(client => client.Exists && client.Version == original.Version);

    public async Task ConnectAsync(string address)
    {
        address = address.Trim();
        Server = null; ServerProblem = "";
        if (address.Length > 0)
        {
            Searching = true; Changed?.Invoke();
            try
            {
                var server = await api.FindAsync(address);
                if (server.Client != original.Version) throw new LauncherException(texts.OtherVersion(server.Client, original.Version));
                if (!server.Online) throw new LauncherException(texts.Offline);
                Server = server;
                preferences.Remember(address);
                preferences.Save();
            }
            catch (LauncherException ex) { ServerProblem = ex.Message; }
            Searching = false;
        }
        Changed?.Invoke();
    }

    /// <summary>Makes the launcher's own copy of the game in that folder.</summary>
    public async Task PrepareAsync(string path)
    {
        if (Copying != null) return;
        var source = new ClientFolder(path);
        ClientProblem = !source.Exists ? texts.NotAClient : source.Version != original.Version ? texts.WrongVersion(source.Version, original.Version) : "";
        if (ClientProblem.Length > 0) { Changed?.Invoke(); return; }
        preferences.Source = path;
        preferences.Save();

        Copying = 0; Changed?.Invoke();
        try
        {
            int shown = 0;
            Client = await Task.Run(() => source.CopyTo(Preferences.Copy(original.Version).Path, original, done =>
            {
                int percent = (int)(done * 100);
                if (Interlocked.Exchange(ref shown, percent) == percent) return;
                Copying = done;
                Changed?.Invoke();
            }, CancellationToken.None));
        }
        catch (ClientDamagedException ex) { ClientProblem = texts.Damaged(ex.Part); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ClientProblem = texts.CopyFailed(ex.Message); }
        Copying = null; Changed?.Invoke();
    }

    private static ClientFolder? Ready(GameClient original) => Preferences.Copy(original.Version) is { Exists: true, IsOurs: true } copy ? copy : null;
}
