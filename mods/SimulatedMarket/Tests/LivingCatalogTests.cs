using Vulbis.SimulatedMarket.Living;
using Xunit;

namespace Vulbis.SimulatedMarket.Tests;

public sealed class LivingCatalogTests : IDisposable
{
    private const int House = 1261, Ore = 1, Wood = 40, Rare = 100;
    private readonly string _folder = Directory.CreateTempSubdirectory("living-catalog-").FullName;
    private readonly FakeHouses _houses = new();
    private readonly MarketBalance _balance;
    private readonly LivingCatalog _market;
    private DateTimeOffset _now = new(2026, 12, 29, 18, 0, 0, TimeSpan.Zero);

    /// <summary>Two hundred items, from an ore everybody wants to resources worth half a million.</summary>
    public LivingCatalogTests()
    {
        var goods = Enumerable.Range(1, 200).Select(gid => Goods.Of(gid, House, gid % 9, 100, 30 * Math.Pow(1.05, gid), gid < 50 ? 12 : 2, gid < 20, 5)).ToArray();
        _balance = new MarketBalance(_folder, 5);
        _balance.Use(goods, [], _now);
        _market = Start(1);
        _market.Step(_now);
    }

    public void Dispose() => Directory.Delete(_folder, true);

    private LivingCatalog Start(int random)
    {
        var market = new LivingCatalog(_folder, _houses, _balance, FakeHouses.Market, 1, _ => { }, new Random(random));
        market.Use(_balance.Goods.SelectMany(g => new[] { 1, 10, 100, 1000 }.Select(q => new LotKind(House, g.Gid, q, null, 1, 0, 8))).ToArray(), [House], 5);
        return market;
    }

    private void Run(double hours, double minutes = 2)
    {
        for (var end = _now.AddHours(hours); _now < end;)
        {
            _now = _now.AddMinutes(minutes);
            _balance.Step(_now);
            _market.Step(_now);
        }
    }

    private double Worth(int gid, int quantity) => _balance.UnitValue(gid, _now) * quantity;

    private void Buy(int gid, int quantity) => _balance.Traded(gid, _houses.Take(gid, quantity).Quantity);

    [Fact]
    public void Opens_with_prices_spread_like_on_a_real_server()
    {
        var cheapest = _houses.All.GroupBy(l => (l.Gid, l.Quantity)).Select(g => g.Min(l => l.Price) / Worth(g.Key.Gid, g.Key.Quantity)).Order().ToArray();
        Assert.InRange(cheapest[cheapest.Length / 2], 0.90, 1.06);
        Assert.InRange(cheapest[cheapest.Length / 20], 0.75, 0.93);
        Assert.InRange(cheapest[cheapest.Length * 19 / 20], 1.03, 1.5);
        // Not everything is there in every size, but hardly any item is missing altogether.
        Assert.InRange(cheapest.Length, 540, 760);
        Assert.InRange(_houses.All.Select(l => l.Gid).Distinct().Count(), 194, 200);
        Assert.InRange(_houses.All.Count() / 800.0, 2, 6);
    }

    [Fact]
    public void Days_of_trade_change_the_lots_and_keep_the_market_stocked()
    {
        int before = _houses.All.Count();
        var first = _houses.All.Select(l => l.Id).ToHashSet();
        double worth = Worth(Ore, 100);
        Run(48, 15);
        Assert.InRange(_houses.All.Count(), before * 0.8, before * 1.25);
        Assert.True(_houses.All.Count(l => first.Contains(l.Id)) < before * 0.35, "the same lots are still there");
        Assert.NotEqual(worth, Worth(Ore, 100));
        Assert.InRange(_houses.Of(Ore, 100).First().Price / Worth(Ore, 100), 0.8, 1.25);
    }

    [Fact]
    public void A_players_lot_sells_by_its_price()
    {
        int bargain = _houses.Put(House, 120, 1, (long)(Worth(120, 1) * 0.55));
        Run(1);
        Assert.Contains(_houses.Sold, l => l.Id == bargain);

        int fair = _houses.Put(House, Ore, 100, (long)(Worth(Ore, 100) * 0.95));
        int dear = _houses.Put(House, Ore, 100, (long)(Worth(Ore, 100) * 2));
        Run(24);
        Assert.Contains(_houses.Sold, l => l.Id == fair);
        Assert.DoesNotContain(_houses.Sold, l => l.Id == dear);
        Assert.Contains(_houses.All, l => l.Id == dear);
    }

