using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Vulbis.Server.Handlers;
using Vulbis.Server.Managers;
using Vulbis.Server.Network;
using static Vulbis.Server.Bots.WorldWays;
using Vulbis.World.Content;
using Vulbis.World.Maps;
using Vulbis.World.Quests;
using Game = Vulbis.Protocol.Game;

namespace Vulbis.Server.Bots;

/// <summary>
/// A quest reader and native client driver. Reading a journal never advances it: every action
/// goes through this player's socket and the ordinary handlers decide progress and rewards.
/// Unsupported content remains pending, with a reason and a retry delay.
/// </summary>
internal sealed partial class SimulatedPlayer
{
    /// <summary>The first wait before a blocked objective is tried again; twice as long each time it blocks.</summary>
    private static readonly TimeSpan QuestRetryDelay = TimeSpan.FromMinutes(2), LongestQuestRetry = TimeSpan.FromHours(1);

    // Shared once per server, never a world scan per player decision. These are locations and
    // content, not a global mutable journal; eligibility is always checked for the current session.
    private static readonly Lazy<Dictionary<int, long[]>> QuestNpcMaps = new(() =>
        Npcs.Maps.SelectMany(map => Npcs.Of(map).ToArray())
            .GroupBy(npc => npc.NpcId)
            .ToDictionary(group => group.Key, group => group.Select(npc => npc.MapId).Distinct().ToArray()));
    private static readonly Lazy<Dictionary<int, Resources.Resource[]>> QuestResources = new(() =>
        // A neighbour's plant drawn over a border is gathered on its own map, where its cell is.
        Interactives.MapIds.SelectMany(map => Resources.On(map)).Where(resource => !resource.IsCopy)
            .GroupBy(resource => resource.ItemId)
            .ToDictionary(group => group.Key, group => group.ToArray()));

    private enum QuestAction { Talk, Enter, Walk, Click, Gather, Kill, Use, Emote, Procure, Make, Confirm, Lineage }

    private sealed record QuestPlan(
        int Quest, int Objective, QuestAction Action, long[] Maps,
        int Npc = 0, int Item = 0, int Element = 0, int Cell = -1,
        int Monster = 0, int Needed = 1, QuestBinding? Binding = null, int Area = 0)
    {
        internal (int Quest, int Objective) Key => (Quest, Objective);

        /// <summary>A conversation had for what it hands over, which the objective asks for.</summary>
        internal bool Fetches => Action == QuestAction.Talk && Item != 0;

        /// <summary>What finds its own way to where it is done, and says by itself when it gets nowhere.</summary>
        internal bool Errand => Action is QuestAction.Kill or QuestAction.Procure or QuestAction.Make;
    }

    private readonly Dictionary<(int Quest, int Objective), DateTime> _questBlocked = new();
    private readonly Dictionary<(int Quest, int Objective), int> _questSetbacks = new();
    private readonly Dictionary<(int Quest, int Objective), int> _questAttempts = new();
    private readonly Dictionary<(int Item, long Map), DateTime> _questDryResources = new();
    private readonly HashSet<(Spot From, Spot To)> _questFailedEdges = new();
    private readonly HashSet<(int Quest, int Objective, long Question, long Reply)> _questDialogueVisited = new();
    private List<Step>? _questRoute;
    private Spot _questRouteFrom;
    private (int Quest, int Objective) _questRouteFor;
    private int _questPreferred, _questChanged, _questProgress;
    private string _questGoalText = "No quest action selected";

    internal string QuestGoalDescription => _questGoalText;
    internal int QuestProgressCount => Volatile.Read(ref _questProgress);
    internal bool TakeQuestChange() => Interlocked.Exchange(ref _questChanged, 0) != 0;

    // The last objective emits a step validation instead of an objective validation.
    private void OnQuestFrame(Game.GamePayload content)
    {
        switch (content)
        {
            case Game.QuestObjectiveValidatedEvent or Game.QuestStepValidatedEvent:
                Interlocked.Increment(ref _questProgress);
                PlayerbotTally.Count("quest objectives");
                break;
            case Game.QuestStartedEvent:
                PlayerbotTally.Count("quests started");
                break;
            case Game.QuestValidatedEvent:
                PlayerbotTally.Count("quests finished");
                break;
            default: return;
        }
        Interlocked.Exchange(ref _questChanged, 1);
    }

