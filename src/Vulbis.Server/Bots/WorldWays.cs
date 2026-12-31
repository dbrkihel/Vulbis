using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Vulbis.Server.Handlers;
using Vulbis.Server.Managers;
using Vulbis.World.Maps;

namespace Vulbis.Server.Bots;

/// <summary>
/// The world as whoever walks it finds it: which part of a map leads to which part of the next one.
/// </summary>
/// <remarks>
/// A river, a wall or a cliff cuts many maps into parts that do not touch, so a way is not from map to
/// map: the border seen across the water is no way out. Every step knows the part it is taken from and
/// the part it leaves one in, worked out with the server's own rules for landings, and what it asks of
/// whoever takes it. Nothing here depends on a character: <see cref="Step.OpenTo"/> does.
/// </remarks>
internal static class WorldWays
{
    /// <summary>How a step of a route is taken.</summary>
    internal enum StepKind { Border, Passage, Zaap }

    /// <summary>A part of a map: the places a walk joins. Part 0 is not knowing which.</summary>
    internal readonly record struct Spot(long Map, int Part = 0);

    /// <summary>What a way asks for: a criterion, and the map whose border asks it, or 0 for a passage.</summary>
    internal readonly record struct Condition(string Criterion, long Border)
    {
        /// <summary>That whoever opens a passage by being asked is there and would open it: only the character knows.</summary>
        internal static Condition Asked(long map, int passage) => new("asked for " + passage, map);
    }

    /// <summary>
    /// One step: to <see cref="To"/>, over a border (its cells), through a passage (its cell,
    /// and its element when it has to be clicked), or by the zaap of the map.
    /// </summary>
    internal sealed record Step(StepKind Kind, long To, int[] Cells, int Cell, int Element, int Instance)
    {
        /// <summary>The part of the map it is taken from, and the part of the next one it leads into.</summary>
        internal int From { get; init; }
        internal int Into { get; init; }

        /// <summary>Whether walking onto the cell is enough, or the element has to be used.</summary>
        internal bool OnFoot { get; init; }

        /// <summary>Who opens the passage by being asked, or 0: <see cref="Element"/> is then what his reply names.</summary>
        internal int Npc { get; init; }

        /// <summary>What has to hold, and what must not because it leads somewhere else then.</summary>
        internal Condition[] Needs { get; init; } = [];
        internal Condition[] Unless { get; init; } = [];

        internal Spot Arrival => new(To, Into);

        internal bool OpenTo(Func<Condition, bool> meets) => Needs.All(meets) && !Unless.Any(meets);
    }

    private static readonly ConcurrentDictionary<long, ushort[]> Parts = new();
    private static readonly ConcurrentDictionary<long, Step[]> Steps = new();

    /// <summary>The steps out of a map from any part of it, worked out once.</summary>
    internal static Step[] StepsFrom(long map) => Steps.GetOrAdd(map, ReadSteps);

    /// <summary>The steps that can be walked to from where one stands.</summary>
    internal static IEnumerable<Step> StepsFrom(Spot spot)
        => spot.Part == 0 ? StepsFrom(spot.Map) : StepsFrom(spot.Map).Where(step => step.From == 0 || step.From == spot.Part);

    /// <summary>The place a cell belongs to. A valid arrival just outside the floor belongs where it steps in.</summary>
    internal static Spot SpotOf(long map, int cell) => new(map, PartOf(map, cell));

    private static int PartOf(long map, int cell)
    {
        if (!MapGeometry.IsValid(cell)) return 0;
        var parts = PartsOf(map);
        return parts[cell] != 0 ? parts[cell] : MapGeometry.GetNeighbors(cell).Select(next => (int)parts[next]).FirstOrDefault(part => part != 0);
    }

    /// <summary>The parts of a map from which a cell can be walked up to.</summary>
    internal static int[] PartsBeside(long map, int cell)
    {
        if (!MapGeometry.IsValid(cell)) return [];
        var parts = PartsOf(map);
        return MapGeometry.GetNeighbors(cell).Append(cell).Select(next => (int)parts[next]).Where(part => part != 0).Distinct().ToArray();
    }

