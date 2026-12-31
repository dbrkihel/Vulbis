using System.Text.Json;
using Vulbis.ServerMods;

namespace Vulbis.SimulatedMarket.Living;

/// <summary>
/// The people on the other side of the kamas and ogrines exchange. They keep offers around a rate that moves like the
/// real one (a slow trend, quicker swings, busier evenings), and others come and take the best ones: a player's offer
/// at a fair rate finds a taker, one that asks too much waits. What a player buys or sells pushes the rate a little.
/// </summary>
public sealed class ExchangeMarket
{
    public sealed class Settings
    {
        public bool Enabled { get; set; } = true;
        /// <summary>Kamas per ogrine on the real servers; the rate moves around the part of it that this world's prices are at.</summary>
        public int ReferenceRate { get; set; } = 1300;
        /// <summary>How far the rate moves, against the usual.</summary>
        public double Volatility { get; set; } = 1;
        /// <summary>How many people trade, against the usual.</summary>
        public double Activity { get; set; } = 1;

        public void Validate()
        {
            if (ReferenceRate is < 20 or > 1_000_000 || Volatility is not (>= 0 and <= 5) || Activity is not (>= 0.1 and <= 10))
                throw new InvalidDataException("Invalid exchange settings: referenceRate 20-1000000, volatility 0-5, activity 0.1-10.");
        }
    }

    /// <summary>The push of the players on the rate is all that must be remembered; the rate itself can be worked out again.</summary>
    private sealed class State
    {
        public long LastStep { get; set; }
        public double Push { get; set; }
        public long LastCleaning { get; set; }
    }

    private const double TradesPerDay = 400, TypicalTrade = 1100, DailyOgrines = 700_000;
    private const double Limit = 0.35, PushLimit = 0.25, PushHalfLifeDays = 3;
    private const int HistoryDays = 90, FirstTaker = 10_000;
    private static readonly TimeSpan Round = TimeSpan.FromMinutes(15), OfferLife = TimeSpan.FromHours(48);
    private static readonly MarketNoise.Wave[] Waves = [new(40, 0.075), new(12, 0.045), new(3.5, 0.022), new(0.8, 0.008), new(0.1, 0.003)];
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly IKamaExchangeWorld _world;
    private readonly Settings _settings;
    private readonly PriceLevel _level;
    private readonly ulong _seed;
    private readonly string _statePath;
    private readonly Action<string> _log;
    private readonly Random _random;
    private readonly State _state;
    /// <summary>What was left of the market's own offers when it last looked: what is missing since then, players took.</summary>
    private Dictionary<long, ExchangeOffer> _left = new();

    public ExchangeMarket(string directory, IKamaExchangeWorld world, Settings settings, ulong worldSeed, Action<string> log, Random? random = null, PriceLevel? level = null)
    {
        settings.Validate();
        (_world, _settings, _log, _random, _level) = (world, settings, log, random ?? new Random(), level ?? PriceLevel.Real);
        _seed = MarketNoise.Seed(worldSeed, "exchange", 0);
        _statePath = Path.Combine(directory, "exchange-state.json");
        _state = File.Exists(_statePath) ? JsonSerializer.Deserialize<State>(File.ReadAllText(_statePath)) ?? new() : new();
    }

    /// <summary>What an ogrine is worth at a moment, in kamas.</summary>
    public double RateAt(DateTimeOffset at)
    {
        double move = Math.Clamp(_settings.Volatility * MarketNoise.At(_seed, at.ToUnixTimeSeconds() / 86400.0, Waves), -Limit, Limit);
        return _settings.ReferenceRate * _level.Now * Math.Exp(move + PushAt(at));
    }

    private double PushAt(DateTimeOffset at)
        => at.ToUnixTimeSeconds() < _state.LastStep ? 0
            : _state.Push * Math.Pow(0.5, (at.ToUnixTimeSeconds() - _state.LastStep) / 86400.0 / PushHalfLifeDays);

    /// <summary>The market lives up to that moment: called every half minute or so, and once for all the time the server was off.</summary>
    public void Step(DateTimeOffset now)
    {
        if (!_settings.Enabled) { CloseAll(); return; }
        var offers = _world.Offers();
        if (_state.LastStep == 0) Open(now);
        else FeelPlayers(offers, now);

        var from = DateTimeOffset.FromUnixTimeSeconds(_state.LastStep);
        if (now - from > OfferLife)
        {
            // Nobody's offer of that time is still open: only the rate history has to know about it.
            RecordPast(from, now - OfferLife);
            from = now - OfferLife;
        }
        while (from < now)
        {
            var to = now - from > Round * 1.5 ? from + Round : now;
            Live(from, to, now);
            from = to;
        }

        _left = _world.Offers().Where(o => o.Trader > 0).ToDictionary(o => o.Id);
        _state.Push = PushAt(now);
        _state.LastStep = now.ToUnixTimeSeconds();
        if (now.ToUnixTimeSeconds() - _state.LastCleaning > 86400)
        {
            _world.ForgetOld();
            _state.LastCleaning = now.ToUnixTimeSeconds();
        }
        Save();
    }

    /// <summary>The first day: the exchange has always been there, with three months of trades behind it.</summary>
    private void Open(DateTimeOffset now)
    {
        _state.LastStep = now.ToUnixTimeSeconds();
        if (_world.LastTrade() == null) RecordPast(now.AddDays(-HistoryDays), now);
        Refill(now, TimeSpan.MaxValue);
        _log($"Exchange opened around {RateAt(now):0} kamas per ogrine.");
    }

