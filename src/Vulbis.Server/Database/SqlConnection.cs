using System.Collections;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Microsoft.Data.Sqlite;
using MySqlConnector;

namespace Vulbis.Server.Database;

/// <summary>
/// A connection to one of the server's databases: a SQLite file, or a MariaDB database, by what its connection string
/// says. The queries are written once, in SQLite's words, and <see cref="MariaDb"/> puts them in MariaDB's.
/// </summary>
/// <remarks>
/// <para>
/// Both behave the same to whoever uses them. In MariaDB a command reads all its rows at once, so another can run while
/// they are gone through, and whole numbers always come as long, as SQLite gives them.
/// </para>
/// <para>
/// Writers take turns, as in SQLite, where a transaction has the database for itself from its first line: what it reads
/// is still true when it writes. Nobody can spend the same kamas twice from two places. Whoever only reads never waits.
/// </para>
/// </remarks>
public sealed class SqlConnection : DbConnection
{
    private readonly SqliteConnection? _sqlite;
    private readonly MySqlConnection? _maria;
    private readonly WriteTurn? _turn;
    private string _connectionString;

    public SqlConnection(string connectionString)
    {
        _connectionString = connectionString = Redirected?.Invoke(connectionString) ?? connectionString;
        if (MariaDb.Is(connectionString))
        {
            _maria = MariaDb.NewConnection(connectionString);
            _turn = WriteTurn.Of(connectionString);
        }
        else _sqlite = new SqliteConnection(connectionString);
    }

    /// <summary>A connection that cannot write, where the database lets one say so.</summary>
    internal static SqlConnection OnlyToRead(string connectionString)
        => new(MariaDb.Is(connectionString) ? connectionString
            : new SqliteConnectionStringBuilder(connectionString) { Mode = SqliteOpenMode.ReadOnly }.ToString());

    /// <summary>The tests' way of running what is written for a file against MariaDB.</summary>
    internal static Func<string, string>? Redirected { get; set; }

    /// <summary>Whether this one is MariaDB's.</summary>
    public bool IsMariaDb => _maria != null;

    internal SqliteConnection Sqlite => _sqlite ?? throw new InvalidOperationException("This is not a SQLite database.");
    internal MySqlConnection Maria => _maria!;
    internal SqlTransaction? Active { get; set; }
    internal long LastInsertedId { get; set; }

    [AllowNull]
    public override string ConnectionString { get => _connectionString; set => throw new NotSupportedException(); }
    public override string Database => Inner.Database;
    public override string DataSource => Inner.DataSource;
    public override string ServerVersion => Inner.ServerVersion;
    public override ConnectionState State => Inner.State;
    private DbConnection Inner => _sqlite ?? (DbConnection)_maria!;

    public override void Open() => Inner.Open();
    public override void ChangeDatabase(string databaseName) => throw new NotSupportedException();

    public override void Close()
    {
        Active?.Dispose();
        Inner.Close();
    }

    public new SqlCommand CreateCommand() => new(this);
    protected override DbCommand CreateDbCommand() => CreateCommand();

    /// <summary>From here until it ends, nobody else writes.</summary>
    public new SqlTransaction BeginTransaction()
    {
        if (_sqlite != null) return Active = new SqlTransaction(this, _sqlite.BeginTransaction(deferred: false), null);
        var turn = _turn!.Take();
        try { return Active = new SqlTransaction(this, _maria!.BeginTransaction(), turn); }
        catch { turn.Dispose(); throw; }
    }

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => BeginTransaction();

    /// <summary>The turn of a write outside a transaction; inside one it is already held.</summary>
    internal IDisposable? TakeTurn() => Active == null ? _turn!.Take() : null;

    /// <summary>For a one-time change of an old database that needs a function of ours. Only SQLite has old ones.</summary>
    internal void CreateFunction<T1, T2, TResult>(string name, Func<T1, T2, TResult>? function, bool isDeterministic = false)
        => _sqlite?.CreateFunction(name, function, isDeterministic);

