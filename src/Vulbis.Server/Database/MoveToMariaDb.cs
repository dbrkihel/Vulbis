using Microsoft.Data.Sqlite;
using MySqlConnector;
using Vulbis.Launcher;

namespace Vulbis.Server.Database;

/// <summary>Takes the accounts and the players of a server from SQLite's files to MariaDB, and checks every row there.</summary>
internal static class MoveToMariaDb
{
    /// <returns>The rows of each table.</returns>
    internal static SortedDictionary<string, long> Move(string accounts, string players, DatabaseSettings kept)
    {
        var moved = new SortedDictionary<string, long>(StringComparer.Ordinal);
        MariaDb.WaitFor(kept);
        string[] destinations = [kept.Accounts!, kept.Players!];
        foreach (string to in destinations)
        {
            using var look = MariaDb.NewConnection(to);
            look.Open();
            if (MariaDbCopies.Tables(look) is { Count: > 0 } there)
                throw new InvalidDataException($"The database {look.Database} already has {there.Count} table(s). Only an empty one is written.");
        }
        try
        {
            foreach (var (table, rows) in MoveOne(accounts, destinations[0])) moved["accounts." + table] = rows;
            foreach (var (table, rows) in MoveOne(players, destinations[1])) moved["players." + table] = rows;
        }
        catch
        {
            // Half a server is worse than none.
            foreach (string to in destinations) MariaDbCopies.Empty(to);
            throw;
        }
        return moved;
    }

    private static List<(string, long)> MoveOne(string file, string to)
    {
        var moved = new List<(string, long)>();
        using var from = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
        from.Open();
        using var into = new SqlConnection(to);
        into.Open();
        // The files' order is that in which the tables were made. Rules and triggers come once the rows are in.
        foreach (string sql in Texts(from, "type = 'table'")) Run(into, sql);
        // One picture of the file, whatever else opens it meanwhile.
        using (var reading = from.BeginTransaction(deferred: true))
        {
            foreach (string table in Names(from))
            {
                string[] columns = Columns(from, table);
                Copy(from, into.Maria, table, columns);
                moved.Add((table, Same(from, into.Maria, table, columns)));
            }
        }
        foreach (string sql in Texts(from, "type IN ('index', 'trigger')")) Run(into, sql);
        // A number given once is never given again, not even one whose owner is gone.
        if (Names(from).Count > 0 && Ask(from, "SELECT name FROM sqlite_master WHERE name = 'sqlite_sequence';").Count > 0)
            foreach (string next in Ask(from, "SELECT 'ALTER TABLE \"' || name || '\" AUTO_INCREMENT = ' || (seq + 1) || ';' FROM sqlite_sequence;")) Run(into, next);
        return moved;
    }

    private static void Copy(SqliteConnection from, MySqlConnection into, string table, string[] columns)
    {
        const int Together = 500;
        using var read = from.CreateCommand();
        read.CommandText = $"SELECT {List(columns)} FROM \"{table}\" ORDER BY rowid;";
        using var reader = read.ExecuteReader();
        using var transaction = into.BeginTransaction();
        for (bool more = true; more;)
        {
            using var write = new MySqlCommand { Connection = into, Transaction = transaction };
            var rows = new List<string>();
            while (rows.Count < Together && (more = reader.Read()))
            {
                var names = new string[columns.Length];
                for (int i = 0; i < columns.Length; i++) write.Parameters.AddWithValue(names[i] = $"@v{write.Parameters.Count}", reader.GetValue(i));
                rows.Add("(" + string.Join(",", names) + ")");
            }
            if (rows.Count == 0) break;
            write.CommandText = $"INSERT INTO \"{table}\" ({List(columns)}) VALUES {string.Join(",", rows)};";
            write.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    /// <summary>Reads both sides again and compares them value by value.</summary>
    private static long Same(SqliteConnection from, MySqlConnection into, string table, string[] columns)
    {
        using var one = from.CreateCommand();
        using var other = new MySqlCommand { Connection = into };
        // In the order of what SQLite knows each row by, which is the key or the hidden number written in that same order.
        string? key = NumberKey(from, table);
        one.CommandText = $"SELECT {List(columns)} FROM \"{table}\" ORDER BY rowid;";
        other.CommandText = $"SELECT {List(columns)} FROM \"{table}\" ORDER BY \"{key ?? "rowid"}\";";
        using var a = one.ExecuteReader();
        using var b = other.ExecuteReader();
        long rows = 0;
        while (true)
        {
            bool here = a.Read(), there = b.Read();
            if (here != there) throw new InvalidDataException($"{table} came out with another number of rows.");
            if (!here) return rows;
            rows++;
            for (int i = 0; i < columns.Length; i++)
                if (Shape(a.GetValue(i)) != Shape(b.GetValue(i)))
                    throw new InvalidDataException($"{table}.{columns[i]} came out different in row {rows}.");
        }
    }

    private static string Shape(object value) => value switch
    {
        DBNull => "NULL",
        byte[] bytes => "x" + Convert.ToHexString(bytes),
        double number => "=" + number.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        _ => "=" + Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture),
    };

    private static void Run(SqlConnection into, string sql)
    {
        using var command = into.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static List<string> Names(SqliteConnection from) => Ask(from, "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite\\_%' ESCAPE '\\' ORDER BY rowid;");
    private static List<string> Texts(SqliteConnection from, string which) => Ask(from, $"SELECT sql FROM sqlite_master WHERE {which} AND sql IS NOT NULL AND name NOT LIKE 'sqlite\\_%' ESCAPE '\\' ORDER BY rowid;");
    private static string[] Columns(SqliteConnection from, string table) => [.. Ask(from, $"SELECT name FROM pragma_table_info('{table}') ORDER BY cid;")];
    private static string? NumberKey(SqliteConnection from, string table)
        => Ask(from, $"SELECT name FROM pragma_table_info('{table}') WHERE pk > 0 AND type = 'INTEGER' AND (SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE pk > 0) = 1;").FirstOrDefault();
    private static string List(string[] columns) => string.Join(",", columns.Select(each => $"\"{each}\""));

    private static List<string> Ask(SqliteConnection from, string sql)
    {
        using var command = from.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        var said = new List<string>();
        while (reader.Read()) said.Add(reader.GetString(0));
        return said;
    }
}