    /// <summary>Offers of the market that players took since the last look: buying ogrines makes them dearer, selling them cheaper.</summary>
    private void FeelPlayers(IReadOnlyList<ExchangeOffer> offers, DateTimeOffset now)
    {
        var open = offers.ToDictionary(o => o.Id);
        double taken = 0;
        foreach (var before in _left.Values)
        {
            long left = open.TryGetValue(before.Id, out var o) ? o.Ogrines : now - before.Opened >= OfferLife ? before.Ogrines : 0;
            taken += (before.SellsOgrines ? 1 : -1) * (before.Ogrines - left);
        }
        if (taken == 0) return;
        _state.Push = Math.Clamp(_state.Push + 0.25 * taken / DailyOgrines, -PushLimit, PushLimit);
    }

    /// <summary>A quarter of an hour at most: offers that no longer fit go, new ones come, and takers pass by.</summary>
    private void Live(DateTimeOffset from, DateTimeOffset to, DateTimeOffset now)
    {
        Refill(to, to - from);
        double rate = RateAt(to), days = (to - from).TotalDays;
        int takers = MarketCrowd.Count(_random, TradesPerDay * _settings.Activity * MarketCrowd.Activity(to.ToLocalTime()) * days);
        for (int i = 0; i < takers; i++)
        {
            bool buys = _random.NextDouble() < 0.5;
            // How much worse than the going rate this one still accepts.
            double margin = 0.002 + Math.Abs(MarketCrowd.Normal(_random)) * 0.011;
            long limit = Math.Max(1, (long)Math.Round(rate * (buys ? 1 + margin : 1 - margin)));
            _world.Trade(FirstTaker + _random.Next(100_000), buys, Amount(TypicalTrade), limit, to < now ? to : null);
        }
    }

    private void Refill(DateTimeOffset at, TimeSpan passed)
    {
        double rate = RateAt(at);
        var offers = _world.Offers();
        var mine = offers.Where(o => o.Trader > 0).ToList();
        // Someone who sees the rate leave them behind takes the offer back and makes another.
        var close = mine.Where(o => o.SellsOgrines ? o.Rate < rate * 0.995 || o.Rate > rate * 1.09
                                                   : o.Rate > rate * 1.005 || o.Rate < rate * 0.91).Select(o => o.Id).ToHashSet();
        double wanted = (12 + 12 * MarketCrowd.Activity(at.ToLocalTime())) * Math.Sqrt(_settings.Activity);
        var open = new List<ExchangeNewOffer>();
        foreach (bool sells in new[] { true, false })
        {
            var side = mine.Where(o => o.SellsOgrines == sells && !close.Contains(o.Id)).ToList();
            var busy = mine.Where(o => o.SellsOgrines == sells).Select(o => o.Trader).ToHashSet();
            double missing = wanted - side.Count;
            int coming = passed == TimeSpan.MaxValue ? (int)Math.Round(missing)
                : MarketCrowd.Count(_random, missing * (1 - Math.Exp(-passed.TotalMinutes / 12)));
            for (int i = 0; i < coming; i++)
            {
                int trader;
                do trader = _random.Next(1, FirstTaker); while (!busy.Add(trader));
                double margin = 0.0015 + 0.009 * Math.Exp(0.8 * MarketCrowd.Normal(_random));
                double asked = rate * (sells ? 1 + margin : 1 - margin);
                open.Add(new ExchangeNewOffer(trader, sells, Amount(1800), Math.Max(1, (long)(sells ? Math.Ceiling(asked) : Math.Floor(asked)))));
            }
        }
        _world.Update(open, close.ToArray());
    }

    /// <summary>Trades of a time nobody can look at any more, a few each day are enough to draw the rate.</summary>
    private void RecordPast(DateTimeOffset from, DateTimeOffset to)
    {
        var trades = new List<ExchangePastTrade>();
        for (var at = from; ;)
        {
            at += TimeSpan.FromHours(-Math.Log(1 - _random.NextDouble()) * 0.8);
            if (at >= to) break;
            double rate = RateAt(at) * (1 + 0.006 * MarketCrowd.Normal(_random));
            trades.Add(new ExchangePastTrade(at, Amount(8000), Math.Max(1, (long)Math.Round(rate))));
        }
        _world.RecordPast(trades);
    }

    /// <summary>Most trade a day's worth of shopping, a few a fortune; round amounts, as people type them.</summary>
    private long Amount(double typical)
    {
        double amount = Math.Clamp(typical * Math.Exp(0.95 * MarketCrowd.Normal(_random)), 100, 40_000);
        long step = amount < 1000 ? 50 : amount < 10_000 ? 100 : 500;
        return Math.Max(step, (long)Math.Round(amount / step) * step);
    }

    /// <summary>Turned off, its traders leave; turned on again, the exchange opens as full as on its first day.</summary>
    private void CloseAll()
    {
        if (_state.LastStep != 0) { (_state.LastStep, _state.Push) = (0, 0); Save(); }
        var mine = _world.Offers().Where(o => o.Trader > 0).Select(o => o.Id).ToArray();
        if (mine.Length > 0) _world.Update([], mine);
        _left = new();
    }

    private void Save()
    {
        string temporary = _statePath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(_state, Json));
        File.Move(temporary, _statePath, true);
    }
}
