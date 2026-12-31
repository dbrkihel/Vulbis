using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Vulbis.Server.Managers;
using Vulbis.Server.Network;
using Vulbis.World.Content;
using Vulbis.World.Quests;
using Vulbis.ServerMods;

namespace Vulbis.Server.Bots;

/// <summary>
/// Which quest to go on with and which to take up. What is in hand is read objective by objective;
/// new ones come from what the NPCs around offer and from the prospects of the
/// <see cref="QuestCompass"/> whose requirements it meets. Every member is called with the session's
/// turn held: they read this character's log, inventory and criteria, and change nothing.
/// </summary>
internal sealed partial class SimulatedPlayer
{
    /// <summary>The quests it keeps in hand at once, and how many of them it weighs at each decision.</summary>
    private const int QuestActiveLimit = 20, QuestsWeighed = 3;

    private const int ProspectsKept = 4;
    private static readonly TimeSpan ProspectsLast = TimeSpan.FromMinutes(6);

    private int[] _prospects = Array.Empty<int>();
    private DateTime _prospectsUntil;

    /// <summary>A quest that opens many more and that a couple of levels keep from it; zero when there is none.</summary>
    private int _heldBackBy;

    private IEnumerable<Intent> QuestIntents(GameSession session)
    {
        var book = Quests.Book;
        var log = Quests.Log;
        if (PlayerbotOptions?.EnableQuests != true || book == null || log == null) yield break;
        var now = DateTime.UtcNow;
        if (TakeQuestChange())
        {
            _questAttempts.Clear();
            _questRoute = null;
            _questFailedEdges.Clear();
            _questDialogueVisited.Clear();
            _prospectsUntil = default;
        }
        foreach (var key in _questBlocked.Where(b => b.Value <= now).Select(b => b.Key).ToArray()) _questBlocked.Remove(key);

        var plans = new List<QuestPlan>();
        int inHand = 0;
        var neglect = QuestKinds.Neglect(log.Runs.Keys.Select(q => QuestCompass.Of(q)?.Kind ?? QuestKind.Other));
        double Call(int quest) => CallOf(QuestCompass.Of(quest)?.Kind ?? QuestKind.Other, session.State.CharacterLevel, neglect);
        foreach (var run in log.Doing().OrderByDescending(r => r.QuestId == _questPreferred).ThenByDescending(r => Call(r.QuestId)).ToArray())
        {
            // Those have a side of its life of their own.
            if (Almanax.IsOffering(run.QuestId) || run.QuestId == Almanax.Dragon.Quest || TreasureQuests.OfQuest(run.QuestId) != null) continue;
            inHand++;
            if (plans.Count < QuestsWeighed && PlanActiveQuest(session, book, run) is { } plan) plans.Add(plan);
        }
        foreach (var plan in plans)
        {
            var prospect = QuestCompass.Of(plan.Quest);
            bool here = !plan.Errand && plan.Maps.Contains(session.State.MapId);
            yield return Wants(PlayerbotActivity.Quest, $"quest:{plan.Quest}",
                0.52 + 0.06 * (prospect?.Worth ?? 0) + 0.10 * Call(plan.Quest) + (here ? 0.08 : 0),
                $"«{PlayerbotTexts.QuestName(plan.Quest)}»: {Describe(plan)}", stop => PursueQuestAsync(session, plan, stop)) with { Here = here };
        }

        if (inHand >= QuestActiveLimit || PlanNewQuest(session, book, log, neglect, now) is not { } start) yield break;
        var found = QuestCompass.Of(start.Quest);
        yield return Wants(PlayerbotActivity.Quest, $"quest:{start.Quest}",
            0.42 + 0.08 * (found?.Worth ?? 0) + 0.10 * Call(start.Quest) + (plans.Count == 0 ? 0.08 : 0) + (start.Maps.Contains(session.State.MapId) ? 0.12 : 0),
            $"wants to take «{PlayerbotTexts.QuestName(start.Quest)}»" + (found is { Opens: > 0 } ? $", which opens {found.Opens} more" : ""),
            stop => PursueQuestAsync(session, start, stop));
    }

