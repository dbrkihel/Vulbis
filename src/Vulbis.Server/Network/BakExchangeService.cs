using Vulbis.Protocol.Game;
using Vulbis.Server.Managers;

namespace Vulbis.Server.Network;

/// <summary>
/// Keep live character Kamas and the BaK buffer in sync under the same game
/// session turn. A plain HTTP request cannot name a different paying character.
/// </summary>
internal static class BakExchangeService
{
    internal static bool Valid(BakNativePacket.Listing order)
        => order.Kamas is >= 1 and <= BakExchangeStore.MaximumKamas
           && order.Ogrines is >= 1 and <= BakExchangeStore.MaximumOgrines
           && order.Rate is >= 1 and <= (int)BakExchangeStore.MaximumRate;

    /// <summary>
    /// An order from the game itself, paid by the character who gives it (and the account's bank for what it
    /// lacks). The actions are the client's own: 3 offers kamas, 4 offers ogrines, 5 buys kamas from the offers
    /// there are, 6 buys ogrines. Throws a <see cref="ShopException"/> with the reason when it cannot be done;
    /// nothing has changed then. The caller holds the session's packet turn: do not take it again here.
    /// </summary>
    internal static async Task ExecuteAsync(GameSession session, BakNativePacket.Listing order, bool replay)
    {
        if (!session.IsAuthenticated || !session.IsInWorld || session.AccountId <= 0
            || session.CharacterId <= 0 || session.ServerId <= 0 || !session.HasTransport)
            throw new ShopException(409, "active_character_required");
        if (session.State.Trade is not null || session.State.Commission is not null || session.State.Barter is not null)
            throw new ShopException(409, "inventory_busy");
        if (order.Action is < 3 or > 6) throw new ShopException(400, "unsupported_action");
        if (!Valid(order)) throw new ShopException(400, "invalid_exchange_amount");

        var market = BakExchangeStore.Live;
        bool paysKamas = order.Action is 3 or 6;
        long before = session.State.Kamas, bankBefore = 0;
        if (paysKamas)
        {
            // Persist pending quest/gameplay Kama awards before the saved row is debited.
            DatabaseManager.SaveCurrentCharacter();
            bankBefore = Bank.KamasOf(session.AccountId);
        }
        if (order.Action is 3 or 4)
        {
            var bid = market.CreateBid(session.AccountId, session.ServerId, order.Action == 4,
                order.Ogrines, order.Kamas, order.Rate, paysKamas ? session.CharacterId : 0);
            Program.LogDebug($"[BaK] Native {(bid.SellingOgrines ? "Ogrine" : "Kama")} listing #{bid.Id} created.");
        }
        else
        {
            var sales = market.Buy(session.AccountId, session.ServerId, order.Action == 6,
                order.Ogrines, order.Kamas, order.Rate, paysKamas ? session.CharacterId : 0, replay);
            Program.LogDebug($"[BaK] Native purchase (action {order.Action}) completed with {sales.Count} fill(s).");
        }
        if (!paysKamas) return;

        // The committed amounts, not the requested price: matching may execute below its rate limit, and a retry
        // may return an earlier receipt without a debit.
        long committed = market.CharacterKamas(session.AccountId, session.ServerId, session.CharacterId);
        if (committed > before) throw new ShopException(409, "kamas_balance_changed");
        long fromBank = bankBefore - Bank.KamasOf(session.AccountId);
        try
        {
            session.State.Kamas = committed;
            await session.SendAsync(new KamasUpdateEvent(committed));
            if (committed < before)
                await session.SendAsync(InfoMessages.Message(InfoMessages.ExchangeCharacterDebited, (before - committed).ToString()));
            if (fromBank > 0)
            {
                await session.SendAsync(InfoMessages.Message(InfoMessages.ExchangeBankDebited, fromBank.ToString()));
                await Handlers.BankHandler.RefreshWindowsAsync(session.AccountId, null);
            }
        }
        catch
        {
            // A stale local snapshot must never overwrite a committed transaction on
            // disconnect. Force a fresh session reload.
            session.Stream?.Dispose();
            throw new ShopException(503, "trade_committed_reconnect_required");
        }
    }

    internal static async Task<BakBufferSnapshot> TransferAsync(long account, long server, long amount, bool deposit,
        BakExchangeStore? store = null)
    {
        if (account <= 0) throw new ShopException(401, "authentication_required");
        if (amount <= 0 || amount > BakExchangeStore.MaximumKamas)
            throw new ShopException(400, "invalid_kamas");
        var session = ShopService.ActiveCharacter(account)
            ?? throw new ShopException(409, "active_character_required");
        using var turn = await session.EnterTurnAsync();
        using var context = SessionContext.Push(session);
        if (!session.IsInWorld || session.AccountId != account || session.ServerId != server
            || !session.HasTransport || !SessionRegistry.TryGet(session.Id, out var current)
            || !ReferenceEquals(current, session))
            throw new ShopException(409, "active_character_changed");
        if (session.State.Trade is not null || session.State.Commission is not null
            || session.State.Barter is not null)
            throw new ShopException(409, "inventory_busy");
        long old = session.State.Kamas;
        if (deposit && old < amount) throw new ShopException(402, "insufficient_kamas");
        if (!deposit && old > BakExchangeStore.MaximumKamas - amount)
            throw new ShopException(409, "kamas_limit");
        // Persist pending quest/gameplay Kama awards before debiting the saved row.
        DatabaseManager.SaveCurrentCharacter();
        var result = (store ?? BakExchangeStore.Live)
            .TransferKamas(account, server, session.CharacterId, amount, deposit);
        try
        {
            session.State.Kamas = deposit ? old - amount : checked(old + amount);
            await session.SendAsync(new KamasUpdateEvent(session.State.Kamas));
        }
        catch
        {
            // The durable DB+buffer transaction has committed. Disallow the stale
            // in-memory snapshot from overwriting it when the session is disposed.
            session.Stream?.Dispose();
            throw new ShopException(503, "transfer_committed_reconnect_required");
        }
        return result;
    }
}
