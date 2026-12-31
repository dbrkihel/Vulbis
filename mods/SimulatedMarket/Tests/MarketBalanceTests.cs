using Vulbis.SimulatedMarket.Living;
using Vulbis.SimulatedMarket.Hosting;
using Vulbis.ServerMods;
using Xunit;

namespace Vulbis.SimulatedMarket.Tests;

/// <summary>Supply and demand by themselves, without the lots on sale.</summary>
public sealed class MarketBalanceTests : IDisposable
{
    private const int Ore = 1, Wood = 2, Gem = 3, Ring = 100, Hat = 101;
    private readonly string _folder = Directory.CreateTempSubdirectory("balance-").FullName;
    private readonly DateTimeOffset _start = new(2026, 12, 29, 18, 0, 0, TimeSpan.Zero);
    private static readonly MarketRecipe[] Recipes =
        [new(Ring, [new(Ore, 50), new(Gem, 2)]), new(Hat, [new(Wood, 40)])];

    public void Dispose() => Directory.Delete(_folder, true);

    private static Good[] Goods() =>
        [new(Ore, 1261, 1, 100, 2000, 0.09), new(Wood, 1261, 2, 100, 2000, 0.09), new(Gem, 1261, 3, 2500, 100, 0.09),
         new(Ring, 1262, 9, 14_000, 20, 0.09), new(Hat, 1262, 16, 6_000, 20, 0.09)];

    private MarketBalance New(double volatility = 0, PriceLevel? level = null, Good[]? goods = null)
    {
        var market = new MarketBalance(Directory.CreateDirectory(Path.Combine(_folder, Guid.NewGuid().ToString("N"))).FullName, 5, volatility, level);
        market.Use(goods ?? Goods(), Recipes, _start);
        return market;
    }

    /// <summary>Price against the reference, day by day, while something is done every day.</summary>
    private double[] Days(MarketBalance market, int gid, int days, Action<int>? everyDay = null)
    {
        double unit = market.Find(gid)!.Unit;
        return Enumerable.Range(1, days).Select(d =>
        {
            everyDay?.Invoke(d);
            var at = _start.AddDays(d);
            for (int beat = 7; beat >= 0; beat--) market.Step(at.AddHours(-3 * beat));
            return market.UnitValue(gid, at) / unit;
        }).ToArray();
    }

    [Fact]
    public void Left_alone_and_without_fashions_everything_stays_at_its_reference()
        => Assert.All(Days(New(), Ring, 30), p => Assert.InRange(p, 0.97, 1.03));

    [Fact]
    public void Buying_much_makes_it_dear_for_some_days_and_selling_much_makes_it_cheap()
    {
        var market = New();
        var up = Days(market, Ore, 25, d => { if (d == 1) market.Traded(Ore, 4000); });
        Assert.InRange(up[0], 1.10, 1.9);
        Assert.InRange(up[^1], 0.95, 1.05);
        var other = New();
        var down = Days(other, Ore, 25, d => { if (d == 1) other.Traded(Ore, -6000); });
        Assert.InRange(down[0], 0.5, 0.85);
        Assert.InRange(down[^1], 0.95, 1.05);
    }

    [Fact]
    public void A_shock_dies_out_instead_of_swinging_for_ever()
    {
        var market = New();
        var days = Days(market, Ore, 40, d => { if (d == 1) market.Traded(Ore, 6000); });
        // It may fall below for a while, once producers have come, but by much less than it rose.
        Assert.True(1 - days.Min() < 0.35 * (days.Max() - 1), $"{days.Max():0.00} {days.Min():0.00}");
    }

