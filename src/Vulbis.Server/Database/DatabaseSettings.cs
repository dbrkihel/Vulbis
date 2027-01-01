using MySqlConnector;

namespace Vulbis.Server.Database;

/// <summary>
/// Where the accounts and the players are kept: MariaDB, or, while no server is named, two SQLite files in data/. The
/// world is always a file: it is only read, and is made again from the game's data.
/// </summary>
public sealed class DatabaseSettings
{
    /// <summary>The MariaDB server: its socket (/run/mysqld/mysqld.sock) or its name or address. Empty, SQLite.</summary>
    public string Server { get; set; } = "";
    public int Port { get; set; } = 3306;
    public string User { get; set; } = "vulbis";

    /// <summary>Empty over the socket, where MariaDB knows the user by the account of the system that asks.</summary>
    public string Password { get; set; } = "";
    public string AccountsDatabase { get; set; } = "vulbis_accounts";
    public string PlayersDatabase { get; set; } = "vulbis_players";

    internal bool IsMariaDb => Server.Length > 0;
    internal string? Accounts => To(AccountsDatabase);
    internal string? Players => To(PlayersDatabase);

    private string? To(string database)
    {
        if (!IsMariaDb) return null;
        var text = new MySqlConnectionStringBuilder { Server = Server, UserID = User, Password = Password, Database = database };
        if (Server.StartsWith('/')) text.ConnectionProtocol = MySqlConnectionProtocol.UnixSocket;
        else text.Port = checked((uint)Port);
        return text.ConnectionString;
    }
}