    private async Task<bool> PursueQuestAsync(GameSession session, QuestPlan plan, CancellationToken stop)
    {
        if (session.State.IsInFight || HasPartyCommitment) return false;
        _questPreferred = plan.Quest;
        _questGoalText = $"Quest {plan.Quest}, objective {plan.Objective}: {plan.Action}";

        if (!plan.Errand && !QuestAtDestination(session.State.MapId, plan))
        {
            if (PlayerbotOptions?.EnableWorldTravel != true)
                return DeferQuest(plan, "world travel disabled");
            return await QuestTravelAsync(session, plan, stop);
        }

        // Do not hammer a broken handler, a puzzle or a reply that has a real-world waiting
        // period. Native quest notifications reset this count after actual progress.
        int attempts = _questAttempts.GetValueOrDefault(plan.Key);
        if (attempts >= 3) return DeferQuest(plan, "no native progress after three attempts");
        if (!plan.Errand) _questAttempts[plan.Key] = attempts + 1;

        int before;
        using (await session.EnterTurnAsync())
        using (SessionContext.Push(session))
            before = QuestEvidence(plan);
        _fightHeldBack = false;
        bool acted = plan.Action switch
        {
            QuestAction.Talk => await QuestTalkAsync(session, plan, stop),
            QuestAction.Enter => await QuestReenterAsync(session, plan, stop),
            QuestAction.Walk => await QuestWalkAsync(session, plan, stop),
            QuestAction.Click => await QuestClickAsync(session, plan, stop),
            QuestAction.Gather => await QuestGatherAsync(session, plan, stop),
            QuestAction.Kill when plan.Maps.Length > 0 => await HuntAsync(session,
                group => group.Members.Count(m => m.Monster.Id == plan.Monster) >= plan.Needed, plan.Maps.Contains, stop),
            QuestAction.Kill => await HuntMonsterAsync(session, plan.Monster, plan.Needed, stop),
            QuestAction.Procure => await ProcureAsync(session, plan.Item, plan.Needed, stop),
            QuestAction.Make => RecipeManager.TryGetByResult(plan.Item, out var recipe) && await MakeAsync(session, recipe, plan.Needed, stop),
            QuestAction.Use => await QuestUseAsync(session, plan, stop),
            QuestAction.Confirm => await TutorialConfirmAsync(session, plan, stop),
            QuestAction.Lineage => await ChooseLineageAsync(session, stop),
            QuestAction.Emote => await QuestEmoteAsync(session, plan, stop),
            _ => false,
        };
        using (await session.EnterTurnAsync())
        using (SessionContext.Push(session))
            if (QuestEvidence(plan) != before) _questAttempts.Remove(plan.Key);
        if (!acted && _fightHeldBack)
        {
            // It waits for its turn to fight and tries again; the quest itself is as good as before.
            _questAttempts.Remove(plan.Key);
            PlayerbotTally.Count("fights held back");
            await Task.Delay(_dice.Next(3000, 8000), stop);
            return true;
        }
        if (!acted && !HasPartyCommitment && !_questBlocked.ContainsKey(plan.Key)
            && !(plan.Action == QuestAction.Gather && _questDryResources.ContainsKey((plan.Item, session.State.MapId))))
            DeferQuest(plan, plan.Action switch
            {
                QuestAction.Kill => $"found no group with {PlayerbotTexts.MonsterName(plan.Monster)} that it dares to fight",
                QuestAction.Gather or QuestAction.Procure or QuestAction.Make => $"could not get {NameOf(plan.Item)} this time",
                _ => $"could not {plan.Action.ToString().ToLowerInvariant()} there",
            });
        return acted;
    }

    private static long[] QuestMapsForNpc(int npc, long preferred)
    {
        if (npc <= 0) return Array.Empty<long>();
        // Some catalogue map fields refer to an earlier placement. Prefer it only when that
        // NPC is actually placed there, exactly as the native talking objective does.
        if (preferred > 0 && Npcs.Of(preferred).Any(spawn => spawn.NpcId == npc)) return new[] { preferred };
        return QuestNpcMaps.Value.TryGetValue(npc, out var maps) ? maps : Array.Empty<long>();
    }