    /// <summary>What it is about to do for a quest, in a few words.</summary>
    private static string Describe(QuestPlan plan) => plan.Action switch
    {
        QuestAction.Kill => $"looks for {plan.Needed} x {PlayerbotTexts.MonsterName(plan.Monster)}",
        QuestAction.Gather or QuestAction.Procure => $"gets {plan.Needed} x {NameOf(plan.Item)}",
        QuestAction.Make => $"makes {plan.Needed} x {NameOf(plan.Item)}",
        QuestAction.Talk => "goes to talk to somebody",
        QuestAction.Confirm => "does as it is taught",
        QuestAction.Lineage => "chooses a lineage",
        QuestAction.Click or QuestAction.Use => "has something to look at or use",
        _ => "goes where it is told",
    };

    private QuestPlan? PlanActiveQuest(GameSession session, QuestCatalogue book, QuestRun run)
    {
        foreach (var objective in book.Step(run.StepId)?.Objectives ?? Array.Empty<QuestObjective>())
        {
            if (run.Done.Contains(objective.Id) || _questBlocked.ContainsKey((run.QuestId, objective.Id))
                || Quests.NotYetRevealed(objective.Id)
                // Done by itself once the others it names are, unless somebody hears it.
                || Quests.Bindings.Of(objective.Id) is { Kind: QuestBindingKind.Objectives } itself
                    && (itself.AfterObjectives.Count > 0 || !NpcDialogues.TellersOf(objective.Id).Any())) continue;
            if (PlanQuestObjective(session, run.QuestId, objective) is { } plan) return plan;
        }
        return null;
    }

    private QuestPlan? PlanNewQuest(GameSession session, QuestCatalogue book, QuestLog log, IReadOnlyDictionary<QuestKind, double> neglect, DateTime now)
    {
        // What the NPCs of its map offer first, some of them there for this character alone.
        foreach (var npc in Npcs.OnMap(session.State.MapId).Take(32))
            foreach (int quest in Quests.OfferedRightNowBy(npc.NpcId, npc.MapId))
                if (!_questBlocked.ContainsKey((quest, 0)) && QuestCompass.Of(quest) is { Obstacle: null })
                    return new(quest, 0, QuestAction.Talk, new[] { npc.MapId }, Npc: npc.NpcId);

        if (now >= _prospectsUntil)
        {
            _prospectsUntil = now + ProspectsLast;
            LookForProspects(session, log, neglect);
        }
        foreach (int quest in _prospects)
        {
            if (_questBlocked.ContainsKey((quest, 0)) || !Quests.MayTake(quest)) continue;
            foreach (var giver in book.Of(quest)!.Givers)
                if (QuestMapsForNpc(giver.NpcId, giver.MapId) is { Length: > 0 } maps)
                    return new(quest, 0, QuestAction.Talk, maps, Npc: giver.NpcId);
            foreach (var (map, element) in Readables.PostersOf(quest).OrderByDescending(p => AreaOf(p.Map) == AreaOf(session.State.MapId)))
                return new(quest, 0, QuestAction.Click, new[] { map }, Element: element);
        }
        return null;
    }

    /// <summary>
    /// The quests it could take now, best first: the newcomer's way, then the kinds it has neglected,
    /// what opens more, suits its level and starts near; and the best of those that only a few levels keep from it.
    /// </summary>
    private void LookForProspects(GameSession session, QuestLog log, IReadOnlyDictionary<QuestKind, double> neglect)
    {
        int level = session.State.CharacterLevel, area = AreaOf(session.State.MapId);
        var open = QuestCompass.All.Where(p => p.Obstacle == null && QuestCompass.StartsOn(p.Quest).Any(map => !InsideDungeon(map)) && log.Run(p.Quest.Id) == null
            && p.Level <= level + 10 && p.Quest.Requires.All(log.Finished)).ToArray();
        double Rank(QuestCompass.Prospect p) => 1.5 * CallOf(p.Kind, level, neglect) + 0.6 * p.Worth + 0.4 * (1 - Math.Clamp((level - p.Level) / 100.0, 0, 1))
            + (QuestCompass.StartsOn(p.Quest).Any(map => AreaOf(map) == area) ? 0.35 : 0)
            // Two players do not read the guide in the same order.
            + 0.2 * (HashCode.Combine(_number, p.Quest.Id) & 0xFF) / 255.0;

        _prospects = open.Where(p => p.Level <= level * 1.1 + 2).OrderByDescending(Rank).Select(p => p.Quest.Id)
            .Where(q => !_questBlocked.ContainsKey((q, 0)) && Quests.MayTake(q)).Take(ProspectsKept).ToArray();
        _heldBackBy = open.Where(p => p.Quest.LevelMin > level && p.Quest.LevelMin <= level + 3 && (p.Worth >= 0.4 || p.Kind == QuestKind.Path && level <= NewcomerUntil) && !Quests.MayTake(p.Quest.Id))
            .MaxBy(p => CallOf(p.Kind, level, neglect) + p.Worth)?.Quest.Id ?? 0;
    }