    private static ushort[] PartsOf(long map) => Parts.GetOrAdd(map, static map =>
    {
        var floor = SimulatedPlayer.WalkableOf(map);
        var parts = new ushort[MapGeometry.MaxCells];
        var pending = new Queue<int>();
        ushort part = 0;
        foreach (int start in floor.Order())
        {
            if (parts[start] != 0) continue;
            parts[start] = ++part;
            pending.Enqueue(start);
            while (pending.TryDequeue(out int at))
                foreach (int next in MapGeometry.GetNeighbors(at))
                    if (parts[next] == 0 && floor.Contains(next)) { parts[next] = part; pending.Enqueue(next); }
        }
        return parts;
    });

    // ─── Reading a map ───────────────────────────────────────────────────

    private static Step[] ReadSteps(long map)
        => Borders(map).Concat(Passages(map)).Concat(Zaaps(map)).ToArray();

    private static IEnumerable<Step> Borders(long map)
    {
        bool outdoor = MapManager.GetMapInfo(map)?.Outdoor == true;
        foreach (var side in SimulatedPlayer.SidesOf(map))
        {
            var found = new Dictionary<(int From, int Crossing, int Into), List<int>>();
            var crossings = WorldMoveHandler.CrossingsAt(map, side);
            for (int i = 0; i < crossings.Count; i++)
            {
                var crossing = crossings[i];
                // Two houses drawn on neighbouring squares are not next door: only the open air is
                // walked through on the word of the coordinates.
                if (crossing.Guessed && !(outdoor && MapManager.GetMapInfo(crossing.To)?.Outdoor == true)) continue;
                if (!MapManager.WalkableCells.TryGetValue(crossing.To, out var there) || there.Count == 0) continue;
                var arrival = WorldMoveHandler.ArrivalsAcross(map, crossing.To, crossing.Landing);
                foreach (int cell in side)
                {
                    if (crossing.Cells != null && !crossing.Cells.Contains(cell)) continue;
                    var key = (PartOf(map, cell), i, PartOf(crossing.To, arrival(cell)));
                    if (!found.TryGetValue(key, out var cells)) found.Add(key, cells = []);
                    cells.Add(cell);
                }
            }
            foreach (var ((from, i, into), cells) in found)
                yield return new Step(StepKind.Border, crossings[i].To, cells.ToArray(), 0, 0, 0)
                {
                    From = from, Into = into,
                    Needs = crossings[i].Needs.Select(c => new Condition(c, map)).ToArray(),
                    Unless = crossings[i].Unless.Select(c => new Condition(c, map)).ToArray(),
                };
        }
    }

    /// <summary>The passages somebody opens by being asked.</summary>
    internal static IEnumerable<(long Map, int Npc, int Element)> NpcWays()
        => TeleportManager.OfNpcs().Select(p => (p.SourceMapId, p.NpcId, p.ElementId));

    private static IEnumerable<Step> Passages(long map)
    {
        var floor = SimulatedPlayer.WalkableOf(map);
        foreach (var first in TeleportManager.On(map).Concat(TeleportManager.FloorPassagesOn(map)))
        {
            bool onFoot = first.NpcId == 0 && floor.Contains(first.SourceCellId)
                && TeleportManager.TryGetCellTrigger(map, first.SourceCellId, out var trigger) && ReferenceEquals(trigger, first);
            int instance = 0;
            if (!onFoot && first.NpcId == 0)
            {
                if (first.ElementId <= 0) continue;
                instance = InteractiveRegistry.OnMap(map).FirstOrDefault(i => i.Element.Id == first.ElementId)
                    ?.Actions.FirstOrDefault(a => a.Kind == InteractiveActionKind.Teleport)?.SkillInstanceId ?? 0;
                if (instance == 0) continue;
            }
            int[] from = onFoot ? [PartOf(map, first.SourceCellId)] : PartsBeside(map, first.SourceCellId);
            if (from.Length == 0) from = [0];

            // Several destinations hang from one cell, each with its criterion: the first that holds leads.
            var earlier = new List<Condition>();
            for (var route = first; route != null; route = route.Otherwise)
            {
                Condition[] needs = route.Criterion.Length > 0 ? [new(route.Criterion, 0)] : [];
                if (first.NpcId != 0) needs = [.. needs, Condition.Asked(map, first.ElementId)];
                Condition[] instead = route.InsteadMapId != 0 && route.InsteadWhen.Length > 0 ? [new(route.InsteadWhen, 0)] : [];
                foreach (int part in from)
                {
                    if (Lead(route.DestinationMapId, route.DestinationCellId, !onFoot && route.AllowBorderLanding) is { } usual)
                        yield return usual with { From = part, Needs = needs, Unless = [.. earlier, .. instead] };
                    if (instead.Length > 0 && Lead(route.InsteadMapId, route.InsteadCellId, false) is { } other)
                        yield return other with { From = part, Needs = [.. needs, .. instead], Unless = [.. earlier] };
                }
                if (needs.Length == 0) break;
                earlier.AddRange(needs);
            }

            Step? Lead(long to, int cell, bool keepsBorder)
                => to <= 0 || MapManager.GetMapInfo(to) == null ? null
                    : new Step(StepKind.Passage, to, [], first.SourceCellId, first.ElementId, instance)
                    {
                        OnFoot = onFoot,
                        Npc = first.NpcId,
                        Into = PartOf(to, keepsBorder && cell is >= 0 and < MapGeometry.MaxCells
                            ? WorldMoveHandler.SafeBorderLanding(to, cell) : MapManager.GetNearestWalkableCell(to, cell)),
                    };
        }
    }

