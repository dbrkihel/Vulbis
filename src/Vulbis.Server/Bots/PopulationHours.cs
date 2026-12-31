using System;
using Vulbis.ServerMods;

namespace Vulbis.Server.Bots;

/// <summary>
/// How many bots are in the world at each hour of the day where the players are: fewest before dawn,
/// a crowd at lunchtime and the most of all in the evening; and for how long each of them stays.
/// </summary>
internal static class PopulationHours
{
    /// <summary>What there is of the crowd at an hour, from 0 (the quietest) to 1 (the busiest); between two of them, in proportion.</summary>
    private static readonly (double Hour, double Crowd)[] Day =
    [
        (0, 0.50), (1, 0.28), (2, 0.12), (3.5, 0), (5.5, 0), (7, 0.08), (9, 0.18), (11, 0.30), (12, 0.72), (12.75, 0.88), (13.5, 0.85),
        (14.25, 0.45), (15, 0.30), (16.5, 0.28), (17.5, 0.36), (18, 0.68), (19, 0.88), (20.5, 1), (21.5, 1), (22.5, 0.85), (24, 0.50),
    ];

    /// <summary>How many should be in now: always the same without a quiet population.</summary>
    internal static int Target(PlayerbotPopulationOptions options, DateTimeOffset now)
    {
        if (options.QuietPopulation <= 0) return options.Population;
        double crowd = Crowd(TimeZoneInfo.ConvertTime(now, ZoneOf(options)).TimeOfDay.TotalHours);
        return (int)Math.Round(options.QuietPopulation + crowd * (options.Population - options.QuietPopulation));
    }

    internal static double Crowd(double hour)
    {
        for (int i = 1; i < Day.Length; i++)
            if (hour <= Day[i].Hour)
            {
                var (from, to) = (Day[i - 1], Day[i]);
                return from.Crowd + (to.Crowd - from.Crowd) * (hour - from.Hour) / (to.Hour - from.Hour);
            }
        return Day[^1].Crowd;
    }

    private static TimeZoneInfo ZoneOf(PlayerbotPopulationOptions options)
        => TimeZoneInfo.TryFindSystemTimeZoneById(options.TimeZone, out var zone) ? zone : TimeZoneInfo.Local;

    /// <summary>
    /// How long somebody plays: many an hour or so, some a couple, and a few the whole afternoon.
    /// </summary>
    internal static TimeSpan SessionLength(Random dice) => TimeSpan.FromMinutes(dice.Next(100) switch
    {
        < 45 => dice.Next(45, 81),
        < 82 => dice.Next(100, 151),
        _ => dice.Next(240, 331),
    });
}
