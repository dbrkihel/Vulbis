using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Vulbis.Server.Managers;
using Vulbis.World.Combat;

namespace Vulbis.Server.Bots;

/// <summary>
/// The elements a class can really be played in, read off its own spells: what a player finds out
/// by opening the spell book before putting the first point down.
/// </summary>
internal static class ClassElements
{
    /// <summary>An element with less than this share of the class's best is a side dish, not a build.</summary>
    internal const double WorthBuilding = 0.45;

    /// <summary>A novice has to be able to hit with its element before this level.</summary>
    private const int FirstSpellsLevel = 20;

    private static readonly ConcurrentDictionary<int, IReadOnlyList<Outfitter.Element>> Playable = new();

    /// <summary>The elements of a class, the strongest first; never empty.</summary>
    internal static IReadOnlyList<Outfitter.Element> Of(int breed) => Playable.GetOrAdd(breed, Read);

    private static IReadOnlyList<Outfitter.Element> Read(int breed)
    {
        var power = new Dictionary<Outfitter.Element, double>();
        var early = new HashSet<Outfitter.Element>();
        foreach (var pair in SpellTable.PairsOf(breed))
            foreach (int spell in new[] { pair.Base, pair.Variant })
            {
                if (spell == 0) continue;
                foreach (var (element, damage) in DamageOf(spell, 200))
                {
                    power[element] = power.GetValueOrDefault(element) + damage;
                    if (DatabaseManager.GetSpellMinPlayerLevel(spell) <= FirstSpellsLevel) early.Add(element);
                }
            }
        if (power.Count == 0) return Enum.GetValues<Outfitter.Element>();
        double best = power.Values.Max();
        var chosen = power.Where(p => p.Value >= best * WorthBuilding && (early.Count == 0 || early.Contains(p.Key)))
            .OrderByDescending(p => p.Value).Select(p => p.Key).ToArray();
        return chosen.Length > 0 ? chosen : [power.MaxBy(p => p.Value).Key];
    }

    /// <summary>The damage a spell deals for each action point, by element, at a character level.</summary>
    internal static IReadOnlyDictionary<Outfitter.Element, double> DamageOf(int spell, int level)
    {
        var damage = new Dictionary<Outfitter.Element, double>();
        int grade = SpellTable.GradeFor(spell, level);
        if (grade <= 0 || DatabaseManager.GetSpellCombatData(spell, grade) is not { APCost: > 0 } data) return damage;
        foreach (var effect in SpellEffects.De(spell, grade))
        {
            if (effect.ForClientOnly || ElementOf(effect.EffectId) is not { } element) continue;
            double average = effect.DiceSide > effect.DiceNum ? (effect.DiceNum + effect.DiceSide) / 2.0 : effect.DiceNum;
            damage[element] = Math.Max(damage.GetValueOrDefault(element), average / data.APCost);
        }
        return damage;
    }

    /// <summary>The element of the ten plain damage and theft effects (91-100); neutral hits with strength.</summary>
    private static Outfitter.Element? ElementOf(int effect) => effect switch
    {
        91 or 96 => Outfitter.Element.Chance,
        92 or 97 or 95 or 100 => Outfitter.Element.Strength,
        93 or 98 => Outfitter.Element.Agility,
        94 or 99 => Outfitter.Element.Intelligence,
        _ => null,
    };
}
