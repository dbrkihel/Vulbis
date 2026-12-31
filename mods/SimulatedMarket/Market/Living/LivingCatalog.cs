using System.Text.Json;
using Vulbis.SimulatedMarket.Hosting;

namespace Vulbis.SimulatedMarket.Living;

/// <summary>A lot the market may sell: the item, the size, the level of a pet or a ride, and its price against the item's value.</summary>
public sealed record LotKind(int House, int Gid, int Quantity, int? Level, double PriceFactor, int Effects, int MostCopies)
{
    public (int House, int Gid, int Quantity, int? Level) Key => (House, Gid, Quantity, Level);
}

/// <summary>A lot on sale, whoever sells it. Effects are given for equipment only.</summary>
public sealed record LotOnSale(int Id, int House, int Gid, int Quantity, long Price, long SellerAccount, int? Level = null, string? Effects = null);

/// <summary>The marketplaces, as far as the living market touches them.</summary>
public interface ILivingHouses
{
    /// <summary>Every lot on sale there, players' included.</summary>
    IReadOnlyList<LotOnSale> Lots(IReadOnlyCollection<int> houses);

    /// <summary>One result for each lot, in order: its id, or why the house refused it.</summary>
    IReadOnlyList<CatalogPublishResult> Publish(IReadOnlyList<CatalogToPublish> lots);

    void Withdraw(IReadOnlyList<int> ids);

    /// <summary>Somebody of the market buys a player's lot: the player is paid. False when it is gone or its price has changed.</summary>
    bool Buy(int id, long price);
}

/// <summary>
/// The sellers and buyers of the marketplaces where things sell by the lot. Sellers come, look at the cheapest lot and
/// at what the item is worth, and type a price; buyers come and take the cheapest lot if it is not too dear, a
/// player's or not. So prices spread, sellers undercut each other, a lot somebody buys is not replaced at once, and a
/// player's lot sells sooner or later (or never) by its price.
/// </summary>
public sealed class LivingCatalog
{
    private const double BusiestLotsPerDay = 96, LeastLotsPerDay = 0.25;
    private const int SafetyCap = 100_000;
    private static readonly TimeSpan LongestRound = TimeSpan.FromMinutes(30), LongestAbsence = TimeSpan.FromDays(7), Opening = TimeSpan.FromDays(3);
    /// <summary>In what sizes an item is bought, as shares of all its units.</summary>
    private static readonly Dictionary<int, double> Shares = new() { [1] = 0.10, [10] = 0.25, [100] = 0.45, [1000] = 0.20 };

    private sealed record Stand(LotKind Kind, double LotsPerDay, double Copies);
    /// <summary>A lot in a stand while time passes: Id 0 is one that somebody has just thought of putting on sale.</summary>
    private readonly record struct Lot(int Id, long Price, bool Players);
    private sealed class State { public long LastStep { get; set; } }

    private readonly ILivingHouses _houses;
    private readonly MarketBalance _balance;
    private readonly long _seller;
    private readonly double _activity;
    private readonly Action<string> _log;
    private readonly Random _random;
    private readonly string _path;
    private readonly State _state;
    private readonly HashSet<(int, int, int, int?)> _refused = new();
    private Stand[] _stands = [];
    private HashSet<int> _levelled = new();
    private int[] _houseIds = [];
    private Dictionary<int, int> _listings = new();

    public LivingCatalog(string directory, ILivingHouses houses, MarketBalance balance, long sellerAccount, double activity, Action<string> log, Random? random = null)
    {
        (_houses, _balance, _seller, _activity, _log, _random) = (houses, balance, sellerAccount, activity, log, random ?? new Random());
        _path = Path.Combine(directory, "living-market.json");
        _state = File.Exists(_path) ? JsonSerializer.Deserialize<State>(File.ReadAllText(_path)) ?? new() : new();
    }

    public int Listings(int house) => Volatile.Read(ref _listings).GetValueOrDefault(house);
    public int Listings() => Volatile.Read(ref _listings).Values.Sum();
    public long SoldForPlayers { get; private set; }

