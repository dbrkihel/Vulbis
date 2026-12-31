using Vulbis.SimulatedMarket.Hosting;

namespace Vulbis.SimulatedMarket.Living;

/// <summary>
/// An item as the market sees it: what one is worth, how many change hands on an ordinary day, and how much its price
/// moves by itself (the standard deviation of its logarithm). <c>Floor</c> is what a vendor pays for one: nobody sells for less.
/// <c>Level</c> is that of who it is for, 0 for what everybody uses.
/// </summary>
public sealed record Good(int Gid, int House, int Type, double Unit, double UnitsPerDay, double Volatility, double Floor = 0, int Level = 0);

/// <summary>
/// Turns prices into demand. Nobody publishes how much of each item a server sells, so it is reckoned from what is
/// known: about as many kamas change hands for a dear resource as for a cheap one, more for what many recipes ask for.
/// </summary>
public static class Goods
{
    private const int Equipment = 1262, Consumables = 1263, Runes = 1264, Creatures = 1265, Souls = 1266;
    private const double KamasPerDay = 2_500_000, MostUnits = 40_000;

    public static Good Of(int gid, int house, int type, int level, double unit, int recipes, bool harvested, ulong world, double floor = 0)
    {
        ulong seed = MarketNoise.Seed(world, "demand", gid);
        // Every server has its fashions: the same item is wanted more or less from one world to another.
        double Fashion(double size) => Math.Exp(size * MarketNoise.Normal(seed));
        double units = house switch
        {
            // Gear sells by the piece: more at the levels where characters stop, less when it costs a fortune.
            Equipment => Fashion(0.6) * (level >= 200 ? 7 : level % 10 == 0 ? 4 : 3) * Math.Clamp(Math.Pow(2_000_000 / Math.Max(unit, 1), 0.3), 0.35, 1.8),
            Creatures => Math.Clamp(Fashion(0.6) * KamasPerDay / unit, 1, 40),
            Souls => Math.Clamp(Fashion(0.6) * KamasPerDay / unit, 2, 60),
            Runes => Units(3 * Fashion(0.4)),
            Consumables => Units(0.8 * Fashion(0.7)),
            1261 => Units((0.35 + 0.35 * Math.Log(1 + recipes)) * (harvested ? 1.8 : 1) * Fashion(0.5)),
            _ => Math.Clamp(Fashion(0.6) * KamasPerDay / unit, 0.8, 8),
        };
        double Units(double wanted) => Math.Clamp(wanted * KamasPerDay / unit, 0.5, MostUnits * wanted);
        // What sells by the thousand has a steady price; what sells once a week has whatever price the last seller got.
        double volatility = Math.Clamp(0.13 - 0.011 * Math.Log(1 + units), 0.045, 0.13);
        return new Good(gid, house, type, unit, units, volatility, floor, house == Runes ? 0 : level);
    }
}

/// <summary>
/// What one of an item is worth to begin with: the average price of the real servers. A crafted item keeps within
/// reach of what its ingredients cost: an average made of two sales can be anything, and on servers full of people
/// raising their professions a quarter of the crafts sell for less than they cost, which a young server does not know.
/// </summary>
public sealed class RealValues(PriceReference reference, PricingCache pricing, IReadOnlyList<MarketRecipe> recipes)
{
    private const decimal Least = 0.9m, Most = 3.5m;
    private readonly HashSet<int> _crafted = recipes.Select(r => r.ResultId).ToHashSet();

    public decimal? Of(int gid)
    {
        decimal? cost = pricing.Calculate(gid).Cost;
        if (!reference.TryGet(gid, out decimal average) || average <= 0) return cost;
        return cost is > 0 && _crafted.Contains(gid) ? Math.Clamp(average, cost.Value * Least, cost.Value * Most) : average;
    }
}
