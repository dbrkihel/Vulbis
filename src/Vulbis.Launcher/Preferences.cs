using System.Text.Json;
using System.Text.Json.Serialization;

namespace Vulbis.Launcher;

/// <summary>What the launcher remembers between two times. Never a password nor a session.</summary>
public sealed class Preferences
{
    public static string Folder { get; } = Environment.GetEnvironmentVariable("VULBIS_LAUNCHER_HOME") is { Length: > 0 } home
        ? Path.GetFullPath(home)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vulbis Launcher");

    private static string FilePath => Path.Combine(Folder, "preferences.json");

    /// <summary>The addresses used, the last one first.</summary>
    public List<string> Servers { get; set; } = [];
    public string Login { get; set; } = "";
    /// <summary>The client the player pointed at, to copy from.</summary>
    public string Source { get; set; } = "";
    /// <summary>Empty: the computer's.</summary>
    public string Language { get; set; } = "";

    public void Remember(string server)
    {
        Servers.RemoveAll(known => known.Equals(server, StringComparison.OrdinalIgnoreCase));
        Servers.Insert(0, server);
    }

    /// <summary>
    /// The server to look for: the last one used or, the first time, the one in vulbis.json beside the program, for
    /// whoever runs a server to hand out a launcher that needs no setting up.
    /// </summary>
    [JsonIgnore]
    public string Server => Servers.FirstOrDefault() ?? GivenServer(AppContext.BaseDirectory);

    internal static string GivenServer(string folder)
    {
        try { return JsonSerializer.Deserialize<Given>(File.ReadAllText(Path.Combine(folder, "vulbis.json")), JsonSerializerOptions.Web)?.Server?.Trim() ?? ""; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return ""; }
    }

    private sealed record Given(string? Server);

    /// <summary>The launcher's copy of one version of the client.</summary>
    public static ClientFolder Copy(string version) => new(Path.Combine(Folder, "clients", version));

    public static Preferences Load()
    {
        try { return JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FilePath)) ?? new(); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}
