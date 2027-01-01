using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using MySqlConnector;

namespace Vulbis.Server.Tests;

/// <summary>
/// Runs the whole suite against MariaDB: with VULBIS_TEST_MARIADB="Server=...;User ID=...", each file the tests would
/// open is a database of its own there, named vt_ and a number, and gone when they end.
/// </summary>
internal static class MariaDbRun
{
    private static readonly Dictionary<string, string> Made = new();

#pragma warning disable CA2255 // It has to be there before the first connection of any test.
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Start()
    {
        string? server = Environment.GetEnvironmentVariable("VULBIS_TEST_MARIADB");
        if (string.IsNullOrEmpty(server)) return;
        SqlConnection.Redirected = text =>
        {
            if (MariaDb.Is(text)) return text;
            string file = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(text).DataSource;
            // One kept in memory is another each time, and the world is a file in MariaDB's servers too.
            if (file.Length == 0 || file == ":memory:" || Path.GetFileName(file) == "world.db") return text;
            lock (Made)
            {
                if (Made.TryGetValue(file, out var known)) return known;
                string name = "vt_" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(file + Environment.ProcessId)))[..16].ToLowerInvariant();
                using var connection = new MySqlConnection(server);
                connection.Open();
                using var create = new MySqlCommand($"CREATE DATABASE {name} CHARACTER SET utf8mb4 COLLATE utf8mb4_nopad_bin;", connection);
                create.ExecuteNonQuery();
                return Made[file] = new MySqlConnectionStringBuilder(server) { Database = name }.ConnectionString;
            }
        };
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            using var connection = new MySqlConnection(server);
            connection.Open();
            foreach (string each in Made.Values)
            {
                using var drop = new MySqlCommand($"DROP DATABASE {new MySqlConnectionStringBuilder(each).Database};", connection);
                drop.ExecuteNonQuery();
            }
        };
    }
}
