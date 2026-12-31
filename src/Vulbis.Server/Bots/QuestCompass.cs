using System;
using System.Collections.Generic;
using System.Linq;
using Vulbis.Server.Managers;
using Vulbis.World.Quests;

namespace Vulbis.Server.Bots;

/// <summary>
/// What a player knows of the quests before taking them, as from a guide: the level each is meant
/// for, what it opens, and whether it asks for something a bot does not know how to do.
/// </summary>
internal static class QuestCompass
{
    /// <summary>A quest as a prospect.</summary>
    /// <param name="Level">The level it is meant for.</param>
    /// <param name="Opens">How many other quests wait behind it, directly or further on.</param>
    /// <param name="Obstacle">Why a bot cannot see it through; null when it can.</param>
    internal sealed record Prospect(Quest Quest, QuestKind Kind, int Level, int Opens, string? Obstacle)
    {
        /// <summary>From 0 to 1: what opens the most, and gives something besides experience, is worth the most.</summary>
        internal double Worth { get; } = 0.75 * Math.Min(1, Math.Log2(1 + Opens) / 6)
            + (Quest.Steps.Any(s => s.Rewards.Any(r => !r.Empty)) ? 0.25 : 0);
    }

    private static readonly Lazy<IReadOnlyDictionary<int, Prospect>> Map = new(Read);

    internal static void Prepare() => _ = Map.Value;

    internal static IEnumerable<Prospect> All => Map.Value.Values;

    internal static Prospect? Of(int quest) => Map.Value.GetValueOrDefault(quest);

    /// <summary>
    /// Why a bot cannot do an objective whatever its level or means, or null when it knows how. Only
    /// what the objective itself says: what depends on the moment is judged when its turn comes.
    /// </summary>
    internal static string? ObstacleIn(QuestObjective objective, QuestBindingBook bindings)
    {
        if (WantedPosters.ByObjective(objective.Id) != null) return null;
        var binding = bindings.Of(objective.Id);
        if (bindings.TrailOf(objective.Id) != null) return "a timed trail";
        if (objective.TypeId == QuestCatalogue.BringSouls) return "captured souls";
        if (objective.TypeId == QuestCatalogue.Escort) return "an escort";
        if (objective.UnderAlteration != 0) return "a fight under an alteration";
        if (binding == null)
            return objective.NpcId != 0 || objective.MonsterId != 0 || objective.ItemId != 0
                || objective.DiscoverMapId != 0 || objective.DiscoverAreaId != 0 || NpcDialogues.TellersOf(objective.Id).Any()
                ? null : "something only its text explains";
        if (binding.Lost || binding.Unarmed) return "a fight with rules of its own";
        if (binding.Fight != null || binding.AllMonsters) return "a staged fight";
        if (binding.Worn.Count > 0 || binding.Wears.Count > 0) return "a costume";
        return null;
    }

    private static IReadOnlyDictionary<int, Prospect> Read()
    {
        var book = Quests.Book;
        if (book == null) return new Dictionary<int, Prospect>();
        var all = book.All();
        var followers = all.SelectMany(q => q.Requires.Select(before => (Before: before, After: q.Id))).ToLookup(p => p.Before, p => p.After);
        var kinds = QuestKinds.Read(book, Achievements.Book);
        return all.Where(q => q.Steps.Count > 0).ToDictionary(q => q.Id, q => new Prospect(q, kinds[q.Id], LevelOf(q), Behind(q.Id, followers), ObstacleOf(q)));
    }

    /// <summary>The level a quest is meant for: what it asks for, or what its hardest step was written at.</summary>
    private static int LevelOf(Quest quest)
    {
        int written = quest.Steps.Max(s => s.OptimalLevel);
        return written > 0 ? Math.Max(quest.LevelMin, Math.Min(written, 200)) : Math.Max(1, quest.LevelMin);
    }

    private static int Behind(int quest, ILookup<int, int> followers)
    {
        var seen = new HashSet<int>();
        var open = new Queue<int>(followers[quest]);
        while (open.TryDequeue(out int next))
            if (next != quest && seen.Add(next))
                foreach (int further in followers[next]) open.Enqueue(further);
        return seen.Count;
    }

    /// <summary>The maps where a quest is taken: from who gives it, or off its poster.</summary>
    internal static IEnumerable<long> StartsOn(Quest quest)
        => quest.Givers.Select(g => g.MapId).Concat(Readables.PostersOf(quest.Id).Select(p => p.Map));

    /// <summary>Whether all who give a quest do so by letting one into their dungeon.</summary>
    internal static bool StartsAtADoor(Quest quest)
    {
        var starts = quest.Givers.SelectMany(g => NpcDialogues.For(g.NpcId, g.MapId)?.Lines ?? [])
            .SelectMany(line => line.Choices).Where(choice => choice.QuestsItStarts().Contains(quest.Id)).ToArray();
        return starts.Length > 0 && starts.All(choice => choice.Door.Length > 0);
    }

    private static string? ObstacleOf(Quest quest)
    {
        if (Almanax.IsOffering(quest.Id)) return "an offering, made on its own day";
        if (quest.Event) return "an event of the calendar";
        if (StartsAtADoor(quest)) return "a dungeon to go into: taken with the group that enters it";
        return quest.Steps.SelectMany(s => s.Objectives).Select(o => ObstacleIn(o, Quests.Bindings)).FirstOrDefault(o => o != null);
    }
}
