using Vulbis.Protocol.Game.Wire;

namespace Vulbis.Server.Database.Migrations;

internal static class ShortcutRowsMigration
{
    internal const string Name = "20261130-typed-general-shortcuts";

    internal static bool Apply(SqlConnection db)
    {
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        Execute("CREATE TABLE IF NOT EXISTS VulbisMigrations (Name TEXT PRIMARY KEY, AppliedAt TEXT NOT NULL);");
        cmd.Parameters.AddWithValue("$name", Name);
        cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString(@"yyyy\-MM\-dd\THH\:mm\:ss.fff\Z", System.Globalization.CultureInfo.InvariantCulture));
        cmd.CommandText = "SELECT 1 FROM VulbisMigrations WHERE Name = $name;";
        if (cmd.ExecuteScalar() != null)
        {
            tx.Commit();
            return false;
        }

        cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'CharacterItemShortcuts';";
        bool legacy = cmd.ExecuteScalar() != null;
        if (legacy) Execute("ALTER TABLE CharacterItemShortcuts RENAME TO LegacyCharacterItemShortcuts;");
        Execute(ShortcutRows.CreateTable);
        if (legacy)
        {
            cmd.CommandText = "SELECT CharacterId, Slot, Shortcut FROM LegacyCharacterItemShortcuts ORDER BY CharacterId, Slot;";
            using (var rows = cmd.ExecuteReader())
                while (rows.Read())
                {
                    long character = rows.GetInt64(0), slot = rows.GetInt64(1);
                    try
                    {
                        var shortcut = ShortcutStorageCodec.Decode((byte[])rows.GetValue(2));
                        if (shortcut.SlotId != slot) throw new InvalidDataException($"Payload declares slot {shortcut.SlotId}.");
                        ShortcutRows.Put(db, tx, character, shortcut);
                    }
                    catch (Exception ex)
                    {
                        throw new InvalidDataException($"Cannot migrate shortcut for character {character}, slot {slot}: {ex.Message}", ex);
                    }
                }

            cmd.CommandText = "SELECT (SELECT count(*) FROM CharacterItemShortcuts) = (SELECT count(*) FROM LegacyCharacterItemShortcuts);";
            if ((long)cmd.ExecuteScalar()! != 1) throw new InvalidDataException("Shortcut migration row count mismatch.");
            Execute("DROP TABLE LegacyCharacterItemShortcuts;");
        }
        Execute("INSERT INTO VulbisMigrations (Name, AppliedAt) VALUES ($name, $now);");
        tx.Commit();
        return true;

        void Execute(string sql) { cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
    }
}