    [Fact]
    public void A_dearer_ingredient_makes_the_craft_dearer_and_its_other_ingredients_cheaper_or_equal()
    {
        var market = New();
        void Hoard(int day) => market.Traded(Ore, 1500);
        Days(market, Ore, 20, Hoard);
        var now = _start.AddDays(20);
        Assert.True(market.UnitValue(Ore, now) > 120, $"ore {market.UnitValue(Ore, now):0}");
        Assert.True(market.UnitValue(Ring, now) > 14_000 * 1.06, $"ring {market.UnitValue(Ring, now):0}");
        Assert.InRange(market.UnitValue(Gem, now), 2000, 2525);
        Assert.InRange(market.UnitValue(Hat, now), 5_900, 6_100);
    }

    [Fact]
    public void A_craft_much_wanted_brings_crafters_who_buy_more_of_its_ingredients()
    {
        var market = New();
        Days(market, Ring, 6, _ => market.Traded(Ring, 15));
        var now = _start.AddDays(6);
        Assert.True(market.UnitValue(Ring, now) > 14_000 * 1.08);
        Assert.True(market.MoodOf(Ring).Supply > 1.1);
        Assert.True(market.UnitValue(Ore, now) > 101.5, $"{market.UnitValue(Ore, now):0.0}");
        // The profit has called its makers: with nobody buying more, the price comes back.
        Assert.InRange(Days(market, Ring, 40)[^1], 0.94, 1.06);
    }

    [Fact]
    public void A_month_of_fashions_moves_prices_like_on_a_real_server()
    {
        var goods = Enumerable.Range(1000, 400).Select(g => new Good(g, 1261, g % 25, 1000, 200, 0.09)).ToArray();
        var market = New(1, goods: goods);
        var weekly = goods.Select(g => Math.Abs(Math.Log(market.UnitValue(g.Gid, _start) / market.UnitValue(g.Gid, _start.AddDays(-7))))).Order().ToArray();
        var levels = goods.Select(g => market.UnitValue(g.Gid, _start) / 1000).Order().ToArray();
        Assert.InRange(weekly[200], 0.05, 0.25);
        Assert.InRange(levels[200], 0.85, 1.15);
        Assert.InRange(levels[20], 0.55, 0.9);
        Assert.InRange(levels[380], 1.1, 1.8);
    }

    [Fact]
    public void It_is_found_again_as_it_was_left_with_its_history()
    {
        var market = new MarketBalance(_folder, 5);
        market.Use(Goods(), Recipes, _start);
        market.Traded(Ore, 3000);
        market.Step(_start.AddHours(12));
        market.Save();
        var again = new MarketBalance(_folder, 5);
        again.Use(Goods(), Recipes, _start.AddHours(12));
        foreach (double days in new[] { 0.5, 0, -3, -20 })
            Assert.InRange(again.UnitValue(Ore, _start.AddDays(days)) / market.UnitValue(Ore, _start.AddDays(days)), 0.9999, 1.0001);
        // A server that was off lives the days it missed.
        again.Step(_start.AddDays(9));
        market.Step(_start.AddDays(9));
        Assert.InRange(again.UnitValue(Ore, _start.AddDays(9)) / market.UnitValue(Ore, _start.AddDays(9)), 0.999, 1.001);
    }

    [Fact]
    public void A_new_world_is_cheap_but_nothing_is_below_what_a_vendor_pays()
    {
        var level = new PriceLevel(0.3, 1);
        var market = New(0, level, [new(Ore, 1261, 1, 100, 2000, 0.09), new(Wood, 1261, 2, 100, 2000, 0.09, Floor: 70)]);
        Assert.InRange(market.UnitValue(Ore, _start), 29, 31);
        Assert.Equal(70, market.UnitValue(Wood, _start), 6);
    }

    /// <summary>Two hundred characters of every level, with so many times what is usual at theirs.</summary>
    private static CharacterWealth[] People(double wealth, int levels = 0)
        => Enumerable.Range(1, 200).Select(n => Math.Min(200, n + levels)).Select((level, n) => new CharacterWealth(n, level, (long)(wealth * PriceLevel.Usual(level)))).ToArray();

