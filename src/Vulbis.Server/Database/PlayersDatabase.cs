using System.IO.Compression;
using Microsoft.Data.Sqlite;
using Vulbis.Launcher;

namespace Vulbis.Server;

/// <summary>
/// The players' file and the world's. The world is what the game is: it comes from imported/world.zip, is only read,
/// and can be made again. What the players have is in players.db, and nothing here ever writes over it.
/// </summary>
internal static class PlayersDatabase
{
    /// <summary>The tables of the world. Any other belongs to the players: a table nobody listed is never lost.</summary>
    internal static readonly IReadOnlySet<string> OfTheWorld = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "ItemTemplates", "ItemEffects", "MonsterTemplates", "Monsters", "NpcTemplates", "SpellTemplates", "Spells", "SpellLevels",
        "SpellVariants", "Skills", "Recipes", "RecipeIngredients", "SkillCraftableItems", "SkillModifiableItemTypes", "Jobs",
        "SubAreaTemplates", "Subareas", "Effects", "Translations", "MapPositions", "MapTemplates", "MapScrolls", "MapSubareas",
        // Worked out by the server from the ones above and from content/.
        "MapMobs", "Dungeons", "DungeonRooms",
        // Which edition the world of a Temporis is (TemporisHost).
        "OsatopiaProfile",
    };

    /// <summary>What a backup holds: accounts and players, and the world only while it still has players inside.</summary>
    internal static IReadOnlyList<string> Files()
        => Holds(Paths.WorldDb, world: false) ? [Paths.AuthDb, Paths.PlayersDb, Paths.WorldDb] : [Paths.AuthDb, Paths.PlayersDb];

    /// <summary>Puts a set of copies back. Each is checked before anything is changed.</summary>
    internal static void Restore(string set)
    {
        var copies = Directory.GetFiles(set, "*.db");
        if (!copies.Any(copy => Path.GetFileName(copy) == "auth.db")) throw new InvalidDataException($"There is no auth.db in {set}.");
        foreach (string copy in copies)
            if (!DatabaseBackups.Verify(copy, out string check)) throw new InvalidDataException($"{copy}: {check}");
        SqliteConnection.ClearAllPools();
        // A set without players.db is from when they were inside world.db: the file made for them since then goes.
        if (!copies.Any(copy => Path.GetFileName(copy) == "players.db")) Remove(Paths.PlayersDb);
        foreach (string copy in copies)
        {
            string file = Path.Combine(Path.GetDirectoryName(Paths.WorldDb)!, Path.GetFileName(copy)), next = file + ".next";
            File.Copy(copy, next, overwrite: true);
            Remove(file);
            File.Move(next, file);
        }
    }

    /// <summary>
    /// A server from before the two were apart has everything in world.db: its players get a file of their own.
    /// The new file is whole and checked before it takes its name, and only then do they leave the world, so that
    /// a power cut at any point loses nothing.
    /// </summary>
    /// <returns>Whether there was anybody to take out.</returns>
    internal static bool TakeOutOfTheWorld(string world, string players)
    {
        if (!Holds(world, world: false)) return false;
        SqliteConnection.ClearAllPools();

        string destination = players;
        if (Holds(players, world: false))
        {
            // The players already have their file, and it rules. What the world still has is either what a power cut
            // left behind or an old backup put back: it is kept aside, and the owner decides.
            destination = Path.Combine(Path.GetDirectoryName(players)!, $"players-from-world-{DateTime.UtcNow:yyyyMMdd-HHmmss}.db");
            Console.WriteLine($"[Database] WATCH OUT: world.db also has players. {players} is the one in use; the others are kept in {destination}.");
        }

        string next = destination + ".next";
        Remove(next);
        using (var from = Open(world, SqliteOpenMode.ReadWrite))
        using (var to = Open(next, SqliteOpenMode.ReadWriteCreate))
        {
            from.BackupDatabase(to);
            Execute(to, "PRAGMA journal_mode=DELETE; PRAGMA foreign_keys=OFF;");
            Drop(to, world: true);
            Execute(to, "VACUUM;");
            foreach (string table in Tables(from).Where(table => !OfTheWorld.Contains(table)))
                if (Count(from, table) != Count(to, table))
                    throw new InvalidDataException($"The players could not be taken out of {world}: {table} came out incomplete. Nothing was changed.");
        }
        if (!DatabaseBackups.Verify(next, out string check))
            throw new InvalidDataException($"The players could not be taken out of {world}: {check}. Nothing was changed.");
        // An empty one has nobody in it.
        Remove(destination);
        File.Move(next, destination);

        using (var from = Open(world, SqliteOpenMode.ReadWrite))
        {
            Execute(from, "PRAGMA foreign_keys=OFF;");
            Drop(from, world: false);
            Execute(from, "PRAGMA journal_mode=DELETE; VACUUM;");
        }
        Console.WriteLine($"[Database] The players now have a file of their own: {destination}.");
        return true;
    }

    /// <summary>
    /// Makes the world out of imported/world.zip when it is missing or cannot be read. One that cannot be read and
    /// may have the only copy of the players is not touched: the server stops and says so.
    /// </summary>
    internal static void EnsureWorld(string world, string packed)
    {
        if (Holds(world, world: true) || !File.Exists(packed)) return;
        if (File.Exists(world) && new FileInfo(world).Length > 0 && !File.Exists(Path.Combine(Path.GetDirectoryName(world)!, "players.db")))
            throw new InvalidDataException($"{world} is damaged, and the players may be inside it. Put back a copy from data/backups, " +
                                           "or move that file away to start with nobody.");
        SqliteConnection.ClearAllPools();
        Console.WriteLine("[Database] Making world.db from world.zip...");
        string next = world + ".next";
        Remove(next);
        Directory.CreateDirectory(Path.GetDirectoryName(world)!);
        using (var archive = ZipFile.OpenRead(packed))
            (archive.GetEntry("world.db") ?? throw new InvalidDataException($"There is no world.db in {packed}.")).ExtractToFile(next);
        // Its log would be read as the new one's.
        Remove(world);
        File.Move(next, world);
        Console.WriteLine("[Database] world.db is ready.");
    }

    /// <summary>Whether a database has tables of the world, or of the players. One that is missing or cannot be read has neither.</summary>
    private static bool Holds(string database, bool world)
    {
        if (!File.Exists(database)) return false;
        try
        {
            using var db = Open(database, SqliteOpenMode.ReadWrite);
            var tables = Tables(db);
            return world ? tables.Contains("ItemTemplates") : tables.Any(table => !OfTheWorld.Contains(table));
        }
        catch (SqliteException) { return false; }
    }

    private static HashSet<string> Tables(SqliteConnection db)
    {
        using var command = db.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite\\_%' ESCAPE '\\';";
        using var reader = command.ExecuteReader();
        var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read()) tables.Add(reader.GetString(0));
        return tables;
    }

    /// <summary>Everything goes, or nothing: indexes and triggers with their table.</summary>
    private static void Drop(SqliteConnection db, bool world)
    {
        using var transaction = db.BeginTransaction();
        foreach (string table in Tables(db).Where(table => OfTheWorld.Contains(table) == world))
            Execute(db, $"DROP TABLE {Quoted(table)};");
        transaction.Commit();
    }

    private static long Count(SqliteConnection db, string table)
    {
        using var command = db.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM {Quoted(table)};";
        return (long)command.ExecuteScalar()!;
    }

    private static void Execute(SqliteConnection db, string sql)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static SqliteConnection Open(string database, SqliteOpenMode mode)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Mode = mode, Pooling = false }.ToString());
        db.Open();
        return db;
    }

    private static string Quoted(string name) => '"' + name.Replace("\"", "\"\"") + '"';

    private static void Remove(string database)
    {
        foreach (string file in new[] { database, database + "-wal", database + "-shm", database + "-journal" }) File.Delete(file);
    }
}
