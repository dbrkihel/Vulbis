using Vulbis.Server.Managers;
using Vulbis.ServerMods;

namespace Vulbis.Server.Mods;

/// <summary><see cref="IKamaExchangeWorld"/> over the order book of the world's own server. Trader n is account -n there.</summary>
internal sealed class KamaExchangeWorld(Func<BakExchangeStore>? store = null, long? server = null) : IKamaExchangeWorld
{
    private BakExchangeStore Book => store?.Invoke() ?? BakExchangeStore.Live;
    private long Server => server ?? DatabaseManager.DefaultServerId;

    private static long Account(int trader)
        => trader > 0 ? -(long)trader : throw new ArgumentOutOfRangeException(nameof(trader), "A trader's number starts at 1.");

    public IReadOnlyList<ExchangeOffer> Offers()
        => Book.OpenBids(Server).Select(b => new ExchangeOffer(b.Id, b.Account < 0 ? (int)-b.Account : 0, b.SellingOgrines,
            b.RemainingOgrines, b.Rate, DateTimeOffset.FromUnixTimeSeconds(b.CreatedUtc))).ToArray();

    public void Update(IReadOnlyList<ExchangeNewOffer> open, IReadOnlyList<long> close)
        => Book.KeepMarket(Server, open.Select(o => (Account(o.Trader), o.SellsOgrines, o.Ogrines, o.Rate)).ToArray(), close);

    public long Trade(int trader, bool buyOgrines, long ogrines, long rateLimit, DateTimeOffset? at = null)
        => Book.MarketTrade(Server, Account(trader), buyOgrines, ogrines, rateLimit, at?.ToUnixTimeSeconds());

    public DateTimeOffset? LastTrade()
        => Book.LastTrade(Server) is { } at ? DateTimeOffset.FromUnixTimeSeconds(at) : null;

    public void RecordPast(IReadOnlyList<ExchangePastTrade> trades)
        => Book.RecordPast(Server, trades.Select(t => new BakPastTrade(t.At.ToUnixTimeSeconds(), t.Ogrines, t.Rate)).ToArray());

    public void ForgetOld() => Book.ForgetOldMarket(Server);
}