    public static void ClearAllPools()
    {
        SqliteConnection.ClearAllPools();
        MySqlConnection.ClearAllPools();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Active?.Dispose();
            Inner.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>The turn to write in a MariaDB database.</summary>
internal sealed class WriteTurn
{
    /// <summary>What SQLite waits by default. Longer than this is somebody waiting for himself.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, WriteTurn> All = new();
    private readonly SemaphoreSlim _free = new(1, 1);

    internal static WriteTurn Of(string connectionString) => All.GetOrAdd(connectionString, _ => new WriteTurn());

    internal IDisposable Take()
        => _free.Wait(Patience) ? new Held(_free) : throw new SqlBusyException("The database is busy: another write did not end in time.");

    private sealed class Held(SemaphoreSlim free) : IDisposable
    {
        private int _given;
        public void Dispose() { if (Interlocked.Exchange(ref _given, 1) == 0) free.Release(); }
    }
}

public sealed class SqlBusyException(string message) : DbException(message);

public sealed class SqlTransaction : DbTransaction
{
    private readonly SqlConnection _connection;
    private readonly DbTransaction _inner;
    private readonly IDisposable? _turn;
    private bool _ended;

    internal SqlTransaction(SqlConnection connection, DbTransaction inner, IDisposable? turn)
        => (_connection, _inner, _turn) = (connection, inner, turn);

    internal DbTransaction Inner => _inner;
    public new SqlConnection Connection => _connection;
    protected override DbConnection DbConnection => _connection;
    public override IsolationLevel IsolationLevel => _inner.IsolationLevel;

    public override void Commit() { _inner.Commit(); End(); }
    public override void Rollback() { try { _inner.Rollback(); } finally { End(); } }

    private void End()
    {
        if (_ended) return;
        _ended = true;
        if (ReferenceEquals(_connection.Active, this)) _connection.Active = null;
        _turn?.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) try { _inner.Dispose(); } finally { End(); }
        base.Dispose(disposing);
    }
}

public sealed class SqlParameter : DbParameter
{
    public override DbType DbType { get; set; } = DbType.Object;
    public override ParameterDirection Direction { get; set; } = ParameterDirection.Input;
    public override bool IsNullable { get; set; }
    [AllowNull] public override string ParameterName { get; set; } = "";
    public override int Size { get; set; }
    [AllowNull] public override string SourceColumn { get; set; } = "";
    public override bool SourceColumnNullMapping { get; set; }
    public override object? Value { get; set; }
    public override void ResetDbType() => DbType = DbType.Object;
}

public sealed class SqlParameters : DbParameterCollection
{
    private readonly List<SqlParameter> _all = [];

    public override int Count => _all.Count;
    public override object SyncRoot => _all;
    public new SqlParameter this[int index] => _all[index];
    public new SqlParameter this[string name] => _all[Known(name)];

    public SqlParameter Add(string name) => AddWithValue(name, DBNull.Value);

    public SqlParameter AddWithValue(string name, object? value)
    {
        var parameter = new SqlParameter { ParameterName = name, Value = value };
        _all.Add(parameter);
        return parameter;
    }

    public override int Add(object value) { _all.Add((SqlParameter)value); return _all.Count - 1; }
    public override void AddRange(Array values) { foreach (object value in values) Add(value); }
    public override void Clear() => _all.Clear();
    public override bool Contains(object value) => _all.Contains((SqlParameter)value);
    public override bool Contains(string value) => IndexOf(value) >= 0;
    public override void CopyTo(Array array, int index) => ((ICollection)_all).CopyTo(array, index);
    public override IEnumerator GetEnumerator() => _all.GetEnumerator();
    public override int IndexOf(object value) => _all.IndexOf((SqlParameter)value);
    public override int IndexOf(string parameterName) => _all.FindIndex(each => each.ParameterName == parameterName);
    public override void Insert(int index, object value) => _all.Insert(index, (SqlParameter)value);
    public override void Remove(object value) => _all.Remove((SqlParameter)value);
    public override void RemoveAt(int index) => _all.RemoveAt(index);
    public override void RemoveAt(string parameterName) => _all.RemoveAt(Known(parameterName));
    protected override DbParameter GetParameter(int index) => _all[index];
    protected override DbParameter GetParameter(string parameterName) => this[parameterName];
    protected override void SetParameter(int index, DbParameter value) => _all[index] = (SqlParameter)value;
    protected override void SetParameter(string parameterName, DbParameter value) => _all[Known(parameterName)] = (SqlParameter)value;

    private int Known(string name) => IndexOf(name) is >= 0 and var index ? index : throw new ArgumentOutOfRangeException(nameof(name), name, null);
}

public sealed class SqlCommand : DbCommand
{
    private readonly SqlConnection _connection;
    private SqliteCommand? _sqlite;

    internal SqlCommand(SqlConnection connection) => _connection = connection;

    [AllowNull] public override string CommandText { get; set; } = "";
    public override int CommandTimeout { get; set; } = 30;
    public override CommandType CommandType { get; set; } = CommandType.Text;
    public override bool DesignTimeVisible { get; set; }
    public override UpdateRowSource UpdatedRowSource { get; set; }
    public new SqlParameters Parameters { get; } = new();
    public new SqlTransaction? Transaction { get; set; }
    public new SqlConnection Connection => _connection;

    protected override DbConnection? DbConnection
    {
        get => _connection;
        set { if (!ReferenceEquals(value, _connection)) throw new NotSupportedException("A command stays with its connection."); }
    }
    protected override DbParameterCollection DbParameterCollection => Parameters;
    protected override DbTransaction? DbTransaction { get => Transaction; set => Transaction = (SqlTransaction?)value; }
    protected override DbParameter CreateDbParameter() => new SqlParameter();