    private bool DeferQuest(QuestPlan plan, string reason)
    {
        BlockQuest(plan.Quest, plan.Objective, reason);
        _questRoute = null;
        return false;
    }

    private void BlockQuest(int quest, int objective, string reason)
    {
        int times = Math.Min(8, _questSetbacks.GetValueOrDefault((quest, objective)));
        _questSetbacks[(quest, objective)] = times + 1;
        _questBlocked[(quest, objective)] = DateTime.UtcNow
            + TimeSpan.FromTicks(Math.Min(LongestQuestRetry.Ticks, QuestRetryDelay.Ticks << times));
        _questAttempts.Remove((quest, objective));
        _questDialogueVisited.RemoveWhere(turn => turn.Quest == quest && turn.Objective == objective);
        _questGoalText = $"Quest {quest}, objective {objective}: waiting — {reason}";
        if (PlayerbotOptions?.KeepDiary == true)
            PlayerbotDiary.Write($"{Session?.State.CharacterName ?? _name} leaves «{PlayerbotTexts.QuestName(quest)}» ({quest}/{objective}) for later: {reason}");
    }

    private static bool QuestAtDestination(long map, QuestPlan plan)
        => plan.Area > 0 ? MapManager.GetMapInfo(map)?.SubAreaId == plan.Area
            : plan.Maps.Length == 0 || plan.Maps.Contains(map);

    /// <summary>
    /// Walks on as a player does, map after map; an invitation or a fight stops it at the next border,
    /// and the way is taken up again from there. Where a passage does not open it looks for another
    /// way round before it gives up. Doors, costs and arrival remain native.
    /// </summary>
    private async Task<bool> QuestTravelAsync(GameSession session, QuestPlan plan, CancellationToken stop)
    {
        if (_questRouteFor != plan.Key) _questFailedEdges.Clear();
        for (int refused = 0; ;)
        {
            var route = QuestRouteFor(session, plan);
            if (route.Count == 0)
            {
                await RecallIfStrandedAsync(session);
                return DeferQuest(plan, refused == 0 ? "no way there that it can take" : "the ways there did not open");
            }
            var next = route[0];
            if (HasPartyCommitment || session.State.IsInFight) return false;
            if (QuestAtDestination(next.To, plan) && plan.Binding?.SpawnsAttack == true && !MayStartAutonomousFight())
                return false;
            var at = Here(session);
            bool moved;
            try { moved = await TakeAsync(session, next, stop); }
            catch (TimeoutException) { moved = false; }
            if (moved || !session.State.IsInFight) HowItWent(at, next, _characterId, moved);
            if (!moved)
            {
                _questFailedEdges.Add((at, next.Arrival));
                _questRoute = null;
                if (++refused >= PassagesTried) return DeferQuest(plan, "the ways there did not open");
                continue;
            }
            route.RemoveAt(0);
            _questRouteFrom = next.Arrival;
            if (route.Count == 0) return true;
            await Task.Delay(_dice.Next(600, 1500), stop);
        }
    }

    /// <summary>Closed passages it runs into on one journey before it leaves the quest for later.</summary>
    private const int PassagesTried = 3;

    /// <summary>The way it was following when it still holds from here, or a new one. Empty when there is none.</summary>
    private List<Step> QuestRouteFor(GameSession session, QuestPlan plan)
    {
        var from = Here(session);
        if (_questRoute is { Count: > 0 } && _questRouteFor == plan.Key && _questRouteFrom == from
            && QuestAtDestination(_questRoute[^1].To, plan)) return _questRoute;
        _questRouteFor = plan.Key;
        _questRouteFrom = from;
        return _questRoute = RouteTo(session, map => QuestAtDestination(map, plan), ManagedErrandSearchLimit, _questFailedEdges)
            ?? new List<Step>();
    }

