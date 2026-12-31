using System.Text.Json;
using Vulbis.SimulatedMarket.Hosting;
using Vulbis.ServerMods;

namespace Vulbis.SimulatedMarket.Living;

/// <summary>How lively one item is now: how many come to buy it and to sell it, and how much of it is around, 1 being an ordinary day.</summary>
public readonly record struct Mood(double Demand, double Supply, double Stock)
{
    public static readonly Mood Ordinary = new(1, 1, 1);
}

/// <summary>
/// Supply and demand of every item. Each one has a stock that producers fill and buyers empty; its price rises when the
/// stock runs low and falls when it piles up. A dear item is bought less and, a few days later, produced more; that is
/// what brings a price back, and nothing else does.
/// </summary>
/// <remarks>
/// Recipes tie the items together. What an ingredient costs changes what a craft leaves its maker, and so how many make
/// it; how many make it changes how many ingredients are bought. Fashions come and go by themselves
/// (<see cref="MarketNoise"/>), but only by changing how many people buy or produce, never the price itself. What players
/// and bots buy and sell leaves the same stock or enters it, and what the Almanax asks for is bought by many at once
/// (<see cref="OfferingRush"/>).
/// </remarks>
public sealed class MarketBalance
{
    /// <summary>The stock of an ordinary day, in days of trade.</summary>
    private const double Ordinary = 3, Least = 0.05, Most = 40;
    /// <summary>How the price follows the stock and, for a craft, the cost of its ingredients; and how fast sellers notice.</summary>
    private const double Scarcity = 0.6, CostPass = 0.35, NoticeDays = 0.12;
    /// <summary>How much fewer buy when it is dear, how much more is produced when it pays, and how long producers take to turn to it.</summary>
    private const double BuyersCare = 0.9, GatherersCare = 1.3, CraftersCare = 2, TurnDays = 2;
    /// <summary>The most of an ingredient's buyers that can be crafters.</summary>
    private const double MostCrafters = 0.6;
    private const double PriceLimit = 1.6, OrdinaryVolatility = 0.09;
    private const int PointSeconds = 3 * 3600, Points = 31 * 8, ReferenceSeconds = 36 * 3600;
    private static readonly TimeSpan LongestStep = TimeSpan.FromHours(1), PastStep = TimeSpan.FromHours(2), Opening = TimeSpan.FromDays(45);
    private static readonly MarketNoise.Wave[] Everybody = [new(30, 0.07), new(6, 0.03)];
    private static readonly MarketNoise.Wave[] Family = [new(20, 0.16), new(5, 0.08)];
    private static readonly MarketNoise.Wave[] Buyers = [new(18, 0.42), new(5, 0.32), new(1.2, 0.14)];
    private static readonly MarketNoise.Wave[] Producers = [new(14, 0.32), new(3, 0.22)];

    /// <summary>From one reference price to the next, starting at a moment.</summary>
    private sealed record Reference(double From, double To, long At);

    private sealed class Saved
    {
        public long At { get; set; }
        public Dictionary<int, double[]> Items { get; set; } = new();
        public Dictionary<int, Reference> References { get; set; } = new();
    }

    /// <summary>What an ingredient counts for in the cost of a craft, and the craft in the demand for the ingredient.</summary>
    private readonly record struct Link(int Item, double Share);

    /// <summary>One item: <c>Price</c> is the logarithm of its price against the reference, <c>Effort</c> that of its producers.</summary>
    private sealed class Item
    {
        public required Good Good;
        public required Reference Reference;
        public double Price, Stock = Ordinary, Effort, Demand = 1, Supply = 1;
        public double NextPrice, NextStock, NextEffort, NextSupply;
        public Link[] Ingredients = [], Crafts = [];
        public double Crafters, Rush;
        public double Crowd = 1;
        public float[] Past = new float[Points];
        public ulong Seed, Kin;
    }

    private readonly string _path, _pastPath;
    private readonly ulong _world;
    private readonly double _volatility;
    private readonly PriceLevel _level;
    private readonly Func<DateTimeOffset, DateTimeOffset, IReadOnlyList<AlmanaxOffering>>? _offerings;
    private readonly object _gate = new();
    private readonly Saved _saved;
    private Dictionary<int, Item> _items = new();
    private Item[] _all = [];
    private readonly List<Item> _expected = [];
    private long _at;
    private bool _pastChanged;

