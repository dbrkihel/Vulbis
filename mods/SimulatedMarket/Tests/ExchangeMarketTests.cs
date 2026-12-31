using Vulbis.SimulatedMarket.Living;
using Xunit;

namespace Vulbis.SimulatedMarket.Tests;

public sealed class ExchangeMarketTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("exchange-market-").FullName;
    private DateTimeOffset _now = new(2026, 12, 29, 20, 0, 0, TimeSpan.Zero);
    private readonly FakeExchange _world;
    private ExchangeMarket _market;

    public ExchangeMarketTests()
    {
        _world = new FakeExchange(() => _now);
        _market = Start();
        _market.Step(_now);
    }

    public void Dispose() => Directory.Delete(_folder, true);

    private ExchangeMarket Start(ExchangeMarket.Settings? settings = null, int random = 1)
        => new(_folder, _world, settings ?? new(), 77, _ => { }, new Random(random));

    /// <summary>The server runs for that long, a step every minute.</summary>
    private void Run(double hours)
    {
        for (var end = _now.AddHours(hours); _now < end;)
        {
            _now = _now.AddSeconds(60);
            _market.Step(_now);
        }
    }

    private double Rate => _market.RateAt(_now);

    [Fact]
    public void Opens_with_offers_on_both_sides_and_three_months_of_rates()
    {
        var offers = _world.Offers();
        var asks = offers.Where(o => o.SellsOgrines).ToArray();
        var bids = offers.Where(o => !o.SellsOgrines).ToArray();

        Assert.InRange(asks.Length, 12, 40);
        Assert.InRange(bids.Length, 12, 40);
        Assert.True(asks.Min(o => o.Rate) > bids.Max(o => o.Rate));
        Assert.All(offers, o => Assert.InRange(o.Rate, Rate * 0.7, Rate * 1.4));
        Assert.Equal(90, (_now - _world.Trades.Min(t => t.At)).TotalDays, 1.0);
        var days = _world.Trades.GroupBy(t => (int)(_now - t.At).TotalDays).ToArray();
        Assert.Equal(90, days.Length);
        var daily = days.Select(d => d.Average(t => t.Rate)).ToArray();
        Assert.All(daily, r => Assert.InRange(r, 1300 * 0.65, 1300 * 1.5));
        Assert.True(daily.Max() / daily.Min() > 1.05, "the rate never moved");
    }

    [Theory]
    [InlineData(true, 1.004)]
    [InlineData(false, 0.996)]
    public void A_fair_offer_of_a_player_finds_takers_the_same_day(bool sellsOgrines, double against)
    {
        _world.PlayerOffers(sellsOgrines, 5000, (long)(Rate * against));
        Run(12);
        Assert.Equal(5000, _world.PlayerSold);
    }

    [Fact]
    public void An_offer_that_asks_too_much_waits_in_vain()
    {
        _world.PlayerOffers(true, 5000, (long)(Rate * 1.15));
        Run(24);
        Assert.Equal(0, _world.PlayerSold);
    }

    [Fact]
    public void The_exchange_goes_on_while_the_server_is_off()
    {
        _world.PlayerOffers(true, 5000, (long)(Rate * 1.004));
        long before = _world.Trades.Count;
        _now = _now.AddHours(20);
        _market = Start(random: 2);
        _market.Step(_now);

        Assert.Equal(5000, _world.PlayerSold);
        var hours = _world.Trades.Skip((int)before).Select(t => (int)(_now - t.At).TotalHours).Distinct().Count();
        Assert.True(hours >= 15, $"trades in {hours} of the 20 hours only");
    }

    [Fact]
    public void A_long_absence_leaves_no_hole_in_the_history()
    {
        var left = _now;
        _now = _now.AddDays(12);
        _market = Start(random: 2);
        _market.Step(_now);
        for (int day = 0; day < 12; day++)
            Assert.Contains(_world.Trades, t => t.At > left.AddDays(day) && t.At <= left.AddDays(day + 1));
        Assert.InRange(_world.Offers().Count, 20, 80);
    }

    [Fact]
    public void Buying_everything_makes_ogrines_dearer_for_a_while()
    {
        var untouched = new ExchangeMarket(Directory.CreateTempSubdirectory("exchange-market-").FullName, new FakeExchange(() => _now), new(), 77, _ => { });
        long all = _world.Offers().Where(o => o.SellsOgrines).Sum(o => o.Ogrines);
        for (int i = 0; i < 6; i++) { _world.PlayerTakes(true, all); Run(1); }
        double push = Rate / untouched.RateAt(_now);
        Assert.InRange(push, 1.02, 1.25);
        Run(24 * 6);
        Assert.InRange(Rate / untouched.RateAt(_now), 0.99, 1 + (push - 1) * 0.5);
    }

    [Fact]
    public void Switched_off_it_leaves_only_the_players()
    {
        _world.PlayerOffers(true, 100, 5000);
        _market = Start(new() { Enabled = false });
        _market.Step(_now);
        Assert.Equal(0, Assert.Single(_world.Offers()).Trader);
    }

    [Fact]
    public void In_a_new_world_ogrines_are_as_cheap_as_everything_else()
    {
        var market = new ExchangeMarket(_folder, _world, new() { Volatility = 0 }, 5, _ => { }, new Random(1), new PriceLevel(0.3, 1));
        Assert.Equal(390, market.RateAt(_now), 0);
    }

    [Fact]
    public void Turned_off_and_on_again_it_opens_full_with_the_history_it_had()
    {
        int trades = _world.Trades.Count;
        int open = _world.Offers().Count(offer => offer.Trader > 0);
        Start(new() { Enabled = false }).Step(_now);
        Assert.DoesNotContain(_world.Offers(), offer => offer.Trader > 0);

        _now = _now.AddMinutes(1);
        Start().Step(_now);
        Assert.InRange(_world.Offers().Count(offer => offer.Trader > 0), open / 2, open * 2);
        Assert.InRange(_world.Trades.Count, trades, trades + 20);
    }
}
