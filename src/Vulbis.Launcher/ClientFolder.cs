namespace Vulbis.Launcher;

/// <summary>
/// A game client on this computer. The one the player installed is only read: what gets the address of a server is
/// the launcher's own copy, which carries a mark.
/// </summary>
public sealed class ClientFolder(string path)
{
    public const string ConfigPath = "/config/dofus3.json";
    private const string Mark = ".vulbis-client", Setting = "ConfigUrl=";

    public string Path { get; } = System.IO.Path.GetFullPath(path);
    public string Executable => System.IO.Path.Combine(Path, "Dofus.exe");
    private string VersionFile => System.IO.Path.Combine(Path, "Dofus_Data", "StreamingAssets", "version");

    public bool Exists => File.Exists(Executable) && File.Exists(VersionFile);

    /// <summary>Whether the launcher made it, and so may change it.</summary>
    public bool IsOurs => File.Exists(System.IO.Path.Combine(Path, Mark));

    public string Version => File.ReadLines(VersionFile).FirstOrDefault(line => line.StartsWith("Version=", StringComparison.Ordinal))?["Version=".Length..].Trim() ?? "";

    /// <summary>Where the game asks which server to connect to. The rest of the client is left as it came.</summary>
    public void PointTo(string api)
    {
        if (!IsOurs) throw new InvalidOperationException($"{Path} is not a copy made by the launcher.");
        string wanted = Setting + api + ConfigPath;
        var lines = File.ReadAllLines(VersionFile).ToList();
        int index = lines.FindIndex(line => line.StartsWith(Setting, StringComparison.Ordinal));
        if (index >= 0 && lines[index] == wanted) return;
        if (index >= 0) lines[index] = wanted; else lines.Add(wanted);
        File.WriteAllLines(VersionFile, lines);
    }

    /// <summary>Copies the client to a new folder. A copy cut halfway never passes for a whole one.</summary>
    public ClientFolder CopyTo(string destination, Action<double> progress, CancellationToken cancel)
    {
        destination = System.IO.Path.GetFullPath(destination);
        string partial = destination + ".partial";
        if (Directory.Exists(partial)) Directory.Delete(partial, recursive: true);
        Directory.CreateDirectory(partial);
        try
        {
            var files = new DirectoryInfo(Path).GetFiles("*", SearchOption.AllDirectories);
            long total = Math.Max(1, files.Sum(file => file.Length)), done = 0;
            if (new DriveInfo(partial).AvailableFreeSpace < total) throw new IOException($"{total / 1_000_000_000.0:0.#} GB");
            foreach (var file in files)
            {
                cancel.ThrowIfCancellationRequested();
                string target = System.IO.Path.Combine(partial, System.IO.Path.GetRelativePath(Path, file.FullName));
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
                file.CopyTo(target);
                done += file.Length;
                progress((double)done / total);
            }
            File.WriteAllText(System.IO.Path.Combine(partial, Mark), "");
            Directory.Move(partial, destination);
        }
        catch
        {
            Directory.Delete(partial, recursive: true);
            throw;
        }
        return new(destination);
    }
}
