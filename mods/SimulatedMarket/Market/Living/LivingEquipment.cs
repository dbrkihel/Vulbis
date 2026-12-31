using System.Text.Json;

namespace Vulbis.SimulatedMarket.Living;

/// <summary>
/// The buyers and sellers of the equipment marketplace. No two pieces are alike there, so a buyer does not simply take
/// the cheapest: they compare what each one asks with what it is worth, and mostly take one of the best bargains.
/// The pieces the market sells come from <see cref="EquipmentFamilyStock"/>; here is decided when they sell, for how
/// much they are offered, and how long an item is missing after one was bought.
/// </summary>
public sealed class LivingEquipment
{
    public const int House = 1262;
    /// <summary>How much buyers care about the price, and how good a deal not buying at all is.</summary>
    private const double Pickiness = 8, Nothing = 0.65;
    private const double LongestWaitDays = 0.75;
    private static readonly TimeSpan LongestAbsence = TimeSpan.FromDays(7);

    private sealed class State
    {
        public long LastStep { get; set; }
        public Dictionary<int, long> MissingUntil { get; set; } = new();
    }

    private readonly ILivingHouses _houses;
    private readonly MarketBalance _balance;
    private readonly long _seller;
    private readonly double _activity;
    private readonly Action<string> _log;
    private readonly Random _random;
    private readonly string _path;
    private readonly State _state;
    private readonly object _gate = new();
    /// <summary>Each piece on sale against an ordinary one of its item: read once, as a piece never changes.</summary>
    private Dictionary<int, double> _factors = new();
    private Func<int, string, double?> _appraise = (_, _) => null;

    public LivingEquipment(string directory, ILivingHouses houses, MarketBalance balance, long sellerAccount, double activity, Action<string> log, Random? random = null)
    {
        (_houses, _balance, _seller, _activity, _log, _random) = (houses, balance, sellerAccount, activity, log, random ?? new Random());
        _path = Path.Combine(directory, "living-equipment.json");
        _state = File.Exists(_path) ? JsonSerializer.Deserialize<State>(File.ReadAllText(_path)) ?? new() : new();
    }

    /// <summary>Whether the pieces on sale, if there are any, were priced before this market existed.</summary>
    public bool Opening => _state.LastStep == 0;

    public long SoldForPlayers { get; private set; }

    /// <param name="appraise">The worth of a piece against an ordinary one of its item; null for an item the market does not know.</param>
    public void Use(Func<int, string, double?> appraise)
    {
        _appraise = appraise;
        _factors = new();
    }

    /// <summary>The price somebody asks for a piece now.</summary>
    public long Asked(int gid, string effects)
    {
        double worth = _balance.UnitValue(gid, DateTimeOffset.UtcNow) * (_appraise(gid, effects) ?? 1);
        double idea = _random.NextDouble() > 0.92 ? 0.12 + 0.25 * Math.Abs(MarketCrowd.Normal(_random)) : 0.02 + 0.08 * MarketCrowd.Normal(_random);
        return MarketCrowd.Typed(_random, Math.Max(1, worth * Math.Exp(idea)));
    }

    /// <summary>Whether nobody has the item to sell for now.</summary>
    public bool Missing(int gid, long now)
    {
        lock (_gate) return _state.MissingUntil.TryGetValue(gid, out long until) && until > now;
    }

    /// <summary>Whether whoever sells that piece has had enough of waiting: they take it back after two to five days.</summary>
    public static bool TiredOfWaiting(int listing, long listed, long now)
        => listed > 0 && now - listed > 86400 * (2 + 3 * MarketNoise.Unit((ulong)listing));

    /// <summary>One of the market's pieces was bought: the next seller of that item takes some time to come.</summary>
    public void Bought(int gid, DateTimeOffset now)
    {
        double units = Math.Max(0.1, (_balance.Find(gid)?.UnitsPerDay ?? 1) * _activity * _balance.MoodOf(gid).Supply);
        double days = Math.Min(LongestWaitDays, -Math.Log(1 - _random.NextDouble()) / units);
        lock (_gate) _state.MissingUntil[gid] = now.ToUnixTimeSeconds() + (long)(days * 86400);
    }

    public void Step(DateTimeOffset now)
    {
        var from = DateTimeOffset.FromUnixTimeSeconds(_state.LastStep);
        if (!Opening && from < now)
        {
            if (now - from > LongestAbsence) from = now - LongestAbsence;
            Trade(from, now);
        }
        lock (_gate)
        {
            _state.LastStep = now.ToUnixTimeSeconds();
            foreach (int gid in _state.MissingUntil.Where(m => m.Value <= _state.LastStep).Select(m => m.Key).ToArray()) _state.MissingUntil.Remove(gid);
            string temporary = _path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(_state));
            File.Move(temporary, _path, true);
        }
    }

    private void Trade(DateTimeOffset from, DateTimeOffset now)
    {
        double days = (now - from).TotalDays;
        // Over a long absence the hours of the day even out.
        double busy = days * _activity * (days > 0.5 ? 1 : MarketCrowd.Activity(now.ToLocalTime()));
        var factors = new Dictionary<int, double>();
        var leaving = new List<int>();
        int bought = 0;
        foreach (var item in _houses.Lots([House]).GroupBy(l => l.Gid))
        {
            if (_balance.Find(item.Key) is not { } good) continue;
            double unit = _balance.UnitValue(item.Key, now);
            var pieces = new List<(LotOnSale Lot, double Ratio)>();
            foreach (var lot in item)
            {
                if (!_factors.TryGetValue(lot.Id, out double factor)) factor = _appraise(lot.Gid, lot.Effects ?? "") ?? 0;
                factors[lot.Id] = factor;
                if (factor > 0) pieces.Add((lot, lot.Price / (unit * factor)));
            }
            void Sell(int index)
            {
                var lot = pieces[index].Lot;
                pieces.RemoveAt(index);
                if (lot.SellerAccount == _seller) { leaving.Add(lot.Id); Bought(lot.Gid, now); return; }
                if (!_houses.Buy(lot.Id, lot.Price)) return;
                bought++;
                SoldForPlayers += lot.Price;
                _balance.Traded(lot.Gid, -1);
                _log($"Bought from account {lot.SellerAccount}: piece {lot.Gid} for {lot.Price}.");
            }
            for (int buyers = MarketCrowd.Count(_random, good.UnitsPerDay * busy * _balance.MoodOf(item.Key).Demand); buyers > 0 && pieces.Count > 0; buyers--)
            {
                double draw = _random.NextDouble() * (Nothing + pieces.Sum(p => Appeal(p.Ratio)));
                int index = 0;
                while (index < pieces.Count && (draw -= Appeal(pieces[index].Ratio)) >= 0) index++;
                if (index < pieces.Count) Sell(index);
            }
            // A piece given away does not last: resellers watch for them.
            for (int i = pieces.Count - 1; i >= 0; i--)
                if (pieces[i].Ratio < 0.7 && _random.NextDouble() < 1 - Math.Exp(-days * 96)) Sell(i);
        }
        _factors = factors;
        if (leaving.Count > 0) _houses.Withdraw(leaving);
        if (days > 1 / 24.0) _log($"Equipment caught up {days * 24:0} h: {leaving.Count} pieces of the market sold, {bought} bought from players.");
    }

    private static double Appeal(double ratio) => Math.Min(50, Math.Pow(ratio, -Pickiness));
}
