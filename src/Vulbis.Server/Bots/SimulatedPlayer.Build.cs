using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Vulbis.Server.Managers;
using Vulbis.Server.Network;
using Game = Vulbis.Protocol.Game;

namespace Vulbis.Server.Bots;

/// <summary>
/// A bot's build: the element it plays, the points it puts down and the spells it picks, all three
/// saying the same thing, as its equipment then does (<see cref="Outfitter"/>).
/// </summary>
internal sealed partial class SimulatedPlayer
{
    private static readonly Outfitter.Element[] Elements = Enum.GetValues<Outfitter.Element>();

    /// <summary>A managed bot plays what its class can; the others keep an element by number.</summary>
    private Outfitter.Element MyElement => IsPlayerbotManaged && PartyBreed > 0
        ? PlayerbotCharacter.ElementOf(_number, PartyBreed) : Elements[_number % Elements.Length];

    /// <summary>The capital it last asked to have spent.</summary>
    private int _capitalSent;

    /// <summary>The level its spells were last gone through at.</summary>
    private int _spellsChosenAt;

    /// <summary>Its capital put down (the request is the desired sheet, not an increment).</summary>
    private async Task SpendCapitalAsync()
    {
        var session = Session;
        if (session == null || session.State.CharacterRemainingPoints <= 0) return;
        int capital = CharacteristicRules.TotalCapitalForLevel(session.State.CharacterLevel);
        // Once per total: the server takes a moment to put the points down.
        if (capital <= _capitalSent) return;
        _capitalSent = capital;
        var element = MyElement;
        var (stat, vitality) = ShareOut(session.State.Breed, element, capital,
            IsPlayerbotManaged ? PlayerbotCharacter.ElementCeilingOf(_number) : int.MaxValue);
        await SendAsync(new Game.CharacterCharacteristicUpgradeRequest(
            Intelligence: element == Outfitter.Element.Intelligence ? stat : 0,
            Chance: element == Outfitter.Element.Chance ? stat : 0, Vitality: vitality, Wisdom: 0,
            Agility: element == Outfitter.Element.Agility ? stat : 0,
            Strength: element == Outfitter.Element.Strength ? stat : 0));
    }

    /// <summary>
    /// The capital split between the element, up to so many points of it, and vitality. A point costs
    /// more the more there are, and a purchase that does not come out even is refused whole: what is
    /// left over goes to vitality, which always costs one.
    /// </summary>
    internal static (int Element, int Vitality) ShareOut(int breed, Outfitter.Element element, int capital, int ceiling)
    {
        string name = element.ToString().ToLowerInvariant();
        int low = 0, high = Math.Min(capital, ceiling);
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (BreedStatCost.CostOf(breed, name, middle) <= capital) low = middle; else high = middle - 1;
        }
        int paid = (int)BreedStatCost.CostOf(breed, name, low);
        return (paid, capital - paid);
    }

    /// <summary>
    /// After each level, the half of every pair of its class's spells that suits its element: the
    /// one that hits harder with it, or, where neither does, the one it has always liked.
    /// </summary>
    private async Task ChooseSpellsAsync(GameSession session, CancellationToken stop)
    {
        int level = session.State.CharacterLevel;
        if (!IsPlayerbotManaged || _spellsChosenAt == level || session.State.IsInFight) return;
        _spellsChosenAt = level;
        foreach (int wanted in SpellPicks(session.State.Breed, level, MyElement, _number))
        {
            var pair = SpellTable.PairOf(wanted);
            if (pair == null || session.State.ChosenSpells.GetValueOrDefault(pair.Id, pair.Base) == wanted) continue;
            if (session.State.IsInFight) return;
            await SendAsync(new Game.SpellVariantActivationRequest(wanted));
            await Task.Delay(_dice.Next(150, 400), stop);
        }
    }

    /// <summary>One spell of each of the class's pairs that the level reaches.</summary>
    internal static IEnumerable<int> SpellPicks(int breed, int level, Outfitter.Element element, int number)
    {
        foreach (var pair in SpellTable.PairsOf(breed))
        {
            var open = new[] { pair.Base, pair.Variant }.Where(s => s > 0 && SpellTable.GradeFor(s, level) > 0).ToArray();
            if (open.Length == 0) continue;
            double Suits(int spell) => ClassElements.DamageOf(spell, level).GetValueOrDefault(element);
            yield return open.Length == 1 || Suits(open[0]) > Suits(open[1]) ? open[0]
                : Suits(open[1]) > Suits(open[0]) ? open[1]
                : open[(number + pair.Id) % 2];
        }
    }
}