    /// <summary>The level up to which the way from Incarnam to the Silver Dofus comes before everything else.</summary>
    private const int NewcomerUntil = 60;

    /// <summary>
    /// How much a kind of quest calls it: 1 for the newcomer's way while it is one, otherwise more the
    /// more it has neglected that kind, so that it gets on with all of them.
    /// </summary>
    private static double CallOf(QuestKind kind, int level, IReadOnlyDictionary<QuestKind, double> neglect)
        => kind == QuestKind.Path && level <= NewcomerUntil ? 1 : Math.Clamp(neglect.GetValueOrDefault(kind == QuestKind.Path ? QuestKind.Main : kind) * 2, -0.5, 0.8);

    /// <summary>The NPC of a map whose conversation has one of these replies, for the objectives that only name the words; 0 when nobody does.</summary>
    internal static int WhoIsTold(IReadOnlyList<int> replies, long map)
        => Npcs.Of(map).FirstOrDefault(npc => NpcDialogues.For(npc.NpcId, map)?.Lines
            .Any(line => line.Choices.Any(choice => replies.Contains((int)choice.Reply))) == true)?.NpcId ?? 0;

    /// <summary>Who gives a quest past a boss is met by getting there, not by setting out to see them.</summary>
    private static bool InsideDungeon(long map) => DungeonManager.IsRoom(map) || DungeonExitRooms.At(map) != null;

