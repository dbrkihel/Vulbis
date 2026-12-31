using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Vulbis.Server.Network;
using Vulbis.World.Fights;
using Vulbis.World.Quests;

namespace Vulbis.Server.Managers;

/// <summary>
/// Skale's training, weekly unless <see cref="ServerSettings.DailyJusticeKnights"/>. Cuerbax's
/// evaluations in the other rooms are separate.
/// </summary>
internal static class SkaleTraining
{
    internal const long Room = 121899268;
    private const int FirstNpc = 2208;
    private const int FirstMonster = 3593;
    private const int FirstCard = 14938;
    private static readonly int[] Replies = { 19857, 19869, 19880, 19899, 19915, 19929 };

    /// <summary>The quests of the ten years at the school.</summary>
    internal static IEnumerable<int> Years => Enumerable.Range(1446, 10);

    /// <summary>The enrolment and the years, which open again together.</summary>
    internal static IEnumerable<int> Trainings => Years.Prepend(1445);

    internal static bool IsYear(int quest) => quest is >= 1446 and <= 1455;
    internal static bool IsRecruit(int npc) => npc >= FirstNpc && npc < FirstNpc + Replies.Length;

    // The historical rolls are unknown. Draw once for the Paris reset week, or day when the
    // training is daily, then keep the NPC in the saved quest seed even if a fight is
    // repeated after the reset.
    internal static int Draw(DateTime paris)
    {
        bool daily = ServerSettings.Current.DailyJusticeKnights;
        var reset = daily ? QuestResets.Daily(paris) : QuestResets.Weekly(paris);
        // Replay one draw per reset from the first of this year. Consecutive
        // seeds give highly correlated first rolls, often only three recruits for months.
        var rolls = new Random(reset.Year);
        for (int i = 0; i < (reset.DayOfYear - 1) / (daily ? 1 : 7); i++) rolls.Next(Replies.Length);
        return FirstNpc + rolls.Next(Replies.Length);
    }

    internal static int Current(QuestLog? log)
    {
        if (log == null) return 0;
        for (int year = 1446; year <= 1455; year++)
        {
            if (log.Run(year) is not { Finished: false } run) continue;
            int win = 8009 + (year - 1446) * 4;
            if (!run.Done.Contains(win - 1) || run.Done.Contains(win)) return 0;
            // Keep the original assignment for formations already in progress on upgrade.
            return IsRecruit(run.Seed) ? run.Seed : ((year - 1446) % 6) switch
            {
                0 => 2213, 1 => 2210, 2 => 2208, 3 => 2211, 4 => 2209, _ => 2212
            };
        }
        return 0;
    }

    // The content rows select the prisoner by year and completed bounty. Substitute
    // the weekly recruit at that year's grade without modifying the cached fight.
    internal static NpcFights.Fight? Match(IEnumerable<NpcFights.Fight> rows, int npc, long reply)
    {
        if (!IsRecruit(npc) || Replies[npc - FirstNpc] != reply || Current(Quests.Log) != npc) return null;
        foreach (var row in rows)
        {
            if (row.MapId != Room || !IsRecruit(row.NpcId) || row.Allies.Count != 1
                || !PlayerCriteria.Met(row.Criterion, Room)) continue;
            return new NpcFights.Fight
            {
                MapId = Room, NpcId = npc, Reply = reply, Solo = row.Solo,
                Monsters = row.Monsters, Criterion = row.Criterion, AlliesMustLive = true,
                Allies = new[] { (FirstMonster + npc - FirstNpc, row.Allies[0].Grade) }
            };
        }
        return null;
    }

    internal static int Card(FightInstance fight)
    {
        var ally = fight.Azul.FirstOrDefault(a => a.IsMonster && a.IsAlive && !a.EsInvocado
            && a.MonsterId >= FirstMonster && a.MonsterId < FirstMonster + Replies.Length);
        return ally == null ? 0 : FirstCard + ally.MonsterId - FirstMonster;
    }

    internal static async Task AwardAsync(GameSession session, int card)
    {
        if (Equipment.HowMany(session, card) == 0 && await QuestFollowers.GiveAsync(session.Stream, card, 1))
            await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemGained, 1, card));
    }
}