    private async Task<bool> QuestReenterAsync(GameSession session, QuestPlan plan, CancellationToken stop)
    {
        // A discovery accepted while already on its map needs a genuine new arrival. Never call
        // OnMapEntered/Tick directly. Take a supported exit; the next decision returns normally.
        if (PlayerbotOptions?.EnableWorldTravel != true || HasPartyCommitment) return false;
        var exit = StepsItCanTake(session, Here(session)).FirstOrDefault(step => step.Kind == StepKind.Border
            && !QuestAtDestination(step.To, plan));
        return exit != null && await TakeAsync(session, exit, stop);
    }

    private async Task<bool> QuestWalkAsync(GameSession session, QuestPlan plan, CancellationToken stop)
    {
        var floor = WalkableOf(session.State.MapId);
        int target = plan.Cell >= 0 ? plan.Cell
            : MapGeometry.GetNeighbors(session.State.CellId).FirstOrDefault(floor.Contains, -1);
        if (target < 0 || !floor.Contains(target) || HasPartyCommitment) return false;
        if (session.State.CellId == target)
        {
            var beside = MapGeometry.GetNeighbors(target).FirstOrDefault(floor.Contains, -1);
            if (beside < 0 || !await WalkToAsync(session, beside, stop)) return false;
        }
        return !HasPartyCommitment && await WalkToAsync(session, target, stop);
    }

    private async Task<bool> QuestClickAsync(GameSession session, QuestPlan plan, CancellationToken stop)
    {
        long map = session.State.MapId;
        int cell, instance;
        bool startsFight;
        using (await session.EnterTurnAsync())
        using (SessionContext.Push(session))
        {
            if (!QuestStillPending(plan)) return false;
            instance = OfferedOn(session, map, plan.Element, plan.Binding?.SkillId ?? 0);
            if (instance == 0) return false;
            cell = Interactives.ByElementId(map, plan.Element).Cell;
            startsFight = plan.Binding?.Kind == QuestBindingKind.Beat || plan.Binding?.SpawnsAttack == true
                || plan.Binding?.ElementSpawns.ContainsKey((map, plan.Element)) == true
                || NpcFights.OnMap(map).Any(fight => fight.ElementId == plan.Element);
        }
        if (HasPartyCommitment) return false;
        await WalkNextToAsync(session, cell, stop);
        if (session.State.MapId != map || session.State.IsInFight || HasPartyCommitment) return false;
        if (startsFight && !MayStartAutonomousFight()) return false;
        await UseInteractiveAsync(instance, plan.Element);
        await Task.Delay(500, stop);
        await QuestCloseReadingAsync(session, plan, stop);
        return true;
    }

    private async Task<bool> QuestGatherAsync(GameSession session, QuestPlan plan, CancellationToken stop)
    {
        long map = session.State.MapId;
        Resources.Resource? resource;
        int before;
        using (await session.EnterTurnAsync())
        {
            before = Equipment.HowMany(session, plan.Item);
            resource = Resources.On(map).FirstOrDefault(candidate => candidate.ItemId == plan.Item
                && !candidate.IsCopy
                && session.State.JobLevel(candidate.JobId) >= candidate.LevelMin
                && Resources.StateOf(map, candidate.ElementId) == ResourceState.Full);
        }
        if (resource == null)
        {
            _questDryResources[(plan.Item, map)] = DateTime.UtcNow.AddMinutes(1);
            // Exhaustion is not a failed quest; another location may have the same resource.
            _questAttempts.Remove(plan.Key);
            return false;
        }
        if (HasPartyCommitment) return false;
        await WalkNextToAsync(session, resource.Cell, stop);
        if (session.State.MapId != map || session.State.IsInFight || HasPartyCommitment) return false;
        await UseInteractiveAsync(Interactives.SkillInstanceOf(resource.ElementId), resource.ElementId);
        if (!await HarvestedAsync(session, plan.Item, before, stop)) return false;
        _questAttempts.Remove(plan.Key); // more than three real harvests may be required
        return true;
    }

