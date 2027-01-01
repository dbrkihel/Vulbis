using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
using System.Globalization;
using MySqlConnector;

namespace Vulbis.Server.Database;

/// <summary>Runs a command written in SQLite's words on MariaDB: one statement after another, as SQLite does.</summary>
internal static class MariaDb
{
    /// <summary>
    /// How each connection works. Quotes and || as in SQLite and in the standard; a zero is a zero, not "the next number";
    /// an UPDATE reads every column as it was before; and a transaction, which has the turn to write for itself
    /// (<see cref="WriteTurn"/>), always reads what is there now.
    /// </summary>
    private const string Setup =
        "SET SESSION sql_mode = 'STRICT_ALL_TABLES,ANSI_QUOTES,PIPES_AS_CONCAT,NO_AUTO_VALUE_ON_ZERO,SIMULTANEOUS_ASSIGNMENT," +
        "NO_ENGINE_SUBSTITUTION,ERROR_FOR_DIVISION_BY_ZERO,NO_BACKSLASH_ESCAPES', " +
        "SESSION lock_wait_timeout = 30; SET SESSION TRANSACTION ISOLATION LEVEL READ COMMITTED;";

    /// <summary>Texts already put in MariaDB's words. Some carry numbers inside, so it is emptied when it grows too much.</summary>
    private static readonly ConcurrentDictionary<string, IReadOnlyList<MariaDbStatement>> Known = new();
    private const int MostKnown = 8192;

    private static readonly ConcurrentDictionary<string, MySqlDataSource> Sources = new();

    internal static bool Is(string connectionString) => connectionString.StartsWith("Server=", StringComparison.OrdinalIgnoreCase);

    internal static MySqlConnection NewConnection(string connectionString)
        => Sources.GetOrAdd(connectionString, text =>
        {
            var options = new MySqlConnectionStringBuilder(text)
            {
                // Its settings last as long as the connection: they are not sent again each time one is taken.
                ConnectionReset = false, ConnectionIdlePingTime = 5,
                // It goes with NO_BACKSLASH_ESCAPES in the setup: values are written into the text as that mode reads them.
                NoBackslashEscapes = true,
                UseAffectedRows = false, IgnoreCommandTransaction = true, AllowPublicKeyRetrieval = true,
                MaximumPoolSize = 100, CharacterSet = "utf8mb4", TreatTinyAsBoolean = false,
            };
            var builder = new MySqlDataSourceBuilder(options.ConnectionString);
            builder.UseConnectionOpenedCallback((context, _) =>
            {
                if ((context.Conditions & MySqlConnectionOpenedConditions.New) == 0) return default;
                using var command = new MySqlCommand(Setup, context.Connection);
                command.ExecuteNonQuery();
                return default;
            });
            return builder.Build();
        }).CreateConnection();

    /// <summary>MariaDB may still be starting, as after the machine does.</summary>
    internal static void WaitFor(DatabaseSettings kept)
    {
        for (long until = Environment.TickCount64 + 60_000; ; Thread.Sleep(1000))
        {
            try
            {
                foreach (string? each in new[] { kept.Accounts, kept.Players })
                {
                    using var connection = NewConnection(each!);
                    connection.Open();
                }
                Console.WriteLine($"[MariaDB] Accounts and players are in {kept.Server}: {kept.AccountsDatabase} and {kept.PlayersDatabase}.");
                return;
            }
            catch (MySqlException notYet) when (notYet.ErrorCode == MySqlErrorCode.UnableToConnectToHost && Environment.TickCount64 < until) { }
            catch (MySqlException refused)
            {
                throw new InvalidOperationException($"MariaDB at {kept.Server} does not let {kept.User} in: {refused.Message} " +
                                                    "See \"Database\" in config/server_settings.json.", refused);
            }
        }
    }

    internal static IReadOnlyList<MariaDbStatement> Translate(string text)
    {
        if (Known.TryGetValue(text, out var known)) return known;
        if (Known.Count >= MostKnown) Known.Clear();
        return Known[text] = MariaDbTranslator.Translate(text);
    }

    /// <param name="results">Where the rows go, or null when nobody asked for them.</param>
    /// <param name="affected">The rows written, or -1 when nothing writes.</param>
    internal static void Run(SqlCommand command, List<SqlRows>? results, out int affected)
    {
        affected = -1;
        if (command.Connection.State != ConnectionState.Open) throw new InvalidOperationException("The connection is not open.");
        var statements = Translate(command.CommandText);
        using var turn = statements.Any(each => each.Writes) ? command.Connection.TakeTurn() : null;
        foreach (var statement in statements)
        {
            int written = RunOne(command, statement, results);
            if (written >= 0) affected = Math.Max(affected, 0) + written;
        }
    }

