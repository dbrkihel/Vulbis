namespace Vulbis.SimulatedMarket.Living;

/// <summary>
/// People buy for the level they are at, so what is asked for moves up with them: where most of a world's characters are,
/// things sell better, and where few are, a little worse. Only a little, either way: whoever starts late finds what they
/// need cheaper and still sells what they gather.
/// </summary>
public static class LevelWave
{
    /// <summary>How far from its own level somebody still buys; how demand answers to how many there are; and its limits.</summary>
    private const int Around = 25;
    private const double Answer = 0.35, Least = 0.7, Most = 1.5;
    private const int FewestCharacters = 30;

    /// <summary>For each level from 0 to 200, how many buyers there are against an even spread of characters; null when they are too few to tell.</summary>
    public static double[]? Of(IReadOnlyList<int> levels)
    {
        if (levels.Count < FewestCharacters) return null;
        var there = new int[201];
        foreach (int level in levels) there[Math.Clamp(level, 1, 200)]++;
        return Enumerable.Range(0, 201).Select(level =>
        {
            int from = Math.Max(1, level - Around), to = Math.Min(200, level + Around), near = 0;
            for (int l = from; l <= to; l++) near += there[l];
            double even = levels.Count * (to - from + 1) / 200.0;
            return Math.Clamp(Math.Pow(near / even, Answer), Least, Most);
        }).ToArray();
    }
}