    /// <summary>The items a criterion wants carried, when it wants all it names: with alternatives there is no telling which.</summary>
    internal static IEnumerable<(int Item, int Count)> CarriedFor(string criterion)
        => string.IsNullOrEmpty(criterion) || criterion.Contains('|') ? []
            : CarriedItems.Matches(criterion).Select(m => m.Groups[1].Success ? (int.Parse(m.Groups[1].Value), 1)
                : (int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value) + 1));

    /// <summary>«PO=item», one of it, and «PO>item,more than so many».</summary>
    private static readonly System.Text.RegularExpressions.Regex CarriedItems = new(@"PO=(\d+)|PO>(\d+),(\d+)", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private QuestPlan? PlanQuestObjective(GameSession session, int quest, QuestObjective objective)
    {
        var binding = Quests.Bindings.Of(objective.Id);
        QuestPlan Basic(QuestAction action, long[] maps, int npc = 0, int item = 0,
            int element = 0, int cell = -1, int monster = 0, int needed = 1)
            => new(quest, objective.Id, action, maps, npc, item, element, cell, monster, needed, binding);

        QuestPlan? Blocked(string reason)
        {
            BlockQuest(quest, objective.Id, reason);
            return null;
        }

        // The first of what a reply takes or asks to see that it has not enough of; none of it when it has it all.
        (int Item, int Count) LackedFor(DialogueChoice choice)
            => choice.TakesAll.Select(item => (Item: item, Count: 1)).Append((Item: choice.Takes, Count: choice.TakesCount)).Append((Item: choice.Holds, Count: choice.HoldsCount))
                .Concat(CarriedFor(choice.Criterion))
                .Where(asked => asked.Item != 0).Select(asked => (Item: asked.Item, Count: asked.Count - Equipment.HowMany(session, asked.Item)))
                .FirstOrDefault(asked => asked.Count > 0);

        // Somebody who gives it for the asking, as the character stands now.
        QuestPlan? Handed(int item, bool own)
        {
            foreach (var (npc, map, choice) in NpcDialogues.GiversOf(item))
                if (choice.Quest == quest == own && (QuestChoiceSafe(choice) || Affords(session, choice)) && QuestMapsForNpc(npc, map) is { Length: > 0 } maps
                    && Handlers.NpcHandler.ChoiceBlocker(session, choice, npc) == null)
                    return Basic(QuestAction.Talk, maps, npc: npc, item: item, needed: HowMany(session, item) + 1);
            return null;
        }

        // What the NPC himself is fought for: the fight he starts leaves it.
        QuestPlan? WonFrom(int npc, long[] maps, int item)
        {
            foreach (long map in maps)
                foreach (var fight in NpcFights.ByReply(npc, map))
                {
                    int bearer = fight.Monsters.Concat(fight.MonsterPool).Select(member => member.Monster)
                        .FirstOrDefault(monster => DatabaseManager.GetMonsterDrops(monster, 0).Any(drop => drop.ObjectId == item));
                    if (bearer == 0) continue;
                    return HuntingGrounds.LevelOf(bearer) > DaresLevels(session)
                        ? Blocked($"{PlayerbotTexts.MonsterName(bearer)} is still too strong for it")
                        : Basic(QuestAction.Talk, [map], npc: npc, monster: bearer);
                }
            return null;
        }

        // So many more of an item than it has: by whatever way it can get them.
        QuestPlan? Missing(int item, int count)
        {
            if (binding?.Kind == QuestBindingKind.Gather && item == binding.ItemId)
                return GatherForQuest(session, binding, item, count) is { } maps ? Basic(QuestAction.Gather, maps, item: item, needed: count)
                    : Blocked($"nothing ripe of {NameOf(item)} that it can gather");
            // Who the quest itself has hand it over comes before any market; who does for other reasons, after.
            if (Handed(item, own: true) is { } given) return given;
            return SourceOf(session, item, count) != null
                ? Basic(QuestAction.Procure, Array.Empty<long>(), item: item, needed: HowMany(session, item) + count)
                : Handed(item, own: false) is { } gift ? gift
                : Blocked($"needs {count} x {NameOf(item)} and has no way to get it yet");
        }

        if (Quests.Tutorial.Value?.Quests.Contains(quest) == true)
        {
            if (TutorialCombatGate.FightOf(objective.Id) is { } lesson) return Basic(QuestAction.Kill, [lesson.Map], monster: lesson.Monster);
            if (QuestClaims.ClientMayClaim(objective, binding)) return Basic(QuestAction.Confirm, []);
        }
        if (binding?.Kind == QuestBindingKind.Lineage) return Basic(QuestAction.Lineage, []);
        if (QuestCompass.ObstacleIn(objective, Quests.Bindings) is { } obstacle) return Blocked("asks for " + obstacle);
        if (WantedPosters.ByObjective(objective.Id) is { } criminal)
        {
            if (objective.Id == criminal.Catch)
            {
                long[] seenOn = WantedPosters.WhereIs(criminal.Monster) is { } stands ? [stands.Map] : [];
                return WhyNotHunt(session, criminal.Monster, 1, seenOn) is { } not ? Blocked(not)
                    : Basic(QuestAction.Kill, seenOn, monster: criminal.Monster);
            }
            // Handed over at the prison of the poster, or to any of the jailers who take him.
            foreach (var jailer in criminal.Jailers)
                if (QuestMapsForNpc(jailer.Npc, criminal.Map) is { Length: > 0 } prisons) return Basic(QuestAction.Talk, prisons, npc: jailer.Npc);
            return Blocked("no jailer who takes that criminal is anywhere");
        }
        if (binding != null)
        {
            // Of a row that closes by itself, it says for whom it does: the others do what it asks.
            if (binding.Criterion.Length > 0 && binding.Kind != QuestBindingKind.Objectives && !ItemCriteria.Holds(binding.Criterion)) return Blocked("its condition is not met yet");
            foreach (var requirement in binding.Requires)
            {
                int missing = requirement.Count - Equipment.HowMany(session, requirement.Item);
                if (missing > 0) return Missing(requirement.Item, missing);
            }
        }
        if (binding?.Kind == QuestBindingKind.Beat && binding.Elements.Count > 0)
        {
            int monster = binding.MonsterId != 0 ? binding.MonsterId : binding.SpawnsMonster;
            if (monster != 0 && binding.Elements.Any(element => element.MapId == session.State.MapId)
                && MobSpawnManager.GetMobsForMap(session.State.MapId)
                    .Any(group => MobSpawnManager.SeenBy(session, group, session.State.MapId)
                        && group.Members.Any(member => member.Monster.Id == monster)))
                return Basic(QuestAction.Kill, new[] { session.State.MapId }, monster: monster);
        }

        bool deliveredItemsReady = objective.ItemId > 0
            && objective.TypeId is QuestCatalogue.BringItems or QuestCatalogue.ShowItems
            && Equipment.HowMany(session, objective.ItemId) >= Math.Max(1, objective.ItemCount);
        if (binding?.Kind is QuestBindingKind.Click or QuestBindingKind.Beat or QuestBindingKind.Read
            && binding.Elements.Count > 0 && !(binding.OnlyGives && deliveredItemsReady))
        {
            var choices = binding.Elements.Where(element => Quests.PickCounts(binding,
                QuestPicks.ElementKey(element.MapId, element.ElementId))).ToArray();
            if (binding.AfterElement != 0 && !session.State.ElementsUsed.Contains(binding.AfterElement))
                choices = binding.Props.Where(element => element.ElementId == binding.AfterElement).ToArray();
            if (binding.AllElements)
            {
                var ordered = binding.Elements.Distinct().OrderBy(element => element.MapId)
                    .ThenBy(element => element.ElementId).ToArray();
                int mask = Quests.Log?.Run(quest)?.Counted.GetValueOrDefault(objective.Id) ?? 0;
                choices = choices.Where(element => Array.IndexOf(ordered, element) is int index
                    && index >= 0 && index < 30 && (mask & (1 << index)) == 0).ToArray();
            }
            else if (binding.AllMaps)
            {
                var taken = session.State.QuestElementsTaken;
                choices = choices.Where(element => !binding.Elements.Any(other => other.MapId == element.MapId
                    && taken.Contains((objective.Id, other.ElementId)))).ToArray();
            }
            else if (binding.GivesEach)
                choices = choices.Where(element => !session.State.QuestElementsTaken.Contains((objective.Id, element.ElementId))).ToArray();
            else if (binding.Kind == QuestBindingKind.Read)
                choices = choices.Where(element => !session.State.ElementsUsed.Contains(element.ElementId)).ToArray();
            var chosen = choices.OrderBy(element => element.MapId == session.State.MapId ? 0 : 1).FirstOrDefault();
            if (chosen.ElementId != 0)
            {
                if (binding.ElementItems.TryGetValue(chosen, out int required) && Equipment.HowMany(session, required) == 0)
                    return Missing(required, 1);
                return Basic(QuestAction.Click, new[] { chosen.MapId }, element: chosen.ElementId);
            }
        }

        if (objective.ItemId > 0 && objective.TypeId is QuestCatalogue.BringItems or QuestCatalogue.ShowItems)
        {
            int missing = Math.Max(1, objective.ItemCount) - Equipment.HowMany(session, objective.ItemId);
            if (missing > 0) return Missing(objective.ItemId, missing);
        }

        // Made on purpose: having one already does not count.
        if (objective.TypeId == QuestCatalogue.CraftItem && objective.ItemId > 0)
        {
            if (!RecipeManager.TryGetByResult(objective.ItemId, out var recipe) || session.State.JobLevel(recipe.JobId) < recipe.ResultLevel
                || MinutesToMake(session, recipe, objective.ItemCount, 0) is not <= PatienceMinutes)
                return Blocked($"cannot make {NameOf(objective.ItemId)} yet");
            return Basic(QuestAction.Make, Array.Empty<long>(), item: objective.ItemId, needed: objective.ItemCount);
        }

        if (binding?.Kind is QuestBindingKind.Talk or QuestBindingKind.Reply || objective.NpcId != 0
            || binding?.Kind == QuestBindingKind.Beat && binding.NpcId > 0)
        {
            int npc = binding?.NpcId > 0 ? binding.NpcId : objective.NpcId;
            long map = binding?.MapId > 0 ? binding.MapId : objective.MapId;
            if (npc == 0 && binding != null)
            {
                npc = WhoIsTold(binding.Replies, map > 0 ? map : session.State.MapId);
                // The words alone, with no place: whoever has them to hear, wherever they stand.
                if (npc == 0 && map == 0)
                    (npc, map) = binding.Replies.SelectMany(reply => NpcDialogues.SpeakersOf(reply)).FirstOrDefault(s => QuestMapsForNpc(s.Npc, s.Map).Length > 0);
            }
            var maps = QuestMapsForNpc(npc, map);
            // What it is to be given or shown is brought along, unless some other reply does without.
            var ways = NpcDialogues.TellersOf(objective.Id).Where(t => t.Npc == npc && (t.Map == 0 || maps.Contains(t.Map)))
                .Select(t => LackedFor(t.Choice)).ToArray();
            if (npc > 0 && maps.Length > 0 && ways.Length > 0 && ways.All(lacked => lacked.Item != 0))
                return WonFrom(npc, maps, ways[0].Item) ?? Missing(ways[0].Item, ways[0].Count);
            if (npc > 0 && maps.Length > 0) return Basic(QuestAction.Talk, maps, npc: npc,
                monster: binding?.Kind == QuestBindingKind.Beat ? binding.MonsterId : 0);
        }

        // What only its text explains is done by saying it to somebody. With several to say it to, the
        // next one is tried when the last had nothing to offer.
        if (binding is null or { Kind: QuestBindingKind.Order or QuestBindingKind.Objectives } && objective is { NpcId: 0, MonsterId: 0, ItemId: 0, DiscoverMapId: 0, DiscoverAreaId: 0 })
        {
            var tellers = NpcDialogues.TellersOf(objective.Id).Where(t => QuestMapsForNpc(t.Npc, t.Map).Length > 0)
                .OrderByDescending(t => QuestMapsForNpc(t.Npc, t.Map).Contains(session.State.MapId)).ThenBy(t => t.Npc).ThenBy(t => t.Map).ToArray();
            if (tellers.Length == 0) return Blocked("nobody to say it to is anywhere");
            var (npc, map, choice) = tellers[_questSetbacks.GetValueOrDefault((quest, objective.Id)) % tellers.Length];
            // They hear it from whoever brings what they are to be given or shown.
            if (LackedFor(choice) is { Item: not 0 } lacked) return Missing(lacked.Item, lacked.Count);
            return Basic(QuestAction.Talk, QuestMapsForNpc(npc, map), npc: npc);
        }

        if (objective.DiscoverAreaId > 0)
            return Basic(QuestAction.Enter, Array.Empty<long>()) with { Area = objective.DiscoverAreaId };

        if (binding?.Kind is QuestBindingKind.Enter or QuestBindingKind.Walk || objective.DiscoverMapId != 0)
        {
            var maps = binding?.PickMaps.Count > 0
                ? binding.PickMaps.Where(map => Quests.PickCounts(binding, QuestPicks.MapKey(map))).ToArray()
                : new[] { binding?.MapId > 0 ? binding.MapId : objective.DiscoverMapId };
            maps = maps.Where(map => map > 0).ToArray();
            if (maps.Length > 0)
            {
                if (binding?.Kind == QuestBindingKind.Walk)
                    return Basic(QuestAction.Walk, maps, cell: binding.Cells.FirstOrDefault(-1));
                return Basic(QuestAction.Enter, maps);
            }
        }

        if (binding?.Kind == QuestBindingKind.Gather && binding.ItemId > 0)
            return Missing(binding.ItemId, Math.Max(1, binding.GatherCount));

        if (binding?.Kind is QuestBindingKind.Read or QuestBindingKind.Use && binding.ItemId > 0)
        {
            if (Equipment.HowMany(session, binding.ItemId) == 0) return Missing(binding.ItemId, 1);
            return Basic(QuestAction.Use, binding.MapId > 0 ? new[] { binding.MapId } : Array.Empty<long>(), item: binding.ItemId);
        }

        if (binding?.Kind == QuestBindingKind.Emote && binding.MapId > 0)
        {
            int emote = binding.Emotes.FirstOrDefault(emote => session.State.Emotes.Contains(emote)
                && (session.State.MapEmotesMap != binding.MapId || !session.State.MapEmotes.Contains(emote)));
            if (emote > 0) return Basic(QuestAction.Emote, new[] { binding.MapId }, item: emote,
                cell: binding.Cells.Count > 0 ? binding.Cells[0] : -1);
        }

        if (binding?.Kind == QuestBindingKind.Beat || objective.MonsterId > 0)
        {
            int monster = objective.MonsterId != 0 ? objective.MonsterId
                : binding?.MonsterId > 0 ? binding.MonsterId : binding?.AnyOfMonsters.FirstOrDefault() ?? 0;
            long where = objective.OnMap != 0 ? objective.OnMap : binding?.MapId > 0 ? binding.MapId : objective.MapId;
            var maps = binding?.FightMaps.Count > 0 ? binding.FightMaps.ToArray()
                : where > 0 ? new[] { where } : Array.Empty<long>();
            foreach (long fightMap in maps.Take(16))
            {
                // Some are fought by talking to them, or to who sends them.
                var challenge = Npcs.Of(fightMap).SelectMany(npc => NpcFights.ByReply(npc.NpcId, fightMap)).FirstOrDefault(fight =>
                    fight.Monsters.Concat(fight.MonsterPool).Any(member => member.Monster == monster));
                if (challenge != null) return HuntingGrounds.LevelOf(monster) > DaresLevels(session)
                    ? Blocked($"{PlayerbotTexts.MonsterName(monster)} is still too strong for it")
                    : Basic(QuestAction.Talk, new[] { fightMap }, npc: challenge.NpcId, monster: monster);
            }
            int together = objective.InOneFight ? Math.Max(1, objective.Needed) : 1;
            if (WantedPosters.WhereIs(monster) is { } seen) maps = new[] { seen.Map };
            if (monster > 0) return WhyNotHunt(session, monster, together, maps) is { } reason ? Blocked(reason)
                : Basic(QuestAction.Kill, maps, monster: monster, needed: together);
        }

        return Blocked($"objective type {objective.TypeId}, binding {binding?.Kind.ToString() ?? "none"} needs a specialised plan");
    }

    /// <summary>Why a monster of a quest is not to be hunted now, or null when it is.</summary>
    private string? WhyNotHunt(GameSession session, int monster, int together, long[] maps)
    {
        if (WantedPosters.Is(monster) && WantedPosters.WhereIs(monster) == null) return "nobody has seen that criminal lately";
        if (HuntingGrounds.LevelOf(monster) * together > DaresLevels(session) * CompanySize) return "too strong even for a group of its level";
        if (IsQuarry(monster) && HuntingGrounds.LevelOf(monster) * together > DaresLevels(session) * WorthSharing)
        {
            _quarryWanted = monster;
            return "a monster to call people for";
        }
        if (maps.Length > 0 ? maps.All(DungeonManager.IsRoom) : !WantedPosters.Is(monster) && !HuntingGrounds.Of(monster).Any())
        {
            var dungeon = DungeonManager.All.Values.Where(d => d.Bosses.Contains(monster) || maps.Any(d.Rooms.Contains)).MinBy(d => d.OptimalLevel);
            if (dungeon == null) return "nobody knows where that monster is";
            _dungeonWanted = dungeon.Id;
            return $"that monster lives in {dungeon.ShownName}: a matter for a group";
        }
        if (HuntingGrounds.LevelOf(monster) * together <= DaresLevels(session)) return null;
        return "those monsters are still too strong for it";
    }

    /// <summary>The dungeon a quest of its waits for, for when it gets a group together.</summary>
    private int _dungeonWanted;

    private long[]? GatherForQuest(GameSession session, QuestBinding binding, int item, int count)
    {
        if (PlayerbotOptions?.EnableGathering != true || !QuestResources.Value.TryGetValue(item, out var plants)) return null;
        var now = DateTime.UtcNow;
        var maps = plants.Where(r => Reaches(session, r) && (binding.MapId == 0 || r.MapId == binding.MapId)
                && (!_questDryResources.TryGetValue((item, r.MapId), out var until) || until <= now))
            .Select(r => r.MapId).Distinct().ToArray();
        return maps.Length > 0 ? maps : null;
    }
}
