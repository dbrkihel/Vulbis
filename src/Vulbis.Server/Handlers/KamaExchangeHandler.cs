using System.Security.Cryptography;
using Vulbis.Protocol;
using Vulbis.Protocol.Game;
using Vulbis.Server.Managers;
using Vulbis.Server.Network;

namespace Vulbis.Server.Handlers;

/// <summary>What the player asked of the exchange and has not confirmed yet.</summary>
internal sealed record PendingExchange(string Token, BakNativePacket.Listing Order);

/// <summary>
/// The kamas and ogrines exchange (BaK) inside the game, as the 3.8.4.9 client speaks it. The offers, rates and
/// balances the window shows come from <see cref="BakHttpApi"/>; what changes something goes through here.
/// </summary>
/// <remarks>
/// <para>Read in the client's own code (class <c>eun</c> receives, <c>eum</c> asks, <c>WebBakUi</c> shows), in the
/// letters of 3.6.10.10 that <see cref="Protocol.Game.Wire.RawMessages"/> translates:</para>
/// <code>
///   C lrm { 1 kamas, 2 action, 3 rate, 4 ogrines }           a button of the window
///   S lrs { 1 kamas, 2 token, 3 action, 4 ogrines, 5 rate }  the window asks the player to confirm
///   C lre { 1 token }                                        confirmed
///   S lrc { 1 result, 2 action }                             an offer or a transfer: done, or why not
///   S lrn { 1 amount, 2 { lrc }, 3 address }                 an immediate purchase: done, or why not
///   C lrk { 1 offer, 3 kind }                                cancel an offer
///   C lrr {}                                                 what the exchange owes this account: S lrg
///   C lrf {}                                                 "recover my kamas": S lrc for the action Transfer
/// </code>
/// </remarks>
internal static class KamaExchangeHandler
{
    internal enum ExchangeAction { None, Transfer, Cancel, OfferKamas, OfferOgrines, BuyKamas, BuyOgrines }

    /// <summary>The client's own list; each one but Done has its sentence in the window (ui.bak.error…).</summary>
    internal enum ExchangeResult
    {
        Unknown = 0, NothingOffered = 2, OneOfferAtATime = 3, NotEnoughKamas = 4, NotEnoughOgrines = 5, ServiceDown = 6,
        OwnOffer = 8, Done = 9, LinkedOgrines = 10, RateChanged = 11,
    }

    /// <summary>One of the window's requests, by its 3.6.10.10 letters. False when it is none of them.</summary>
    internal static async Task<bool> TryHandleAsync(GameSession session, string typeUrl, byte[] payload)
    {
        if (typeUrl == Op.Uri("lrm")) await AskAsync(session, payload);
        else if (typeUrl == Op.Uri("lre")) await ConfirmAsync(session, payload);
        else if (typeUrl == Op.Uri("lrk")) await CancelAsync(session, payload);
        else if (typeUrl == Op.Uri("lrr")) await SendOwedAsync(session);
        else if (typeUrl == Op.Uri("lrf")) await TransferAsync(session);
        else return false;
        return true;
    }

    /// <summary>Nothing is taken yet: the order is kept under a token and the client is told to ask its player.</summary>
    private static async Task AskAsync(GameSession session, byte[] frame)
    {
        var fields = Fields(frame, "lrm");
        var order = new BakNativePacket.Listing(Number(fields, 1), (int)Number(fields, 2), (int)Number(fields, 3), Number(fields, 4));
        session.State.PendingExchange = null;
        if ((ExchangeAction)order.Action is < ExchangeAction.OfferKamas or > ExchangeAction.BuyOgrines) return;
        if (!BakExchangeService.Valid(order))
        {
            await RefuseAsync(session, order.Action, ExchangeResult.NothingOffered);
            return;
        }
        var pending = new PendingExchange(Convert.ToHexString(RandomNumberGenerator.GetBytes(12)), order);
        session.State.PendingExchange = pending;
        await session.SendAsync(ConnectionProtocol.Push("lrs", Pb.New().Var(1, order.Kamas).Str(2, pending.Token)
            .Var(3, order.Action).Var(4, order.Ogrines).Var(5, order.Rate).Build()));
    }

