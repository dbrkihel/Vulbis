using System;
using System.IO;
using Vulbis.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Vulbis.Server.Tests;

public sealed class SqliteConnectionsTests
{
    /// <summary>A setting made on one connection says nothing of the next: every one opened has to have it.</summary>
    [Fact]
    public void Every_connection_leaves_the_disk_to_the_checkpoints_and_waits_its_turn()
    {
        SqliteConnections.Configure();
        SqliteConnections.Configure();
        string path = Path.Combine(Path.GetTempPath(), $"vulbis-connections-{Guid.NewGuid():N}.db");
        try
        {
            for (int opened = 0; opened < 3; opened++)
            {
                using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
                connection.Open();
                Assert.Equal(1L, Ask(connection, "PRAGMA synchronous;"));
                Assert.Equal(5000L, Ask(connection, "PRAGMA busy_timeout;"));
            }
        }
        finally { File.Delete(path); }
    }

    private static object? Ask(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }
}
