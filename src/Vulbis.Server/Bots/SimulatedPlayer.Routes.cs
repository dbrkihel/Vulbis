using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Game = Vulbis.Protocol.Game;
using Vulbis.Server.Handlers;
using Vulbis.Server.Managers;
using Vulbis.Server.Network;
using Vulbis.Launcher;
using static Vulbis.Server.Bots.WorldWays;
using DialogueChoice = Vulbis.World.Content.DialogueChoice;

namespace Vulbis.Server.Bots
{
    /// <summary>
    /// The way from one map to another, as a player goes: over the borders, through the doors and
    /// the cells that take one elsewhere, and by zaap when it is far.
    /// </summary>
    internal sealed partial class SimulatedPlayer
    {
        /// <summary>How many places a search may look at before it gives up.</summary>
        private const int SearchLimit = 40000;
        internal const int ManagedRouteSearchLimit = 2048;

        /// <summary>
        /// For a counter or a bench, which may stand in another city: past the zaap, whose cost
        /// opens the surroundings of every other zaap before the way is found.
        /// </summary>
        internal const int ManagedErrandSearchLimit = 12_000;

        private HashSet<long> _zaapsKnown = new();
        private DateTime _zaapsReadAt;
        private HashSet<Condition> _met = new();
        private DateTime _metReadAt;

        /// <summary>What to say to that NPC for him to open the passage, for nothing in return, or null when he is not there or does not.</summary>
        private static DialogueChoice? WayTold(long map, int npc, int passage)
            => !Npcs.OnMap(map).Any(there => there.NpcId == npc) ? null
                : NpcDialogues.For(npc, map)?.Lines.SelectMany(line => line.Choices)
                    .FirstOrDefault(choice => choice.TeleportPassage == passage && choice.BuysPrice == 0 && QuestChoiceSafe(choice));

        /// <summary>Asks the NPC of a passage for the way, answer by answer.</summary>
        private async Task AskTheWayAsync(GameSession session, Step step, CancellationToken stop)
        {
            long map = session.State.MapId;
            Npcs.Spawn? npc;
            using (await session.EnterTurnAsync())
            using (SessionContext.Push(session))
                npc = Npcs.OnMap(map).FirstOrDefault(there => there.NpcId == step.Npc);
            if (npc == null) return;
            await WalkUpToAsync(session, npc.Cell, stop);
            await SendAsync(new Game.NpcGenericActionRequest(Npcs.Talk, map, checked((int)npc.ContextualId)));
            for (int waited = 0; waited < 25 && session.State.OpenDialogueNpcId != npc.NpcId; waited++) await Task.Delay(100, stop);
            for (int said = 0; said < 8 && session.State.MapId == map && session.State.OpenDialogueNpcId == npc.NpcId; said++)
            {
                await Task.Delay(400, stop);
                ThrowIfAutonomousPartyPriority();
                long reply;
                using (await session.EnterTurnAsync())
                using (SessionContext.Push(session))
                    reply = NpcDialogues.For(npc.NpcId, map) is { } tree
                        ? QuestDialogueReply(tree, session.State.LastNpcQuestion, session.State.LastNpcReplies ?? [],
                            choice => choice.TeleportPassage == step.Element && choice.BuysPrice == 0, currentChoice: NpcHandler.SeLeOfrece)
                        : 0;
                if (reply is <= 0 or > int.MaxValue) break;
                await SendAsync(new Game.NpcDialogReplyRequest((int)reply));
            }
            if (session.State.MapId == map && session.State.OpenDialogueNpcId != 0) await SendAsync(new Game.DialogLeaveRequest());
        }

        /// <summary>Where it stands: its map and the part of it that it can walk.</summary>
        private static Spot Here(GameSession session) => SpotOf(session.State.MapId, session.State.CellId);

        /// <summary>
        /// Reads which of the world's conditional ways -- a quest's bridge, a key's door -- are open to
        /// it now. With the session's turn held: it looks into its quests and its bags.
        /// </summary>
        private void LearnOpenWays(bool changed)
        {
            if (!changed && DateTime.UtcNow - _metReadAt < TimeSpan.FromMinutes(2)) return;
            _metReadAt = DateTime.UtcNow;
            _met = Conditions().Where(c => c.Border != 0 ? PlayerCriteria.Met(c.Criterion, c.Border) : ItemCriteria.Holds(c.Criterion)).ToHashSet();
            _met.UnionWith(NpcWays().Where(way => WayTold(way.Map, way.Npc, way.Element) is { } told
                && NpcHandler.ChoiceBlocker(Session!, told, way.Npc) == null).Select(way => Condition.Asked(way.Map, way.Element)));
        }

        private HashSet<long> ZaapsKnown()
        {
            if (DateTime.UtcNow - _zaapsReadAt > TimeSpan.FromMinutes(1))
            {
                _zaapsKnown = ZaapDiscoveries.KnownMaps(_characterId).ToHashSet();
                _zaapsReadAt = DateTime.UtcNow;
            }
            return _zaapsKnown;
        }

