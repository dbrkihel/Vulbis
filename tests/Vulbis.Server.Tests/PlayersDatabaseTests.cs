using System.IO.Compression;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Vulbis.Server.Tests;

/// <summary>The players of a server from before players.db get their own file, whole, whatever happens in between.</summary>
public sealed class PlayersDatabaseTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    private string World => Path.Combine(_root.FullName, "world.db");
    private string Players => Path.Combine(_root.FullName, "players.db");
    private string Packed => Path.Combine(_root.FullName, "world.zip");

    private const string Together = """
        PRAGMA journal_mode=WAL;
        CREATE TABLE ItemTemplates (Id INTEGER PRIMARY KEY, Data TEXT); INSERT INTO ItemTemplates VALUES (44, 'sword');
        CREATE TABLE Characters (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT); INSERT INTO Characters VALUES (7, 'Ana'), (9, 'Beto');
        CREATE TABLE CharacterItems (Uid INTEGER, CharacterId INTEGER, Gid INTEGER); INSERT INTO CharacterItems VALUES (1, 7, 44);
        CREATE UNIQUE INDEX idx_items_uid ON CharacterItems(Uid);
        CREATE TRIGGER gone AFTER DELETE ON Characters BEGIN DELETE FROM CharacterItems WHERE CharacterId = OLD.Id; END;
        CREATE TABLE SomeModsTable (Id INTEGER); INSERT INTO SomeModsTable VALUES (1);
        """;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _root.Delete(recursive: true);
    }

    [Fact]
    public void Each_side_keeps_its_own_tables_and_nothing_else()
    {
        Run(World, Together);
        Assert.True(PlayersDatabase.TakeOutOfTheWorld(World, Players));

        Assert.Equal(["ItemTemplates"], Tables(World));
        Assert.Equal(["CharacterItems", "Characters", "SomeModsTable"], Tables(Players));
        // What came with the tables came along: the index, the trigger and the count of ids.
        Assert.ThrowsAny<SqliteException>(() => Run(Players, "INSERT INTO CharacterItems VALUES (1, 9, 44);"));
        Run(Players, "INSERT INTO Characters (Name) VALUES ('Caio'); DELETE FROM Characters WHERE Id = 7;");
        Assert.Equal(10L, Ask(Players, "SELECT Id FROM Characters WHERE Name = 'Caio';"));
        Assert.Equal(0L, Ask(Players, "SELECT COUNT(*) FROM CharacterItems;"));
        // And there is nobody left to take out.
        Assert.False(PlayersDatabase.TakeOutOfTheWorld(World, Players));
    }

    [Fact]
    public void A_copy_cut_halfway_is_made_again()
    {
        Run(World, Together);
        File.WriteAllText(Players + ".next", "half a file");
        File.WriteAllText(Players, "");
        Assert.True(PlayersDatabase.TakeOutOfTheWorld(World, Players));
        Assert.Equal(2L, Ask(Players, "SELECT COUNT(*) FROM Characters;"));
    }

    [Fact]
    public void Players_found_in_the_world_later_never_replace_the_ones_in_use()
    {
        Run(World, Together);
        PlayersDatabase.TakeOutOfTheWorld(World, Players);
        Run(Players, "UPDATE Characters SET Name = 'Ana II' WHERE Id = 7;");
        SqliteConnection.ClearAllPools();
        File.Delete(World);
        Run(World, Together);

        Assert.True(PlayersDatabase.TakeOutOfTheWorld(World, Players));
        Assert.Equal("Ana II", Ask(Players, "SELECT Name FROM Characters WHERE Id = 7;"));
        string aside = Assert.Single(_root.GetFiles("players-from-world-*.db")).FullName;
        Assert.Equal("Ana", Ask(aside, "SELECT Name FROM Characters WHERE Id = 7;"));
        Assert.Equal(["ItemTemplates"], Tables(World));
    }

    [Fact]
    public void The_world_can_be_lost_and_the_players_stay()
    {
        Pack();
        PlayersDatabase.EnsureWorld(World, Packed);
        Run(Players, "CREATE TABLE Characters (Id INTEGER); INSERT INTO Characters VALUES (7);");
        SqliteConnection.ClearAllPools();
        File.WriteAllText(World, "this is not a database, as a power cut may leave it");

        PlayersDatabase.EnsureWorld(World, Packed);
        Assert.Equal("sword", Ask(World, "SELECT Data FROM ItemTemplates WHERE Id = 44;"));
        Assert.Equal(1L, Ask(Players, "SELECT COUNT(*) FROM Characters;"));
    }

    [Fact]
    public void A_damaged_world_that_may_hold_the_players_is_not_written_over()
    {
        Pack();
        const string damaged = "not a database, and the players may have been in it";
        File.WriteAllText(World, damaged);
        Assert.Throws<InvalidDataException>(() => PlayersDatabase.EnsureWorld(World, Packed));
        Assert.Equal(damaged, File.ReadAllText(World));
    }

    private void Pack()
    {
        string source = Path.Combine(_root.FullName, "source.db");
        Run(source, "CREATE TABLE ItemTemplates (Id INTEGER PRIMARY KEY, Data TEXT); INSERT INTO ItemTemplates VALUES (44, 'sword');");
        SqliteConnection.ClearAllPools();
        using var archive = ZipFile.Open(Packed, ZipArchiveMode.Create);
        archive.CreateEntryFromFile(source, "world.db");
    }

    private static List<string> Tables(string database)
    {
        using var db = Open(database);
        using var command = db.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite%' ORDER BY name;";
        using var reader = command.ExecuteReader();
        var names = new List<string>();
        while (reader.Read()) names.Add(reader.GetString(0));
        return names;
    }

    private static object? Ask(string database, string sql)
    {
        using var db = Open(database);
        using var command = db.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    private static void Run(string database, string sql) => Ask(database, sql);

    private static SqliteConnection Open(string database)
    {
        var db = new SqliteConnection($"Data Source={database};Pooling=False");
        db.Open();
        return db;
    }
}
