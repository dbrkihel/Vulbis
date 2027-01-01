namespace Vulbis.Server.Database;

/// <summary>What a database says of its own tables.</summary>
internal static class SqlSchema
{
    /// <summary>A query with every column (p.name) of every table (m.name), open to one more condition.</summary>
    internal static string Columns(SqlConnection connection) => connection.IsMariaDb
        ? "SELECT m.name, p.name FROM (SELECT DISTINCT TABLE_NAME AS name FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE()) m " +
          "JOIN (SELECT TABLE_NAME AS owner, COLUMN_NAME AS name FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE()) p ON p.owner = m.name WHERE 1 = 1"
        : "SELECT m.name, p.name FROM sqlite_master m JOIN pragma_table_info(m.name) p WHERE m.type = 'table' AND m.name NOT LIKE 'sqlite\\_%' ESCAPE '\\'";
}
