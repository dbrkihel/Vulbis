using System.Text;
using Vulbis.Launcher;
using Vulbis.Server.Managers;
using Vulbis.Server.Network;

namespace Vulbis.Server;

/// <summary>
/// What the owner of a server does from the terminal, with the server running or not.
/// </summary>
/// <remarks>
/// A new server has no account at all, so nobody can come in with a password known beforehand. The first
/// administrator is made here, by whoever already commands the machine.
/// </remarks>
internal static partial class OwnerCommands
{
    private const string Usage = """
        Usage:
          vulbis account create <login> [--admin]    Creates an account. Asks for the password.
          vulbis account role <login> <role>         Changes a role: player, moderator, padawan, master or admin.
          vulbis backup <folder> [sets to keep]      Copies the databases and checks the copy. Keeps 7 sets.
          vulbis restore <set>                       Puts a copy back over what there is. The server has to be stopped.
          vulbis mariadb <server> [user]             Moves accounts and players to MariaDB, at its socket or its address.
                                                     Both databases have to exist, empty, and the server to be stopped.
          vulbis data <folder>                       Puts the data the importer made. The server has to be stopped.
          vulbis modules                             Says which modules are on.
          vulbis module <name> on|off                Turns one on or off. Restart the server after it.
          vulbis log [--essential|--all]             Shows the log live: as it is, only what matters, or packets too.
          vulbis domain <name> <certificate> <key>   Players come by this name, over HTTPS. Restart the server after it.
        """;

    private static readonly Dictionary<string, int> RoleNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["player"] = Roles.Jugador, ["moderator"] = Roles.Moderador, ["padawan"] = Roles.GameMasterPadawan,
        ["master"] = Roles.GameMaster, ["admin"] = Roles.Administrador,
    };

    /// <summary>Whether the arguments ask for one of these commands instead of starting the server.</summary>
    internal static bool Asked(string[] args) => args is ["account" or "backup" or "restore" or "mariadb" or "data" or "domain" or "modules" or "module" or "help" or "--help", ..];

    /// <summary>Runs the command and returns the exit code of the process.</summary>
    internal static int Run(string[] args, Func<string> readPassword, TextWriter output)
    {
        if (args[0] is "help" or "--help")
        {
            output.WriteLine(Usage);
            return 0;
        }
        if (args is ["data", var fresh]) return UpdateData(fresh, output);
        if (args is ["domain", var domain, var certificate, var key]) return SetDomain(domain, certificate, key, output);
        if (args is ["modules"]) return ServerModules.Tell(output);
        if (args is ["module", var module, "on" or "off"]) return ServerModules.Turn(module, args[2] == "on", output);
        if (args is ["mariadb", var where]) return UseMariaDb(where, "vulbis", readPassword, output);
        if (args is ["mariadb", var server, var user]) return UseMariaDb(server, user, readPassword, output);
        if (args is ["restore", var set]) return Restore(set, output);
        if (!DatabaseManager.AccountsExist)
        {
            output.WriteLine("The server has no databases yet: start it once and try again.");
            return 1;
        }
        switch (args)
        {
            case ["backup", var folder]: return BackUp(folder, keep: 7, output);
            case ["backup", var folder, var sets] when int.TryParse(sets, out int keep) && keep > 0:
                return BackUp(folder, keep, output);
            case ["account", "create", var login]: return Create(login, admin: false, readPassword, output);
            case ["account", "create", var login, "--admin"]: return Create(login, admin: true, readPassword, output);
            case ["account", "role", var login, var name] when RoleNames.TryGetValue(name, out int role):
                return SetRole(login, role, output);
            default:
                output.WriteLine(Usage);
                return 2;
        }
    }

    private static int UpdateData(string fresh, TextWriter output)
    {
        if (IsRunning())
        {
            output.WriteLine("The server is running: stop it first.");
            return 1;
        }
        try
        {
            var changed = GameDataUpdate.Apply(fresh, Paths.WorldDb, Path.GetDirectoryName(Paths.WorldZip)!);
            foreach (var (table, rows) in changed.Where(each => each.Value > 0)) output.WriteLine($"  {table}: {rows} row(s)");
            output.WriteLine("The new data is in place.");
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or DbException)
        {
            output.WriteLine($"Nothing was changed: {ex.Message}");
            return 1;
        }
    }

    /// <summary>The name players come by, the HTTPS address of the API and the chat's certificate, which go together.</summary>
    private static int SetDomain(string name, string certificate, string key, TextWriter output)
    {
        try
        {
            if (Uri.CheckHostName(name) != UriHostNameType.Dns || !name.Contains('.'))
                throw new InvalidDataException($"'{name}' is not a domain name.");
            using var signed = ChatCertificate.Read(certificate, key).Certificate;
            if (!signed.MatchesHostname(name)) throw new InvalidDataException($"that certificate is not for {name}.");
            if (signed.NotAfter < DateTime.Now) throw new InvalidDataException($"that certificate expired on {signed.NotAfter:yyyy-MM-dd}.");

            var settings = ServerSettings.Load();
            (settings.PublicAddress, settings.PublicApiUrl) = (name, $"https://{name}");
            (settings.ChatCertificate, settings.ChatCertificateKey) = (Path.GetFullPath(certificate), Path.GetFullPath(key));
            settings.Save();
            output.WriteLine($"Players come by {name}. Restart the server to apply it.");
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException
                                       or System.Security.Cryptography.CryptographicException)
        {
            output.WriteLine($"Nothing was changed: {ex.Message}");
            return 1;
        }
    }

    private static bool IsRunning()
    {
        using var probe = new System.Net.Sockets.TcpClient();
        try { probe.Connect(System.Net.IPAddress.Loopback, ClientPorts.Game); }
        catch (System.Net.Sockets.SocketException) { return false; }
        return true;
    }

    private static int BackUp(string folder, int keep, TextWriter output)
    {
        try
        {
            var made = DatabaseBackups.CreateAll(folder, keep);
            output.WriteLine($"Backup created and checked: {made.Directory}");
            return 0;
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            output.WriteLine($"The backup failed: {ex.Message}");
            return 1;
        }
    }

    private static int Create(string login, bool admin, Func<string> readPassword, TextWriter output)
    {
        if (!DatabaseManager.RegisterNewAccount(login, readPassword(), login, "", out string error))
        {
            output.WriteLine(error);
            return 1;
        }
        output.WriteLine($"Account {login} created.");
        return admin ? SetRole(login, Roles.Administrador, output) : 0;
    }

    private static int SetRole(string login, int role, TextWriter output)
    {
        if (!DatabaseManager.SetAccountRole(login, role, out _))
        {
            output.WriteLine($"There is no account called {login}.");
            return 1;
        }
        output.WriteLine($"{login} is now {Roles.Nombre(role)}.");
        return 0;
    }

    /// <summary>The password typed without showing it, or the first line of the input when it comes from a script.</summary>
    internal static string ReadPassword()
    {
        if (Console.IsInputRedirected) return Console.ReadLine() ?? "";
        Console.Write("Password: ");
        var typed = new StringBuilder();
        while (Console.ReadKey(intercept: true) is { Key: not ConsoleKey.Enter } key)
        {
            if (key.Key == ConsoleKey.Backspace) { if (typed.Length > 0) typed.Length--; }
            else if (!char.IsControl(key.KeyChar)) typed.Append(key.KeyChar);
        }
        Console.WriteLine();
        return typed.ToString();
    }
}
