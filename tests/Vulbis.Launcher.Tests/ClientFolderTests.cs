using System.Security.Cryptography;
using System.Text;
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

    /// <summary>As tools/client.py describes the folder made here, worked out by hand from its rule.</summary>
    private static GameClient Game(string executable = "game") => new("1.2.3.4",
    [
        new("Dofus.exe", 1, 4, Sha(executable)),
        new("Dofus_Data/Content", 2, 6, Sha($"a/2.bundle\t3\t{Sha("two")}\nb.bundle\t3\t{Sha("one")}\n")),
    ]);

    private static string Sha(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    public ClientFolderTests()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(VersionOf(Installed))!);
        File.WriteAllText(Path.Combine(Installed, "Dofus.exe"), "game");
        File.WriteAllText(VersionOf(Installed), Original);
        Directory.CreateDirectory(Path.Combine(Installed, "Dofus_Data", "Content", "a"));
        File.WriteAllText(Path.Combine(Installed, "Dofus_Data", "Content", "b.bundle"), "one");
        File.WriteAllText(Path.Combine(Installed, "Dofus_Data", "Content", "a", "2.bundle"), "two");
        Directory.CreateDirectory(Path.Combine(Installed, "Mods"));
        File.WriteAllText(Path.Combine(Installed, "Mods", "somebody.dll"), "mod");
    }

    public void Dispose() => _root.Delete(recursive: true);

    [Fact]
    public void The_copy_goes_to_the_server_and_the_installed_game_does_not()
    {
        var installed = new ClientFolder(Installed);
        double progress = 0;
        var copy = installed.CopyTo(Copy, Game(), done => progress = done, CancellationToken.None);
        copy.PointTo("https://play.example.org");

        Assert.Equal(1, progress);
        Assert.Equal(["Version=1.2.3.4", "BuildDate=2026-01-01", "ConfigUrl=https://play.example.org/config/dofus3.json", "Environment=release"], File.ReadAllLines(VersionOf(Copy)));
        Assert.Equal(Original, File.ReadAllText(VersionOf(Installed)));
        Assert.True(copy is { Exists: true, IsOurs: true, Version: "1.2.3.4" });
        Assert.False(installed.IsOurs);
        Assert.Equal("two", File.ReadAllText(Path.Combine(Copy, "Dofus_Data", "Content", "a", "2.bundle")));
        Assert.False(Directory.Exists(Path.Combine(Copy, "Mods")));
    }

    [Fact]
    public void The_installed_game_is_refused_even_if_asked()
    {
        Assert.Throws<InvalidOperationException>(() => new ClientFolder(Installed).PointTo("https://play.example.org"));
        Assert.Equal(Original, File.ReadAllText(VersionOf(Installed)));
    }

    [Theory]
    [InlineData("b.bundle", "ONE")]
    [InlineData("b.bundle", null)]
    [InlineData("c.bundle", "extra")]
    public void A_game_that_is_not_the_original_is_not_used_and_the_player_is_told_where(string file, string? content)
    {
        string changed = Path.Combine(Installed, "Dofus_Data", "Content", file);
        if (content == null) File.Delete(changed); else File.WriteAllText(changed, content);
        var error = Assert.Throws<ClientDamagedException>(() => new ClientFolder(Installed).CopyTo(Copy, Game(), _ => { }, CancellationToken.None));
        Assert.Equal("Dofus_Data/Content", error.Part);
        Assert.Empty(Directory.GetFileSystemEntries(Path.GetDirectoryName(Copy)!));
    }

    [Fact]
    public void A_copy_cut_halfway_is_not_taken_for_a_game()
    {
        using var stop = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => new ClientFolder(Installed).CopyTo(Copy, Game(), _ => stop.Cancel(), stop.Token));
        Assert.False(new ClientFolder(Copy).Exists);
        Assert.Empty(Directory.GetFileSystemEntries(Path.GetDirectoryName(Copy)!));
    }
}