    private async Task<bool> QuestUseAsync(GameSession session, QuestPlan plan, CancellationToken stop)
    {
        long uid;
        using (await session.EnterTurnAsync())
            uid = Equipment.All(session).FirstOrDefault(item => item.Template == plan.Item && item.Quantity > 0)?.Uid ?? 0;
        if (uid <= 0 || uid > int.MaxValue || HasPartyCommitment || session.State.IsInFight) return false;
        if (plan.Binding?.SpawnsAttack == true && !MayStartAutonomousFight()) return false;
        await SendAsync(new Game.ObjectUseRequest(checked((int)uid)));
        await Task.Delay(400, stop);
        await QuestCloseReadingAsync(session, plan, stop);
        return true;
    }

    private async Task QuestCloseReadingAsync(GameSession session, QuestPlan plan, CancellationToken stop)
    {
        int accept = 0;
        bool open;
        using (await session.EnterTurnAsync())
        {
            open = session.State.DocumentOpen || session.State.NoticeOffer.HasValue;
            if (plan.Binding?.Kind == QuestBindingKind.Read && session.State.NoticeOffer is { } notice
                && notice.Element == plan.Element) accept = notice.Accept;
        }
        // A poster's own button takes the quest; the document is closed below.
        if (open && plan.Objective == 0 && !HasPartyCommitment)
        {
            await SendAsync(new Game.QuestStartRequest(plan.Quest));
            await Task.Delay(300, stop);
        }
        // A notice's native offer explicitly identifies its accept button. It is not inferred
        // from a numerical first reply, and other NPC dialogues cannot be answered behind it.
        if (accept > 0 && !HasPartyCommitment)
        {
            await SendAsync(new Game.NpcDialogReplyRequest(accept));
            await Task.Delay(300, stop);
        }
        else if (open)
            await SendAsync(new Game.DialogLeaveRequest());
    }

    private async Task<bool> QuestEmoteAsync(GameSession session, QuestPlan plan, CancellationToken stop)
    {
        if (plan.Cell >= 0 && session.State.CellId != plan.Cell && !await QuestWalkAsync(session, plan, stop)) return false;
        bool learned;
        using (await session.EnterTurnAsync()) learned = session.State.Emotes.Contains(plan.Item);
        if (!learned || !QuestAtDestination(session.State.MapId, plan) || session.State.IsInFight || HasPartyCommitment) return false;
        await SendAsync(new Game.EmotePlayRequest(plan.Item, false));
        await Task.Delay(400, stop);
        return true;
    }

    private static bool QuestStillPending(QuestPlan plan)
        => plan.Objective == 0 ? Quests.Log?.Active(plan.Quest) != true && Quests.MayTake(plan.Quest)
            : Quests.Log?.ObjectivePending(plan.Objective) == true && !(plan.Fetches && Equipment.HowMany(SessionContext.Current, plan.Item) >= plan.Needed);

    private static int QuestEvidence(QuestPlan plan)
    {
        var run = Quests.Log?.Run(plan.Quest);
        var hash = new HashCode();
        hash.Add(run?.StepId ?? 0);
        hash.Add(run?.Finished ?? false);
        hash.Add(run?.Done.Contains(plan.Objective) ?? false);
        hash.Add(run?.Counted.GetValueOrDefault(plan.Objective) ?? 0);
        hash.Add(SessionContext.State.QuestElementsTaken.Count(element => element.Objective == plan.Objective));
        if (plan.Binding?.Kind == QuestBindingKind.Read)
            hash.Add(plan.Binding.Elements.Count(element => SessionContext.State.ElementsUsed.Contains(element.ElementId)));
        if (plan.Fetches || plan.Action is QuestAction.Gather or QuestAction.Use) hash.Add(Equipment.HowMany(SessionContext.Current, plan.Item));
        if (plan.Action == QuestAction.Emote) hash.Add(SessionContext.State.MapEmotes.Count);
        return hash.ToHashCode();
    }

