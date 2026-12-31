using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace Vulbis.Server.Managers;

internal sealed record BakBidSnapshot(long Id, long Account, long Server, bool SellingOgrines,
    long OriginalOgrines, long RemainingOgrines, long Rate, string Status, long CreatedUtc, long UpdatedUtc);
internal sealed record BakOfferSnapshot(long Ogrines, long Kamas, long Rate);
internal sealed record BakDailyRate(string Date, long Ogrines, long Kamas, long Rate, long Trades);
internal sealed record BakSaleSnapshot(long Id, BakBidSnapshot Bid, long BuyAmount, long PaidAmount, long CreatedUtc);
internal sealed record BakBufferSnapshot(long Id, long Account, long Server, long Kamas);

/// <summary>
/// Durable local Kama/Ogrine exchange. A player's bid is funded by the player:
/// creation escrows currency; matching, receipts, payouts and partial fills are
/// committed in one world SQLite transaction. One active bid per side and server,
/// open for 48 hours, as in the official BaK.
/// The other side of the book may be kept by the market itself (a server mod,
/// through IKamaExchangeWorld): its traders have negative account ids, nothing in
/// escrow and no wallet, and their bids are matched like anybody's.
/// </summary>
internal sealed partial class BakExchangeStore
{
    /// <summary>How long an offer waits for a taker before what is left of it goes back to its owner.</summary>
    internal const long OfferLifetimeSeconds = 48 * 3600;
    internal const long MaximumOgrines = 180_000;
    internal const long MaximumKamas = 1_000_000_000_000;
    internal const long MaximumRate = 10_000_000;
    private static readonly Lazy<BakExchangeStore> Current =
        new(() => new BakExchangeStore(DatabaseManager.PlayersConnectionString));
    internal static BakExchangeStore Live => Current.Value;

    internal static void MigrateServerReceipts(SqliteConnection connection, SqliteTransaction transaction, int oldId, int newId)
    {
        using var exists = connection.CreateCommand();
        exists.Transaction = transaction;
        exists.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name='BakBuyReceipts';";
        if (exists.ExecuteScalar() is null) return;

        var receipts = new List<(long RowId, string Payload)>();
        using (var read = connection.CreateCommand())
        {
            read.Transaction = transaction;
            read.CommandText = "SELECT rowid, Receipt FROM BakBuyReceipts WHERE ServerId=$old;";
            read.Parameters.AddWithValue("$old", oldId);
            using var reader = read.ExecuteReader();
            while (reader.Read()) receipts.Add((reader.GetInt64(0), reader.GetString(1)));
        }
        foreach (var (rowId, text) in receipts)
        {
            var payload = JsonNode.Parse(text) as JsonArray
                ?? throw new InvalidDataException($"Cannot migrate exchange receipt {rowId}: invalid payload.");
            foreach (var sale in payload)
            {
                var bid = sale?["Bid"]
                    ?? throw new InvalidDataException($"Cannot migrate exchange receipt {rowId}: missing bid.");
                if (bid["Server"]?.GetValue<long>() != oldId)
                    throw new InvalidDataException($"Cannot migrate exchange receipt {rowId}: inconsistent server.");
                bid["Server"] = newId;
            }
            using var update = connection.CreateCommand();
            update.Transaction = transaction;
            update.CommandText = "UPDATE BakBuyReceipts SET Receipt=$receipt WHERE rowid=$id AND ServerId=$old;";
            update.Parameters.AddWithValue("$receipt", payload.ToJsonString());
            update.Parameters.AddWithValue("$id", rowId);
            update.Parameters.AddWithValue("$old", oldId);
            if (update.ExecuteNonQuery() != 1) throw new InvalidOperationException("Exchange receipt changed during server migration.");
        }
    }

