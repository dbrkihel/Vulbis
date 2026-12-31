using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Vulbis.Launcher;

namespace Vulbis.Server.Managers
{
    /// <summary>
    /// The sellers beside the zaap of Amakna Village (content/npcs/stalls.json): where each stands, and what it has.
    /// </summary>
    /// <remarks>
    /// A stall names kinds of item and, if it wants, a range of levels, and sells every one the client has: a new
    /// client's items are on sale without anybody writing them down. "least" is the least it asks for one: the client
    /// gives no price, or 1 kama, for mounts and for much of what is only worn for its looks.
    /// </remarks>
    public static class Stalls
    {
        /// <summary>The most a stall shows. The catalogue goes in one message, and no longer one is known to work.</summary>
        public const int Longest = 444;

        public sealed record Stall(int NpcId, int Cell, int Orientation, IReadOnlySet<int> Types, int From, int To, IReadOnlyList<int> Items, long Least = 0);

        private static IReadOnlyDictionary<int, Stall> _stalls = new Dictionary<int, Stall>();

        /// <summary>The map they are on, 0 when this server has none.</summary>
        public static long MapId { get; private set; }

        public static IReadOnlyCollection<Stall> All => _stalls.Values.ToList();

        public static Stall? Of(int npcId) => _stalls.GetValueOrDefault(npcId);

        public static void Initialize()
        {
            _stalls = new Dictionary<int, Stall>();
            MapId = 0;
            string path = Paths.StallsJson;
            if (!ServerSettings.Current.VillageStalls || !File.Exists(path)) return;

            using var document = JsonDocument.Parse(File.ReadAllText(path));
            MapId = document.RootElement.GetProperty("map").GetInt64();
            _stalls = document.RootElement.GetProperty("stalls").EnumerateArray().Select(Read).ToDictionary(stall => stall.NpcId);
        }

        private static Stall Read(JsonElement row)
        {
            int[] levels = Numbers(row, "levels") is { Length: 2 } range ? range : new[] { 0, int.MaxValue };
            return new Stall(row.GetProperty("npc").GetInt32(), row.GetProperty("cell").GetInt32(), row.GetProperty("orientation").GetInt32(),
                             Numbers(row, "types").ToHashSet(), levels[0], levels[1], Numbers(row, "items"),
                             row.TryGetProperty("least", out var least) ? least.GetInt64() : 0);
        }

        private static int[] Numbers(JsonElement row, string name)
            => row.TryGetProperty(name, out var list) ? list.EnumerateArray().Select(number => number.GetInt32()).ToArray() : Array.Empty<int>();

        /// <summary>What each stall sells: the highest levels first and, of a level, the newest items.</summary>
        public static Dictionary<int, int[]> Catalogues(SqliteConnection world)
        {
            var known = new List<(int Id, int Type, int Level)>();
            using (var command = world.CreateCommand())
            {
                command.CommandText = "SELECT Id, Type, COALESCE(json_extract(Data, '$.level'), 1) FROM ItemTemplates;";
                using var reader = command.ExecuteReader();
                while (reader.Read()) known.Add((reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2)));
            }
            known = known.OrderByDescending(item => item.Level).ThenByDescending(item => item.Id).ToList();
            return _stalls.Values.ToDictionary(
                stall => stall.NpcId,
                stall => stall.Items.Concat(known.Where(item => stall.Types.Contains(item.Type) && item.Level >= stall.From && item.Level <= stall.To)
                                                 .Select(item => item.Id)).Take(Longest).ToArray());
        }
    }
}
