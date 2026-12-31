namespace Vulbis.SimulatedMarket.Living;

/// <summary>What the people of the market do by chance: how many come, how much they want, the price they type.</summary>
public static class MarketCrowd
{
    /// <summary>How busy each hour of the day is, midnight first; the average is 1.</summary>
    private static readonly double[] Hours =
        [0.80, 0.50, 0.30, 0.20, 0.17, 0.20, 0.30, 0.45, 0.62, 0.80, 0.95, 1.05, 1.15, 1.20, 1.25, 1.30, 1.38, 1.50, 1.65, 1.78, 1.88, 1.85, 1.60, 1.12];

    /// <summary>How busy the market is at that local time, against an average hour of the week.</summary>
    public static double Activity(DateTimeOffset local)
    {
        double from = Hours[local.Hour], to = Hours[(local.Hour + 1) % 24];
        double day = local.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? 1.2 : 0.92;
        return (from + (to - from) * (local.Minute / 60.0)) * day;
    }

    /// <summary>How many of something that happens that often did happen.</summary>
    public static int Count(Random random, double expected)
    {
        if (expected <= 0) return 0;
        if (expected > 30) return Math.Max(0, (int)Math.Round(expected + Math.Sqrt(expected) * Normal(random)));
        double limit = Math.Exp(-expected), product = random.NextDouble();
        int count = 0;
        while (product > limit) { count++; product *= random.NextDouble(); }
        return count;
    }

    public static double Normal(Random random)
        => Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());

    /// <summary>
    /// The price somebody types for a lot that should fetch about that much. On the real marketplaces a third of the
    /// prices end just under a round number (…99, …98), a quarter are round, and the rest are whatever they are.
    /// </summary>
    public static long Typed(Random random, double price)
    {
        long exact = Math.Max(1, (long)Math.Round(Math.Min(price, 9e17)));
        if (exact < 20) return exact;
        double style = random.NextDouble();
        if (style >= 0.62) return exact;
        // Two or three significant figures are kept: 1 243 becomes 1 200 or 1 240.
        long step = 1, figures = random.NextDouble() < 0.5 ? 100 : 1000;
        while (exact / step >= figures) step *= 10;
        long round = Math.Max(step, (long)Math.Round((double)exact / step) * step);
        return style < 0.25 ? round : Math.Max(1, round - (random.NextDouble() < 0.75 ? 1 : 2));
    }
}
