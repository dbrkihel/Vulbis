using System;
using System.Collections.Generic;
using System.Linq;
using Vulbis.Server.Handlers;
using Vulbis.Server.Network;
using Microsoft.Data.Sqlite;
using Game = Vulbis.Protocol.Game;

namespace Vulbis.Server.Managers;

/// <summary>Both sessions are held by the caller. No socket or session state participates in the SQLite transaction.</summary>
internal sealed class TradeSettlement(SqliteConnection db, SqliteTransaction tx)
{
    private readonly List<Action> publish = [];
    internal readonly List<(GameSession Session, Game.GameEvent Update)> Updates = [];

    internal void Publish()
    {
        foreach (var change in publish) change();
    }

    internal void Pay(GameSession side, long offered, long received)
    {
        if (offered < 0 || received < 0 || side.State.Kamas < offered)
            throw new InvalidOperationException("Insufficient funds.");
        long balance = checked(side.State.Kamas - offered + received);
        Bank.WriteCharacterKamas(db, tx, side.CharacterId, balance);
        publish.Add(() => side.State.Kamas = balance);
    }

    private SqliteCommand Command(string sql, long id)
    {
        var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = sql;
        command.Parameters.AddWithValue("$id", id);
        return command;
    }

    private (int Gid, string Effects) Take(GameSession side, long uid, int quantity)
    {
        using var read = Command("SELECT Gid, Quantity, IFNULL(Effects,'') FROM CharacterItems " +
            "WHERE CharacterId=$id AND Uid=$uid AND Position=$bag", side.CharacterId);
        read.Parameters.AddWithValue("$uid", uid);
        read.Parameters.AddWithValue("$bag", Equipment.Bag);
        int gid, left;
        string effects;
        using (var row = read.ExecuteReader())
        {
            if (!row.Read() || quantity <= 0 || row.GetInt32(1) < quantity)
                throw new InvalidOperationException("The offered stack changed.");
            gid = row.GetInt32(0);
            left = row.GetInt32(1) - quantity;
            effects = row.GetString(2);
        }
        if (ItemBinding.BlocksTransfer(Equipment.ParseEffects(effects), DateTimeOffset.UtcNow) ||
            !DatabaseManager.DestroyCharacterItem(db, tx, side.CharacterId, uid, quantity))
            throw new InvalidOperationException("The offered stack cannot be traded.");

        Updates.Add((side, new TradeHandler.GivenStack(uid, left, gid, effects).Update));
        publish.Add(() =>
        {
            Equipment.Remove(side, uid, quantity);
            var items = side.State.GetInventoryCopy();
            if (left == 0) items.RemoveAll(i => i.Uid == uid);
            else if (items.Find(i => i.Uid == uid) is { } item) item.Quantity = left;
            side.State.SetInventory(items);
        });
        return (gid, Forgemagic.WithoutPool(effects));
    }

    internal TradeHandler.ReceivedStack Receive(GameSession side, int gid, int quantity, string effects)
    {
        if (quantity <= 0 || gid <= 0) throw new InvalidOperationException("Invalid lot.");
        var parsed = Equipment.ParseEffects(effects);
        long uid = 0;
        int total = quantity;
        // The database already includes earlier removals and arrivals in this trade.
        using (var find = Command("SELECT Uid, Quantity, IFNULL(Effects,'') FROM CharacterItems " +
            "WHERE CharacterId=$id AND Gid=$gid AND Position=$bag ORDER BY Uid", side.CharacterId))
        {
            find.Parameters.AddWithValue("$gid", gid);
            find.Parameters.AddWithValue("$bag", Equipment.Bag);
            using var row = find.ExecuteReader();
            while (row.Read())
            {
                if (!Equipment.ParseEffects(row.GetString(2)).SequenceEqual(parsed)) continue;
                uid = row.GetInt64(0);
                total = checked(row.GetInt32(1) + quantity);
                break;
            }
        }
        HavenBagStore.StoredItem? added = null;
        if (uid == 0)
        {
            uid = DatabaseManager.NextItemUid();
            using var insert = DatabaseManager.NewCharacterItem(db, uid, side.CharacterId, gid, quantity, Equipment.Bag, effects);
            insert.Transaction = tx;
            if (insert.ExecuteNonQuery() != 1) throw new InvalidOperationException("Missing arrival.");
            added = new() { Uid = uid, Gid = gid, Quantity = quantity, Effects = effects };
        }
        else
        {
            using var add = Command("UPDATE CharacterItems SET Quantity=$n WHERE CharacterId=$id AND Uid=$uid", side.CharacterId);
            add.Parameters.AddWithValue("$uid", uid);
            add.Parameters.AddWithValue("$n", total);
            if (add.ExecuteNonQuery() != 1) throw new InvalidOperationException("Missing stack.");
        }
        var result = new TradeHandler.ReceivedStack(uid, total, added);
        Updates.Add((side, result.Update));
        publish.Add(() =>
        {
            Equipment.Add(side, uid, gid, quantity, Equipment.Bag, effects);
            if (added != null) TradeHandler.AddLegacyItem(side, uid, gid, quantity, effects);
            else if (side.State.GetInventoryItem(uid) is { } item) item.Quantity = total;
        });
        return result;
    }

    internal static TradeSettlement? Exchange(Trade trade, GameSession a, GameSession b)
    {
        TradeSettlement changes;
        try
        {
            using var connection = new SqliteConnection(DatabaseManager.PlayersConnectionString);
            connection.Open();
            using var transaction = connection.BeginTransaction();
            changes = new(connection, transaction);
            var arrivals = new List<(GameSession Side, int Gid, int Quantity, string Effects)>();
            foreach (var (giver, receiver) in new[] { (a, b), (b, a) })
                foreach (var (uid, quantity) in trade.OfferOf(giver.CharacterId))
                {
                    var item = changes.Take(giver, uid, quantity);
                    arrivals.Add((receiver, item.Gid, quantity, item.Effects));
                }
            foreach (var item in arrivals) changes.Receive(item.Side, item.Gid, item.Quantity, item.Effects);
            long left = trade.KamasOf(a.CharacterId), right = trade.KamasOf(b.CharacterId);
            changes.Pay(a, left, right);
            changes.Pay(b, right, left);
            transaction.Commit();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Trade] Settlement failed: {ex.Message}");
            return null;
        }
        changes.Publish();
        return changes;
    }
}