    private static IEnumerable<Step> Zaaps(long map)
    {
        var zaap = InteractiveRegistry.OnMap(map)
            .SelectMany(i => i.Actions.Where(a => a.Kind == InteractiveActionKind.Zaap).Select(a => (i.Element, a.SkillInstanceId)))
            .FirstOrDefault();
        // A vestige looks like a zaap and leads to anomalies alone.
        if (zaap.SkillInstanceId == 0 || Interactives.IsVestige(map, zaap.Element)) yield break;
        int[] from = PartsBeside(map, zaap.Element.Cell);
        if (from.Length == 0) from = [0];
        foreach (var waypoint in Interactives.Waypoints)
        {
            if (!waypoint.Activated || waypoint.MapId == map || MapManager.GetMapInfo(waypoint.MapId) == null) continue;
            int into = PartOf(waypoint.MapId, FightHandler.CellBeside(waypoint.MapId, ZaapTravelHandler.ArrivalOn(waypoint.MapId, 0).Cell));
            foreach (int part in from)
                yield return new Step(StepKind.Zaap, waypoint.MapId, [], zaap.Element.Cell, zaap.Element.Id, zaap.SkillInstanceId)
                    { From = part, Into = into };
        }
    }

    /// <summary>Everything a way of the world may ask for.</summary>
    internal static IEnumerable<Condition> Conditions()
        => TeleportManager.Criteria().Select(c => new Condition(c, 0))
            .Concat(BorderPassages.All().Values.SelectMany(p => p).Where(p => p.Criterion.Length > 0).Select(p => new Condition(p.Criterion, p.Map)))
            .Concat(ClosedBorders.All().Select(b => new Condition(b.Value, b.Key.Map)))
            .Distinct();

    // ─── Finding the way ─────────────────────────────────────────────────

    /// <summary>A zaap trip costs what fifteen maps walked do: it is taken when the walk is longer.</summary>
    private const int ZaapCost = 15;

    /// <summary>
    /// The cheapest way to the first place that is a goal: empty when it is there already, null when
    /// there is none within <paramref name="budget"/> places looked at.
    /// </summary>
    internal static List<Step>? Search(Spot from, Func<Spot, bool> goal, Func<Spot, IEnumerable<Step>> steps, int budget,
        ISet<(Spot From, Spot To)>? avoid = null)
    {
        if (goal(from)) return [];
        var cost = new Dictionary<Spot, int> { [from] = 0 };
        var came = new Dictionary<Spot, (Spot From, Step Step)>();
        var open = new PriorityQueue<Spot, int>();
        open.Enqueue(from, 0);
        int looked = 0;
        while (open.TryDequeue(out var at, out int paid))
        {
            if (paid > cost[at]) continue;
            if (goal(at))
            {
                var route = new List<Step>();
                for (; at != from; at = came[at].From) route.Add(came[at].Step);
                route.Reverse();
                return route;
            }
            if (++looked > budget) break;
            foreach (var step in steps(at))
            {
                var to = step.Arrival;
                if (step.To <= 0 || avoid?.Contains((at, to)) == true) continue;
                int next = paid + (step.Kind == StepKind.Zaap ? ZaapCost : 1);
                if (cost.TryGetValue(to, out int known) && known <= next) continue;
                cost[to] = next;
                came[to] = (at, step);
                open.Enqueue(to, next);
            }
        }
        return null;
    }
}
