using Vulbis.ServerMods;

namespace Vulbis.SimulatedMarket.Living;

/// <summary>
/// What the Almanax does to the market: everybody knows what tomorrow's saint is to be offered. Some buy it the day
/// before, most on the day itself, and nobody once it is over; those who can make it bring more, but not enough.
/// </summary>
public static class OfferingRush
{
    /// <summary>How many keep the day, and the most that an item's buyers can grow by, in ordinary days of trade a day.</summary>
    private const double Faithful = 700, Most = 4;
    /// <summary>The part of what is asked for that those who saw it coming bring.</summary>
    public const double Foreseen = 0.25;
    public static readonly TimeSpan Before = TimeSpan.FromDays(1.5), Lasts = TimeSpan.FromDays(1);

    /// <summary>How strong it is at some days from the beginning of its own: 0 to 1.</summary>
    public static double Strength(double days)
        => days < -Before.TotalDays || days >= Lasts.TotalDays ? 0 : days < 0 ? 0.8 * (1 + days / Before.TotalDays) : 1 - 0.6 * days;

    /// <summary>How much more of the item is asked for at a moment, in ordinary days of trade a day.</summary>
    public static double Of(AlmanaxOffering offering, double unitsPerDay, DateTimeOffset at)
        => Math.Min(Most, Faithful * offering.Quantity / unitsPerDay) * Strength((at - offering.Begins).TotalDays);
}
