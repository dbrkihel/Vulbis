namespace Vulbis.SimulatedMarket.Living;

/// <summary>
/// A random movement that can be read at any moment, past or future, and is always the same for the same seed: a sum
/// of waves, each one drifting between independent normal draws placed one period apart. Prices built on it need no
/// history to be stored, and a server that was off for a week finds the market where that week would have left it.
/// </summary>
public static class MarketNoise
{
    /// <summary>One wave: how many days between two draws, and the standard deviation it adds.</summary>
    public readonly record struct Wave(double Days, double Size);

    public static double At(ulong seed, double day, ReadOnlySpan<Wave> waves)
    {
        double sum = 0;
        for (int i = 0; i < waves.Length; i++)
        {
            ulong own = Mix(seed + (ulong)(i + 1) * 0x9E3779B97F4A7C15UL);
            // Each wave starts somewhere else, so that two items never turn at the same minute.
            double position = day / waves[i].Days + Unit(own);
            double knot = Math.Floor(position), part = position - knot;
            double weight = part * part * (3 - 2 * part), rest = 1 - weight;
            double value = Normal(own, (long)knot) * rest + Normal(own, (long)knot + 1) * weight;
            // Between two draws the average would be calmer than the draws: this keeps the size constant.
            sum += waves[i].Size * value / Math.Sqrt(rest * rest + weight * weight);
        }
        return sum;
    }

    /// <summary>A normal draw that belongs to this seed and number.</summary>
    public static double Normal(ulong seed, long number = 0)
    {
        ulong a = Mix(seed ^ Mix((ulong)number)), b = Mix(a);
        return Math.Sqrt(-2 * Math.Log(1 - Unit(a))) * Math.Cos(2 * Math.PI * Unit(b));
    }

    /// <summary>A number from 0 to 1 (excluded) that belongs to this seed.</summary>
    public static double Unit(ulong seed) => (Mix(seed) >> 11) * (1.0 / (1UL << 53));

    public static ulong Seed(ulong world, string kind, long id)
    {
        ulong hash = 14695981039346656037UL;
        foreach (char c in kind) hash = (hash ^ c) * 1099511628211UL;
        return Mix(world ^ hash ^ Mix((ulong)id));
    }

    private static ulong Mix(ulong x)
    {
        x += 0x9E3779B97F4A7C15UL;
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
        return x ^ (x >> 31);
    }
}