    public override void Cancel() { }
    public override void Prepare() { }

    public override int ExecuteNonQuery()
    {
        if (!_connection.IsMariaDb) return Sqlite().ExecuteNonQuery();
        MariaDb.Run(this, results: null, out int affected);
        return affected;
    }

    public override object? ExecuteScalar()
    {
        if (!_connection.IsMariaDb) return Sqlite().ExecuteScalar();
        var results = new List<SqlRows>();
        MariaDb.Run(this, results, out _);
        return results.Count > 0 && results[0].Rows.Count > 0 && results[0].Rows[0].Length > 0 ? results[0].Rows[0][0] : null;
    }

    public new SqlReader ExecuteReader()
    {
        if (!_connection.IsMariaDb) return new SqlReader(Sqlite().ExecuteReader());
        var results = new List<SqlRows>();
        MariaDb.Run(this, results, out int affected);
        return new SqlReader(results, affected);
    }

    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => ExecuteReader();

    /// <summary>The file's own command. It is kept: SQLite remembers there how to run the same text again.</summary>
    private SqliteCommand Sqlite()
    {
        _sqlite ??= _connection.Sqlite.CreateCommand();
        if (_sqlite.CommandText != CommandText) _sqlite.CommandText = CommandText;
        _sqlite.CommandTimeout = CommandTimeout;
        // Whatever runs on a connection belongs to its transaction, said or not.
        _sqlite.Transaction = (SqliteTransaction?)_connection.Active?.Inner;
        bool same = _sqlite.Parameters.Count == Parameters.Count;
        for (int i = 0; same && i < Parameters.Count; i++) same = _sqlite.Parameters[i].ParameterName == Parameters[i].ParameterName;
        if (!same)
        {
            _sqlite.Parameters.Clear();
            foreach (SqlParameter each in Parameters) _sqlite.Parameters.AddWithValue(each.ParameterName, each.Value);
        }
        else for (int i = 0; i < Parameters.Count; i++) _sqlite.Parameters[i].Value = Parameters[i].Value;
        return _sqlite;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _sqlite?.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>What one query gave, read whole.</summary>
internal sealed record SqlRows(string[] Names, List<object[]> Rows);

/// <summary>The rows of a query: SQLite's as they come, or MariaDB's already read, converted as SQLite does.</summary>
public sealed class SqlReader : DbDataReader
{
    private readonly SqliteDataReader? _sqlite;
    private readonly List<SqlRows> _results = [];
    private readonly int _affected;
    private int _result, _row = -1;
    private bool _closed;

    internal SqlReader(SqliteDataReader sqlite) => _sqlite = sqlite;
    internal SqlReader(List<SqlRows> results, int affected) => (_results, _affected) = (results, affected);

    private SqlRows? Current => _result < _results.Count ? _results[_result] : null;
    private object At(int column) => Current!.Rows[_row][column];
    private object Filled(int column)
        => At(column) is var value and not DBNull ? value : throw new InvalidCastException($"{GetName(column)} is NULL.");

    public override int FieldCount => _sqlite?.FieldCount ?? Current?.Names.Length ?? 0;
    public override bool HasRows => _sqlite?.HasRows ?? Current?.Rows.Count > 0;
    public override bool IsClosed => _sqlite?.IsClosed ?? _closed;
    public override int RecordsAffected => _sqlite?.RecordsAffected ?? _affected;
    public override int Depth => 0;
    public override object this[int ordinal] => GetValue(ordinal);
    public override object this[string name] => GetValue(GetOrdinal(name));

    public override bool Read()
    {
        if (_sqlite != null) return _sqlite.Read();
        if (Current == null || _row >= Current.Rows.Count) return false;
        return ++_row < Current.Rows.Count;
    }

    public override bool NextResult()
    {
        if (_sqlite != null) return _sqlite.NextResult();
        (_result, _row) = (_result + 1, -1);
        return Current != null;
    }

    public override bool IsDBNull(int ordinal) => _sqlite?.IsDBNull(ordinal) ?? At(ordinal) is DBNull;
    public override object GetValue(int ordinal) => _sqlite?.GetValue(ordinal) ?? At(ordinal);
    public override string GetName(int ordinal) => _sqlite?.GetName(ordinal) ?? Current!.Names[ordinal];

    public override int GetOrdinal(string name)
    {
        if (_sqlite != null) return _sqlite.GetOrdinal(name);
        int index = Array.FindIndex(Current!.Names, each => string.Equals(each, name, StringComparison.OrdinalIgnoreCase));
        return index >= 0 ? index : throw new ArgumentOutOfRangeException(nameof(name), name, null);
    }

    public override long GetInt64(int ordinal) => _sqlite?.GetInt64(ordinal) ?? Filled(ordinal) switch
    {
        long number => number,
        double number => (long)number,
        var other => long.TryParse(Convert.ToString(other, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out long number) ? number : 0,
    };

    public override double GetDouble(int ordinal) => _sqlite?.GetDouble(ordinal) ?? Filled(ordinal) switch
    {
        double number => number,
        long number => number,
        var other => double.TryParse(Convert.ToString(other, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out double number) ? number : 0,
    };

    public override string GetString(int ordinal) => _sqlite?.GetString(ordinal) ?? Convert.ToString(Filled(ordinal), CultureInfo.InvariantCulture)!;

    public override T GetFieldValue<T>(int ordinal)
    {
        if (_sqlite != null) return _sqlite.GetFieldValue<T>(ordinal);
        object value = At(ordinal);
        if (value is T same) return same;
        var type = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
        if (value is DBNull) return default(T) is null ? default! : throw new InvalidCastException($"{GetName(ordinal)} is NULL.");
        return (T)Convert.ChangeType(value, type, CultureInfo.InvariantCulture);
    }

    public override int GetInt32(int ordinal) => checked((int)GetInt64(ordinal));
    public override short GetInt16(int ordinal) => checked((short)GetInt64(ordinal));
    public override byte GetByte(int ordinal) => checked((byte)GetInt64(ordinal));
    public override bool GetBoolean(int ordinal) => GetInt64(ordinal) != 0;
    public override float GetFloat(int ordinal) => (float)GetDouble(ordinal);
    public override decimal GetDecimal(int ordinal) => decimal.Parse(GetString(ordinal), NumberStyles.Float, CultureInfo.InvariantCulture);
    public override char GetChar(int ordinal) => GetString(ordinal)[0];
    public override DateTime GetDateTime(int ordinal) => DateTime.Parse(GetString(ordinal), CultureInfo.InvariantCulture);
    public override Guid GetGuid(int ordinal) => Guid.Parse(GetString(ordinal));
    public override Type GetFieldType(int ordinal) => _sqlite?.GetFieldType(ordinal) ?? (_row >= 0 && _row < Current!.Rows.Count ? At(ordinal).GetType() : typeof(object));
    public override string GetDataTypeName(int ordinal) => _sqlite?.GetDataTypeName(ordinal) ?? GetFieldType(ordinal).Name;

    public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length)
    {
        if (_sqlite != null) return _sqlite.GetBytes(ordinal, dataOffset, buffer, bufferOffset, length);
        var bytes = (byte[])Filled(ordinal);
        if (buffer == null) return bytes.Length;
        int count = (int)Math.Min(length, bytes.Length - dataOffset);
        Array.Copy(bytes, dataOffset, buffer, bufferOffset, count);
        return count;
    }

    public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) => throw new NotSupportedException();

    public override int GetValues(object[] values)
    {
        int count = Math.Min(values.Length, FieldCount);
        for (int i = 0; i < count; i++) values[i] = GetValue(i);
        return count;
    }

    public override IEnumerator GetEnumerator() => new DbEnumerator(this);

    public override void Close()
    {
        _sqlite?.Close();
        _closed = true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _sqlite?.Dispose(); _closed = true; }
        base.Dispose(disposing);
    }
}

/// <summary>What went wrong, in either database.</summary>
internal static class SqlErrors
{
    /// <summary>The value is already in the table: another row has that key, or that unique column.</summary>
    internal static bool IsTaken(DbException error, string table, string column) => error switch
    {
        SqliteException { SqliteErrorCode: 19 } sqlite => sqlite.Message.Contains($"{table}.{column}", StringComparison.Ordinal),
        MySqlException { ErrorCode: MySqlErrorCode.DuplicateKeyEntry } maria => maria.Message.Contains("PRIMARY", StringComparison.Ordinal)
            || maria.Message.Contains(column, StringComparison.OrdinalIgnoreCase),
        _ => false,
    };

    /// <summary>A rule of the table refused the row: a key already taken, a value out of range or missing.</summary>
    internal static bool IsConstraint(DbException error) => error switch
    {
        SqliteException sqlite => sqlite.SqliteErrorCode == 19,
        MySqlException maria => maria.ErrorCode is MySqlErrorCode.DuplicateKeyEntry or MySqlErrorCode.ColumnCannotBeNull
            or MySqlErrorCode.NoDefaultForField || maria.Number == 4025, // 4025: CONSTRAINT failed.
        _ => false,
    };

    internal static string Code(DbException error) => error switch
    {
        SqliteException sqlite => $"SQLite {sqlite.SqliteErrorCode}",
        MySqlException maria => $"MariaDB {maria.Number}",
        _ => error.GetType().Name,
    };
}
