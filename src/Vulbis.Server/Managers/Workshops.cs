using Vulbis.Launcher;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Vulbis.Server.Managers
{
    /// <summary>
    /// The workshop stations of the world: the oven, the anvil, the sewing machine, the magus
    /// tables. Recognised by their graphic, the way <see cref="Resources"/> recognises a wheat.
    /// </summary>
    /// <remarks>
    /// The client knows where each element stands and what it looks like, never what it does: its type and its
    /// skills are the server's to say. content/interactives/workshops.json says it per graphic, as anyone who looks
    /// at the drawing would, and element by element where one offers something else. One graphic can offer several:
    /// the forgemagus table (49506) smithmages, carvmages and craftmages at once.
    ///
    /// A station is not a resource: it does not run out and it is never busy. In the alchemists'
    /// capture another player opens the same alembic while the first one still has it open, and
    /// the server announces both.
    /// </remarks>
    public static class Workshops
    {
        /// <summary>What a station graphic is.</summary>
        public sealed class Station
        {
            public int Gfx { get; init; }
            public int Type { get; init; }
            public IReadOnlyList<int> Skills { get; init; } = Array.Empty<int>();
        }

        /// <summary>
        /// The stations as one set: <see cref="Initialize"/> fills a new one on its own thread and
        /// publishes it whole, so whoever reads meanwhile -- a house plaque, a map being sent, a test
        /// running beside -- sees the old stations or the new ones, never a half.
        /// </summary>
        private sealed class Tables
        {
            public readonly Dictionary<int, Station> ByGfx = new();

            /// <summary>Stations a person declared for one element, over its graphic's (content/interactives/workshops.json).</summary>
            public readonly Dictionary<(long MapId, int ElementId), Station> ByElement = new();

            /// <summary>The artisans' book, skill 170.</summary>
            public (int Gfx, int Type, int Skill) Book;
        }

        private static volatile Tables _published = new();
        [ThreadStatic] private static Tables? _building;
        private static Tables Current => _building ?? _published;

        private static Dictionary<int, Station> _byGfx => Current.ByGfx;
        private static Dictionary<(long, int), Station> _byElement => Current.ByElement;

        /// <summary>"Consultar": the skill of every artisans' book.</summary>
        public const int BookSkill = 170;

        public static void Initialize()
        {
            var fresh = new Tables();
            _building = fresh;
            try
            {
                Fill();
            }
            finally
            {
                _building = null;
            }
            _published = fresh;
        }

        /// <summary>
        /// The loading proper, into the set being built (<see cref="Tables"/>). A station declared for one element
        /// offers what its graphic does not elsewhere -- the workbench by Kaponor's raft, where the raft's planks and
        /// beams are made, on a handyman's graphic.
        /// </summary>
        private static void Fill()
        {
            string path = Paths.ContentFile("interactives/workshops.json");
            if (!File.Exists(path))
            {
                Console.WriteLine($"[Workshops] {Path.GetFileName(path)} is missing; no workshop can be used.");
                return;
            }

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                var root = doc.RootElement;
                static int[] Ints(JsonElement list) => list.EnumerateArray().Select(value => value.GetInt32()).ToArray();
                foreach (var row in root.GetProperty("drawings").EnumerateArray())
                {
                    var skills = Ints(row.GetProperty("skills"));
                    foreach (int gfx in Ints(row.GetProperty("gfx")))
                        _byGfx[gfx] = new Station { Gfx = gfx, Type = row.GetProperty("type").GetInt32(), Skills = skills };
                }
                foreach (var row in root.GetProperty("stations").EnumerateArray())
                {
                    _byElement[(row.GetProperty("map").GetInt64(), row.GetProperty("element").GetInt32())] = new Station
                    {
                        Gfx = row.TryGetProperty("gfx", out var g) ? g.GetInt32() : 0,
                        Type = row.GetProperty("type").GetInt32(),
                        Skills = Ints(row.GetProperty("skills")),
                    };
                }
                var book = root.GetProperty("book");
                Current.Book = (book.GetProperty("gfx").GetInt32(), book.GetProperty("type").GetInt32(), book.GetProperty("skill").GetInt32());
                Console.WriteLine($"[Workshops] {_byGfx.Count} station graphics and {_byElement.Count} stations of their own.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Workshops] Could not read {Path.GetFileName(path)}: {ex.Message}");
            }
        }

        /// <summary>The station a graphic is, if it is one.</summary>
        public static bool TryGet(int gfx, out Station station) => _byGfx.TryGetValue(gfx, out station!);

        /// <summary>The stations standing on a map, with the element each one is.</summary>
        public static IEnumerable<(Interactives.Element Element, Station Station)> On(long mapId)
        {
            var stations = _byGfx;
            var declared = _byElement;
            foreach (var element in Interactives.ElementsOf(mapId))
            {
                if (declared.TryGetValue((mapId, element.Id), out var own)) yield return (element, own);
                else if (stations.TryGetValue(element.Gfx, out var station)) yield return (element, station);
            }
        }

        /// <summary>The artisans' books standing on a map, with their type and skill.</summary>
        public static IEnumerable<(Interactives.Element Element, int Type, int Skill)> BooksOn(long mapId)
        {
            var book = Current.Book;
            foreach (var element in Interactives.ElementsOf(mapId))
            {
                if (element.Gfx == book.Gfx && book.Gfx != 0 && BookJobsOn(mapId).Count > 0) yield return (element, book.Type, book.Skill);
            }
        }

        /// <summary>The jobs whose directory the book of this map opens: those practised at its stations.</summary>
        public static IReadOnlyList<int> BookJobsOn(long mapId)
            => On(mapId).SelectMany(station => station.Station.Skills)
                        .Select(skill => SkillManager.TryGet(skill, out var row) ? row.ParentJobId : 0)
                        .Where(job => job > 1).Distinct().Order().ToArray();
    }
}