    /// <summary>What the market sells from now on. Lots of the market in these houses that are no longer in the plan leave.</summary>
    public void Use(IReadOnlyList<LotKind> kinds, IReadOnlyCollection<int> houses, ulong world)
    {
        var stands = new List<Stand>();
        foreach (var item in kinds.GroupBy(k => k.Gid))
        {
            if (_balance.Find(item.Key) is not { } good) continue;
            double shares = item.Select(k => k.Quantity).Distinct().Sum(q => Shares.GetValueOrDefault(q, 0.1));
            int levels = Math.Max(1, item.Select(k => k.Level).Distinct().Count());
            foreach (var kind in item)
            {
                double bought = good.UnitsPerDay * _activity * Shares.GetValueOrDefault(kind.Quantity, 0.1) / shares / kind.Quantity / levels;
                // Nobody bothers to pile up a hundred of what sells by the unit.
                if (kind.Quantity >= 100 && bought < LeastLotsPerDay) continue;
                double habit = 0.7 + 0.6 * MarketNoise.Unit(MarketNoise.Seed(world, "stand", (long)kind.Gid * 10_000 + kind.Quantity + (kind.Level ?? 0)));
                double copies = Math.Clamp(1.3 + 1.1 * Math.Log(1 + Math.Min(bought, BusiestLotsPerDay)) * habit, 1, kind.MostCopies);
                // Even what hardly sells comes back within the day: a player alone must be able to find it.
                stands.Add(new Stand(kind, Math.Clamp(bought, copies, BusiestLotsPerDay), copies));
            }
        }
        double total = stands.Sum(s => s.Copies);
        if (total > SafetyCap * 0.8)
            stands = stands.Select(s => s with { Copies = s.Copies * SafetyCap * 0.8 / total }).ToList();
        _stands = stands.ToArray();
        _levelled = kinds.Where(k => k.Level != null).Select(k => k.Gid).ToHashSet();
        _houseIds = houses.ToArray();
        _refused.Clear();
        _log($"Living market: {_stands.Length} kinds of lots, about {stands.Sum(s => s.Copies):0} on sale at a time.");
    }

    /// <summary>The next step opens the market again, with new lots of its own.</summary>
    public void Restart() => _state.LastStep = 0;

    /// <summary>The market lives up to that moment; the first time, up to a state three days of trade would have left.</summary>
    public void Step(DateTimeOffset now)
    {
        if (_stands.Length == 0) return;
        bool opening = _state.LastStep == 0;
        var from = DateTimeOffset.FromUnixTimeSeconds(_state.LastStep);
        var earliest = now - (opening ? Opening : LongestAbsence);
        if (from < earliest) from = earliest;
        if (from >= now) return;

        var onSale = new Dictionary<(int, int, int, int?), List<LotOnSale>>();
        var leaving = new List<int>();
        var kinds = _stands.Select(s => s.Kind.Key).ToHashSet();
        foreach (var lot in _houses.Lots(_houseIds))
        {
            var key = (lot.House, lot.Gid, lot.Quantity, _levelled.Contains(lot.Gid) ? lot.Level : null);
            if (lot.SellerAccount == _seller && (opening || !kinds.Contains(key))) { leaving.Add(lot.Id); continue; }
            if (!onSale.TryGetValue(key, out var list)) onSale[key] = list = new();
            list.Add(lot);
        }

        var coming = new List<CatalogToPublish>();
        var buying = new List<LotOnSale>();
        var counts = new Dictionary<int, int>();
        foreach (var stand in _stands)
        {
            var kind = stand.Kind;
            var before = onSale.GetValueOrDefault(kind.Key);
            var lots = before?.Select(l => new Lot(l.Id, l.Price, l.SellerAccount != _seller)).OrderBy(l => l.Price).ToList() ?? [];
            // An absence of a week matters to what a player left on sale; the market's own lots only remember the last days.
            var start = lots.Exists(l => l.Players) || now - from < Opening ? from : now - Opening;
            Live(stand, lots, start, now, opening);

            var left = lots.Where(l => l.Id != 0).Select(l => l.Id).ToHashSet();
            foreach (var gone in before?.Where(l => !left.Contains(l.Id)) ?? [])
                if (gone.SellerAccount == _seller) leaving.Add(gone.Id); else buying.Add(gone);
            if (!_refused.Contains(kind.Key))
                foreach (var lot in lots.Where(l => l.Id == 0))
                    coming.Add(new CatalogToPublish(kind.House, kind.Gid, kind.Quantity, lot.Price, kind.Effects, kind.Level));
            counts[kind.House] = counts.GetValueOrDefault(kind.House) + lots.Count(l => !l.Players);
        }

        if (leaving.Count > 0) _houses.Withdraw(leaving);
        foreach (var lot in buying)
            if (_houses.Buy(lot.Id, lot.Price))
            {
                _balance.Traded(lot.Gid, -lot.Quantity);
                SoldForPlayers += lot.Price;
                _log($"Bought from account {lot.SellerAccount}: {lot.Gid} x{lot.Quantity} for {lot.Price}.");
            }
        int refused = 0;
        if (coming.Count > 0)
        {
            var results = _houses.Publish(coming);
            for (int i = 0; i < results.Count; i++)
                if (results[i].Refusal is { } why)
                {
                    if (refused++ < 10) _log($"The house refuses {coming[i].ItemId} x{coming[i].Quantity}: {why}");
                    _refused.Add((coming[i].HouseId, coming[i].ItemId, coming[i].Quantity, coming[i].Level));
                }
        }
        Volatile.Write(ref _listings, counts);
        _state.LastStep = now.ToUnixTimeSeconds();
        Save();
        if (opening || now - from > TimeSpan.FromHours(1))
            _log($"Living market caught up {(now - from).TotalHours:0} h: {counts.Values.Sum()} lots on sale, {leaving.Count} gone, {buying.Count} bought from players, {refused} refused.");
    }

