using Microsoft.Data.Sqlite;

namespace Vulbis.Server.Managers;

/// <summary>A trade between two of the market's own traders, as the history keeps it.</summary>
internal readonly record struct BakPastTrade(long Utc, long Ogrines, long Rate);

/// <summary>
/// The side of the book the market keeps, and the way of a player's proceeds to the bank. A trader is a
/// negative account id: its offers sit among the players', are matched by the same rules and appear in the
/// same history, but nothing is escrowed for them and nobody is paid.
/// </summary>
internal sealed partial class BakExchangeStore
{
    /// <summary>How long the market's own closed offers and old trades are kept: longer than any history shown.</summary>
    private const long MarketHistorySeconds = 100 * 86400L;

    /// <summary>Every open offer of a server, one by one.</summary>
    internal IReadOnlyList<BakBidSnapshot> OpenBids(long server)
    {
        if (server <= 0) throw new ShopException(400, "invalid_server");
        using var db = Ready();
        ReturnExpired(db);
        using var cmd = Cmd(db, null, "SELECT " + BidColumns + " FROM BakBids WHERE ServerId=$s AND Status='ACTIVE' ORDER BY Id;",
            ("$s", server));
        var open = new List<BakBidSnapshot>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) open.Add(ReadBid(reader));
        return open;
    }

    /// <summary>Opens offers of the market's traders and closes others, in one transaction. A trader already on that side is skipped.</summary>
    internal void KeepMarket(long server, IReadOnlyList<(long Trader, bool SellOgrines, long Ogrines, long Rate)> open, IReadOnlyList<long> close)
    {
        if (server <= 0) throw new ShopException(400, "invalid_server");
        if (open.Count == 0 && close.Count == 0) return;
        using var db = Ready();
        using var tx = db.BeginTransaction();
        long now = _clock();
        foreach (long id in close)
        {
            using var cancel = Cmd(db, tx, """
                UPDATE BakBids SET Status='CANCELED',UpdatedUtc=$now
                WHERE Id=$id AND ServerId=$s AND AccountId<0 AND Status='ACTIVE';
                """, ("$id", id), ("$s", server), ("$now", now));
            cancel.ExecuteNonQuery();
        }
        foreach (var (trader, sellOgrines, ogrines, rate) in open)
        {
            if (trader >= 0) throw new ShopException(400, "invalid_trader");
            try { Amounts(ogrines, rate, checked(ogrines * rate)); }
            catch (OverflowException) { throw new ShopException(400, "invalid_exchange_amount"); }
            using var insert = Cmd(db, tx, """
                INSERT OR IGNORE INTO BakBids(AccountId,ServerId,SellOgrines,OriginalOgrines,
                    RemainingOgrines,Rate,Status,CreatedUtc,UpdatedUtc)
                VALUES($a,$s,$side,$q,$q,$rate,'ACTIVE',$now,$now);
                """, ("$a", trader), ("$s", server), ("$side", sellOgrines ? 1 : 0),
                ("$q", ogrines), ("$rate", rate), ("$now", now));
            insert.ExecuteNonQuery();
        }
        tx.Commit();
    }

    /// <summary>
    /// A trader of the market buys (or sells) up to that many ogrines from the best offers within the rate, a
    /// player's included. <paramref name="at"/> dates a trade that took place while the server was off. Returns how
    /// many changed hands.
    /// </summary>
    internal long MarketTrade(long server, long trader, bool buyOgrines, long ogrines, long rateLimit, long? at = null)
    {
        long now = _clock();
        if (at > now) throw new ShopException(400, "invalid_trade_date");
        if (server <= 0) throw new ShopException(400, "invalid_server");
        if (trader >= 0) throw new ShopException(400, "invalid_trader");
        if (ogrines <= 0 || ogrines > MaximumOgrines || rateLimit <= 0 || rateLimit > MaximumRate)
            throw new ShopException(400, "invalid_exchange_amount");
        using var db = Ready();
        ReturnExpired(db);
        using var tx = db.BeginTransaction();
        var fills = Match(db, tx, trader, server, buyOgrines, ogrines, rateLimit);
        if (fills.Count == 0) return 0;
        try { Settle(db, tx, trader, server, buyOgrines, fills, at ?? now); }
        // A player whose wallet or buffer has no room left: that trade does not happen.
        catch (ShopException ex) when (ex.Code is "wallet_limit" or "kamas_limit") { return 0; }
        tx.Commit();
        return fills.Sum(x => x.Ogrines);
    }

    /// <summary>When the last trade of that server took place; null when there has been none.</summary>
    internal long? LastTrade(long server)
    {
        using var db = Ready();
        long last = Number(db, null, "SELECT COALESCE(MAX(CreatedUtc),0) FROM BakSales WHERE ServerId=$s;", ("$s", server));
        return last == 0 ? null : last;
    }

    /// <summary>Writes down trades the market's traders made between themselves while nobody was looking.</summary>
    internal void RecordPast(long server, IReadOnlyList<BakPastTrade> trades)
    {
        if (server <= 0) throw new ShopException(400, "invalid_server");
        using var db = Ready();
        using var tx = db.BeginTransaction();
        long now = _clock();
        foreach (var trade in trades)
        {
            Amounts(trade.Ogrines, trade.Rate, checked(trade.Ogrines * trade.Rate));
            if (trade.Utc > now) throw new ShopException(400, "invalid_trade_date");
            using var insert = Cmd(db, tx, """
                INSERT INTO BakSales(BidId,AccountId,SellerAccountId,ServerId,Ogrines,Kamas,CreatedUtc)
                VALUES(0,-1,-1,$s,$og,$k,$at);
                """, ("$s", server), ("$og", trade.Ogrines), ("$k", trade.Ogrines * trade.Rate), ("$at", trade.Utc));
            insert.ExecuteNonQuery();
        }
        tx.Commit();
    }

    /// <summary>Forgets what the market's traders did longer ago than any history shows. Players' rows are never touched.</summary>
    internal void ForgetOldMarket(long server)
    {
        using var db = Ready();
        using var clean = Cmd(db, null, """
            DELETE FROM BakSales WHERE ServerId=$s AND AccountId<0 AND SellerAccountId<0 AND CreatedUtc<$old;
            DELETE FROM BakBids WHERE ServerId=$s AND AccountId<0 AND Status<>'ACTIVE' AND UpdatedUtc<$old
                AND NOT EXISTS(SELECT 1 FROM BakSales WHERE BidId=BakBids.Id);
            """, ("$s", server), ("$old", _clock() - MarketHistorySeconds));
        clean.ExecuteNonQuery();
    }

    /// <summary>Everything the exchange owes the account on that server, moved to its bank. Returns how much it was.</summary>
    internal long DeliverToBank(long account, long server)
    {
        Require(account, server);
        using var db = Ready();
        using var tx = db.BeginTransaction();
        long owed = LoadBuffer(db, tx, account, server).Kamas;
        if (owed == 0) return 0;
        DebitKamas(db, tx, account, server, owed);
        if (!Bank.TryAddKamas(db, tx, account, owed)) throw new ShopException(409, "kamas_limit");
        tx.Commit();
        return owed;
    }
}