    private async Task<bool> QuestTalkAsync(GameSession session, QuestPlan plan, CancellationToken stop)
    {
        long map = session.State.MapId;
        Npcs.Spawn? npc;
        using (await session.EnterTurnAsync())
        using (SessionContext.Push(session))
            npc = Npcs.OnMap(map).FirstOrDefault(candidate => candidate.NpcId == plan.Npc);
        if (npc == null || npc.ContextualId < int.MinValue || npc.ContextualId > int.MaxValue || HasPartyCommitment) return false;
        await WalkUpToAsync(session, npc.Cell, stop);
        if (session.State.MapId != map || session.State.IsInFight || HasPartyCommitment) return false;
        if (session.State.OpenDialogueNpcId != npc.NpcId || session.State.OpenDialogueMapId != map)
        {
            await SendAsync(new Game.NpcGenericActionRequest(Npcs.Talk, map, checked((int)npc.ContextualId)));
            for (int waited = 0; waited < 25 && session.State.OpenDialogueNpcId != npc.NpcId && !session.State.IsInFight; waited++) await Task.Delay(100, stop);
            await Task.Delay(300, stop);
        }

        int sent = 0;
        for (int turns = 0; turns < 8 && !session.State.IsInFight && !HasPartyCommitment && session.State.MapId == map; turns++)
        {
            long question = 0, reply = 0;
            bool completed, startsFight = false;
            using (await session.EnterTurnAsync())
            using (SessionContext.Push(session))
            {
                completed = !QuestStillPending(plan);
                // Done, but the conversation goes on to what it hands over or whom it sets on one:
                // closed now, it does not come back.
                if (completed && sent > 0 && session.State.OpenDialogueNpcId == npc.NpcId && session.State.OpenDialogueMapId == map
                    && NpcDialogues.For(npc.NpcId, map) is { } rest)
                {
                    question = session.State.LastNpcQuestion;
                    reply = QuestDialogueReply(rest, question, session.State.LastNpcReplies,
                        choice => choice.Quest == plan.Quest && (choice.Gives != 0 || choice.AlsoGives.Count > 0)
                            || NpcFights.For(npc.NpcId, map, choice.Reply) != null,
                        currentChoice: choice => NpcHandler.SeLeOfrece(choice)
                            && !_questDialogueVisited.Contains((plan.Quest, plan.Objective, question, choice.Reply)));
                    startsFight = reply != 0 && NpcFights.For(npc.NpcId, map, reply) != null;
                }
                if (!completed && session.State.OpenDialogueNpcId == npc.NpcId && session.State.OpenDialogueMapId == map)
                {
                    question = session.State.LastNpcQuestion;
                    var offered = session.State.LastNpcReplies;
                    var tree = NpcDialogues.For(npc.NpcId, map);
                    if (WantedPosters.ByQuest(plan.Quest) is { } criminal && plan.Objective == criminal.Deliver)
                        reply = criminal.To(npc.NpcId) is { } report && offered.Contains(report.Deliver) ? report.Deliver : 0;
                    else if (tree != null)
                    {
                        reply = QuestDialogueReply(tree, question, offered, choice => QuestChoiceHelps(plan, npc.NpcId, map, choice),
                            currentChoice: NpcHandler.SeLeOfrece,
                            pays: choice => QuestChoiceHelps(plan, npc.NpcId, map, choice) && Affords(session, choice));
                        // With nothing in sight that does it, what else the quest has to say here and was not said yet.
                        if (reply == 0 && plan.Objective != 0)
                            reply = QuestDialogueReply(tree, question, offered,
                                choice => choice.Quest == plan.Quest || NpcFights.For(npc.NpcId, map, choice.Reply) != null && sent > 0,
                                currentChoice: choice => NpcHandler.SeLeOfrece(choice)
                                    && !_questDialogueVisited.Contains((plan.Quest, plan.Objective, question, choice.Reply)));
                    }
                    else if (plan.Objective == 0 && offered.Count == 1
                        && Quests.Book?.Of(plan.Quest)?.Steps.FirstOrDefault()?.DialogId == question)
                        reply = offered[0]; // native legacy acceptance on its exact authored start question
                    startsFight = reply != 0 && NpcFights.For(npc.NpcId, map, reply) != null;
                }
            }
            if (completed && (reply is <= 0 or > int.MaxValue || startsFight && !MayStartAutonomousFight()))
            {
                if (session.State.OpenDialogueNpcId != 0)
                    await SendAsync(new Game.DialogLeaveRequest());
                return true;
            }
            if (reply == 0 || reply > int.MaxValue || reply < int.MinValue
                || !_questDialogueVisited.Add((plan.Quest, plan.Objective, question, reply))) break;
            if (startsFight && !MayStartAutonomousFight()) break;

            bool stillOffered;
            using (await session.EnterTurnAsync())
                stillOffered = session.State.OpenDialogueNpcId == npc.NpcId
                    && session.State.OpenDialogueMapId == map && session.State.LastNpcQuestion == question
                    && session.State.LastNpcReplies.Contains(reply);
            if (!stillOffered || HasPartyCommitment) break;
            await SendAsync(new Game.NpcDialogReplyRequest(checked((int)reply)));
            await Task.Delay(400, stop);
            sent++;
            // A fight may be lost: the same words lead to it again.
            if (startsFight) _questDialogueVisited.RemoveWhere(said => said.Item1 == plan.Quest && said.Item2 == plan.Objective);
        }
        if (sent == 8 && !HasPartyCommitment && session.State.OpenDialogueNpcId == npc.NpcId && session.State.MapId == map)
        {
            // Continue a long, advancing conversation on the next activity. Visited replies are
            // retained across activities, so a long dialogue loop still stops instead of spinning.
            _questAttempts.Remove(plan.Key);
            return true;
        }
        if (session.State.OpenDialogueNpcId != 0 && !session.State.IsInFight)
            await SendAsync(new Game.DialogLeaveRequest());
        if (HasPartyCommitment) return false;
        if (session.State.IsInFight) return true;
        using (await session.EnterTurnAsync())
        using (SessionContext.Push(session))
            if (!QuestStillPending(plan)) return true;
        if (_fightHeldBack)
        {
            _questDialogueVisited.RemoveWhere(said => said.Item1 == plan.Quest && said.Item2 == plan.Objective);
            return false;
        }
        return DeferQuest(plan, $"NPC {plan.Npc} offers no way on (question {session.State.LastNpcQuestion}, replies {string.Join(' ', session.State.LastNpcReplies ?? [])}, {sent} said)");
    }