        /// <summary>
        /// The steps this bot can really take from a place: those open to it, and by zaap only to the
        /// ones it has discovered, may enter and can pay for, as any character.
        /// </summary>
        private IEnumerable<Step> StepsItCanTake(GameSession session, Spot spot)
        {
            var known = ZaapsKnown();
            var met = _met;
            var open = StepsFrom(spot).Where(step => step.OpenTo(met.Contains)
                    && (step.Kind != StepKind.Zaap || (known.Contains(step.To)
                        && ZaapTravelHandler.FareOf(ZaapTravelHandler.CostBetween(spot.Map, step.To), GameVersion.Compiled) <= session.State.Kamas
                        && !ZaapTravelHandler.ClosedToLevel(MapManager.GetMapInfo(step.To)!.SubAreaId, session.State.CharacterLevel))))
                .ToArray();
            // With every way out of a place in doubt, they are all tried again: nobody stays shut in for hearsay.
            var trusted = open.Where(step => !KnownToFail(spot, step)).ToArray();
            return (trusted.Length > 0 ? trusted : open).Concat(TempleSteps(spot.Map));
        }

        /// <summary>The way from where it stands to the first map that is a goal, or null when there is none.</summary>
        private List<Step>? RouteTo(GameSession session, Func<long, bool> goal, int limit, ISet<(Spot From, Spot To)>? avoid = null)
            => Search(Here(session), spot => goal(spot.Map),
                spot => IsPlayerbotManaged ? StepsItCanTake(session, spot) : StepsFrom(spot).Where(step => step.OpenTo(_ => false)),
                IsPlayerbotManaged ? limit : SearchLimit, avoid);

        // ─── Ways that do not work ───────────────────────────────────────────────────────

        /// <summary>
        /// The ways out that let everybody down lately: how many times in a row, and since when. Word
        /// gets round, so after a few nobody else walks up to a door that does not open.
        /// </summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<(Spot From, Spot To), (int Times, long Who, DateTime Last)> _letDown = new();

        private const int TimesLetDown = 3;
        private static readonly TimeSpan WordOfMouth = TimeSpan.FromMinutes(5);

        /// <summary>A zaap that does not open does not for any destination, so its failures are counted together.</summary>
        private static (Spot From, Spot To) WayOut(Spot from, Step step) => (from, step.Kind == StepKind.Zaap ? default : step.Arrival);

        private static bool KnownToFail(Spot from, Step step)
            => _letDown.TryGetValue(WayOut(from, step), out var fails) && fails.Times >= TimesLetDown && DateTime.UtcNow - fails.Last < WordOfMouth;

        /// <summary>The same one failing over and over is its own trouble, not the way's.</summary>
        private static void HowItWent(Spot from, Step step, long who, bool arrived)
        {
            var way = WayOut(from, step);
            if (arrived) _letDown.TryRemove(way, out _);
            else _letDown.AddOrUpdate(way, (1, who, DateTime.UtcNow), (_, before) => before.Who == who ? before : (before.Times + 1, who, DateTime.UtcNow));
        }

        /// <summary>The Almanax temple's ways lead where the day says, so they are never kept with the others.</summary>
        private static IEnumerable<Step> TempleSteps(long map)
        {
            if (map != AlmanaxTemple.Sanctuary && !AlmanaxTemple.IsHall(map) && !AlmanaxTemple.IsRoom(map)) yield break;
            foreach (var interactive in InteractiveRegistry.OnMap(map))
                foreach (var way in interactive.Actions.Where(a => a.Kind == InteractiveActionKind.AlmanaxWay))
                    if (AlmanaxTemple.Destination(map, interactive.Element.Cell, Almanax.Clock()) is { } to)
                        yield return new Step(StepKind.Passage, to.Map, Array.Empty<int>(), interactive.Element.Cell,
                                              interactive.Element.Id, way.SkillInstanceId);
        }

        /// <summary>
        /// Goes to the first map that is a goal, step by step; false when there is no way or a step
        /// did not take it where it should have.
        /// </summary>
        private async Task<bool> GoToAsync(GameSession session, Func<long, bool> goal, CancellationToken stop,
                                           int managedLimit = ManagedRouteSearchLimit)
        {
            // A step that did not go is not tried again on this trip: the way is sought anew
            // without it, twice at the most.
            var failed = new HashSet<(Spot From, Spot To)>();
            for (int attempt = 0; attempt < 3; attempt++)
            {
                ThrowIfAutonomousPartyPriority();
                var route = RouteTo(session, goal, managedLimit, failed);
                ThrowIfAutonomousPartyPriority();
                if (route == null)
                {
                    if (IsPlayerbotManaged) await RecallIfStrandedAsync(session);
                    return false;
                }
                bool went = true;
                foreach (var step in route)
                {
                    ThrowIfAutonomousPartyPriority();
                    if (_closed || session.State.IsInFight) return false;
                    var at = Here(session);
                    bool arrived = await TakeAsync(session, step, stop) || session.State.MapId == step.To;
                    if (arrived || !session.State.IsInFight) HowItWent(at, step, _characterId, arrived);
                    if (!arrived)
                    {
                        SimulatedPlayers.Journal($"{_name}: a {step.Kind} step from {at.Map} to {step.To} did not take it there " +
                                                 $"(it is on {session.State.MapId}).");
                        failed.Add((at, step.Arrival));
                        went = false;
                        break;
                    }
                    // The map loads, as the client's does, before the next step: the server puts it
                    // on its cell only after requesting map information.
                    await Task.Delay(800, stop);
                }
                if (went) return goal(session.State.MapId);
            }
            return false;
        }

