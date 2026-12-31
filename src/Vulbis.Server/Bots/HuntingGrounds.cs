using System;
using System.Collections.Generic;
using System.Linq;
using Vulbis.Server.Managers;

namespace Vulbis.Server.Bots;

/// <summary>
/// What any player learns of the world's monsters from the bestiary: where each roams, at what
/// level, and what it leaves behind. Not where a group stands right now: that has to be looked for.
/// </summary>
internal static class HuntingGrounds
{
    /// <summary>A place to hunt: a subarea's open maps and the usual level of what roams them.</summary>
    internal sealed record Ground(int SubArea, IReadOnlySet<long> Maps, double Level);

    /// <summary>A monster that drops an item, its chance at its lowest grade and who it drops it to: anybody when empty.</summary>
    internal readonly record struct Dropper(int Monster, double Percent, string Criterion);

    private sealed record Index(IReadOnlyDictionary<int, Ground> Grounds, ILookup<int, int> SubAreasOf, ILookup<int, Dropper> DroppersOf);

    private static readonly Lazy<Index> World = new(Read);

    /// <summary>A share of a drop this small is not something a player sets out to hunt for.</summary>
    private const double WorthHuntingPercent = 0.5;

    internal static void Prepare() => _ = World.Value;

    internal static IEnumerable<Ground> All => World.Value.Grounds.Values;

    /// <summary>The grounds a monster roams.</summary>
    internal static IEnumerable<Ground> Of(int monster)
        => World.Value.SubAreasOf[monster].Select(area => World.Value.Grounds[area]);

    /// <summary>The monsters of the open world that drop an item, the likeliest first.</summary>
    internal static IEnumerable<Dropper> DroppersOf(int item) => World.Value.DroppersOf[item];

    /// <summary>A monster's level, in the middle of its wild grades.</summary>
    internal static double LevelOf(int monster)
        => MobSpawnManager.GetMonsterData(monster) is { Grades.Count: > 0 } data
            ? data.Grades.Take(MobSpawnManager.MobMember.MaxGradesPerMonster).Average(g => g.Level) : 0;

    /// <summary>
    /// How well a ground suits a character alone: 1 where the monsters are about six tenths of its
    /// level, less as they get stronger or stop teaching anything, 0 where it has no business.
    /// </summary>
    internal static double Suits(double groundLevel, int level)
    {
        double ratio = groundLevel / Math.Max(1, level);
        if (level <= 5) return groundLevel <= 8 ? 1 / (1 + groundLevel / 8) : 0;
        return ratio is < 0.2 or > 1.05 ? 0 : 1 - Math.Abs(ratio - 0.6) / 0.6;
    }

    private static Index Read()
    {
        var maps = MapManager.Maps.Keys
            .Where(map => MapManager.OnTheWorldMap(map) && !DungeonManager.IsRoom(map) && !MapManager.IsArena(map)
                && !MobSpawnManager.IsVetoed(map) && MapManager.WalkableCells.TryGetValue(map, out var cells) && cells.Count > 0
                && MobSpawnManager.RosterOfMap(map).Count > 0)
            .GroupBy(map => MapManager.GetMapInfo(map).SubAreaId);
        var grounds = new Dictionary<int, Ground>();
        var roams = new List<(int Monster, int SubArea)>();
        foreach (var area in maps)
        {
            long any = area.First();
            var roster = MobSpawnManager.RosterOfMap(any).Distinct()
                .Where(m => !MobSpawnManager.QuestOnly(any, m) && !MobSpawnManager.BossOutsideItsDungeon(any, m) && LevelOf(m) > 0).ToArray();
            if (roster.Length == 0) continue;
            grounds[area.Key] = new Ground(area.Key, area.ToHashSet(), roster.Average(LevelOf));
            roams.AddRange(roster.Select(m => (m, area.Key)));
        }
        var wild = roams.Select(r => r.Monster).Distinct();
        var drops = from monster in wild
                    from drop in DatabaseManager.GetMonsterDrops(monster, 0)
                    where drop.PercentDrop >= WorthHuntingPercent
                    orderby drop.PercentDrop descending
                    select (drop.ObjectId, Dropper: new Dropper(monster, drop.PercentDrop, drop.ReceiverCriterion ?? ""));
        return new Index(grounds, roams.ToLookup(r => r.Monster, r => r.SubArea), drops.ToLookup(d => d.ObjectId, d => d.Dropper));
    }
}