    private readonly string _connectionString;
    private readonly Func<long> _clock;
    private readonly object _schemaLock = new();
    private bool _ready;
    internal BakExchangeStore(string connectionString, Func<long>? clock = null)
    {
        _connectionString = connectionString;
        _clock = clock ?? (() => DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }
    private void EnsureSchema(SqliteConnection db)
    {
        lock (_schemaLock)
        {
            if (_ready) return;
            BakOgrineLedger.EnsureSchema(db);
            Bank.CreateTables(db);
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS BakKamaBuffers(
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    AccountId INTEGER NOT NULL, ServerId INTEGER NOT NULL,
                    Amount INTEGER NOT NULL DEFAULT 0 CHECK(Amount>=0 AND Amount<=1000000000000),
                    UNIQUE(AccountId,ServerId));
                CREATE TABLE IF NOT EXISTS BakBids(
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    AccountId INTEGER NOT NULL, ServerId INTEGER NOT NULL,
                    SellOgrines INTEGER NOT NULL CHECK(SellOgrines IN (0,1)),
                    OriginalOgrines INTEGER NOT NULL CHECK(OriginalOgrines>0),
                    RemainingOgrines INTEGER NOT NULL CHECK(RemainingOgrines>=0),
                    Rate INTEGER NOT NULL CHECK(Rate>0),
                    Status TEXT NOT NULL CHECK(Status IN ('ACTIVE','SOLD','CANCELED')),
                    CreatedUtc INTEGER NOT NULL, UpdatedUtc INTEGER NOT NULL);
                CREATE UNIQUE INDEX IF NOT EXISTS IX_BakBids_OneActive
                    ON BakBids(AccountId,ServerId,SellOgrines) WHERE Status='ACTIVE';
                CREATE INDEX IF NOT EXISTS IX_BakBids_Market
                    ON BakBids(ServerId,SellOgrines,Status,Rate,CreatedUtc);
                CREATE TABLE IF NOT EXISTS BakSales(
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    BidId INTEGER NOT NULL, AccountId INTEGER NOT NULL,
                    SellerAccountId INTEGER NOT NULL, ServerId INTEGER NOT NULL,
                    Ogrines INTEGER NOT NULL CHECK(Ogrines>0),
                    Kamas INTEGER NOT NULL CHECK(Kamas>0),
                    CreatedUtc INTEGER NOT NULL);
                CREATE INDEX IF NOT EXISTS IX_BakSales_ServerTime
                    ON BakSales(ServerId,CreatedUtc);
                CREATE TABLE IF NOT EXISTS BakBuyReceipts(
                    AccountId INTEGER NOT NULL, ServerId INTEGER NOT NULL, Side INTEGER NOT NULL,
                    Ogrines INTEGER NOT NULL, Kamas INTEGER NOT NULL, Rate INTEGER NOT NULL,
                    CreatedUtc INTEGER NOT NULL, Receipt TEXT NOT NULL,
                    PRIMARY KEY(AccountId,ServerId,Side,Ogrines,Kamas,Rate));
                """;
            cmd.ExecuteNonQuery();
            _ready = true;
        }
    }

    private SqliteConnection Ready()
    {
        var db = Open();
        try { EnsureSchema(db); return db; }
        catch { db.Dispose(); throw; }
    }

    private static SqliteCommand Cmd(SqliteConnection db, SqliteTransaction? tx,
        string sql, params (string Key, object Value)[] p)
    {
        var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (key, value) in p) cmd.Parameters.AddWithValue(key, value);
        return cmd;
    }
    private static long Number(SqliteConnection db, SqliteTransaction? tx,
        string sql, params (string Key, object Value)[] p)
    {
        using var cmd = Cmd(db, tx, sql, p);
        return Convert.ToInt64(cmd.ExecuteScalar() ?? 0L);
    }

    private static void Require(long account, long server)
    {
        if (account <= 0) throw new ShopException(401, "authentication_required");
        if (server <= 0) throw new ShopException(400, "invalid_server");
    }
    private static void Amounts(long ogrines, long rate, long kamas)
    {
        if (ogrines <= 0 || ogrines > MaximumOgrines || rate <= 0 || rate > MaximumRate
            || kamas <= 0 || kamas > MaximumKamas)
            throw new ShopException(400, "invalid_exchange_amount");
        if (checked(ogrines * rate) != kamas)
            throw new ShopException(400, "exchange_amount_mismatch");
    }
    private static BakBidSnapshot ReadBid(SqliteDataReader row)
        => new(row.GetInt64(0), row.GetInt64(1), row.GetInt64(2), row.GetInt64(3) != 0,
            row.GetInt64(4), row.GetInt64(5), row.GetInt64(6), row.GetString(7),
            row.GetInt64(8), row.GetInt64(9));
    private const string BidColumns =
        "Id,AccountId,ServerId,SellOgrines,OriginalOgrines,RemainingOgrines,Rate,Status,CreatedUtc,UpdatedUtc";

    internal IReadOnlyList<BakOfferSnapshot> Offers(long server, bool sellingOgrines)
    {
        if (server <= 0) throw new ShopException(400, "invalid_server");
        using var db = Ready();
        ReturnExpired(db);
        using var cmd = Cmd(db, null, """
            SELECT Rate,COALESCE(SUM(RemainingOgrines),0) AS Ogrines
            FROM BakBids
            WHERE ServerId=$server AND SellOgrines=$side AND Status='ACTIVE'
            GROUP BY Rate ORDER BY
                CASE WHEN $side=1 THEN Rate END ASC,
                CASE WHEN $side=0 THEN Rate END DESC LIMIT 200;
            """, ("$server", server), ("$side", sellingOgrines ? 1 : 0));
        var offers = new List<BakOfferSnapshot>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            long rate = reader.GetInt64(0), ogrines = reader.GetInt64(1);
            offers.Add(new(ogrines, checked(rate * ogrines), rate));
        }
        return offers;
    }

    internal (long OgrinesForKamas, long KamasForOgrines, long Average) Rates(long server)
    {
        if (server <= 0) throw new ShopException(400, "invalid_server");
        using var db = Ready();
        long ask = Number(db, null, """
            SELECT COALESCE(MIN(Rate),0) FROM BakBids
            WHERE ServerId=$s AND SellOgrines=1 AND Status='ACTIVE';
            """, ("$s", server));
        long bid = Number(db, null, """
            SELECT COALESCE(MAX(Rate),0) FROM BakBids
            WHERE ServerId=$s AND SellOgrines=0 AND Status='ACTIVE';
            """, ("$s", server));
        // The trades of the last week determine the reference course.
        long totalKamas = Number(db, null, """
            SELECT COALESCE(SUM(Kamas),0) FROM BakSales
            WHERE ServerId=$s AND CreatedUtc>=$since;
            """, ("$s", server), ("$since", _clock() - 7 * 86400L));
        long totalOgrines = Number(db, null, """
            SELECT COALESCE(SUM(Ogrines),0) FROM BakSales
            WHERE ServerId=$s AND CreatedUtc>=$since;
            """, ("$s", server), ("$since", _clock() - 7 * 86400L));
        long average = totalOgrines > 0 ? totalKamas / totalOgrines : 0;
        return (ask, bid, average);
    }

    /// <summary>
    /// Market history: daily volume-weighted rate of the completed trades. Empty days have rate zero.
    /// </summary>
    internal IReadOnlyList<BakDailyRate> History(long server, int days = 30)
    {
        if (server <= 0) throw new ShopException(400, "invalid_server");
        if (days < 1 || days > 90) throw new ShopException(400, "invalid_days");
        long today = _clock() / 86400;
        long first = today - days + 1;
        using var db = Ready();
        var values = new Dictionary<long, (long Kamas, long Ogrines, long Trades)>();
        using (var command = Cmd(db, null, """
            SELECT CreatedUtc/86400 AS Day, COALESCE(SUM(Kamas),0),
                   COALESCE(SUM(Ogrines),0), COUNT(*)
            FROM BakSales
            WHERE ServerId=$server AND CreatedUtc>=$start AND CreatedUtc<$end
            GROUP BY CreatedUtc/86400 ORDER BY Day;
            """, ("$server", server), ("$start", first * 86400),
            ("$end", (today + 1) * 86400)))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
                values[reader.GetInt64(0)] =
                    (reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3));
        }
        var result = new List<BakDailyRate>(days);
        for (long day = first; day <= today; day++)
        {
            values.TryGetValue(day, out var measure);
            result.Add(new(DateTimeOffset.FromUnixTimeSeconds(day * 86400)
                    .UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                measure.Ogrines, measure.Kamas,
                measure.Ogrines > 0 ? measure.Kamas / measure.Ogrines : 0,
                measure.Trades));
        }
        return result;
    }

    internal IReadOnlyList<BakBidSnapshot> AccountBids(long account, string? status, long server = 0)
    {
        if (account <= 0) throw new ShopException(401, "authentication_required");
        if (server < 0) throw new ShopException(400, "invalid_server");
        string normalized = (status ?? "").Trim().ToUpperInvariant();
        if (normalized is not ("" or "ALL" or "ACTIVE" or "SOLD" or "CANCELED"))
            throw new ShopException(400, "invalid_offer_status");
        // Apply both filters BEFORE the limit. Otherwise a player's old active
        // bid can disappear after 200 canceled listings, and the in-client
        // bank can show bids belonging to a different game server.
        using var db = Ready();
        ReturnExpired(db);
        var values = new List<BakBidSnapshot>();
        using var cmd = Cmd(db, null,
            "SELECT " + BidColumns + " " + """
              FROM BakBids WHERE AccountId=$a AND ($server=0 OR ServerId=$server)
              AND ($status='ALL' OR Status=$status)
              ORDER BY Id DESC LIMIT 200;
             """,
            ("$a", account), ("$server", server),
            ("$status", normalized.Length == 0 ? "ALL" : normalized));
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) values.Add(ReadBid(reader));
        return values;
    }

    internal BakBidSnapshot GetBid(long id)
    {
        if (id <= 0) throw new ShopException(400, "invalid_bid");
        using var db = Ready();
        return FindBid(db, null, id);
    }
    private static BakBidSnapshot FindBid(SqliteConnection db, SqliteTransaction? tx, long id)
    {
        using var cmd = Cmd(db, tx, "SELECT " + BidColumns + " FROM BakBids WHERE Id=$id;",
            ("$id", id));
        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) throw new ShopException(404, "bid_not_found");
        return ReadBid(reader);
    }

    internal BakBufferSnapshot Buffer(long account, long server)
    {
        Require(account, server);
        using var db = Ready();
        return LoadBuffer(db, null, account, server);
    }
    private static BakBufferSnapshot LoadBuffer(SqliteConnection db, SqliteTransaction? tx,
        long account, long server)
    {
        using var cmd = Cmd(db, tx, """
            SELECT Id,AccountId,ServerId,Amount FROM BakKamaBuffers
            WHERE AccountId=$a AND ServerId=$s;
            """, ("$a", account), ("$s", server));
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? new(reader.GetInt64(0), reader.GetInt64(1),
            reader.GetInt64(2), reader.GetInt64(3)) : new(0, account, server, 0);
    }
    private static void CreditKamas(SqliteConnection db, SqliteTransaction tx,
        long account, long server, long amount)
    {
        if (amount <= 0 || amount > MaximumKamas) throw new ShopException(400, "invalid_kamas");
        using var cmd = Cmd(db, tx, """
            INSERT INTO BakKamaBuffers(AccountId,ServerId,Amount) VALUES($a,$s,$q)
            ON CONFLICT(AccountId,ServerId)
            DO UPDATE SET Amount=Amount+excluded.Amount
            WHERE Amount<=$max-excluded.Amount;
            """, ("$a", account), ("$s", server), ("$q", amount), ("$max", MaximumKamas));
        if (cmd.ExecuteNonQuery() != 1) throw new ShopException(409, "kamas_limit");
    }
    private static void DebitKamas(SqliteConnection db, SqliteTransaction tx,
        long account, long server, long amount)
    {
        if (amount <= 0 || amount > MaximumKamas) throw new ShopException(400, "invalid_kamas");
        using var cmd = Cmd(db, tx, """
            UPDATE BakKamaBuffers SET Amount=Amount-$q
            WHERE AccountId=$a AND ServerId=$s AND Amount>=$q;
            """, ("$a", account), ("$s", server), ("$q", amount));
        if (cmd.ExecuteNonQuery() != 1) throw new ShopException(402, "insufficient_kamas");
    }

    /// <summary>
    /// Native game packets can escrow directly from their authenticated, active
    /// character. Callers must hold the character's session turn and have just
    /// persisted the in-memory Kama balance before invoking these methods.
    /// The debit and its market mutation share the SAME SQLite transaction.
    /// </summary>
    private static void DebitCharacterKamas(SqliteConnection db, SqliteTransaction tx,
        long account, long server, long character, long amount)
    {
        if (character <= 0 || amount <= 0 || amount > MaximumKamas)
            throw new ShopException(400, "invalid_kamas");
        using var debit = Cmd(db, tx, """
            UPDATE Characters SET Kamas=Kamas-$q
            WHERE Id=$c AND AccountId=$a AND ServerId=$s AND Kamas>=$q;
            """, ("$q", amount), ("$c", character),
            ("$a", account), ("$s", server));
        if (debit.ExecuteNonQuery() != 1)
            throw new ShopException(402, "insufficient_kamas");
    }

    /// <summary>
    /// What a player pays with in the game: the character's kamas first, then the account's bank for
    /// the rest. The client offers both as one sum.
    /// </summary>
    private static void PayFromPurse(SqliteConnection db, SqliteTransaction tx,
        long account, long server, long character, long amount)
    {
        long carried = Number(db, tx, """
            SELECT Kamas FROM Characters WHERE Id=$c AND AccountId=$a AND ServerId=$s;
            """, ("$c", character), ("$a", account), ("$s", server));
        long fromCharacter = Math.Min(Math.Max(0, carried), amount);
        if (fromCharacter > 0) DebitCharacterKamas(db, tx, account, server, character, fromCharacter);
        if (amount > fromCharacter && !Bank.TryAddKamas(db, tx, account, fromCharacter - amount))
            throw new ShopException(402, "insufficient_kamas");
    }

    internal long CharacterKamas(long account, long server, long character)
    {
        Require(account, server);
        if (character <= 0) throw new ShopException(400, "invalid_character");
        using var db = Ready();
        using var cmd = Cmd(db, null, """
            SELECT Kamas FROM Characters
            WHERE Id=$c AND AccountId=$a AND ServerId=$s;
            """, ("$c", character), ("$a", account), ("$s", server));
        if (cmd.ExecuteScalar() is not long value)
            throw new ShopException(403, "character_not_owned");
        return value;
    }

    // User-facing game transfer wrappers synchronize the character session before and
    // after calling this method. Its database mutation may never be called without a
    // verified, locked game session or by a public HTTP account-id parameter alone.
    internal BakBufferSnapshot TransferKamas(long account, long server, long character,
        long amount, bool deposit)
    {
        Require(account, server);
        if (character <= 0 || amount <= 0 || amount > MaximumKamas)
            throw new ShopException(400, "invalid_kamas");
        using var db = Ready();
        using var tx = db.BeginTransaction();
        if (deposit)
        {
            using var take = Cmd(db, tx, """
                UPDATE Characters SET Kamas=Kamas-$q
                WHERE Id=$c AND AccountId=$a AND ServerId=$s AND Kamas>=$q;
                """, ("$q", amount), ("$c", character), ("$a", account), ("$s", server));
            if (take.ExecuteNonQuery() != 1) throw new ShopException(402, "insufficient_kamas");
            CreditKamas(db, tx, account, server, amount);
        }
        else
        {
            DebitKamas(db, tx, account, server, amount);
            using var give = Cmd(db, tx, """
                UPDATE Characters SET Kamas=Kamas+$q
                WHERE Id=$c AND AccountId=$a AND ServerId=$s AND Kamas<=$max-$q;
                """, ("$q", amount), ("$c", character), ("$a", account), ("$s", server),
                ("$max", MaximumKamas));
            if (give.ExecuteNonQuery() != 1) throw new ShopException(409, "kamas_limit");
        }
        var result = LoadBuffer(db, tx, account, server);
        tx.Commit();
        return result;
    }

    internal BakBidSnapshot CreateBid(long account, long server, bool sellOgrines,
        long ogrines, long kamas, long rate, long payerCharacterId = 0)
    {
        Require(account, server);
        try { Amounts(ogrines, rate, kamas); }
        catch (OverflowException) { throw new ShopException(400, "invalid_exchange_amount"); }
        using var db = Ready();
        ReturnExpired(db);
        using var tx = db.BeginTransaction();
        if (Number(db, tx, """
            SELECT COUNT(*) FROM BakBids WHERE AccountId=$a AND ServerId=$s
            AND SellOgrines=$side AND Status='ACTIVE';
            """, ("$a", account), ("$s", server), ("$side", sellOgrines ? 1 : 0)) > 0)
            throw new ShopException(409, "existing_active_offer");
        if (sellOgrines)
            BakOgrineLedger.SpendTradeable(db, tx, account, ogrines, _clock());
        else if (payerCharacterId > 0)
            PayFromPurse(db, tx, account, server, payerCharacterId, kamas);
        else DebitKamas(db, tx, account, server, kamas);
        long now = _clock();
        using var insert = Cmd(db, tx, """
            INSERT INTO BakBids(AccountId,ServerId,SellOgrines,OriginalOgrines,
                RemainingOgrines,Rate,Status,CreatedUtc,UpdatedUtc)
            VALUES($a,$s,$side,$q,$q,$rate,'ACTIVE',$now,$now);
            SELECT last_insert_rowid();
            """, ("$a", account), ("$s", server), ("$side", sellOgrines ? 1 : 0),
            ("$q", ogrines), ("$rate", rate), ("$now", now));
        long id = Convert.ToInt64(insert.ExecuteScalar());
        var bid = FindBid(db, tx, id);
        tx.Commit();
        return bid;
    }

    internal BakBidSnapshot CancelBid(long account, long id, bool? sellOgrines = null)
    {
        if (account <= 0) throw new ShopException(401, "authentication_required");
        using var db = Ready();
        using var tx = db.BeginTransaction();
        var bid = FindBid(db, tx, id);
        if (bid.Account != account) throw new ShopException(403, "bid_not_owned");
        if (sellOgrines.HasValue && bid.SellingOgrines != sellOgrines.Value)
            throw new ShopException(409, "bid_side_mismatch");
        if (bid.Status != "ACTIVE") return bid;
        Close(db, tx, bid);
        var result = FindBid(db, tx, id);
        tx.Commit();
        return result;
    }

    /// <summary>Takes a bid off the book and gives its owner back what was not traded.</summary>
    private void Close(SqliteConnection db, SqliteTransaction tx, BakBidSnapshot bid)
    {
        if (bid.RemainingOgrines > 0 && bid.Account > 0)
        {
            if (bid.SellingOgrines)
                BakOgrineLedger.Credit(db, tx, bid.Account, bid.RemainingOgrines, _clock(), linked: false);
            else CreditKamas(db, tx, bid.Account, bid.Server, checked(bid.RemainingOgrines * bid.Rate));
        }
        using var close = Cmd(db, tx, """
            UPDATE BakBids SET Status='CANCELED',UpdatedUtc=$now WHERE Id=$id AND Status='ACTIVE';
            """, ("$id", bid.Id), ("$now", _clock()));
        if (close.ExecuteNonQuery() != 1) throw new ShopException(409, "bid_changed");
    }

    /// <summary>Closes every offer older than its 48 hours. Called before the book is read or changed.</summary>
    private void ReturnExpired(SqliteConnection db)
    {
        const string old = "FROM BakBids WHERE Status='ACTIVE' AND CreatedUtc<=$old";
        var limit = ("$old", (object)(_clock() - OfferLifetimeSeconds));
        if (Number(db, null, "SELECT COUNT(*) " + old + ";", limit) == 0) return;
        using var tx = db.BeginTransaction();
        var expired = new List<BakBidSnapshot>();
        using (var read = Cmd(db, tx, "SELECT " + BidColumns + " " + old + ";", limit))
        using (var reader = read.ExecuteReader())
            while (reader.Read()) expired.Add(ReadBid(reader));
        foreach (var bid in expired) Close(db, tx, bid);
        tx.Commit();
    }

    /// <summary>
    /// Buys from the offers of the other side, the best rate first. With <paramref name="replay"/>, the same
    /// purchase asked again within a minute is a retry and gets the first one's receipt; a caller that tells
    /// its purchases apart by itself turns it off.
    /// </summary>
    internal IReadOnlyList<BakSaleSnapshot> Buy(long account, long server, bool buyOgrines,
        long ogrines, long kamasLimit, long rateLimit, long payerCharacterId = 0, bool replay = true)
    {
        Require(account, server);
        if (ogrines <= 0 || ogrines > MaximumOgrines || kamasLimit <= 0
            || kamasLimit > MaximumKamas || rateLimit <= 0 || rateLimit > MaximumRate)
            throw new ShopException(400, "invalid_exchange_amount");
        using var db = Ready();
        ReturnExpired(db);
        using var tx = db.BeginTransaction();
        long now = _clock();
        int side = buyOgrines ? 1 : 0;
        if (replay)
        {
            using var receipt = Cmd(db, tx, """
            SELECT CreatedUtc,Receipt FROM BakBuyReceipts
            WHERE AccountId=$a AND ServerId=$s AND Side=$side AND
                  Ogrines=$o AND Kamas=$k AND Rate=$r;
            """, ("$a", account), ("$s", server), ("$side", side),
            ("$o", ogrines), ("$k", kamasLimit), ("$r", rateLimit));
            using var reader = receipt.ExecuteReader();
            if (reader.Read() && now - reader.GetInt64(0) is >= 0 and <= 60)
                return JsonSerializer.Deserialize<BakSaleSnapshot[]>(reader.GetString(1)) ?? [];
        }
        var fills = Match(db, tx, account, server, buyOgrines, ogrines, rateLimit);
        long totalKamas = fills.Sum(x => x.Kamas), found = fills.Sum(x => x.Ogrines);
        if (found != ogrines)
        {
            bool own = Number(db, tx, """
                SELECT COUNT(*) FROM BakBids
                WHERE ServerId=$s AND SellOgrines=$side AND Status='ACTIVE' AND AccountId=$a
                    AND (($side=1 AND Rate<=$rate) OR ($side=0 AND Rate>=$rate));
                """, ("$s", server), ("$side", side), ("$a", account), ("$rate", rateLimit)) > 0;
            throw new ShopException(409, own ? "own_offer" : "offers_unavailable");
        }
        if (buyOgrines && totalKamas > kamasLimit)
            throw new ShopException(409, "rate_changed");
        if (!buyOgrines && totalKamas < kamasLimit)
            throw new ShopException(409, "rate_changed");
        if (buyOgrines)
        {
            if (payerCharacterId > 0)
                PayFromPurse(db, tx, account, server, payerCharacterId, totalKamas);
            else DebitKamas(db, tx, account, server, totalKamas);
            BakOgrineLedger.Credit(db, tx, account, ogrines, now, linked: true);
        }
        else
        {
            BakOgrineLedger.SpendTradeable(db, tx, account, ogrines, now);
            CreditKamas(db, tx, account, server, totalKamas);
        }
        var sales = Settle(db, tx, account, server, buyOgrines, fills, now);
        if (replay)
        {
            using var save = Cmd(db, tx, """
            INSERT INTO BakBuyReceipts(AccountId,ServerId,Side,Ogrines,Kamas,Rate,CreatedUtc,Receipt)
            VALUES($a,$s,$side,$og,$k,$r,$now,$body)
            ON CONFLICT(AccountId,ServerId,Side,Ogrines,Kamas,Rate) DO UPDATE SET
                CreatedUtc=excluded.CreatedUtc,Receipt=excluded.Receipt;
            """, ("$a", account), ("$s", server), ("$side", side), ("$og", ogrines),
            ("$k", kamasLimit), ("$r", rateLimit), ("$now", now),
            ("$body", JsonSerializer.Serialize(sales)));
            save.ExecuteNonQuery();
        }
        tx.Commit();
        return sales;
    }

    /// <summary>What the offers of the other side give for that many ogrines within the rate: best rate first, then the oldest.</summary>
    private static List<(BakBidSnapshot Bid, long Ogrines, long Kamas)> Match(SqliteConnection db, SqliteTransaction tx,
        long account, long server, bool buyOgrines, long ogrines, long rateLimit)
    {
        var fills = new List<(BakBidSnapshot, long, long)>();
        using var read = Cmd(db, tx, "SELECT " + BidColumns + " " + """
            FROM BakBids
            WHERE ServerId=$s AND SellOgrines=$side AND Status='ACTIVE'
                AND AccountId<>$account
                AND (($side=1 AND Rate<=$rate) OR ($side=0 AND Rate>=$rate))
            ORDER BY CASE WHEN $side=1 THEN Rate END ASC,
                     CASE WHEN $side=0 THEN Rate END DESC,CreatedUtc,Id;
            """, ("$s", server), ("$side", buyOgrines ? 1 : 0), ("$account", account), ("$rate", rateLimit));
        using var reader = read.ExecuteReader();
        for (long outstanding = ogrines; outstanding > 0 && reader.Read();)
        {
            var bid = ReadBid(reader);
            long fill = Math.Min(outstanding, bid.RemainingOgrines);
            fills.Add((bid, fill, checked(fill * bid.Rate)));
            outstanding -= fill;
        }
        return fills;
    }

    /// <summary>Takes the matched amounts from the offers, pays their owners and writes the sales down.</summary>
    private static List<BakSaleSnapshot> Settle(SqliteConnection db, SqliteTransaction tx, long account, long server,
        bool buyOgrines, IEnumerable<(BakBidSnapshot Bid, long Ogrines, long Kamas)> fills, long now)
    {
        var sales = new List<BakSaleSnapshot>();
        foreach (var (bid, fill, paidKamas) in fills)
        {
            using var reduce = Cmd(db, tx, """
                UPDATE BakBids SET RemainingOgrines=RemainingOgrines-$q,
                    Status=CASE WHEN RemainingOgrines=$q THEN 'SOLD' ELSE 'ACTIVE' END,
                    UpdatedUtc=$now
                WHERE Id=$id AND Status='ACTIVE' AND RemainingOgrines>=$q;
                """, ("$q", fill), ("$now", now), ("$id", bid.Id));
            if (reduce.ExecuteNonQuery() != 1) throw new ShopException(409, "bid_changed");
            if (bid.Account < 0) { /* The market's own: it has no wallet. */ }
            else if (buyOgrines)
                CreditKamas(db, tx, bid.Account, server, paidKamas);
            else
                BakOgrineLedger.Credit(db, tx, bid.Account, fill, now, linked: true);
            using var insert = Cmd(db, tx, """
                INSERT INTO BakSales(BidId,AccountId,SellerAccountId,ServerId,
                    Ogrines,Kamas,CreatedUtc)
                VALUES($bid,$a,$seller,$server,$og,$k,$now);
                SELECT last_insert_rowid();
                """, ("$bid", bid.Id), ("$a", account), ("$seller", bid.Account),
                ("$server", server), ("$og", fill), ("$k", paidKamas), ("$now", now));
            long saleId = Convert.ToInt64(insert.ExecuteScalar());
            var updated = FindBid(db, tx, bid.Id);
            sales.Add(new(saleId, updated, buyOgrines ? fill : paidKamas,
                buyOgrines ? paidKamas : fill, now));
        }
        return sales;
    }

    internal IReadOnlyList<BakSaleSnapshot> Purchases(long account, long server = 0)
    {
        if (account <= 0) throw new ShopException(401, "authentication_required");
        using var db = Ready();
        var sales = new List<BakSaleSnapshot>();
        using var cmd = Cmd(db, null, """
            SELECT Id,BidId,Ogrines,Kamas,CreatedUtc FROM BakSales
            WHERE AccountId=$a AND ($s=0 OR ServerId=$s)
            ORDER BY Id DESC LIMIT 200;
            """, ("$a", account), ("$s", server));
        var rows = new List<(long Id, long Bid, long Ogrines, long Kamas, long Time)>();
        using (var reader = cmd.ExecuteReader())
            while (reader.Read()) rows.Add((reader.GetInt64(0), reader.GetInt64(1),
                reader.GetInt64(2), reader.GetInt64(3), reader.GetInt64(4)));
        foreach (var row in rows)
            sales.Add(new(row.Id, FindBid(db, null, row.Bid), row.Ogrines, row.Kamas, row.Time));
        return sales;
    }
}
