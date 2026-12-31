using System;
using System.Collections.Generic;
using System.Linq;
using Vulbis.Server.Managers;
using Vulbis.World.Achievements;
using Vulbis.World.Quests;

namespace Vulbis.Server.Bots;

/// <summary>What a quest is to whoever plans their game.</summary>
internal enum QuestKind
{
    /// <summary>On the way from Incarnam to Astrub that the game suggests to a newcomer, up to the Silver Dofus.</summary>
    Path,
    /// <summary>On the way to another Dofus.</summary>
    Main,
    /// <summary>A story of some part of the world.</summary>
    Side,
    /// <summary>What is done now and then: wanted posters, the temple's, the orders', the ones that come back every day or week.</summary>
    Other,
}

/// <summary>
/// The kinds of quests, read off the game's own achievements: whoever earns a Dofus does so by an
/// achievement, and the quests it asks for, with all that come before them, are its way.
/// </summary>
internal static class QuestKinds
{
    /// <summary>The Silver Dofus, which «From Incarnam to Astrub» gives.</summary>
    internal const int SilverDofus = 19629;

    /// <summary>The client's categories of what is done now and then: temple, Almanax, wanted posters, Bonta's and Brakmar's orders, Justice Knights.</summary>
    private static readonly IReadOnlySet<int> NowAndThen = new HashSet<int> { 2, 31, 6, 9, 10, 32 };

    /// <summary>How much of a player's quests are of each kind, when nothing is neglected.</summary>
    private static readonly IReadOnlyDictionary<QuestKind, double> Balance = new Dictionary<QuestKind, double>
    {
        [QuestKind.Main] = 0.45, [QuestKind.Side] = 0.35, [QuestKind.Other] = 0.20,
    };

    /// <summary>The kind of every quest of the book.</summary>
    internal static IReadOnlyDictionary<int, QuestKind> Read(QuestCatalogue book, AchievementCatalogue? achievements)
    {
        var silver = Towards(book, achievements, item => item == SilverDofus);
        var dofus = Towards(book, achievements, IsDofus);
        return book.All().ToDictionary(q => q.Id, q => silver.Contains(q.Id) ? QuestKind.Path : dofus.Contains(q.Id) ? QuestKind.Main
            : q.RepeatType != 0 || q.Repeatable || NowAndThen.Contains(q.CategoryId) ? QuestKind.Other : QuestKind.Side);
    }

    private static bool IsDofus(int item) => DatabaseManager.GetItemTemplateType(item) == RandomLoot.DofusType;

    /// <summary>The quests of the achievements that give such an item, of those they are made of, and all that have to come before.</summary>
    private static HashSet<int> Towards(QuestCatalogue book, AchievementCatalogue? achievements, Func<int, bool> item)
    {
        var quests = new HashSet<int>();
        if (achievements == null) return quests;
        var seen = new HashSet<int>();
        var open = new Queue<int>(achievements.All().Where(a => a.Rewards.Any(r => r.Items.Any(i => item(i.Item)))).Select(a => a.Id));
        var asked = new Queue<int>();
        while (open.TryDequeue(out int id))
        {
            if (!seen.Add(id) || achievements.Of(id) is not { } achievement) continue;
            foreach (int part in achievement.FromAchievements) open.Enqueue(part);
            foreach (int quest in achievement.FromQuests) asked.Enqueue(quest);
        }
        while (asked.TryDequeue(out int id))
            if (quests.Add(id) && book.Of(id) is { } quest)
                foreach (int before in quest.Requires) asked.Enqueue(before);
        return quests;
    }

    /// <summary>
    /// How much each kind is behind its part among these quests: above zero for what has been
    /// neglected, below for what there has been much of. The newcomer's way counts for nothing here.
    /// </summary>
    internal static IReadOnlyDictionary<QuestKind, double> Neglect(IEnumerable<QuestKind> taken)
    {
        var counts = taken.Where(Balance.ContainsKey).GroupBy(k => k).ToDictionary(g => g.Key, g => g.Count());
        // With few quests behind, one more of a kind says little about what is missing.
        double all = counts.Values.Sum() + 4;
        return Balance.ToDictionary(b => b.Key, b => b.Value - (counts.GetValueOrDefault(b.Key) + 4 * b.Value) / all);
    }
}