    [Fact]
    public void A_players_lot_sells_while_the_server_is_off()
    {
        int fair = _houses.Put(House, Rare, 1, (long)(Worth(Rare, 1) * 0.95));
        _now = _now.AddDays(2);
        Start(9).Step(_now);
        Assert.Contains(_houses.Sold, l => l.Id == fair);
    }

    [Fact]
    public void What_a_player_buys_out_comes_back_little_by_little_and_dearer()
    {
        int rare = Enumerable.Range(150, 50).First(g => _houses.Of(g, 1).Any());
        var quiet = Quiet();
        foreach (int size in new[] { 1, 10, 100 }) while (_houses.Of(rare, size).Any()) Buy(rare, size);
        _now = _now.AddSeconds(30);
        _market.Step(_now);
        Assert.Empty(_houses.Of(rare, 1));
        Run(6, 15);
        Assert.True(Against(quiet, rare) > 1.01);
        Run(42, 15);
        Assert.NotEmpty(_houses.Of(rare, 1));
    }

    /// <summary>The same market without the player.</summary>
    private MarketBalance Quiet()
    {
        var quiet = new MarketBalance(Directory.CreateDirectory(Path.Combine(_folder, "quiet")).FullName, 5);
        quiet.Use(_balance.Goods, [], _now);
        return quiet;
    }

    private double Against(MarketBalance quiet, int gid)
    {
        quiet.Step(_now);
        return _balance.UnitValue(gid, _now) / quiet.UnitValue(gid, _now);
    }

    [Fact]
    public void Flooding_the_market_brings_the_price_down()
    {
        var quiet = Quiet();
        for (int i = 0; i < 40; i++) _houses.Put(House, Wood, 100, (long)(Worth(Wood, 100) * 0.8));
        Run(24, 5);
        double against = Against(quiet, Wood);
        Assert.True(against < 0.97, $"{against:0.00}");
        Assert.True(_houses.Sold.Count(l => l.Gid == Wood) > 5);
    }

    [Fact]
    public void A_new_plan_withdraws_what_it_no_longer_sells_and_nothing_of_the_players()
    {
        int kept = _houses.Put(House, Rare, 1, 999_999_999);
        _market.Use([new LotKind(House, Ore, 10, null, 1, 0, 8)], [House], 5);
        Run(0.1);
        Assert.All(_houses.All, l => Assert.True(l.Id == kept || (l.Gid, l.Quantity) == (Ore, 10)));
        Assert.Contains(_houses.All, l => l.Id == kept);
    }

    [Fact]
    public void A_house_that_refuses_an_item_is_not_asked_again()
    {
        _houses.Refuses.Add(Ore);
        foreach (int q in new[] { 1, 10, 100, 1000 }) while (_houses.Of(Ore, q).Any()) _houses.Take(Ore, q);
        Run(6);
        Assert.Empty(_houses.All.Where(l => l.Gid == Ore));
    }

    [Fact]
    public void The_history_of_an_item_shows_a_month_that_moves()
    {
        var trades = _balance.Trades(Ore, _now.AddDays(-30), _now);
        Assert.InRange(trades.Count, 600, 720);
        var days = trades.GroupBy(t => (int)(_now - t.At).TotalDays).Select(d => d.Sum(t => t.Price) / (double)d.Sum(t => t.Quantity)).ToArray();
        Assert.True(days.Max() / days.Min() > 1.06, $"{days.Max() / days.Min():0.000}");
        Assert.InRange(trades.Sum(t => (long)t.Quantity) / 30.0 / _balance.Find(Ore)!.UnitsPerDay, 0.85, 1.2);
    }

    [Fact]
    public void A_new_reference_price_is_reached_little_by_little()
    {
        double before = _balance.UnitValue(Ore, _now), unit = _balance.Find(Ore)!.Unit;
        _balance.Use(_balance.Goods.Select(g => g.Gid == Ore ? g with { Unit = unit * 1.5 } : g).ToArray(), [], _now);
        Assert.InRange(_balance.UnitValue(Ore, _now) / before, 0.999, 1.001);
        var later = _now.AddHours(18);
        double halfway = _balance.UnitValue(Ore, later);
        _balance.Save();
        var again = new MarketBalance(_folder, 5);
        again.Use(_balance.Goods, [], _now);
        Assert.InRange(again.UnitValue(Ore, later) / halfway, 0.9999, 1.0001);
        Assert.InRange(halfway / before, 1.10, 1.36);
    }
}