    public MarketBalance(string directory, ulong world, double volatility = 1, PriceLevel? level = null,
        Func<DateTimeOffset, DateTimeOffset, IReadOnlyList<AlmanaxOffering>>? offerings = null)
    {
        (_world, _volatility, _level, _offerings) = (world, volatility, level ?? PriceLevel.Real, offerings);
        _path = Path.Combine(directory, "market-balance.json");
        _pastPath = Path.Combine(directory, "market-past.bin");
        _saved = File.Exists(_path) ? JsonSerializer.Deserialize<Saved>(File.ReadAllText(_path)) ?? new() : new();
        _at = _saved.At;
    }

    public IReadOnlyCollection<Good> Goods { get { lock (_gate) return _all.Select(i => i.Good).ToArray(); } }

    public Good? Find(int gid) => Volatile.Read(ref _items).GetValueOrDefault(gid)?.Good;

    /// <summary>
    /// The items of the market and what makes them. A new reference price is reached in a day and a half; an item the
    /// market did not know begins with an ordinary stock. The first time, the market lives a month and a half at once.
    /// </summary>
    public void Use(IEnumerable<Good> goods, IReadOnlyList<MarketRecipe> recipes, DateTimeOffset now)
    {
        lock (_gate)
        {
            long time = now.ToUnixTimeSeconds();
            var known = _items;
            var items = new Dictionary<int, Item>();
            foreach (var good in goods)
            {
                if (items.ContainsKey(good.Gid)) continue;
                var before = known.GetValueOrDefault(good.Gid);
                var reference = before?.Reference ?? _saved.References.GetValueOrDefault(good.Gid);
                if (reference == null) reference = new(good.Unit, good.Unit, time);
                else if (Math.Abs(reference.To / good.Unit - 1) > 0.001) reference = new(Blend(reference, time), good.Unit, time);
                var item = new Item
                {
                    Good = good, Reference = reference,
                    Seed = MarketNoise.Seed(_world, "item", good.Gid), Kin = MarketNoise.Seed(_world, "family", good.Type),
                };
                if (before != null) (item.Price, item.Stock, item.Effort, item.Demand, item.Supply, item.Past, item.Crowd) = (before.Price, before.Stock, before.Effort, before.Demand, before.Supply, before.Past, before.Crowd);
                else if (_saved.Items.GetValueOrDefault(good.Gid) is [var price, var stock, var effort]) (item.Price, item.Stock, item.Effort) = (price, stock, effort);
                items.Add(good.Gid, item);
            }
            _all = items.Values.ToArray();
            Tie(items, recipes);
            if (known.Count == 0) ReadPast(items);
            Volatile.Write(ref _items, items);
            if (_at == 0)
            {
                _at = (now - Opening).ToUnixTimeSeconds();
                while (_at < time) Live(Math.Min(time, _at + (long)PastStep.TotalSeconds));
            }
        }
    }

    private void Tie(Dictionary<int, Item> items, IReadOnlyList<MarketRecipe> recipes)
    {
        var index = _all.Select((item, i) => (item.Good.Gid, i)).ToDictionary(p => p.Gid, p => p.i);
        var bought = new Dictionary<int, List<Link>>();
        foreach (var recipe in recipes.DistinctBy(r => r.ResultId))
        {
            if (!items.TryGetValue(recipe.ResultId, out var made)) continue;
            var parts = recipe.Ingredients.Where(p => items.ContainsKey(p.ItemId) && p.ItemId != recipe.ResultId).ToArray();
            double cost = parts.Sum(p => p.Quantity * items[p.ItemId].Good.Unit);
            if (parts.Length == 0 || cost <= 0) continue;
            made.Ingredients = parts.Select(p => new Link(index[p.ItemId], p.Quantity * items[p.ItemId].Good.Unit / cost)).ToArray();
            foreach (var part in parts)
            {
                if (!bought.TryGetValue(part.ItemId, out var list)) bought[part.ItemId] = list = [];
                list.Add(new Link(index[recipe.ResultId], made.Good.UnitsPerDay * part.Quantity));
            }
        }
        foreach (var (gid, crafts) in bought)
        {
            var item = items[gid];
            double units = crafts.Sum(c => c.Share);
            item.Crafters = Math.Min(MostCrafters, units / item.Good.UnitsPerDay);
            // The few crafts that use most of it are enough to know how its crafters are doing.
            var main = crafts.OrderByDescending(c => c.Share).Take(24).ToArray();
            double counted = main.Sum(c => c.Share);
            item.Crafts = main.Select(c => c with { Share = c.Share / counted }).ToArray();
        }
    }

    private static double Blend(Reference r, long at)
    {
        double part = Math.Clamp((at - r.At) / (double)ReferenceSeconds, 0, 1);
        return part == 1 ? r.To : r.From * Math.Pow(r.To / r.From, part);
    }

