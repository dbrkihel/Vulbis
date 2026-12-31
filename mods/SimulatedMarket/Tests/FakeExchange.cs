using Vulbis.ServerMods;

namespace Vulbis.SimulatedMarket.Tests;

/// <summary>The exchange of the server in memory, with its rules: best rate first, one offer per trader and side, 48 hours.</summary>
internal sealed class FakeExchange(Func<DateTimeOffset> clock) : IKamaExchangeWorld
{
    private readonly List<ExchangeOffer> _offers = [];
    private long _next;
    public List<ExchangePastTrade> Trades { get; } = [];

    /// <summary>What the player's offers have brought so far, in ogrines.</summary>
    public long PlayerSold { get; private set; }

    public long PlayerOffers(bool sellsOgrines, long ogrines, long rate)
    {
        _offers.Add(new(++_next, 0, sellsOgrines, ogrines, rate, clock()));
        return _next;
    }

    public long PlayerTakes(bool buyOgrines, long ogrines) => Take(buyOgrines, ogrines, buyOgrines ? long.MaxValue : 1, clock());

    public IReadOnlyList<ExchangeOffer> Offers()
    {
        _offers.RemoveAll(o => clock() - o.Opened >= TimeSpan.FromHours(48));
        return _offers.ToArray();
    }

    public void Update(IReadOnlyList<ExchangeNewOffer> open, IReadOnlyList<long> close)
    {
        _offers.RemoveAll(o => o.Trader > 0 && close.Contains(o.Id));
        foreach (var o in open)
            if (!_offers.Any(x => x.Trader == o.Trader && x.SellsOgrines == o.SellsOgrines))
                _offers.Add(new(++_next, o.Trader, o.SellsOgrines, o.Ogrines, o.Rate, clock()));
    }

    public long Trade(int trader, bool buyOgrines, long ogrines, long rateLimit, DateTimeOffset? at = null)
        => Take(buyOgrines, ogrines, rateLimit, at ?? clock());

    private long Take(bool buy, long ogrines, long limit, DateTimeOffset at)
    {
        long left = ogrines;
        var side = Offers().Where(o => o.SellsOgrines == buy && (buy ? o.Rate <= limit : o.Rate >= limit));
        foreach (var o in (buy ? side.OrderBy(o => o.Rate) : side.OrderByDescending(o => o.Rate)).ToArray())
        {
            if (left == 0) break;
            long fill = Math.Min(left, o.Ogrines);
            left -= fill;
            _offers.Remove(o);
            if (fill < o.Ogrines) _offers.Add(o with { Ogrines = o.Ogrines - fill });
            if (o.Trader == 0) PlayerSold += fill;
            Trades.Add(new(at, fill, o.Rate));
        }
        return ogrines - left;
    }

    public DateTimeOffset? LastTrade() => Trades.Count == 0 ? null : Trades.Max(t => t.At);
    public void RecordPast(IReadOnlyList<ExchangePastTrade> trades) => Trades.AddRange(trades);
    public void ForgetOld() { }
}