    private static async Task ConfirmAsync(GameSession session, byte[] frame)
    {
        string token = System.Text.Encoding.UTF8.GetString(Fields(frame, "lre").FirstOrDefault(f => f.FieldNumber == 1 && f.WireType == 2)?.BytesValue ?? []);
        // Each confirmation is good for one order: a second click finds nothing to do.
        if (session.State.PendingExchange is not { } pending || pending.Token != token) return;
        session.State.PendingExchange = null;
        var order = pending.Order;
        try
        {
            await BakExchangeService.ExecuteAsync(session, order, replay: false);
        }
        catch (Exception ex) when (ex is ShopException or OverflowException)
        {
            Program.LogDebug($"[BaK] Action {order.Action} refused ({(ex as ShopException)?.Code ?? "amount_overflow"}).");
            await RefuseAsync(session, order.Action, ResultOf(ex));
            return;
        }
        if ((ExchangeAction)order.Action is ExchangeAction.BuyKamas or ExchangeAction.BuyOgrines)
        {
            long received = (ExchangeAction)order.Action == ExchangeAction.BuyKamas ? order.Kamas : order.Ogrines;
            await session.SendAsync(ConnectionProtocol.Push("lrn", Pb.New().Var(1, received)
                .Msg(2, Outcome(order.Action, ExchangeResult.Done)).Build()));
            await DeliverAsync(session);
        }
        else await TellAsync(session, order.Action, ExchangeResult.Done);
    }

    private static async Task CancelAsync(GameSession session, byte[] frame)
    {
        long id = Number(Fields(frame, "lrk"), 1);
        const int action = (int)ExchangeAction.Cancel;
        try
        {
            BakExchangeStore.Live.CancelBid(session.AccountId, id);
        }
        catch (ShopException ex)
        {
            Program.LogDebug($"[BaK] Offer {id} not cancelled ({ex.Code}).");
            await TellAsync(session, action, ResultOf(ex));
            return;
        }
        await DeliverAsync(session);
        await TellAsync(session, action, ExchangeResult.Done);
    }

    private static async Task TransferAsync(GameSession session)
        => await TellAsync(session, (int)ExchangeAction.Transfer, await DeliverAsync(session) ? ExchangeResult.Done : ExchangeResult.ServiceDown);

    /// <summary>What the exchange owes: the sum the window offers to recover.</summary>
    private static Task SendOwedAsync(GameSession session)
    {
        var owed = BakExchangeStore.Live.Buffer(session.AccountId, session.ServerId);
        var list = Pb.New();
        if (owed.Kamas > 0) list.Msg(1, Pb.New().Var(1, owed.Id).Var(2, owed.Kamas));
        return session.SendAsync(ConnectionProtocol.Push("lrg", list.Build()));
    }

    /// <summary>
    /// The kamas the exchange owes the account go to its bank, and the player is told as the game does. Done as the
    /// character enters the world too, for what was sold meanwhile. False when they had to stay where they were.
    /// </summary>
    internal static async Task<bool> DeliverAsync(GameSession session)
    {
        long delivered;
        try { delivered = BakExchangeStore.Live.DeliverToBank(session.AccountId, session.ServerId); }
        catch (ShopException ex)
        {
            Program.LogDebug($"[BaK] Kamas of account {session.AccountId} not delivered ({ex.Code}).");
            return false;
        }
        if (delivered == 0) return true;
        await session.SendAsync(InfoMessages.Message(InfoMessages.ExchangeBankCredited, delivered.ToString()));
        await BankHandler.RefreshWindowsAsync(session.AccountId, null);
        return true;
    }

    private static ExchangeResult ResultOf(Exception ex) => (ex as ShopException)?.Code switch
    {
        "insufficient_kamas" => ExchangeResult.NotEnoughKamas,
        "insufficient_unlinked_ogrines" => ExchangeResult.LinkedOgrines,
        "insufficient_ogrines" => ExchangeResult.NotEnoughOgrines,
        "existing_active_offer" => ExchangeResult.OneOfferAtATime,
        "own_offer" => ExchangeResult.OwnOffer,
        "offers_unavailable" or "rate_changed" => ExchangeResult.RateChanged,
        "invalid_exchange_amount" or "exchange_amount_mismatch" or "invalid_ogrine_amount" => ExchangeResult.NothingOffered,
        _ => ExchangeResult.Unknown,
    };

    private static Task RefuseAsync(GameSession session, int action, ExchangeResult why)
        => (ExchangeAction)action is ExchangeAction.BuyKamas or ExchangeAction.BuyOgrines
            ? session.SendAsync(ConnectionProtocol.Push("lrn", Pb.New().Msg(2, Outcome(action, why)).Build()))
            : TellAsync(session, action, why);

    private static Task TellAsync(GameSession session, int action, ExchangeResult result)
        => session.SendAsync(ConnectionProtocol.Push("lrc", Outcome(action, result).Build()));

    private static Pb Outcome(int action, ExchangeResult result) => Pb.New().Var(1, (int)result).Var(2, action);

    private static List<ProtoField> Fields(byte[] frame, string letters)
        => ProtoMessage.Parse(ConnectionProtocol.ReadPayload(frame, letters) ?? []).Fields;

    private static long Number(List<ProtoField> fields, int number)
        => fields.FirstOrDefault(f => f.FieldNumber == number && f.WireType == 0)?.VarIntValue ?? 0;
}