    [Fact]
    public void Prices_rise_and_fall_with_the_money_there_is_and_not_with_time()
    {
        var level = new PriceLevel(0.3, 1, _folder);
        double After(double wealth, int from, int to, int levels = 0)
        {
            for (int hour = from * 24; hour <= to * 24; hour++) level.Follow(People(wealth, levels), _start.AddHours(hour));
            return level.Now;
        }
        // The first ones to come say little of what a world has.
        level.Follow(People(5), _start.AddMinutes(-5));
        Assert.Equal(0.3, After(1, 0, 60), 3);
        // Everybody is stronger and as rich as is usual for it: there is as much more to buy.
        Assert.Equal(0.3, After(1, 60, 90, levels: 60), 3);
        // Twice the money: a day later hardly anybody has noticed, in three weeks everybody.
        Assert.InRange(After(2, 90, 91), 0.32, 0.36);
        Assert.InRange(After(2, 91, 112), 0.47, 0.50);
        Assert.InRange(new PriceLevel(0.3, 1, _folder).Now / level.Now, 0.9999, 1.0001);
        Assert.InRange(After(1, 112, 140), 0.295, 0.31);
        Assert.InRange(After(500, 140, 300), 1.9, 2);
        Assert.Equal(0.3, new PriceLevel(0.3, 0, _folder).Now, 6);
    }

    [Fact]
    public void One_fortune_does_not_make_everything_dear()
    {
        var level = new PriceLevel(0.3, 1);
        for (int hour = 0; hour <= 24; hour++) level.Follow(People(1), _start.AddHours(hour));
        var people = People(1);
        people[50] = people[50] with { Kamas = 2_000_000_000 };
        for (int day = 1; day < 60; day++) level.Follow(people, _start.AddDays(day));
        Assert.InRange(level.Now, 0.3, 0.303);
    }

    [Fact]
    public void What_most_are_the_level_of_is_dearer_and_a_newcomers_things_cheaper_but_still_sold()
    {
        var goods = new Good[] { new(Ore, 1261, 1, 100, 2000, 0.09, Level: 10), new(Wood, 1261, 2, 100, 2000, 0.09, Level: 100), new(Gem, 1261, 3, 100, 2000, 0.09) };
        var market = New(goods: goods);
        market.Peopled(Enumerable.Range(0, 300).Select(n => n < 30 ? 5 : 80 + n % 40).ToArray());
        for (int day = 1; day <= 20; day++) market.Step(_start.AddDays(day));
        double At(int gid) => market.UnitValue(gid, _start.AddDays(20)) / 100;
        Assert.InRange(At(Wood), 1.08, 1.35);
        Assert.InRange(At(Ore), 0.8, 0.97);
        Assert.InRange(At(Gem), 0.98, 1.02);
        Assert.Null(LevelWave.Of([1, 1, 200]));
    }

    /// <summary>«Bring twenty of this»: dearer from the day before, at its dearest on the day, and cheap when it is over.</summary>
    [Fact]
    public void What_the_Almanax_asks_for_gets_dear_the_day_before_and_cheap_after()
    {
        var begins = _start.AddDays(10);
        var market = new MarketBalance(Directory.CreateDirectory(Path.Combine(_folder, "almanax")).FullName, 5, 0, null,
            (from, to) => begins >= from && begins < to ? [new(begins, Ore, 20)] : []);
        market.Use(Goods(), Recipes, _start);
        double Price(double day)
        {
            for (double at = 0; at <= 10 + day; at += 0.125) market.Step(_start.AddDays(at));
            return market.UnitValue(Ore, begins.AddDays(day)) / 100;
        }
        Assert.InRange(Price(-3), 0.98, 1.02);
        double eve = Price(-0.1), dearest = Price(0.7);
        Assert.InRange(eve, 1.15, 2);
        Assert.InRange(dearest, 1.5, 3.2);
        Assert.InRange(market.UnitValue(Wood, begins.AddDays(0.7)) / 100, 0.9, 1.1);
        Assert.InRange(Price(3), 0.6, dearest * 0.75);
        Assert.InRange(Price(20), 0.95, 1.05);
    }
}
