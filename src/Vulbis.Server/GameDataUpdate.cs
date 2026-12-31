using System.IO.Compression;
using Microsoft.Data.Sqlite;

namespace Vulbis.Server;

/// <summary>
/// Puts the data of a new import in a server that already has players. The world's tables and the players' live in
/// the same database: only the ones the client fills are written, and either everything changes or nothing does.
/// </summary>
internal static class GameDataUpdate
{
    /// <summary>The tables a client fills. A row it no longer has stays: a character may hold it.</summary>
    private static readonly string[] FromClient =
    [
        "ItemTemplates", "ItemEffects", "MonsterTemplates", "Monsters", "NpcTemplates", "SpellTemplates", "Spells", "SpellLevels",
        "SpellVariants", "Skills", "Recipes", "RecipeIngredients", "SkillCraftableItems", "SubAreaTemplates", "SubAreas", "Effects",
        "Translations",
    ];

    /// <summary>The ones that also hold what was written by hand: only what is new comes in.</summary>
    private static readonly string[] OnlyNew = ["MapPositions", "MapTemplates", "MapScrolls", "MapSubareas", "Dungeons"];

    /// <param name="fresh">The folder the importer made.</param>
    /// <param name="imported">The server's own, which is replaced.</param>
    /// <returns>How many rows changed in each table.</returns>
    internal static IReadOnlyDictionary<string, int> Apply(string fresh, string world, string imported)
    {
        string packed = Path.Combine(fresh, "world.zip"), previous = imported + ".previous", next = imported + ".next";
        if (!File.Exists(packed)) throw new InvalidDataException($"There is no world.zip in {fresh}: it is not a folder made by the importer.");
        if (Path.GetFullPath(fresh).TrimEnd(Path.DirectorySeparatorChar) == Path.GetFullPath(imported).TrimEnd(Path.DirectorySeparatorChar))
            throw new InvalidDataException("That is the folder the server is using.");
        Remove(next);
        Copy(fresh, next);

        var changed = new Dictionary<string, int>();
        // Without a world yet, the first start opens the one of the new folder.
        if (!File.Exists(world))
        {
            Swap(imported, previous, next);
            return changed;
        }

        var work = Directory.CreateTempSubdirectory("vulbis-data-");
        try
        {
            ZipFile.ExtractToDirectory(packed, work.FullName);
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = world, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
            db.Open();
            using (var attach = db.CreateCommand())
            {
                attach.CommandText = "ATTACH DATABASE $fresh AS fresh;";
                attach.Parameters.AddWithValue("$fresh", Path.Combine(work.FullName, "world.db"));
                attach.ExecuteNonQuery();
            }
            using var transaction = db.BeginTransaction();
            foreach (string table in FromClient) changed[table] = Merge(db, transaction, table, replace: true);
            // Before the dungeons themselves. Its rooms go by their place in it, and the server puts them in another order:
            // one that is already here would end with rooms of both.
            changed["DungeonRooms"] = Merge(db, transaction, "DungeonRooms", replace: false, "DungeonId NOT IN (SELECT Id FROM main.Dungeons)");
            foreach (string table in OnlyNew) changed[table] = Merge(db, transaction, table, replace: false);
            Swap(imported, previous, next);
            try { transaction.Commit(); }
            catch
            {
                Remove(imported);
                Directory.Move(previous, imported);
                throw;
            }
        }
        finally
        {
            work.Delete(recursive: true);
            Remove(next);
        }
        return changed;
    }

    private static int Merge(SqliteConnection db, SqliteTransaction transaction, string table, bool replace, string which = "true")
    {
        var fresh = Columns(db, transaction, "fresh", table);
        var own = Columns(db, transaction, "main", table).Select(column => column.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (fresh.Count == 0) throw new InvalidDataException($"The new data has no table {table}.");
        if (own.Count == 0) throw new InvalidDataException($"The server's world has no table {table}.");
        if (fresh.FirstOrDefault(column => !own.Contains(column.Name)) is { Name: not null } unknown)
            throw new InvalidDataException($"The new data has a column this server does not know: {table}.{unknown.Name}. Update the server first.");
        string[] keys = [.. fresh.Where(column => column.Key).Select(column => Quoted(column.Name))];
        string[] values = [.. fresh.Where(column => !column.Key).Select(column => Quoted(column.Name))];
        if (keys.Length == 0) throw new InvalidDataException($"The table {table} has no key.");

        string columns = string.Join(", ", keys.Concat(values));
        string onConflict = replace && values.Length > 0
            ? $"DO UPDATE SET {string.Join(", ", values.Select(name => $"{name} = excluded.{name}"))} WHERE {string.Join(" OR ", values.Select(name => $"{name} IS NOT excluded.{name}"))}"
            : "DO NOTHING";
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        // There is always a WHERE: without it SQLite reads ON CONFLICT as the condition of a join.
        command.CommandText = $"INSERT INTO main.{Quoted(table)} ({columns}) SELECT {columns} FROM fresh.{Quoted(table)} WHERE {which} " +
                              $"ON CONFLICT ({string.Join(", ", keys)}) {onConflict};";
        return command.ExecuteNonQuery();
    }

    private static List<(string Name, bool Key)> Columns(SqliteConnection db, SqliteTransaction transaction, string database, string table)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"PRAGMA {database}.table_info({Quoted(table)});";
        using var reader = command.ExecuteReader();
        var columns = new List<(string, bool)>();
        while (reader.Read()) columns.Add((reader.GetString(1), reader.GetInt32(5) > 0));
        return columns;
    }

    private static string Quoted(string name) => '"' + name.Replace("\"", "\"\"") + '"';

    /// <summary>The new folder takes the place of the old one, which stays beside it until the next update.</summary>
    private static void Swap(string imported, string previous, string next)
    {
        Remove(previous);
        if (Directory.Exists(imported)) Directory.Move(imported, previous);
        Directory.Move(next, imported);
    }

    private static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (string folder in Directory.GetDirectories(from)) Copy(folder, Path.Combine(to, Path.GetFileName(folder)));
    }

    private static void Remove(string folder)
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }
}