    private static bool QuestChoiceHelps(QuestPlan plan, int npc, long map, DialogueChoice choice)
    {
        if (plan.Fetches) return choice.Gives == plan.Item || choice.AlsoGives.Contains(plan.Item) || choice.BuysItem == plan.Item;
        if (plan.Objective == 0) return choice.QuestsItStarts().Contains(plan.Quest);
        if (choice.Objectives().Contains(plan.Objective) || plan.Binding?.Replies.Contains((int)choice.Reply) == true)
            return true;
        if (plan.Monster > 0 && NpcFights.For(npc, map, choice.Reply) is { } fight)
            return fight.Monsters.Concat(fight.MonsterPool).Any(member => member.Monster == plan.Monster);
        return false;
    }

    /// <summary>
    /// Finds the shortest useful dialogue branch, but returns only a reply the server just offered.
    /// Refusal/end branches are never chosen just because they are first or the only button.
    /// The search is bounded even for a cyclic or malformed authored tree.
    /// </summary>
    internal static long QuestDialogueReply(NpcDialogue tree, long question, IReadOnlyList<long> offered,
        Func<DialogueChoice, bool> goal, int maximumLines = 64, Func<DialogueChoice, bool>? currentChoice = null,
        Func<DialogueChoice, bool>? pays = null)
    {
        bool Fine(DialogueChoice choice) => QuestChoiceSafe(choice) || pays?.Invoke(choice) == true;
        var first = tree.Line(question);
        if (first == null || offered.Count == 0 || maximumLines <= 0) return 0;
        var queue = new Queue<(DialogueChoice Choice, long First)>();
        foreach (var choice in first.Choices)
            if (offered.Contains(choice.Reply) && Fine(choice) && (currentChoice?.Invoke(choice) ?? true))
                queue.Enqueue((choice, choice.Reply));
        var visited = new HashSet<(long Line, long First)>();
        int lines = 0;
        while (queue.TryDequeue(out var candidate) && lines < maximumLines)
        {
            if (goal(candidate.Choice)) return candidate.First;
            long next = candidate.Choice.Next;
            if (next == 0 || !visited.Add((next, candidate.First))) continue;
            lines++;
            var line = tree.Line(next);
            if (line == null) continue;
            foreach (var choice in line.Choices)
                if (Fine(choice)) queue.Enqueue((choice, candidate.First));
        }
        return 0;
    }