        /// <summary>Out of a dungeon by the map panel's own option, which leads to its way out.</summary>
        private async Task<bool> LeaveDungeonAsync(GameSession session)
        {
            long room = session.State.MapId;
            _arrived = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
            await SendAsync(new Game.ExitRequest());
            return await WithinAsync(_arrived.Task) != room;
        }

        private (long Map, int Times, DateTime Since) _nowhereToGo;

        /// <summary>
        /// Somewhere no zaap can be walked to from, trip after trip, it goes back to its saved zaap:
        /// what a recall potion does, and what a player shut in ends up asking for.
        /// </summary>
        private async Task RecallIfStrandedAsync(GameSession session)
        {
            long map = session.State.MapId;
            if (_nowhereToGo.Map != map) _nowhereToGo = (map, 0, DateTime.UtcNow);
            _nowhereToGo.Times++;
            if (_nowhereToGo.Times < 3 || DateTime.UtcNow - _nowhereToGo.Since < TimeSpan.FromMinutes(3) || session.State.IsInFight
                || RouteTo(session, m => Interactives.WaypointOf(m) is { Activated: true }, ManagedRouteSearchLimit) != null) return;
            using (await session.EnterTurnAsync())
            using (SessionContext.Push(session))
            {
                // Read as itself: with no saved zaap, it is where it stands that says which one is its.
                var (home, cell) = FightHandler.SavePointOf(_characterId);
                await TeleportHandler.ToMapAsync(session, home, cell);
            }
            PlayerbotTally.Count("recalled when shut in");
            SimulatedPlayers.Journal($"{session.State.CharacterName} was shut in on map {map}: back to its zaap.");
        }

        private Task<bool> GoToAsync(GameSession session, long map, CancellationToken stop)
            => GoToAsync(session, m => m == map, stop);

        /// <summary>
        /// Whether it gets to the map it set out for. The word of an earlier arrival can still be on its
        /// way when it sets out, so it is where it stands that tells.
        /// </summary>
        private async Task<bool> ArrivedAsync(GameSession session, long to, CancellationToken stop)
        {
            await WithinAsync(_arrived!.Task);
            for (int waited = 0; waited < 40 && session.State.MapId != to && !session.State.IsInFight; waited++) await Task.Delay(100, stop);
            return session.State.MapId == to;
        }

        /// <summary>One cell away from where it stands, onto none that leads anywhere.</summary>
        private async Task StepAsideAsync(GameSession session, CancellationToken stop)
        {
            long map = session.State.MapId;
            var floor = WalkableOf(map);
            foreach (int beside in Vulbis.World.Maps.MapGeometry.GetNeighbors(session.State.CellId))
                if (floor.Contains(beside) && !TeleportManager.TryGetCellTrigger(map, beside, out _) && await WalkToAsync(session, beside, stop)) return;
        }

        /// <summary>One step of a route, as a click does it.</summary>
        private async Task<bool> TakeAsync(GameSession session, Step step, CancellationToken stop)
        {
            ThrowIfAutonomousPartyPriority();
            switch (step.Kind)
            {
                case StepKind.Border:
                    return await TakeTheWayAsync(session, (step.To, step.Cells), stop);

                case StepKind.Passage:
                    _arrived = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
                    if (step.OnFoot)
                    {
                        // Onto the passage's cell: the walk's end takes it through (WorldMoveHandler),
                        // so the walk itself ends on another map and is not asked how it went. Whoever
                        // came out on that very cell steps aside first, or there is no walk to end.
                        if (session.State.CellId == step.Cell) await StepAsideAsync(session, stop);
                        await WalkToAsync(session, step.Cell, stop);
                    }
                    else if (step.Npc != 0) await AskTheWayAsync(session, step, stop);
                    else
                    {
                        await WalkNextToAsync(session, step.Cell, stop);
                        ThrowIfAutonomousPartyPriority();
                        await UseInteractiveAsync(step.Instance, step.Element);
                    }
                    return await ArrivedAsync(session, step.To, stop);

                default:
                    await WalkNextToAsync(session, step.Cell, stop);
                    ThrowIfAutonomousPartyPriority();
                    _arrived = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
                    await UseInteractiveAsync(step.Instance, step.Element);
                    await Task.Delay(800, stop);
                    ThrowIfAutonomousPartyPriority();
                    await SendAsync(new Game.TeleportRequest(step.To));
                    return await ArrivedAsync(session, step.To, stop);
            }
        }
    }
}
