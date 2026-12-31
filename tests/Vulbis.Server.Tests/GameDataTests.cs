using Xunit;

namespace Vulbis.Server.Tests;

/// <summary>Whoever installs a server for the first time has no data, and has to be told what to do.</summary>
public sealed class GameDataTests
{
    [Fact]
    public void Only_a_server_without_any_world_is_told_to_import_one()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            string world = Path.Combine(folder.FullName, "data", "world.db"), packed = Path.Combine(folder.FullName, "imported", "world.zip");
            Assert.Contains(Path.Combine(folder.FullName, "imported"), GameData.Missing(world, packed));
            Directory.CreateDirectory(Path.GetDirectoryName(packed)!);
            File.WriteAllText(packed, "");
            Assert.Null(GameData.Missing(world, packed));
            File.Delete(packed);
            Directory.CreateDirectory(Path.GetDirectoryName(world)!);
            File.WriteAllText(world, "");
            Assert.Null(GameData.Missing(world, packed));
        }
        finally { folder.Delete(recursive: true); }
    }
}
