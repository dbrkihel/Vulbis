using Xunit;

namespace Vulbis.Launcher.Tests;

/// <summary>The game the player installed stays as it was; only the launcher's copy gets the server's address.</summary>
public sealed class ClientFolderTests : IDisposable
{
    private const string Original = "Version=1.2.3.4\nBuildDate=2026-01-01\nConfigUrl=https://official.example/config.json\nEnvironment=release\n";
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    private string Installed => Path.Combine(_root.FullName, "installed");
    private string Copy => Path.Combine(_root.FullName, "clients", "1.2.3.4");
    private static string VersionOf(string client) => Path.Combine(client, "Dofus_Data", "StreamingAssets", "version");

    public ClientFolderTests()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(VersionOf(Installed))!);
        File.WriteAllText(Path.Combine(Installed, "Dofus.exe"), "game");
        File.WriteAllText(VersionOf(Installed), Original);
    }

    public void Dispose() => _root.Delete(recursive: true);

    [Fact]
    public void The_copy_goes_to_the_server_and_the_installed_game_does_not()
    {
        var installed = new ClientFolder(Installed);
        double progress = 0;
        var copy = installed.CopyTo(Copy, done => progress = done, CancellationToken.None);
        copy.PointTo("https://play.example.org");

        Assert.Equal(1, progress);
        Assert.Equal(["Version=1.2.3.4", "BuildDate=2026-01-01", "ConfigUrl=https://play.example.org/config/dofus3.json", "Environment=release"], File.ReadAllLines(VersionOf(Copy)));
        Assert.Equal(Original, File.ReadAllText(VersionOf(Installed)));
        Assert.True(copy is { Exists: true, IsOurs: true, Version: "1.2.3.4" });
        Assert.False(installed.IsOurs);
    }

    [Fact]
    public void The_installed_game_is_refused_even_if_asked()
    {
        Assert.Throws<InvalidOperationException>(() => new ClientFolder(Installed).PointTo("https://play.example.org"));
        Assert.Equal(Original, File.ReadAllText(VersionOf(Installed)));
    }

    [Fact]
    public void A_copy_cut_halfway_is_not_taken_for_a_game()
    {
        using var stop = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => new ClientFolder(Installed).CopyTo(Copy, _ => stop.Cancel(), stop.Token));
        Assert.False(new ClientFolder(Copy).Exists);
        Assert.Empty(Directory.GetFileSystemEntries(Path.GetDirectoryName(Copy)!));
    }
}
