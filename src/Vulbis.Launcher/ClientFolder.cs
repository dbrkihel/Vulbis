using System.Security.Cryptography;
using System.Text;

namespace Vulbis.Launcher;

/// <summary>
/// A game client on this computer. The one the player installed is only read: what gets the address of a server is
/// the launcher's own copy, which carries a mark.
/// </summary>
public sealed class ClientFolder(string path)
{
    public const string ConfigPath = "/config/dofus3.json";
    private const string Mark = ".vulbis-client", Setting = "ConfigUrl=";

    /// <summary>Where the game is when it was installed the usual way.</summary>
    public static ClientFolder Usual { get; } = new(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ankama", "Games", "dofus"));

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

    /// <summary>
    /// Copies the game to a new folder and checks it on the way against the original. Only what is part of the game
    /// goes, so the mods of whoever installed it stay behind. A copy cut halfway never passes for a whole one.
    /// </summary>
    /// <exception cref="ClientDamagedException">Something in this folder is missing or is not the original.</exception>
    public ClientFolder CopyTo(string destination, GameClient original, Action<double> progress, CancellationToken cancel)
    {
        destination = System.IO.Path.GetFullPath(destination);
        string partial = destination + ".partial";
        if (Directory.Exists(partial)) Directory.Delete(partial, recursive: true);
        Directory.CreateDirectory(partial);
        try
        {
            long total = Math.Max(1, original.Parts.Sum(part => part.Bytes)), done = 0;
            if (new DriveInfo(partial).AvailableFreeSpace < total) throw new IOException($"{total / 1_000_000_000.0:0.#} GB");
            foreach (var part in original.Parts)
                if (CopyPart(part, partial, bytes => progress((double)Interlocked.Add(ref done, bytes) / total), cancel) != part.Sha256)
                    throw new ClientDamagedException(part.Path);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(new ClientFolder(partial).VersionFile)!);
            File.Copy(VersionFile, new ClientFolder(partial).VersionFile);
            File.WriteAllText(System.IO.Path.Combine(partial, Mark), "");
            // An earlier copy only stands here when it was not whole.
            if (Directory.Exists(destination)) Directory.Delete(destination, recursive: true);
            Directory.Move(partial, destination);
        }
        catch
        {
            Directory.Delete(partial, recursive: true);
            throw;
        }
        return new(destination);
    }

    /// <summary>The SHA-256 of what was copied, in the form of client.json; empty when there is nothing to copy.</summary>
    private string CopyPart(ClientPart part, string to, Action<long> copied, CancellationToken cancel)
    {
        string from = System.IO.Path.Combine(Path, part.Path);
        if (File.Exists(from)) return CopyFile(from, System.IO.Path.Combine(to, part.Path), copied, cancel).Hash;
        if (!Directory.Exists(from)) return "";
        var names = Directory.GetFiles(from, "*", SearchOption.AllDirectories)
            .Select(file => System.IO.Path.GetRelativePath(from, file).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();
        var lines = new string[names.Length];
        Parallel.For(0, names.Length, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancel }, index =>
        {
            var (size, hash) = CopyFile(System.IO.Path.Combine(from, names[index]), System.IO.Path.Combine(to, part.Path, names[index]), copied, cancel);
            lines[index] = $"{names[index]}\t{size}\t{hash}\n";
        });
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(lines))));
    }

    private static (long Size, string Hash) CopyFile(string from, string to, Action<long> copied, CancellationToken cancel)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(to)!);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var source = File.OpenRead(from);
        using var target = File.Create(to);
        var buffer = new byte[1 << 20];
        long size = 0;
        for (int read; (read = source.Read(buffer)) > 0; size += read)
        {
            cancel.ThrowIfCancellationRequested();
            hash.AppendData(buffer, 0, read);
            target.Write(buffer, 0, read);
            copied(read);
        }
        return (size, Convert.ToHexStringLower(hash.GetHashAndReset()));
    }
}

/// <summary>A game that is not as it was published.</summary>
public sealed class ClientDamagedException(string part) : IOException(part)
{
    public string Part { get; } = part;
}
