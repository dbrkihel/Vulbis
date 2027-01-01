using Xunit;

namespace Vulbis.Server.Tests;

/// <summary>What SQLite does and MariaDB is made to do too. Runs on one or the other (see <see cref="MariaDbRun"/>).</summary>
public sealed class MariaDbTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".db");
    private readonly SqlConnection _db;

    public MariaDbTests()
    {
        _db = Open();
        Run("""
            CREATE TABLE IF NOT EXISTS Bags (Id INTEGER PRIMARY KEY AUTOINCREMENT, Owner INTEGER NOT NULL, Name TEXT NOT NULL UNIQUE, Kamas INTEGER NOT NULL DEFAULT 0, Note TEXT);
            CREATE TABLE IF NOT EXISTS Friends (A INTEGER NOT NULL, B INTEGER NOT NULL, Kind TEXT NOT NULL, PRIMARY KEY (A, B));
            CREATE TABLE IF NOT EXISTS Bids (Id INTEGER PRIMARY KEY, Account INTEGER NOT NULL, Status TEXT NOT NULL);
            CREATE UNIQUE INDEX IF NOT EXISTS OneActive ON Bids(Account) WHERE Status = 'ACTIVE';
            """);
    }

    private SqlConnection Open()
    {
        var connection = new SqlConnection($"Data Source={_file}");
        connection.Open();
        return connection;
    }

    private SqlCommand Command(string sql, params object?[] values)
    {
        var command = _db.CreateCommand();
        command.CommandText = sql;
        for (int i = 0; i < values.Length; i++) command.Parameters.AddWithValue("$" + (char)('a' + i), values[i]);
        return command;
    }

    private int Run(string sql, params object?[] values) { using var command = Command(sql, values); return command.ExecuteNonQuery(); }
    private object? Ask(string sql, params object?[] values) { using var command = Command(sql, values); return command.ExecuteScalar(); }

    [Theory]
    [InlineData("""it's "quoted" \ and \\ twice \' ; -- $a @a""")]
    [InlineData("Ação çãõ ñ 龍 🐉")]
    [InlineData("  spaces at both ends  ")]
    [InlineData("\\'); DROP TABLE Bags; -- ")]
    [InlineData("line\r\nbreak\0zero")]
    public void A_text_comes_back_as_it_went(string text)
    {
        Run("INSERT INTO Bags (Owner, Name, Note) VALUES (1, 'x', $a);", text);
        Assert.Equal(text, Ask("SELECT Note FROM Bags WHERE Note = $a;", text));
    }

    [Fact]
    public void Texts_are_told_apart_by_case_accent_and_spaces()
    {
        Assert.Equal(4, Run("INSERT INTO Bags (Owner, Name) VALUES (1, 'Joao'), (1, 'joao'), (1, 'João'), (1, 'Joao ');"));
        Assert.Equal(1L, Ask("SELECT COUNT(*) FROM Bags WHERE Name = 'Joao';"));
        Assert.Equal(2L, Ask("SELECT COUNT(*) FROM Bags WHERE LOWER(Name) = LOWER('JOAO');"));
    }

    [Fact]
    public void Numbers_come_back_as_SQLite_gives_them()
    {
        Assert.Null(Ask("SELECT Id FROM Bags;"));
        Assert.Equal(1L, Ask("INSERT INTO Bags (Owner, Name, Kamas) VALUES (7, 'one', 9000000000); SELECT last_insert_rowid();"));
        Assert.Equal(2L, Ask("INSERT INTO Bags (Owner, Name, Kamas) VALUES (7, 'two', 1); SELECT last_insert_rowid();"));
        Assert.Equal(9000000001L, Ask("SELECT SUM(Kamas) FROM Bags WHERE Owner = $a;", 7));
        Assert.Equal(1L, Ask("SELECT EXISTS(SELECT 1 FROM Bags WHERE Name = 'one');"));
        Assert.Equal(DBNull.Value, Ask("SELECT Note FROM Bags WHERE Id = 1;"));
        Assert.Equal(5L, Ask("SELECT MAX(3, 5);"));
        // A number that was given is never given again.
        Run("DELETE FROM Bags WHERE Id = 2;");
        Assert.Equal(3L, Ask("INSERT INTO Bags (Owner, Name) VALUES (7, 'three'); SELECT last_insert_rowid();"));
    }

    [Fact]
    public void A_row_that_is_there_is_written_over_or_left()
    {
        Assert.Equal(1, Run("INSERT INTO Friends (A, B, Kind) VALUES (1, 2, 'friend');"));
        Assert.Equal(0, Run("INSERT OR IGNORE INTO Friends (A, B, Kind) VALUES (1, 2, 'enemy');"));
        Assert.Equal(0, Run("INSERT INTO Friends (A, B, Kind) VALUES (1, 2, 'enemy') ON CONFLICT (A, B) DO NOTHING;"));
        Assert.Equal("friend", Ask("SELECT Kind FROM Friends;"));
        Assert.Equal(1, Run("INSERT INTO Friends (A, B, Kind) VALUES (1, 2, 'enemy') ON CONFLICT (A, B) DO UPDATE SET Kind = excluded.Kind;"));
        Assert.Equal("enemy", Ask("SELECT Kind FROM Friends;"));
        Assert.Equal(1, Run("INSERT OR REPLACE INTO Friends (A, B, Kind) VALUES (1, 2, 'none');"));
        Assert.Equal(1L, Ask("SELECT COUNT(*) FROM Friends;"));
    }

    /// <summary>A purse with a limit: what goes over it is not written, and the answer says so.</summary>
    [Fact]
    public void A_condition_decides_whether_the_row_changes()
    {
        const string put = "INSERT INTO Friends (A, B, Kind) VALUES ($a, $b, 'x') ON CONFLICT (A, B) DO UPDATE SET Kind = Kind || excluded.Kind WHERE LENGTH(Kind) < 3;";
        Assert.Equal(1, Run(put, 1, 1));
        Assert.Equal(1, Run(put, 1, 1));
        Assert.Equal(1, Run(put, 1, 1));
        Assert.Equal(0, Run(put, 1, 1));
        Assert.Equal("xxx", Ask("SELECT Kind FROM Friends;"));
    }

    [Fact]
    public void An_update_reads_every_column_as_it_was()
    {
        Run("INSERT INTO Friends (A, B, Kind) VALUES (1, 2, 'x');");
        Assert.Equal(1, Run("UPDATE Friends SET A = B, B = A;"));
        Assert.Equal(1L, Ask("SELECT COUNT(*) FROM Friends WHERE A = 2 AND B = 1;"));
        // The same values count as written.
        Assert.Equal(1, Run("UPDATE Friends SET Kind = 'x';"));
    }

    [Fact]
    public void A_rule_for_some_rows_leaves_the_rest_alone()
    {
        Run("INSERT INTO Bids (Account, Status) VALUES (1, 'ACTIVE'), (1, 'DONE'), (1, 'DONE'), (2, 'ACTIVE');");
        var taken = Assert.ThrowsAny<DbException>(() => Run("INSERT INTO Bids (Account, Status) VALUES (1, 'ACTIVE');"));
        Assert.True(SqlErrors.IsConstraint(taken));
        Assert.Equal(1, Run("UPDATE Bids SET Status = 'DONE' WHERE Account = 1 AND Status = 'ACTIVE';"));
        Assert.Equal(1, Run("INSERT INTO Bids (Account, Status) VALUES (1, 'ACTIVE');"));
    }

    [Fact]
    public void The_order_of_arrival_is_kept()
    {
        foreach (int each in new[] { 9, 3, 7 }) Run("INSERT INTO Friends (A, B, Kind) VALUES (1, $a, 'x');", each);
        using var command = Command("SELECT B FROM Friends ORDER BY rowid;");
        using var reader = command.ExecuteReader();
        var order = new List<long>();
        // Another command runs while the rows are gone through.
        while (reader.Read()) { order.Add(reader.GetInt64(0)); Run("UPDATE Friends SET Kind = 'y' WHERE B = $a;", reader.GetInt32(0)); }
        Assert.Equal([9, 3, 7], order);
        using var all = Command("SELECT * FROM Friends;");
        using var shown = all.ExecuteReader();
        Assert.Equal(3, shown.FieldCount);
    }

    [Fact]
    public void A_transaction_that_does_not_end_leaves_nothing()
    {
        using (var transaction = _db.BeginTransaction())
        {
            using var write = Command("INSERT INTO Friends (A, B, Kind) VALUES (1, 1, 'x');");
            write.Transaction = transaction;
            write.ExecuteNonQuery();
        }
        Assert.Equal(0L, Ask("SELECT COUNT(*) FROM Friends;"));
    }

    [Fact]
    public void A_command_belongs_to_the_transaction_of_its_connection()
    {
        using var before = Command("INSERT INTO Friends (A, B, Kind) VALUES (1, 1, 'x');");
        using (_db.BeginTransaction())
        {
            before.ExecuteNonQuery();
            Run("INSERT INTO Friends (A, B, Kind) VALUES (2, 2, 'x');");
        }
        Assert.Equal(0L, Ask("SELECT COUNT(*) FROM Friends;"));
        using (var transaction = _db.BeginTransaction()) { before.ExecuteNonQuery(); transaction.Commit(); }
        Assert.Equal(1L, Ask("SELECT COUNT(*) FROM Friends;"));
    }

    [Fact]
    public void Json_is_read_and_changed_inside_the_row()
    {
        Run("INSERT INTO Bags (Owner, Name, Note) VALUES (1, 'x', $a);", """{"Hash":"AB\"c","Level":7,"Spells":{"1":2}}""");
        Assert.Equal(1L, Ask("SELECT COUNT(*) FROM Bags WHERE json_valid(Note) AND json_extract(Note, '$.Hash') = $a AND json_extract(Note, '$.Level') = $b;", "AB\"c", 7));
        Assert.Equal(1, Run("UPDATE Bags SET Note = json_set(Note, '$.Spells', json('{}'), '$.Hash', $a);", "new"));
        using var note = System.Text.Json.JsonDocument.Parse((string)Ask("SELECT Note FROM Bags;")!);
        Assert.Equal("{}", note.RootElement.GetProperty("Spells").GetRawText());
        Assert.Equal("new", note.RootElement.GetProperty("Hash").GetString());
        Assert.Equal(7, note.RootElement.GetProperty("Level").GetInt32());
    }

    [Fact]
    public void A_change_that_would_repeat_a_key_is_left_out()
    {
        Run("INSERT INTO Friends (A, B, Kind) VALUES (1, 1, 'x'), (2, 1, 'x'), (3, 2, 'x');");
        Run("UPDATE OR IGNORE Friends SET A = 1 WHERE A = 2;");
        Run("UPDATE OR IGNORE Friends SET A = 1 WHERE A = 3;");
        Assert.Equal(2L, Ask("SELECT COUNT(*) FROM Friends WHERE A = 1;"));
        Assert.Equal(1L, Ask("SELECT COUNT(*) FROM Friends WHERE A = 2;"));
    }

    [Theory]
    [InlineData(5, 20, true, 15L)]
    [InlineData(20, 20, true, null)]
    [InlineData(21, 20, false, 20L)]
    [InlineData(5, 19, false, 20L)]
    public void Tokens_pay_for_an_item_or_nothing_changes(int price, int expected, bool bought, object? left)
    {
        Run("CREATE TABLE CharacterItems (Id INTEGER PRIMARY KEY AUTOINCREMENT, CharacterId INTEGER NOT NULL, Uid INTEGER NOT NULL UNIQUE, Gid INTEGER NOT NULL, Quantity INTEGER NOT NULL, Position INTEGER NOT NULL, Effects TEXT);");
        Run("INSERT INTO CharacterItems (CharacterId, Uid, Gid, Quantity, Position) VALUES (7, 100, 30, 20, 63);");
        Assert.Equal(bought, DatabaseManager.BuyWithTokens(_db, 7, 101, 44, 2, "[]", 100, 30, price, expected));
        Assert.Equal(left, Ask("SELECT Quantity FROM CharacterItems WHERE Uid = 100;"));
        Assert.Equal(bought ? 2L : null, Ask("SELECT Quantity FROM CharacterItems WHERE Uid = 101 AND Gid = 44 AND CharacterId = 7;"));
    }

    /// <summary>Many at once take from the same purse, each reading what there is and then writing what is left.</summary>
    [Fact]
    public void Nobody_spends_the_same_kamas_twice()
    {
        Run("INSERT INTO Bags (Id, Owner, Name, Kamas) VALUES (1, 1, 'purse', 100);");
        int paid = 0;
        Parallel.For(0, 200, new ParallelOptions { MaxDegreeOfParallelism = 16 }, _ =>
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction();
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT Kamas FROM Bags WHERE Id = 1;";
            long there = (long)command.ExecuteScalar()!;
            if (there == 0) return;
            command.CommandText = "UPDATE Bags SET Kamas = $left WHERE Id = 1;";
            command.Parameters.AddWithValue("$left", there - 1);
            command.ExecuteNonQuery();
            transaction.Commit();
            Interlocked.Increment(ref paid);
        });
        Assert.Equal(100, paid);
        Assert.Equal(0L, Ask("SELECT Kamas FROM Bags;"));
    }

    [Fact]
    public void What_has_no_same_words_is_refused_and_not_guessed()
        => Assert.Throws<NotSupportedException>(() => MariaDb.Translate("SELECT strftime('%s', 'now');"));

    public void Dispose()
    {
        _db.Dispose();
        SqlConnection.ClearAllPools();
        File.Delete(_file);
    }
}
