using System.Runtime.CompilerServices;
using Vulbis.SimulatedMarket.Living;
using Vulbis.SimulatedMarket.Hosting;
using Xunit;

namespace Vulbis.SimulatedMarket.Tests;

public sealed class LivingEquipmentTests : IDisposable
{
    private const int Hat = 8000, Ring = 9000;
    private readonly string _folder = Directory.CreateTempSubdirectory("living-equipment-").FullName;
    private readonly FakeHouses _houses = new();
    private readonly MarketBalance _balance;
    private LivingEquipment _market;
    private DateTimeOffset _now = new(2026, 12, 29, 18, 0, 0, TimeSpan.Zero);

    public LivingEquipmentTests()
    {
        _balance = new MarketBalance(_folder, 5, volatility: 0);
        _balance.Use([new Good(Hat, LivingEquipment.House, 16, 100_000, 4, 0), new Good(Ring, LivingEquipment.House, 9, 1_000_000, 0.5, 0)], [], _now);
        _market = Start(1);
        _market.Step(_now);
    }

    public void Dispose() => Directory.Delete(_folder, true);

    /// <summary>In these tests a piece's effects are simply its worth against an ordinary one.</summary>
    private LivingEquipment Start(int random)
    {
        var market = new LivingEquipment(_folder, _houses, _balance, FakeHouses.Market, 1, _ => { }, new Random(random));
        market.Use((_, effects) => double.Parse(effects, System.Globalization.CultureInfo.InvariantCulture));
        return market;
    }

    private void Run(double hours)
    {
        for (var end = _now.AddHours(hours); _now < end;) { _now = _now.AddMinutes(10); _balance.Step(_now); _market.Step(_now); }
    }

    private int Put(double price, double worth, long seller = FakeHouses.Player, int gid = Hat)
        => _houses.Put(LivingEquipment.House, gid, 1, (long)price, seller, worth.ToString(System.Globalization.CultureInfo.InvariantCulture));

    [Fact]
    public void Buyers_look_at_what_a_piece_is_worth_and_not_only_at_its_price()
    {
        int bargain = 0, plain = 0;
        for (int day = 0; day < 40; day++)
        {
            // Twice as good for 1.6 times the price, against an ordinary one at its price.
            int good = Put(160_000, 2), ordinary = Put(100_000, 1);
            while (_houses.Sold.Count == day) Run(1);
            if (_houses.Sold[^1].Id == good) bargain++; else plain++;
            foreach (var left in _houses.All.ToArray()) _houses.Withdraw([left.Id]);
            while (_houses.Sold.Count > day + 1) _houses.Sold.RemoveAt(_houses.Sold.Count - 1);
        }
        Assert.True(bargain > 2 * plain, $"{bargain} against {plain}");
    }

    [Theory]
    [InlineData(1.0, true)]
    [InlineData(2.5, false)]
    public void A_players_piece_sells_by_its_price(double ratio, bool sells)
    {
        for (int i = 0; i < 12; i++) Put(100_000, 1, FakeHouses.Market);
        int mine = Put(100_000 * ratio, 1);
        Run(72);
        Assert.Equal(sells, _houses.Sold.Any(l => l.Id == mine));
        Assert.Equal(sells ? 100_000 : 0, _market.SoldForPlayers);
    }

    [Fact]
    public void Somebody_grabs_a_piece_given_away()
    {
        int mine = Put(300_000, 1, gid: Ring);
        Run(3);
        Assert.Contains(_houses.Sold, l => l.Id == mine);
    }

    [Fact]
    public void A_players_piece_sells_while_the_server_is_off()
    {
        int mine = Put(95_000, 1);
        _market = Start(2);
        _market.Step(_now = _now.AddDays(3));
        Assert.Contains(_houses.Sold, l => l.Id == mine);
    }

    [Fact]
    public void What_was_bought_is_missing_for_a_while_and_no_longer()
    {
        _market.Bought(Ring, _now);
        _market.Step(_now);
        Assert.True(Start(3).Missing(Ring, _now.ToUnixTimeSeconds()));
        Assert.False(_market.Missing(Hat, _now.ToUnixTimeSeconds()));
        Assert.False(_market.Missing(Ring, _now.AddDays(0.76).ToUnixTimeSeconds()));
    }

    [Fact]
    public void Sellers_wait_between_two_and_five_days()
    {
        long now = _now.ToUnixTimeSeconds();
        var ids = Enumerable.Range(1, 500).ToArray();
        Assert.DoesNotContain(ids, id => LivingEquipment.TiredOfWaiting(id, now - 47 * 3600, now));
        Assert.All(ids, id => Assert.True(LivingEquipment.TiredOfWaiting(id, now - 5 * 86400 - 1, now)));
        Assert.InRange(ids.Count(id => LivingEquipment.TiredOfWaiting(id, now - 84 * 3600, now)), 180, 320);
    }

    [Fact]
    public void Prices_asked_follow_the_worth_of_the_piece()
    {
        double[] Of(string worth) => Enumerable.Range(0, 400).Select(_ => (double)_market.Asked(Hat, worth)).Order().ToArray();
        Assert.InRange(Of("1")[200], 97_000, 109_000);
        Assert.InRange(Of("3")[200], 291_000, 327_000);
    }
}

public sealed class EquipmentAppraiserTests
{
    private const int Vitality = 125, Action = 111, Strength = 118;
    private static readonly FmEffectClasses Classes = FmEffectClasses.Load(Beside("../SimulatedMarket.EffectClasses.json"));
    private static readonly ExternalFmSimulator.PricingSettings Pricing = new();
    private static readonly SimulatorTemplate Hat = new(8000, 100, [new(new(Vitality, 101, 150, 0), false, true), new(new(Strength, 31, 40, 0), false, true)]);

    private static string Beside(string path, [CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, path);
    private static double Worth(string effects) => EquipmentAppraiser.Worth(Hat, effects, 500_000, Classes, Pricing) / 500_000;

    [Fact]
    public void A_better_roll_is_worth_more_around_an_ordinary_one()
    {
        double worst = Worth("[[125,101],[118,31]]"), middle = Worth("[[125,125],[118,35]]"), best = Worth("[[125,150],[118,40]]");
        Assert.True(worst < middle && middle < best);
        Assert.InRange(worst, 0.85, 0.92);
        Assert.InRange(middle, 0.97, 1.03);
        Assert.InRange(best, 1.08, 1.15);
    }

    [Fact]
    public void An_over_is_worth_more_than_the_best_roll_and_an_action_point_more_still()
    {
        double best = Worth("[[125,150],[118,40]]"), over = Worth("[[125,220],[118,40]]"), exo = Worth("[[125,150],[118,40],[111,1]]");
        Assert.True(best < over && over < exo, $"{best} {over} {exo}");
    }

    [Fact]
    public void What_cannot_be_read_is_an_ordinary_piece() => Assert.InRange(Worth("?"), 0.8, 1.2);
}
