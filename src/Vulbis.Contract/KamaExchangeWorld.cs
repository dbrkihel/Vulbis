namespace Vulbis.ServerMods;

/// <summary>
/// The kamas and ogrines exchange, for a server mod that keeps a market in it. The mod's traders have no account
/// and no wallet: their offers stand among the players' and are bought by the same rules, best rate first. A rate
/// is always kamas per ogrine.
/// </summary>
public interface IKamaExchangeWorld
{
    /// <summary>The open offers, the players' and the market's.</summary>
    IReadOnlyList<ExchangeOffer> Offers();

    /// <summary>
    /// Opens offers for the market's traders and closes others of theirs, in one storage transaction. A trader has
    /// at most one open offer on each side: a second one is skipped. An offer nobody takes closes after 48 hours.
    /// </summary>
    void Update(IReadOnlyList<ExchangeNewOffer> open, IReadOnlyList<long> close);

    /// <summary>
    /// A trader takes from the best offers, the players' included, up to that many ogrines and no worse than the
    /// rate. Players are paid as for any trade. <paramref name="at"/> dates a trade of the time the server was off.
    /// Returns how many ogrines changed hands.
    /// </summary>
    long Trade(int trader, bool buyOgrines, long ogrines, long rateLimit, DateTimeOffset? at = null);

    /// <summary>When the last trade took place. Null when there has been none.</summary>
    DateTimeOffset? LastTrade();

    /// <summary>Writes down trades between the market's own traders for a time nobody watched, for the rate history.</summary>
    void RecordPast(IReadOnlyList<ExchangePastTrade> trades);

    /// <summary>Drops the market's own records older than any history shown.</summary>
    void ForgetOld();
}

/// <summary>An open offer. <see cref="Trader"/> is the market's trader number, or 0 for a player's offer.</summary>
public sealed record ExchangeOffer(long Id, int Trader, bool SellsOgrines, long Ogrines, long Rate, DateTimeOffset Opened);

public sealed record ExchangeNewOffer(int Trader, bool SellsOgrines, long Ogrines, long Rate);

public sealed record ExchangePastTrade(DateTimeOffset At, long Ogrines, long Rate);