    private static int RunOne(SqlCommand command, MariaDbStatement statement, List<SqlRows>? results)
    {
        var connection = command.Connection;
        switch (statement.Kind)
        {
            case MariaDbKind.Nothing: return -1;
            case MariaDbKind.LastInsertedId:
                results?.Add(new SqlRows(["last_insert_rowid()"], [[connection.LastInsertedId]]));
                return -1;
            case MariaDbKind.Schema:
                RunSchema(connection, statement);
                return -1;
            case MariaDbKind.UpdateOrInsert:
                // The row that is there changes if it meets the condition; one that is not is written. When it is there and
                // does not meet it, its key is taken and nothing happens, which is what SQLite does.
                int changed = Execute(command, statement.Sql, null, out _);
                if (changed > 0) return changed;
                try { return Execute(command, statement.Otherwise!, null, out _); }
                catch (MySqlException taken) when (taken.ErrorCode == MySqlErrorCode.DuplicateKeyEntry) { return 0; }
        }
        int count = Execute(command, statement.Sql, results, out long id);
        if (id != 0) connection.LastInsertedId = id;
        // MariaDB counts two for a row that was there and is written again.
        return statement.Kind == MariaDbKind.Replaces && statement.Rows > 0 ? Math.Min(count, statement.Rows) : count;
    }

    private static int Execute(SqlCommand command, string sql, List<SqlRows>? results, out long id)
    {
        using var inner = new MySqlCommand(sql, command.Connection.Maria) { CommandTimeout = command.CommandTimeout };
        foreach (SqlParameter each in command.Parameters)
            inner.Parameters.AddWithValue("@" + each.ParameterName.TrimStart('$', '@', ':'), ToMaria(each));
        if (results == null)
        {
            int count = inner.ExecuteNonQuery();
            id = inner.LastInsertedId;
            return count;
        }
        using var reader = inner.ExecuteReader();
        if (reader.FieldCount > 0)
        {
            var names = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
            var rows = new List<object[]>();
            while (reader.Read())
            {
                var row = new object[names.Length];
                for (int i = 0; i < row.Length; i++) row[i] = FromMaria(reader.GetValue(i));
                rows.Add(row);
            }
            results.Add(new SqlRows(names, rows));
        }
        reader.Close();
        id = inner.LastInsertedId;
        return reader.RecordsAffected;
    }

    private static object ToMaria(SqlParameter parameter) => parameter.Value switch
    {
        null => throw new InvalidOperationException($"Value must be set for {parameter.ParameterName}."),
        bool yes => yes ? 1L : 0L,
        Enum number => Convert.ToInt64(number, CultureInfo.InvariantCulture),
        ulong number => unchecked((long)number),
        char letter => letter.ToString(),
        Guid id => id.ToString().ToUpperInvariant(),
        DateTimeOffset moment => moment.ToString(@"yyyy\-MM\-dd HH\:mm\:ss.FFFFFFFzzz", CultureInfo.InvariantCulture),
        DateTime moment => moment.ToString(@"yyyy\-MM\-dd HH\:mm\:ss.FFFFFFF", CultureInfo.InvariantCulture),
        var value => value,
    };

    /// <summary>The four shapes SQLite has: whole number, number, text and bytes.</summary>
    private static object FromMaria(object value) => value switch
    {
        DBNull or long or string or double or byte[] => value,
        decimal number => number == decimal.Truncate(number) && Math.Abs(number) < long.MaxValue ? (object)(long)number : (double)number,
        float number => (double)number,
        bool yes => yes ? 1L : 0L,
        ulong number => unchecked((long)number),
        sbyte or byte or short or ushort or int or uint => Convert.ToInt64(value, CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture)!,
    };

    /// <summary>
    /// A change to the tables. MariaDB ends the transaction in progress when it meets one, so it goes through a
    /// connection of its own whenever there is one.
    /// </summary>
    private static void RunSchema(SqlConnection connection, MariaDbStatement statement)
    {
        if (connection.Active == null) { RunSchema(connection.Maria, statement); return; }
        using var apart = NewConnection(connection.ConnectionString);
        apart.Open();
        RunSchema(apart, statement);
    }

    private static void RunSchema(MySqlConnection connection, MariaDbStatement statement)
    {
        if (statement.Indexed is { } indexed) ShortenTexts(connection, indexed.Table, indexed.Columns);
        using var command = new MySqlCommand(statement.Sql, connection);
        command.ExecuteNonQuery();
    }

    /// <summary>MariaDB does not index a text without a limit, so one that enters an index gets it.</summary>
    private static void ShortenTexts(MySqlConnection connection, string table, IReadOnlyList<string> columns)
    {
        var changes = new List<string>();
        using (var look = new MySqlCommand("SELECT COLUMN_NAME, IS_NULLABLE, COLUMN_DEFAULT FROM information_schema.COLUMNS " +
                                           "WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @table AND DATA_TYPE = 'longtext';", connection))
        {
            look.Parameters.AddWithValue("@table", table);
            using var reader = look.ExecuteReader();
            while (reader.Read())
            {
                string name = reader.GetString(0);
                if (!columns.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
                changes.Add($"MODIFY \"{name}\" {MariaDbTranslator.KeyText}{(reader.GetString(1) == "NO" ? " NOT NULL" : "")}" +
                            $"{(reader.IsDBNull(2) || reader.GetString(2) == "NULL" ? "" : $" DEFAULT {reader.GetString(2)}")}");
            }
        }
        if (changes.Count == 0) return;
        using var command = new MySqlCommand($"ALTER TABLE \"{table}\" {string.Join(", ", changes)};", connection);
        command.ExecuteNonQuery();
    }
}
