using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Vulbis.Server.Managers;
using Vulbis.Server.Network;
using Vulbis.ServerMods;
using Game = Vulbis.Protocol.Game;

namespace Vulbis.Server.Bots;

/// <summary>
/// The guided tutorial of the celestial temple, as every new character goes through it: its quests
/// in their order and nothing else until it is over. What its bubbles explain -- how to fight, how
/// to dress -- the client confirms once done, and so does the bot, after doing it.
/// </summary>
internal sealed partial class SimulatedPlayer
{
    /// <summary>The one quest of the tutorial that is on offer before its turn, and the objective it comes after.</summary>
    private const int FirstWeapons = 2511, HandedTheSet = 19169;

    /// <summary>
    /// The last two steps of «Getting Started» only follow what «The Watchful Eyes of the Gods» does: the
    /// chafers beaten, which the client confirms, and Ganymed, who closes both as he leads the way out.
    /// </summary>
    private const int BeatTheChafers = 3191, FollowGanymed = 3192, ChafersBeaten = 10121;

    /// <summary>How long it tries without getting any further before it skips the rest, as the client lets anybody do.</summary>
    private static readonly TimeSpan TutorialPatience = TimeSpan.FromMinutes(12);

    private (int Progress, DateTime Since) _tutorialPace;

    private IEnumerable<Intent> TutorialIntents(GameSession session)
    {
        var book = Quests.Book;
        var log = Quests.Log;
        if (book == null || log == null || Quests.Tutorial.Value is not { } tutorial) yield break;
        var now = DateTime.UtcNow;
        if (TakeQuestChange()) _questDialogueVisited.Clear();
        foreach (var key in _questBlocked.Where(b => b.Value <= now).Select(b => b.Key).ToArray()) _questBlocked.Remove(key);
        if (_tutorialPace.Since == default || _tutorialPace.Progress != QuestProgressCount) _tutorialPace = (QuestProgressCount, now);

        bool gaveUp = now - _tutorialPace.Since > TutorialPatience;
        if (PlayerbotOptions?.EnableQuests != true || gaveUp)
        {
            yield return Wants(PlayerbotActivity.Quest, "tutorial:skip", 1, "skips the rest of the tutorial", _ => SkipTutorialAsync(session, gaveUp));
            yield break;
        }

        var plan = tutorial.Quests.Select(quest => TutorialStart(book, log, quest)).FirstOrDefault(p => p != null);
        if (plan == null)
        {
            // Two of them go on side by side, and the islands are left for good: what is only to be
            // confirmed, and what is done where it stands, come before what takes it away from there.
            // Whoever still has one of the guided fights ahead does not walk on past it: Ganymed, who
            // stands on several islands, is talked to on the one of the fight.
            var runs = tutorial.Quests.Select(log.Run).OfType<World.Quests.QuestRun>().Where(run => !run.Finished).ToArray();
            var fights = runs.SelectMany(run => book.Step(run.StepId)?.Objectives.Where(o => !run.Done.Contains(o.Id)) ?? [])
                .Select(o => TutorialCombatGate.FightOf(o.Id)?.Map).OfType<long>().ToHashSet();
            var plans = runs.Where(run => run.StepId != FollowGanymed && (run.StepId != BeatTheChafers || log.ObjectiveDone(ChafersBeaten)))
                .Select(run => PlanActiveQuest(session, book, run)).OfType<QuestPlan>()
                .Select(p => p.Maps.Any(fights.Contains) ? p with { Maps = p.Maps.Where(fights.Contains).ToArray() } : p)
                .Where(p => fights.Count == 0 || p.Maps.Length == 0 || p.Maps.Contains(session.State.MapId) || p.Maps.Any(fights.Contains)).ToArray();
            plan = plans.FirstOrDefault(p => p.Action == QuestAction.Confirm) ?? plans.FirstOrDefault(p => p.Maps.Contains(session.State.MapId)) ?? plans.FirstOrDefault();
        }
        if (plan != null)
            yield return Wants(PlayerbotActivity.Quest, $"quest:{plan.Quest}", 1, $"«{PlayerbotTexts.QuestName(plan.Quest)}»: {Describe(plan)}",
                stop => PursueQuestAsync(session, plan, stop));
    }

    /// <summary>The talk that begins a quest of the tutorial when its turn has come, or null.</summary>
    private QuestPlan? TutorialStart(World.Quests.QuestCatalogue book, World.Quests.QuestLog log, int quest)
    {
        if (log.Run(quest) != null || _questBlocked.ContainsKey((quest, 0)) || !Quests.MayTake(quest)
            || quest == FirstWeapons && !log.ObjectiveDone(HandedTheSet)) return null;
        foreach (var (npc, map, _) in NpcDialogues.StartersOf(quest))
            if (QuestMapsForNpc(npc, map) is { Length: > 0 } maps) return new(quest, 0, QuestAction.Talk, maps, Npc: npc);
        return null;
    }

    /// <summary>Does what the bubble asks for -- all of it comes down to wearing what it was given -- and says so.</summary>
    private async Task<bool> TutorialConfirmAsync(GameSession session, QuestPlan plan, CancellationToken stop)
    {
        var worn = Outfitter.Best(session.State.CharacterLevel, MyElement, Items(session).Where(i => i.Quantity > 0)
            .Select(i => Outfitter.PieceOf(i.Template)).OfType<Outfitter.Piece>().Where(p => p.Level <= session.State.CharacterLevel).ToList());
        await PutOnAsync(session, worn, stop);
        await Task.Delay(_dice.Next(800, 2500), stop);
        await SendAsync(new Game.QuestObjectiveValidationRequest(plan.Quest, plan.Objective));
        await Task.Delay(400, stop);
        return true;
    }

    /// <summary>One of its class's lineages, as its tab in the client picks it; taking the one it has counts too.</summary>
    private async Task<bool> ChooseLineageAsync(GameSession session, CancellationToken stop)
    {
        var lineages = Lineages.OfBreed(session.State.Breed);
        if (lineages.Count == 0) return false;
        await Task.Delay(_dice.Next(1500, 5000), stop);
        await SendAsync(new Game.LineageSelectRequest(lineages[_dice.Next(lineages.Count)].Id));
        await Task.Delay(500, stop);
        return true;
    }

    private async Task<bool> SkipTutorialAsync(GameSession session, bool stuck)
    {
        if (stuck) PlayerbotTally.Count("tutorials skipped");
        long map = session.State.MapId;
        await SendAsync(new Game.GuideModQuitRequest());
        for (int waited = 0; waited < 30 && session.State.MapId == map; waited++) await Task.Delay(100);
        return session.State.MapId != map;
    }
}
