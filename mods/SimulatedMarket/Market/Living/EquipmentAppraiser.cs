using System.Text.Json;
using Vulbis.SimulatedMarket.Hosting;

namespace Vulbis.SimulatedMarket.Living;

/// <summary>
/// What a piece of gear is worth against an ordinary one of the same item, read from its own characteristics: a good
/// roll is worth more than a bad one, and a smithmagic success (a characteristic over its maximum, or one the item
/// does not have) as much as the pricing of the settings says.
/// </summary>
public static class EquipmentAppraiser
{
    private sealed record Extra(string Stat, string Mode, decimal Bonus);

    /// <param name="unit">What an ordinary one sells for.</param>
    public static double Worth(SimulatorTemplate template, string effects, double unit, FmEffectClasses classes, ExternalFmSimulator.PricingSettings pricing)
    {
        var values = Read(effects);
        var extras = new List<Extra>();
        int missing = 0, lines = 0;
        foreach (var line in template.Lines)
        {
            var natural = line.Line;
            if (!line.ScalarWeighted || line.Malus || classes.TechnicalEffects.Contains(natural.EffectId)) continue;
            int most = Math.Max(natural.Min, natural.Max);
            long value = values.GetValueOrDefault(natural.EffectId);
            lines++;
            missing += (int)Math.Clamp(most - value, 0, most);
            if (value > most && classes.Effects.TryGetValue(natural.EffectId, out var over)) extras.Add(new(over.Key, "Over", value - most));
        }
        var own = template.Lines.Select(l => l.Line.EffectId).ToHashSet();
        foreach (var (effect, value) in values)
            if (value > 0 && !own.Contains(effect) && classes.Effects.TryGetValue(effect, out var added)) extras.Add(new(added.Key, "Exo", value));

        // The one that is worth most gives the piece its price; the next one only counts for its category.
        var ranked = extras.Where(e => ExternalFmSimulator.PricingSettings.CategoryOf(e.Stat) != null)
            .OrderByDescending(e => Array.IndexOf(ExternalFmSimulator.PricingSettings.Order, ExternalFmSimulator.PricingSettings.CategoryOf(e.Stat))).ToArray();
        double quality = (double)(ExternalFmSimulator.NaturalQuality(template, effects) ?? 0.5m);
        var main = ranked.FirstOrDefault();
        string mode = main?.Mode ?? "Natural";
        int? missingPoints = lines > 0 ? missing : null;
        var second = ranked.Length > 1 ? new ExternalFmSimulator.Extra(ranked[1].Stat, ranked[1].Mode, (int)ranked[1].Bonus) : null;
        double rolled = 0.88 + 0.24 * quality;
        if (pricing.Category(template.Level, mode, main?.Stat, missingPoints, second) == "craft") return unit * rolled;
        long basis = Math.Max(1, (long)Math.Round(unit));
        return Math.Max(unit * rolled, pricing.Price(basis, template.Level, mode, main?.Stat, missingPoints, second, (decimal)quality, main?.Bonus));
    }

    private static Dictionary<int, long> Read(string effects)
    {
        var values = new Dictionary<int, long>();
        try
        {
            using var doc = JsonDocument.Parse(effects);
            foreach (var row in doc.RootElement.EnumerateArray())
                if (row.ValueKind == JsonValueKind.Array && row.GetArrayLength() >= 2 && row[0].ValueKind == JsonValueKind.Number && row[1].ValueKind == JsonValueKind.Number)
                    values.TryAdd(row[0].GetInt32(), row[1].GetInt64());
        }
        catch (JsonException) { }
        return values;
    }
}
