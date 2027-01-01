using System.Diagnostics;
using MySqlConnector;

namespace Vulbis.Server.Database;

/// <summary>Copies of the MariaDB databases, made and put back with MariaDB's own programs.</summary>
internal static class MariaDbCopies
{
    private const string Whole = "-- Dump completed";

    internal static IEnumerable<DatabaseBackups.Copy> Of(DatabaseSettings kept) =>
    [
        new("accounts.sql", file => Dump(kept, kept.AccountsDatabase, file)),
        new("players.sql", file => Dump(kept, kept.PlayersDatabase, file)),
    ];

    /// <summary>Everything as it was in one instant, with nobody made to wait for it.</summary>
    private static void Dump(DatabaseSettings kept, string database, string file)
    {
        using (var output = File.Create(file))
            Run("mariadb-dump", kept, ["--single-transaction", "--quick", "--triggers", "--hex-blob", "--no-tablespaces", database],
                process => process.StandardOutput.BaseStream.CopyTo(output));
        // The last line is only there when it got to the end.
        using var check = File.OpenRead(file);
        check.Seek(-Math.Min(check.Length, 200), SeekOrigin.End);
        if (!new StreamReader(check).ReadToEnd().Contains(Whole, StringComparison.Ordinal))
            throw new InvalidDataException($"The copy of {database} came out incomplete.");
    }

    /// <summary>Puts a set back. What the databases have now is gone, tables the copy does not know included.</summary>
    internal static void Restore(DatabaseSettings kept, string set)
    {
        var copies = new[] { (File: Path.Combine(set, "accounts.sql"), Database: kept.AccountsDatabase, Connection: kept.Accounts!),
                             (File: Path.Combine(set, "players.sql"), Database: kept.PlayersDatabase, Connection: kept.Players!) };
        foreach (var copy in copies)
            if (!File.Exists(copy.File)) throw new InvalidDataException($"There is no {Path.GetFileName(copy.File)} in {set}.");
        foreach (var copy in copies)
        {
            Empty(copy.Connection);
            Run("mariadb", kept, [copy.Database], process =>
            {
                using var input = File.OpenRead(copy.File);
                input.CopyTo(process.StandardInput.BaseStream);
                process.StandardInput.Close();
            });
        }
    }

    internal static List<string> Tables(MySqlConnection connection)
    {
        using var command = new MySqlCommand("SELECT TABLE_NAME FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() ORDER BY TABLE_NAME;", connection);
        using var reader = command.ExecuteReader();
        var tables = new List<string>();
        while (reader.Read()) tables.Add(reader.GetString(0));
        return tables;
    }

    internal static void Empty(string connectionString)
    {
        using var connection = MariaDb.NewConnection(connectionString);
        connection.Open();
        foreach (string table in Tables(connection))
        {
            using var drop = new MySqlCommand($"DROP TABLE \"{table}\";", connection);
            drop.ExecuteNonQuery();
        }
    }

    private static void Run(string program, DatabaseSettings kept, string[] arguments, Action<Process> talk)
    {
        var start = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardInput = true, RedirectStandardError = true, UseShellExecute = false };
        // First of all, or the owner's own settings would come in.
        start.ArgumentList.Add("--no-defaults");
        start.ArgumentList.Add(kept.Server.StartsWith('/') ? "--socket=" + kept.Server : "--host=" + kept.Server);
        if (!kept.Server.StartsWith('/')) start.ArgumentList.Add("--port=" + kept.Port);
        start.ArgumentList.Add("--user=" + kept.User);
        start.ArgumentList.Add("--default-character-set=utf8mb4");
        foreach (string each in arguments) start.ArgumentList.Add(each);
        // Not among the arguments, which any user of the machine can see.
        if (kept.Password.Length > 0) start.Environment["MYSQL_PWD"] = kept.Password;
        Process process;
        try { process = Process.Start(start)!; }
        catch (System.ComponentModel.Win32Exception) { throw new InvalidOperationException($"The program {program} is not installed: it comes with MariaDB's client (mariadb-client)."); }
        using (process)
        {
            var said = process.StandardError.ReadToEndAsync();
            try { talk(process); }
            catch (IOException) { } // It ended before its time, and says why.
            process.WaitForExit();
            if (process.ExitCode != 0) throw new InvalidOperationException($"{program} failed: {said.Result.Trim()}");
        }
    }
}