    /// <summary>The market lives up to now, however long that is.</summary>
    public void Step(DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_all.Length == 0) return;
            long time = now.ToUnixTimeSeconds();
            // After a long absence only what the price history shows is worth living.
            if (time - _at > (long)Points * PointSeconds) _at = time - (long)Points * PointSeconds;
            var step = time - _at > 7 * 86400 ? PastStep : LongestStep;
            while (_at < time) Live(Math.Min(time, _at + (long)step.TotalSeconds));
        }
    }

    private void Live(long to)
    {
        double day = to / 86400.0, days = (to - _at) / 86400.0;
        double everybody = MarketNoise.At(MarketNoise.Seed(_world, "market", 0), day, Everybody);
        double notice = 1 - Math.Exp(-days / NoticeDays), turn = 1 - Math.Exp(-days / TurnDays);
        var all = _all;
        Expect(DateTimeOffset.FromUnixTimeSeconds(to));
        void One(int i)
        {
            var item = all[i];
            double size = _volatility * item.Good.Volatility / OrdinaryVolatility;
            double kin = MarketNoise.At(item.Kin, day, Family);
            double cost = 0;
            foreach (var part in item.Ingredients) cost += part.Share * all[part.Item].Price;
            double crafts = 0;
            foreach (var craft in item.Crafts) crafts += craft.Share * all[craft.Item].Supply;
            double wanted = Math.Exp(size * MarketNoise.At(item.Seed, day, Buyers) + _volatility * (everybody + kin) - BuyersCare * item.Price) * item.Crowd;
            item.Demand = wanted * (item.Crafts.Length == 0 ? 1 : 1 - item.Crafters + item.Crafters * crafts)
                + item.Rush * Math.Exp(-0.5 * item.Price);
            double pays = item.Ingredients.Length == 0 ? GatherersCare * item.Price : CraftersCare * (item.Price - cost);
            item.NextEffort = item.Effort + (pays - item.Effort) * turn;
            double made = Math.Clamp(Math.Exp(size * MarketNoise.At(item.Seed ^ 0x5BD1E995, day, Producers) + item.NextEffort), 0.05, 8)
                + OfferingRush.Foreseen * item.Rush;
            // Nobody buys what is not there.
            double sold = Math.Min(item.Demand * days, item.Stock + made * days - Least);
            item.NextStock = Math.Clamp(item.Stock + made * days - sold, Least, Most);
            double due = CostPass * cost - Scarcity * Math.Log((item.NextStock + 0.5) / (Ordinary + 0.5));
            item.NextPrice = Math.Clamp(item.Price + (due - item.Price) * notice, -PriceLimit, PriceLimit);
            item.NextSupply = made;
        }
        if (all.Length > 500) Parallel.For(0, all.Length, One); else for (int i = 0; i < all.Length; i++) One(i);
        var at = DateTimeOffset.FromUnixTimeSeconds(to);
        double level = _level.Now;
        bool point = to / PointSeconds != _at / PointSeconds;
        foreach (var item in all)
        {
            (item.Price, item.Stock, item.Effort, item.Supply) = (item.NextPrice, item.NextStock, item.NextEffort, item.NextSupply);
            if (point) item.Past[to / PointSeconds % Points] = (float)Unit(item, to, level);
        }
        _pastChanged |= point;
        _at = to;
    }

    /// <summary>Where the characters of the world are by now: see <see cref="LevelWave"/>.</summary>
    public void Peopled(IReadOnlyList<int> levels)
    {
        if (LevelWave.Of(levels) is not { } wave) return;
        lock (_gate)
            foreach (var item in _all) item.Crowd = item.Good.Level <= 0 ? 1 : wave[Math.Min(200, item.Good.Level)];
    }

    /// <summary>What the Almanax has people buy at that moment.</summary>
    private void Expect(DateTimeOffset at)
    {
        foreach (var item in _expected) item.Rush = 0;
        _expected.Clear();
        if (_offerings == null) return;
        foreach (var offering in _offerings(at - OfferingRush.Lasts, at + OfferingRush.Before))
            if (_items.TryGetValue(offering.ItemId, out var item))
            {
                item.Rush += OfferingRush.Of(offering, item.Good.UnitsPerDay, at);
                _expected.Add(item);
            }
    }

    private static double Unit(Item item, long at, double level)
        => Math.Max(item.Good.Floor, Blend(item.Reference, at) * level * Math.Exp(item.Price));

    /// <summary>What one of the item is worth at that moment; 0 for an item the market does not know.</summary>
    public double UnitValue(int gid, DateTimeOffset at)
    {
        if (!Volatile.Read(ref _items).TryGetValue(gid, out var item)) return 0;
        long time = at.ToUnixTimeSeconds(), lived = Volatile.Read(ref _at);
        if (time >= lived - PointSeconds) return Unit(item, time, _level.Now);
        long point = time / PointSeconds;
        if (point <= lived / PointSeconds - Points) point = lived / PointSeconds - Points + 1;
        float before = item.Past[point % Points], after = item.Past[(point + 1) % Points];
        if (before <= 0 || after <= 0) return Math.Max(before, after) > 0 ? Math.Max(before, after) : Unit(item, time, _level.Now);
        return before + (after - before) * Math.Clamp((time - point * PointSeconds) / (double)PointSeconds, 0, 1);
    }

    public Mood MoodOf(int gid)
        => Volatile.Read(ref _items).TryGetValue(gid, out var item) ? new(item.Demand, item.Supply, item.Stock / Ordinary) : Mood.Ordinary;

    /// <summary>Somebody real bought that many, which leaves so many fewer in the market, or (negative) sold them to it.</summary>
    public void Traded(int gid, double units)
    {
        if (!Volatile.Read(ref _items).TryGetValue(gid, out var item)) return;
        lock (_gate) item.Stock = Math.Clamp(item.Stock - Math.Clamp(units / item.Good.UnitsPerDay, -5, 5), Least, Most);
    }

    /// <summary>What the item changed hands for lately, a point an hour, for the game's price history window.</summary>
    public IReadOnlyList<(DateTimeOffset At, int Quantity, long Price)> Trades(int gid, DateTimeOffset since, DateTimeOffset now)
    {
        var points = new List<(DateTimeOffset, int, long)>();
        if (Find(gid) is not { } good) return points;
        ulong seed = MarketNoise.Seed(_world, "trades", gid);
        for (long hour = since.ToUnixTimeSeconds() / 3600 + 1; hour * 3600 <= now.ToUnixTimeSeconds(); hour++)
        {
            var at = DateTimeOffset.FromUnixTimeSeconds(hour * 3600);
            double expected = good.UnitsPerDay / 24 * MarketCrowd.Activity(at.ToLocalTime()) * Math.Exp(0.35 * MarketNoise.Normal(seed, hour));
            int quantity = (int)Math.Min(1_000_000, expected + MarketNoise.Unit(seed + (ulong)hour));
            if (quantity == 0) continue;
            double unit = UnitValue(gid, at) * (1 + 0.25 * good.Volatility * MarketNoise.Normal(seed, -hour));
            points.Add((at, quantity, Math.Max(quantity, (long)(unit * quantity))));
        }
        return points;
    }

    /// <summary>The average price of everything over the last days: what the game shows on every item.</summary>
    public IReadOnlyDictionary<int, long> Averages(DateTimeOffset now)
        => Goods.ToDictionary(g => g.Gid, g => Math.Max(1, (long)Math.Round(
            (UnitValue(g.Gid, now) + UnitValue(g.Gid, now.AddDays(-1)) + UnitValue(g.Gid, now.AddDays(-2))) / 3)));

    public void Save()
    {
        string json;
        byte[]? past = null;
        lock (_gate)
        {
            if (_all.Length == 0) return;
            json = JsonSerializer.Serialize(new Saved
            {
                At = _at,
                Items = _all.ToDictionary(i => i.Good.Gid, i => new[] { Math.Round(i.Price, 5), Math.Round(i.Stock, 4), Math.Round(i.Effort, 5) }),
                References = _all.ToDictionary(i => i.Good.Gid, i => i.Reference),
            });
            if (_pastChanged) past = WritePast();
            _pastChanged = false;
        }
        Replace(_path, temporary => File.WriteAllText(temporary, json));
        if (past != null) Replace(_pastPath, temporary => File.WriteAllBytes(temporary, past));
    }

    private static void Replace(string path, Action<string> write)
    {
        write(path + ".tmp");
        File.Move(path + ".tmp", path, true);
    }

    /// <summary>The last month of every item: its number, then a price every three hours.</summary>
    private byte[] WritePast()
    {
        using var memory = new MemoryStream();
        using (var writer = new BinaryWriter(memory))
            foreach (var item in _all)
            {
                writer.Write(item.Good.Gid);
                foreach (float price in item.Past) writer.Write(price);
            }
        return memory.ToArray();
    }

    private void ReadPast(Dictionary<int, Item> items)
    {
        if (!File.Exists(_pastPath)) return;
        byte[] bytes = File.ReadAllBytes(_pastPath);
        const int size = 4 + Points * 4;
        for (int at = 0; at + size <= bytes.Length; at += size)
            if (items.TryGetValue(BitConverter.ToInt32(bytes, at), out var item)) Buffer.BlockCopy(bytes, at + 4, item.Past, 0, Points * 4);
    }
}
