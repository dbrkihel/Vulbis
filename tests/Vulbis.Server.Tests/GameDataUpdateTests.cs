using System.IO.Compression;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Vulbis.Server.Tests;

/// <summary>A new version of the game reaches a server where people already play.</summary>
public sealed class GameDataUpdateTests : IDisposable
{
    private static readonly string[] Tables =
    [
        "ItemTemplates", "ItemEffects", "MonsterTemplates", "Monsters", "NpcTemplates", "SpellTemplates", "Spells", "SpellLevels", "SpellVariants",
        "Skills", "Recipes", "RecipeIngredients", "SkillCraftableItems", "SubAreaTemplates", "SubAreas", "Effects", "Translations",
        "MapPositions", "MapTemplates", "MapScrolls", "MapSubareas", "Dungeons",
    ];

    private const string Rooms = "CREATE TABLE DungeonRooms (DungeonId INTEGER, Position INTEGER, MapId INTEGER, PRIMARY KEY (DungeonId, Position));";

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    private string World => Path.Combine(_root.FullName, "world.db");
    private string Imported => Path.Combine(_root.FullName, "imported");
    private string Fresh => Path.Combine(_root.FullName, "fresh");

    public GameDataUpdateTests()
    {
        string schema = string.Concat(Tables.Select(table => $"CREATE TABLE {table} (Id INTEGER PRIMARY KEY, Data TEXT);")) + Rooms;
        // The server's own columns and tables are not in what the importer makes.
        Run(World, schema + """
            ALTER TABLE ItemTemplates ADD COLUMN Own INTEGER DEFAULT 5;
            CREATE TABLE Characters (Id INTEGER PRIMARY KEY, Name TEXT); INSERT INTO Characters VALUES (1, 'somebody');
            INSERT INTO ItemTemplates (Id, Data) VALUES (1, 'old'), (2, 'dropped by the client'); INSERT INTO MapPositions VALUES (100, 'named by hand');
            """);
        Directory.CreateDirectory(Imported);
        File.WriteAllText(Path.Combine(Imported, "sets.json"), "old");
        Directory.CreateDirectory(Fresh);
        File.WriteAllText(Path.Combine(Fresh, "sets.json"), "new");
        Pack(schema + "INSERT INTO ItemTemplates VALUES (1, 'new'), (3, 'added'); INSERT INTO MapPositions VALUES (100, ''), (101, 'added');");
    }

    public void Dispose() => _root.Delete(recursive: true);

    [Fact]
    public void The_game_is_updated_and_the_players_are_not_touched()
    {
        var changed = GameDataUpdate.Apply(Fresh, World, Imported);

        Assert.Equal(["1:new:5", "2:dropped by the client:5", "3:added:5"], Read("SELECT Id || ':' || Data || ':' || Own FROM ItemTemplates ORDER BY Id"));
        Assert.Equal(["100:named by hand", "101:added"], Read("SELECT Id || ':' || Data FROM MapPositions ORDER BY Id"));
        Assert.Equal(["somebody"], Read("SELECT Name FROM Characters"));
        Assert.Equal((2, 1, 0), (changed["ItemTemplates"], changed["MapPositions"], changed["Spells"]));
        Assert.Equal("new", File.ReadAllText(Path.Combine(Imported, "sets.json")));
        Assert.Equal("old", File.ReadAllText(Path.Combine(Imported + ".previous", "sets.json")));
    }

    [Fact]
    public void Data_the_server_does_not_understand_changes_nothing_at_all()
    {
        // It fails on the last of the tables, with every other one already written.
        Pack(string.Concat(Tables.Where(table => table != "Dungeons").Select(table => $"CREATE TABLE {table} (Id INTEGER PRIMARY KEY, Data TEXT);")) + Rooms
             + "CREATE TABLE Dungeons (Id INTEGER PRIMARY KEY, Unknown TEXT); INSERT INTO ItemTemplates VALUES (1, 'new');");
        Assert.Throws<InvalidDataException>(() => GameDataUpdate.Apply(Fresh, World, Imported));
        Assert.Equal(["old", "dropped by the client"], Read("SELECT Data FROM ItemTemplates ORDER BY Id"));
        Assert.Equal("old", File.ReadAllText(Path.Combine(Imported, "sets.json")));
        Assert.Equal(["fresh", "imported"], _root.GetDirectories().Select(folder => folder.Name).Order());
    }

    [Fact]
    public void A_dungeon_comes_whole_and_one_already_here_keeps_its_rooms()
    {
        Run(World, "INSERT INTO Dungeons VALUES (1, ''); INSERT INTO DungeonRooms VALUES (1, 1, 20), (1, 2, 10);");
        Pack(string.Concat(Tables.Select(table => $"CREATE TABLE {table} (Id INTEGER PRIMARY KEY, Data TEXT);")) + Rooms
             + "INSERT INTO Dungeons VALUES (1, ''), (2, ''); INSERT INTO DungeonRooms VALUES (1, 0, 10), (1, 1, 20), (2, 0, 30), (2, 1, 40);");
        GameDataUpdate.Apply(Fresh, World, Imported);
        Assert.Equal(["1:20", "1:10", "2:30", "2:40"], Read("SELECT DungeonId || ':' || MapId FROM DungeonRooms ORDER BY DungeonId, Position"));
    }

    [Fact]
    public void A_folder_the_importer_did_not_make_is_refused()
        => Assert.Throws<InvalidDataException>(() => GameDataUpdate.Apply(Imported, World, Imported));

    [Fact]
    public void A_new_server_only_needs_the_folder()
    {
        File.Delete(World);
        Assert.Empty(GameDataUpdate.Apply(Fresh, World, Imported));
        Assert.True(File.Exists(Path.Combine(Imported, "world.zip")));
        Assert.False(File.Exists(World));
    }

    private void Pack(string script)
    {
        string database = Path.Combine(_root.FullName, "packed.db"), zip = Path.Combine(Fresh, "world.zip");
        File.Delete(database);
        File.Delete(zip);
        Run(database, script);
        using var archive = ZipFile.Open(zip, ZipArchiveMode.Create);
        archive.CreateEntryFromFile(database, "world.db");
    }

    private static void Run(string database, string script)
    {
        using var db = new SqliteConnection($"Data Source={database};Pooling=False");
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = script;
        command.ExecuteNonQuery();
    }

    private List<string> Read(string query)
    {
        using var db = new SqliteConnection($"Data Source={World};Pooling=False");
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = query;
        using var reader = command.ExecuteReader();
        var rows = new List<string>();
        while (reader.Read()) rows.Add(reader.GetString(0));
        return rows;
    }
}
