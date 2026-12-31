using Vulbis.World.Content;
using Xunit;

namespace Vulbis.Server.Tests;

public sealed class NpcSpawnContentTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("npc-spawns-").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private string Write(string name, string rows)
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllText(path, $"{{\"spawns\": [{rows}]}}");
        return path;
    }

    [Fact]
    public void A_server_adds_its_own_characters_and_takes_others_away()
    {
        string derived = Write("derived.json", """{"npc": 1, "map": 10, "cell": 100}""");
        string authored = Write("authored.json", """{"npc": 2, "map": 10, "cell": 200, "orientation": 3}""");
        string own = Write("own.json", """{"npc": 3, "map": 10, "cell": 300}, {"npc": 1, "map": 10, "cell": 100, "remove": true}""");

        var world = NpcSpawnContent.Load(derived, authored, serverPath: own).Rows;

        Assert.Equal([2, 3], world.Select(row => row.Key.NpcId).Order());
    }

    [Fact]
    public void A_server_without_a_file_of_its_own_has_what_the_project_brings()
    {
        string authored = Write("authored.json", """{"npc": 2, "map": 10, "cell": 200}""");
        Assert.Equal(1, NpcSpawnContent.Load(null, authored, serverPath: Path.Combine(_folder, "none.json")).Count);
    }
}
