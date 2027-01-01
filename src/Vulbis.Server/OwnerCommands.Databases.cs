using Vulbis.Launcher;

namespace Vulbis.Server;

internal static partial class OwnerCommands
{
    private static bool IsExpected(Exception ex)
        => ex is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException or NotSupportedException or DbException;

    /// <summary>Puts a set back, in the databases this server uses now.</summary>
    private static int Restore(string set, TextWriter output)
    {
        if (IsRunning())
        {
            output.WriteLine("The server is running: stop it first.");
            return 1;
        }
        try
        {
            var kept = ServerSettings.Current.Database;
            if (kept.IsMariaDb) MariaDbCopies.Restore(kept, set);
            else PlayersDatabase.Restore(set);
            output.WriteLine($"The copy is in place: {set}");
            return 0;
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            output.WriteLine($"The copy could not be put back: {ex.Message}");
            return 1;
        }
    }

    /// <summary>
    /// From SQLite's files to MariaDB. The files stay, in a folder of their own, and the settings only change once every
    /// row is there and has been compared.
    /// </summary>
    private static int UseMariaDb(string server, string user, Func<string> readPassword, TextWriter output)
    {
        var settings = ServerSettings.Load();
        if (settings.Database.IsMariaDb)
        {
            output.WriteLine($"This server already uses MariaDB, at {settings.Database.Server}.");
            return 0;
        }
        if (IsRunning())
        {
            output.WriteLine("The server is running: stop it first.");
            return 1;
        }
        try
        {
            var kept = new DatabaseSettings { AccountsDatabase = settings.Database.AccountsDatabase, PlayersDatabase = settings.Database.PlayersDatabase,
                                              Server = server, User = user, Password = server.StartsWith('/') ? "" : readPassword() };
            PlayersDatabase.TakeOutOfTheWorld(Paths.WorldDb, Paths.PlayersDb);
            string[] files = [Paths.AuthDb, Paths.PlayersDb];
            if (files.All(File.Exists))
            {
                foreach (var (table, rows) in MoveToMariaDb.Move(Paths.AuthDb, Paths.PlayersDb, kept).Where(each => each.Value > 0))
                    output.WriteLine($"  {table}: {rows} row(s)");
            }
            else MariaDb.WaitFor(kept);

            ServerSettings.SetDatabase(Paths.ServerSettingsFile, kept);
            string aside = Path.Combine(Path.GetDirectoryName(Paths.WorldDb)!, "sqlite-before-mariadb");
            foreach (string file in files.SelectMany(file => new[] { file, file + "-wal", file + "-shm" }).Where(File.Exists))
            {
                Directory.CreateDirectory(aside);
                File.Move(file, Path.Combine(aside, Path.GetFileName(file)), overwrite: true);
            }
            output.WriteLine("Accounts and players are kept in MariaDB now." + (Directory.Exists(aside) ? $" The old files are in {aside}." : ""));
            return 0;
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            output.WriteLine($"Nothing was changed: {ex.Message}");
            return 1;
        }
    }
}