    private static bool QuestChoiceSafe(DialogueChoice choice)
        => HarmsNobody(choice) && choice.BuysItem == 0;

    private static bool HarmsNobody(DialogueChoice choice)
        => !choice.Dies && choice.Forfeits == 0 && !choice.OpensShop && choice.Trades == 0 && !choice.Duel;

    /// <summary>What a reply sells, at a price it can pay without a thought: a beer, a ticket.</summary>
    private static bool Affords(GameSession session, DialogueChoice choice)
        => HarmsNobody(choice) && choice.BuysItem != 0 && choice.BuysPrice <= Spendable(session);

    /// <summary>
    /// Inventory reservations used by the optional economy. Called with the caller's session
    /// context/turn, even before the first quest activity. Future steps count, so selling today's
    /// drops cannot silently make a later hand-in impossible.
    /// </summary>
    private int QuestReserveFor(int gid) => QuestReservedItems().GetValueOrDefault(gid);

    private Dictionary<int, int> QuestReservedItems()
    {
        var book = Quests.Book;
        var log = Quests.Log;
        if (!IsPlayerbotManaged || PlayerbotOptions?.EnableQuests != true || book == null || log == null)
            return new();
        var needs = new List<(int Item, int Count, bool Consumed)>();
        foreach (var run in log.Doing())
        {
            var quest = book.Of(run.QuestId);
            if (quest == null) continue;
            needs.AddRange(QuestRequirements(quest, run.StepId, run.Done, Quests.Bindings));
        }
        return QuestReserveCounts(needs);
    }

    internal static IEnumerable<(int Item, int Count, bool Consumed)> QuestRequirements(
        Quest quest, int currentStep, IReadOnlySet<int> done, QuestBindingBook bindings)
    {
        bool reached = false;
        foreach (var step in quest.Steps)
        {
            reached |= step.Id == currentStep;
            if (!reached) continue;
            foreach (var objective in step.Objectives)
            {
                if (step.Id == currentStep && done.Contains(objective.Id)) continue;
                if (objective.ItemId > 0 && objective.TypeId is QuestCatalogue.BringItems or QuestCatalogue.ShowItems)
                    yield return (objective.ItemId, objective.ItemCount, objective.ConsumesItems);
                var binding = bindings.Of(objective.Id);
                if (binding == null) continue;
                foreach (var item in binding.Requires) yield return (item.Item, item.Count, binding.SpendsRequired);
                foreach (var item in binding.Worn) yield return (item.Item, item.Count, false);
                foreach (int item in binding.Wears) yield return (item, 1, false);
                foreach (int item in binding.ElementItems.Values.Distinct()) yield return (item, 1, false);
                if (binding.ItemId > 0 && binding.Kind is QuestBindingKind.Read or QuestBindingKind.Use)
                    yield return (binding.ItemId, 1, false);
                if (binding.ItemId > 0 && binding.Kind == QuestBindingKind.Gather)
                    yield return (binding.ItemId, Math.Max(1, binding.GatherCount), false);
            }
        }
    }

    internal static Dictionary<int, int> QuestReserveCounts(IEnumerable<(int Item, int Count, bool Consumed)> needs)
    {
        var consumed = new Dictionary<int, long>();
        var retained = new Dictionary<int, int>();
        foreach (var need in needs)
        {
            if (need.Item <= 0 || need.Count <= 0) continue;
            if (need.Consumed) consumed[need.Item] = Math.Min(int.MaxValue, consumed.GetValueOrDefault(need.Item) + need.Count);
            else retained[need.Item] = Math.Max(retained.GetValueOrDefault(need.Item), need.Count);
        }
        return consumed.Keys.Concat(retained.Keys).Distinct().ToDictionary(item => item,
            item => (int)Math.Min(int.MaxValue, consumed.GetValueOrDefault(item) + retained.GetValueOrDefault(item)));
    }
}