    private void Live(Stand stand, List<Lot> lots, DateTimeOffset from, DateTimeOffset now, bool opening)
    {
        if (opening)
        {
            double worth = Worth(stand, from);
            for (int i = MarketCrowd.Count(_random, stand.Copies); i > 0; i--) Add(lots, Asked(worth, lots));
        }
        var mood = _balance.MoodOf(stand.Kind.Gid);
        while (from < now)
        {
            var to = now - from > LongestRound * 1.5 ? from + LongestRound : now;
            Round(stand, lots, Worth(stand, to), (to - from).TotalDays * MarketCrowd.Activity(to.ToLocalTime()), (to - from).TotalDays, mood);
            from = to;
        }
    }

    private double Worth(Stand stand, DateTimeOffset at)
    {
        // Time saved by a thousand of them is worth a little; so is not having to buy ten.
        double size = stand.Kind.Quantity switch { 10 => 0.99, 100 => 1.01, 1000 => 1.04, _ => 1 };
        return Math.Max(1, _balance.UnitValue(stand.Kind.Gid, at) * stand.Kind.PriceFactor * stand.Kind.Quantity * size);
    }

    /// <param name="busy">Those days again, counted in ordinary hours: an evening is worth more than a night.</param>
    private void Round(Stand stand, List<Lot> lots, double worth, double busy, double days, Mood mood)
    {
        double flow = stand.LotsPerDay * busy, copies = stand.Copies * Math.Clamp(mood.Stock, 0.3, 2);
        for (int buyers = MarketCrowd.Count(_random, flow * mood.Demand); buyers > 0 && lots.Count > 0; buyers--)
            if (lots[0].Price <= worth * Math.Exp(0.07 + 0.15 * MarketCrowd.Normal(_random))) lots.RemoveAt(0);
        // Resellers live on what goes for much less than it is worth, and they are quick.
        while (lots.Count > 0 && lots[0].Price < worth * 0.78 && _random.NextDouble() < 1 - Math.Exp(-days * 1440 / (lots[0].Price < worth * 0.6 ? 3 : 10)))
            lots.RemoveAt(0);
        // Too dear for too long: the seller takes it back.
        for (int i = lots.Count - 1; i >= 0; i--)
            if (!lots[i].Players && _random.NextDouble() < 1 - Math.Exp(-days * (lots[i].Price > worth * 1.3 ? 2.5 : 0.15))) lots.RemoveAt(i);
        for (int sellers = MarketCrowd.Count(_random, flow * mood.Supply * Math.Clamp(2 - 1.4 * lots.Count / copies, 0, 2)); sellers > 0; sellers--)
            Add(lots, Asked(worth, lots));
    }

    /// <summary>The price a seller types: under the cheapest lot when it is a fair price, their own idea of it otherwise.</summary>
    private long Asked(double worth, List<Lot> lots)
    {
        double mood = _random.NextDouble();
        if (mood < 0.45 && lots.Count > 0 && lots[0].Price >= worth * 0.85 && lots[0].Price <= worth * 1.5)
            return mood < 0.28 ? Math.Max(1, lots[0].Price - 1) : MarketCrowd.Typed(_random, lots[0].Price * (0.96 + 0.035 * _random.NextDouble()));
        double idea = mood > 0.93 ? 0.15 + 0.3 * Math.Abs(MarketCrowd.Normal(_random)) : 0.005 + 0.09 * MarketCrowd.Normal(_random);
        return MarketCrowd.Typed(_random, worth * Math.Exp(idea));
    }

    private static void Add(List<Lot> lots, long price)
    {
        int at = lots.FindIndex(l => l.Price > price);
        lots.Insert(at < 0 ? lots.Count : at, new Lot(0, price, false));
    }

    private void Save()
    {
        string temporary = _path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(_state));
        File.Move(temporary, _path, true);
    }
}
