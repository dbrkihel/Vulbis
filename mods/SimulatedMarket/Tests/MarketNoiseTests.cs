using Vulbis.SimulatedMarket.Living;
using Xunit;

namespace Vulbis.SimulatedMarket.Tests;

public sealed class MarketNoiseTests
{
    private static readonly MarketNoise.Wave[] Waves = [new(10, 0.1), new(1, 0.02)];

    [Fact]
    public void The_same_moment_always_reads_the_same_and_neighbours_are_close()
    {
        for (double day = 0; day < 50; day += 0.37)
        {
            Assert.Equal(MarketNoise.At(5, day, Waves), MarketNoise.At(5, day, Waves));
            Assert.InRange(Math.Abs(MarketNoise.At(5, day, Waves) - MarketNoise.At(5, day + 1 / 1440.0, Waves)), 0, 0.002);
        }
    }

    [Fact]
    public void Its_size_is_the_one_asked_for_and_two_seeds_do_not_move_together()
    {
        var a = Enumerable.Range(0, 20_000).Select(i => MarketNoise.At(MarketNoise.Seed(1, "a", 1), i, Waves)).ToArray();
        var b = Enumerable.Range(0, 20_000).Select(i => MarketNoise.At(MarketNoise.Seed(1, "a", 2), i, Waves)).ToArray();
        Assert.InRange(a.Average(), -0.02, 0.02);
        Assert.InRange(Math.Sqrt(a.Average(x => x * x)), 0.09, 0.115);
        Assert.InRange(a.Zip(b, (x, y) => x * y).Average() / 0.0104, -0.1, 0.1);
    }

    [Fact]
    public void An_average_week_is_an_average_week()
    {
        var monday = new DateTimeOffset(2026, 12, 28, 0, 0, 0, TimeSpan.Zero);
        double mean = Enumerable.Range(0, 7 * 24 * 4).Average(q => MarketCrowd.Activity(monday.AddMinutes(15 * q)));
        Assert.InRange(mean, 0.99, 1.01);
        Assert.True(MarketCrowd.Activity(monday.AddHours(21)) > 5 * MarketCrowd.Activity(monday.AddHours(4)));
    }

    [Fact]
    public void People_type_prices_like_on_the_real_marketplaces()
    {
        var random = new Random(3);
        var typed = Enumerable.Range(0, 20_000).Select(_ => MarketCrowd.Typed(random, 1000 + random.NextDouble() * 900_000)).ToArray();
        // Measured on 808 lots of a real server: 35 % end from 95 to 99, 23 % are round hundreds.
        Assert.InRange(typed.Count(p => p % 100 >= 95) / 20_000.0, 0.27, 0.43);
        Assert.InRange(typed.Count(p => p % 100 == 0) / 20_000.0, 0.17, 0.30);
        Assert.All(typed, p => Assert.InRange(p, 900, 1_000_000));
    }
}
