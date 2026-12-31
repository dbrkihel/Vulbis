using System.Text;
using Vulbis.Launcher;
using Vulbis.Server.Managers;

namespace Vulbis.Server;

/// <summary>
/// What the owner of a server does with its accounts from the terminal: <c>vulbis account ...</c>.
/// </summary>
/// <remarks>
/// A new server has no account at all, so nobody can come in with a password known beforehand. The first
/// administrator is made here, by whoever already commands the machine.
/// </remarks>
internal static class AccountCommands
{
    private const string Usage = """
        Usage:
          vulbis account create <login> [--admin]    Creates an account. Asks for the password.
          vulbis account role <login> <role>         Changes a role: player, moderator, padawan, master or admin.
        """;

    private static readonly Dictionary<string, int> RoleNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["player"] = Roles.Jugador, ["moderator"] = Roles.Moderador, ["padawan"] = Roles.GameMasterPadawan,
        ["master"] = Roles.GameMaster, ["admin"] = Roles.Administrador,
    };

    /// <summary>Whether the arguments ask for one of these commands instead of starting the server.</summary>
    internal static bool Asked(string[] args) => args is ["account", ..];

    /// <summary>Runs the command and returns the exit code of the process.</summary>
    internal static int Run(string[] args, Func<string> readPassword, TextWriter output)
    {
        if (!File.Exists(Paths.AuthDb))
        {
            output.WriteLine("There are no accounts yet: start the server once and try again.");
            return 1;
        }
        switch (args)
        {
            case [_, "create", var login]: return Create(login, admin: false, readPassword, output);
            case [_, "create", var login, "--admin"]: return Create(login, admin: true, readPassword, output);
            case [_, "role", var login, var name] when RoleNames.TryGetValue(name, out int role):
                return SetRole(login, role, output);
            default:
                output.WriteLine(Usage);
                return 2;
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
