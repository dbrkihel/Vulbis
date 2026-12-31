using Vulbis.Launcher;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Data.Sqlite;

using Vulbis.World.Content;

namespace Vulbis.Server.Managers
{
    /// <summary>An instant passage from one map to another, hanging from a map element.</summary>
    public sealed class InteractiveTeleport
    {
        public long SourceMapId { get; init; }
        public int ElementId { get; init; }
        public int NpcId { get; init; }
        public int SourceCellId { get; init; }
        public int GfxId { get; init; }
        public int InteractiveType { get; init; }
        public int SkillId { get; init; }

        public IReadOnlyList<int>? MarkerSkills { get; init; }

        /// <summary>
        /// What the client calls the skill, a row of its SkillNamesDataRoot -- "Pasar al pasillo",
        /// "Dirigirse a los calabozos" -- instead of the skill's own name; 0 for the skill's.
        /// </summary>
        public int SkillNameId { get; init; }

        public long DestinationMapId { get; init; }
        public int DestinationCellId { get; init; }
        public bool AllowBorderLanding { get; init; }
        public string SourceVersion { get; init; } = "";
        public string Confidence { get; init; } = "";

        /// <summary>What whoever takes it has to meet, in the quests' criterion language; empty for anybody.</summary>
        public string Criterion { get; init; } = "";

        /// <summary>Where it leads instead while <see cref="InsteadWhen"/> holds; zero for nowhere else.</summary>
        public long InsteadMapId { get; init; }

        public int InsteadCellId { get; init; }

        public string InsteadWhen { get; init; } = "";

        /// <summary>The information message said when the criterion does not hold; zero for the generic one.</summary>
        public int Refusal { get; init; }

        /// <summary>The refusal's message type: 0 information, 1 error (449 of the holes).</summary>
        public int RefusalType { get; init; }

        /// <summary>
        /// The next floor passage on the same cell, tried when this one's <see cref="Criterion"/>
        /// does not hold; null for none. One cell can lead to a different map for each quest that
        /// sends players there: the cemetery's luminous vault opens on one crypt for each branch
        /// of «No dejes que tus hijos vaguen».
        /// </summary>
        public InteractiveTeleport? Otherwise { get; set; }
    }

    /// <summary>
    /// The passages between maps: the client's own (imported/teleports.json, from its world graph), with ours laid on
    /// top (content/interactives/teleports.json) and the cells of the floor that move whoever stops on them.
    ///
    /// Houses are left out on purpose: their protocol and their way back belong to <see cref="Houses"/> and HouseHandler.
    /// </summary>
    public static class TeleportManager
    {
        public const int UseSkill = 114;
        public const int ExitSkill = 339;
        internal const int SunGraphic = 3507;
        /// <summary>Fallback type for routes whose source provides no measurement.</summary>
        public const int GenericTeleportType = 0;
        private static IReadOnlyDictionary<(long MapId, int ElementId), InteractiveTeleport> _byElement =
            new Dictionary<(long, int), InteractiveTeleport>();
        private static IReadOnlyDictionary<long, IReadOnlyList<InteractiveTeleport>> _byMap =
            new Dictionary<long, IReadOnlyList<InteractiveTeleport>>();
        private static IReadOnlyDictionary<(long MapId, int CellId), InteractiveTeleport> _byCell =
            new Dictionary<(long, int), InteractiveTeleport>();

        private static IReadOnlyDictionary<long, InteractiveTeleport[]> _floorByMap = new Dictionary<long, InteractiveTeleport[]>();

        public static IEnumerable<InteractiveTeleport> All => _byElement.Values;

        public static void Initialize()
        {
            Load();
            // The per-cell index detects duplicates and also serves the floor passages. Those
            // are triggered after the last jrw is confirmed, while still answering the
            // jqi: normal exits through the edge thus keep their jsq/jqk exchange.
            Console.WriteLine($"[Teleport] {_byElement.Count} routes loaded, on " +
                              $"{_byMap.Count} maps.");
        }

        /// <summary>
        /// The Almanax temple's ways lead where today says (AlmanaxTemple), so the fixed routes the
        /// catalogues give them -- the sanctuary's door always to one hall, each room's way out to
        /// another -- are taken out.
        /// </summary>
        private static void LeaveTheTempleToToday(Dictionary<(long, int), InteractiveTeleport> byElement,
                                                  Dictionary<long, List<InteractiveTeleport>> byMap,
                                                  Dictionary<(long, int), InteractiveTeleport> byCell)
        {
            int taken = 0;
            foreach (var (map, element) in AlmanaxTemple.Ways())
            {
                if (!byElement.Remove((map, element.Id), out var route)) continue;
                if (byMap.TryGetValue(map, out var list)) list.Remove(route);
                if (byCell.TryGetValue((map, route.SourceCellId), out var onCell) && ReferenceEquals(onCell, route))
                    byCell.Remove((map, route.SourceCellId));
                taken++;
            }
            if (taken > 0) Console.WriteLine($"[Teleport] {taken} fixed route(s) of the Almanax temple left to today's ways.");
        }

        /// <summary>
        /// The class temples' statues lead two ways, each with its own condition (InteractiveWays):
        /// the single converted route of each -- to the gods' territory, for everybody, onto a cell
        /// nobody can stand on -- goes, so that neither a click nor a step on its cell takes it.
        /// </summary>
        private static void LeaveTheStatuesToTheirWays(Dictionary<(long, int), InteractiveTeleport> byElement,
                                                       Dictionary<long, List<InteractiveTeleport>> byMap,
                                                       Dictionary<(long, int), InteractiveTeleport> byCell)
        {
            int taken = 0;
            foreach (var ways in InteractiveWays.All)
            {
                if (!byElement.Remove((ways.MapId, ways.ElementId), out var route)) continue;
                if (byMap.TryGetValue(ways.MapId, out var list)) list.Remove(route);
                if (byCell.TryGetValue((ways.MapId, route.SourceCellId), out var onCell) && ReferenceEquals(onCell, route))
                    byCell.Remove((ways.MapId, route.SourceCellId));
                taken++;
            }
            if (taken > 0) Console.WriteLine($"[Teleport] {taken} statue route(s) left to their named ways.");
        }

        /// <summary>
        /// Ways an engine system answers itself keep their own declaration: the dimensions' portals
        /// back, with stay and leave from the Travelers' Tower (TravelersTower.WaysBack), and the
        /// door, grate and stairs of Gargandias's temple (GargandiasHandler.Ways, by cell). The 3.8
        /// client's graph also links some of them as plain passages (131596288/539188,
        /// 134351108/539191, 237240320/539273, 237241344/539272); such a route goes, as the statues'.
        /// A passage written by hand in teleports.json stays: 1595's on the Xelorium portal back
        /// (145100034/539196) is declared with the tower's own type and is part of the quest.
        /// </summary>
        private static void LeaveTheirWaysToTheTowerAndTheTemple(Dictionary<(long, int), InteractiveTeleport> byElement,
                                                                 Dictionary<long, List<InteractiveTeleport>> byMap,
                                                                 Dictionary<(long, int), InteractiveTeleport> byCell)
        {
            var owned = TravelersTower.WaysBack.ToHashSet();
            var temple = Handlers.GargandiasHandler.Ways().ToHashSet();
            var taken = byElement.Values
                .Where(route => route.NpcId == 0 && route.Confidence != "authored" &&
                                (owned.Contains((route.SourceMapId, route.ElementId)) ||
                                 temple.Contains((route.SourceMapId, route.SourceCellId))))
                .ToList();
            foreach (var route in taken)
            {
                byElement.Remove((route.SourceMapId, route.ElementId));
                if (byMap.TryGetValue(route.SourceMapId, out var list)) list.Remove(route);
                if (byCell.TryGetValue((route.SourceMapId, route.SourceCellId), out var onCell) && ReferenceEquals(onCell, route))
                    byCell.Remove((route.SourceMapId, route.SourceCellId));
            }
            if (taken.Count > 0)
                Console.WriteLine($"[Teleport] {taken.Count} route(s) of the dimensions' portals back and Gargandias's temple left to their own ways.");
        }

        /// <summary>
        /// An element that a system of the server has declared -- a paddock's gate, the Travelers' Tower, a
        /// workshop -- is that system's: the plain passage the client's graph gives it goes. One written by
        /// hand in teleports.json stays, beside what the system offers.
        /// </summary>
        internal static void LeaveToTheirSystems(Func<InteractiveTeleport, bool> declared)
        {
            var taken = _byElement.Values.Where(r => r.NpcId == 0 && r.Confidence != "authored" && declared(r)).ToList();
            if (taken.Count == 0) return;
            var gone = taken.ToHashSet();
            _byElement = _byElement.Where(x => !gone.Contains(x.Value)).ToDictionary(x => x.Key, x => x.Value);
            _byCell = _byCell.Where(x => !gone.Contains(x.Value)).ToDictionary(x => x.Key, x => x.Value);
            _byMap = _byMap.ToDictionary(x => x.Key, x => (IReadOnlyList<InteractiveTeleport>)x.Value.Where(r => !gone.Contains(r)).ToList());
            Console.WriteLine($"[Teleport] {taken.Count} route(s) of the client left to the system that declares their element.");
        }

        public static bool TryGet(long mapId, int elementId, out InteractiveTeleport route)
            => _byElement.TryGetValue((mapId, elementId), out route!);

        public static bool TryGetNpcPassage(long mapId, int routeId, int npcId, out InteractiveTeleport route)
            => TryGet(mapId, routeId, out route) && npcId > 0 && route.NpcId == npcId;

        public static bool TryGetCellTrigger(long mapId, int cellId, out InteractiveTeleport route)
            => _byCell.TryGetValue((mapId, cellId), out route!);

        public static IReadOnlyList<InteractiveTeleport> On(long mapId)
            => _byMap.TryGetValue(mapId, out var routes)
                ? routes
                : Array.Empty<InteractiveTeleport>();

        /// <summary>The passages somebody opens by being asked, everywhere.</summary>
        internal static IEnumerable<InteractiveTeleport> OfNpcs()
            => _byMap.Values.SelectMany(routes => routes).Where(route => route.NpcId != 0);

        /// <summary>The floor's own passages of a map, which hang from a cell and from no element.</summary>
        internal static IReadOnlyList<InteractiveTeleport> FloorPassagesOn(long mapId)
            => _floorByMap.TryGetValue(mapId, out var routes) ? routes : Array.Empty<InteractiveTeleport>();

        /// <summary>What the passages ask for, each criterion once.</summary>
        internal static IEnumerable<string> Criteria()
        {
            var asked = new HashSet<string>();
            foreach (var first in _byElement.Values.Concat(_byCell.Values))
                for (var route = first; route != null; route = route.Otherwise)
                {
                    if (route.Criterion.Length > 0) asked.Add(route.Criterion);
                    if (route.InsteadWhen.Length > 0) asked.Add(route.InsteadWhen);
                }
            return asked;
        }

        /// <summary>
        /// The passages of the client's world graph that can be taken in this world. The graph gives no arrival cell:
        /// the importer works out a likely one. Each keeps the criterion the client writes («(Qa=1938|Qf=1938)»),
        /// which TeleportHandler and the floor trigger judge, as they do an authored passage's.
        /// </summary>
        private static List<InteractiveTeleport> OfTheClient()
        {
            var taken = new List<InteractiveTeleport>();
            string path = Paths.TeleportsJson;
            if (!File.Exists(path))
            {
                Console.WriteLine($"[Teleport] {Path.GetFileName(path)} is missing: only the passages written by hand lead anywhere.");
                return taken;
            }
            var elements = new Dictionary<(long, int), InteractiveTeleport>();
            var cells = new HashSet<(long, int)>();
            var refused = new SortedDictionary<string, int>();
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            foreach (var entry in document.RootElement.GetProperty("routes").EnumerateArray())
            {
                if (!entry.GetProperty("enabled").GetBoolean()) continue;
                var route = Read(entry);
                if (IsHouse(route.SourceMapId, route.ElementId)) continue;
                var errors = Validate(route);
                // An element's further rows, each with its criterion: the first that holds leads.
                if (errors.Count == 0 && elements.TryGetValue((route.SourceMapId, route.ElementId), out var last))
                {
                    last.Otherwise = route;
                    elements[(route.SourceMapId, route.ElementId)] = route;
                    continue;
                }
                if (errors.Count == 0 && !cells.Add((route.SourceMapId, route.SourceCellId))) errors.Add("the cell has a passage already");
                if (errors.Count == 0)
                {
                    taken.Add(route);
                    elements[(route.SourceMapId, route.ElementId)] = route;
                }
                else refused[errors[0]] = refused.GetValueOrDefault(errors[0]) + 1;
            }
            Console.WriteLine($"[Teleport] {taken.Count} passages of the client's world graph" +
                              (refused.Count == 0 ? "." : $"; left out: {string.Join(", ", refused.Select(r => $"{r.Value} {r.Key}"))}."));
            return taken;
        }

        private static InteractiveTeleport Read(JsonElement entry)
        {
            long sourceMapId = entry.GetProperty("sourceMapId").GetInt64();
            long destinationMapId = entry.GetProperty("destinationMapId").GetInt64();
            return new InteractiveTeleport
            {
                SourceMapId = sourceMapId,
                ElementId = entry.GetProperty("elementId").GetInt32(),
                SourceCellId = entry.GetProperty("sourceCellId").GetInt32(),
                GfxId = entry.GetProperty("gfxId").GetInt32(),
                // Part of the element's identity for the client: with another, it does not attach the way out to its drawing.
                InteractiveType = ReadInteractiveType(entry),
                SkillId = entry.GetProperty("skillId").GetInt32(),
                DestinationMapId = destinationMapId,
                DestinationCellId = entry.GetProperty("destinationCellId").GetInt32(),
                SourceVersion = entry.TryGetProperty("sourceVersion", out var source) ? source.GetString() ?? "" : "",
                Confidence = entry.TryGetProperty("confidence", out var confidence) ? confidence.GetString() ?? "" : "",
                Criterion = ReadCriterion(entry)
            };
        }

        /// <summary>
        /// A catalogue row's criterion, as written; empty when it has none. The world graph gives
        /// one to a transition only some players may take -- a quest's passage to whoever is at its
        /// step («(Qa=608|Qf=608)»), a door to whoever holds its item («PO&gt;9935,0») --, and
        /// leaving it out opened those to everybody.
        /// </summary>
        internal static string ReadCriterion(JsonElement entry)
            => entry.TryGetProperty("criterion", out var criterion) && criterion.ValueKind == JsonValueKind.String
                ? (criterion.GetString() ?? "").Trim()
                : "";

        internal static int ReadInteractiveType(JsonElement entry)
        {
            if (!entry.TryGetProperty("interactiveType", out var type) ||
                type.ValueKind != JsonValueKind.Number || !type.TryGetInt32(out int measured))
            {
                return GenericTeleportType;
            }
            return measured;
        }

        private static List<string> Validate(InteractiveTeleport route)
        {
            var errors = new List<string>();
            if (route.SourceMapId <= 0 || route.DestinationMapId <= 0) errors.Add("invalid-map");
            if (route.ElementId <= 0) errors.Add("invalid-element");
            if (route.DestinationCellId < 0 || route.DestinationCellId > 559) errors.Add("invalid-cell");
            // -1 is a type too: on the wire it becomes ulong.MaxValue.
            if (route.InteractiveType < -1) errors.Add("invalid-type");
            if (route.SkillId != UseSkill && route.SkillId != ExitSkill) errors.Add("unexpected-skill");
            if (IsReservedInteractive(route.SourceMapId, route.ElementId))
                errors.Add("reserved-interactive");

            var element = Interactives.ByElementId(route.SourceMapId, route.ElementId);
            if (element.Id == 0) errors.Add("missing-source-element");
            else
            {
                if (element.Cell != route.SourceCellId) errors.Add("source-cell-mismatch");
                if (element.Gfx != route.GfxId) errors.Add("gfx-mismatch");
            }
            if (MapManager.GetMapInfo(route.DestinationMapId) == null) errors.Add("missing-destination-map");
            return errors;
        }

        private static bool IsHouse(long mapId, int elementId)
        {
            if (Houses.TryGetDoor(mapId, elementId, out _)) return true;
            return Houses.TryGetExit(mapId, out var exit) && exit.ElementId == elementId;
        }

        /// <summary>
        /// An entry of the graph may really be a zaap, a zaapi or some
        /// other element whose real protocol we already know. Those stay in their manager, which
        /// knows how to do it right; only the generic passages come in here.
        /// </summary>
        private static bool IsReservedInteractive(long mapId, int elementId)
        {
            if (IsHouse(mapId, elementId)) return true;
            foreach (var element in Interactives.ZaapElements(mapId))
                if (element.Id == elementId) return true;
            if (Merkasako.ChestOf(mapId).Id == elementId) return true;
            if (Lottery.Of(mapId).Id == elementId) return true;
            foreach (var element in Zaapis.ElementsOn(mapId))
                if (element.Id == elementId) return true;
            foreach (var element in Bins.On(mapId))
                if (element.Id == elementId) return true;
            // The Temple of Alliances' door: 3.6 offers it with skill 184 and only to whoever carries
            // the gem. As a plain passage, its cell
            // would also let anybody walk in without the gem.
            if (mapId == Handlers.AllianceHandler.TempleMap && elementId == Handlers.AllianceHandler.TempleDoor)
                return true;
            // The localization room's models: 3.6 launches a legendary hunt with them («Localizar
            // una fisura»): they are no plain passage.
            if (mapId == TravelersTower.FissureRoom && TravelersTower.ModelOf(elementId) != null)
                return true;
            return false;
        }

        private static void Load()
        {
            var byElement = new Dictionary<(long, int), InteractiveTeleport>();
            var byMap = new Dictionary<long, List<InteractiveTeleport>>();
            var byCell = new Dictionary<(long, int), InteractiveTeleport>();
            foreach (var route in OfTheClient())
            {
                byElement.Add((route.SourceMapId, route.ElementId), route);
                byCell.Add((route.SourceMapId, route.SourceCellId), route);
                if (!byMap.TryGetValue(route.SourceMapId, out var list))
                    byMap.Add(route.SourceMapId, list = new List<InteractiveTeleport>());
                list.Add(route);
            }

            AplicarLosNuestros(byElement, byMap, byCell);
            AddRaidPassages(byElement, byMap, byCell);
            AddFloorPassages(byCell);
            LeaveTheTempleToToday(byElement, byMap, byCell);
            LeaveTheStatuesToTheirWays(byElement, byMap, byCell);
            LeaveTheirWaysToTheTowerAndTheTemple(byElement, byMap, byCell);

            // An authored passage may be a house's door too.
            foreach (var route in byElement.Values.Where(r => IsHouse(r.SourceMapId, r.ElementId)).ToArray())
            {
                byElement.Remove((route.SourceMapId, route.ElementId));
                if (byMap.TryGetValue(route.SourceMapId, out var routes)) routes.Remove(route);
                if (byCell.TryGetValue((route.SourceMapId, route.SourceCellId), out var onCell)
                    && ReferenceEquals(onCell, route)) byCell.Remove((route.SourceMapId, route.SourceCellId));
                Console.WriteLine($"[Teleport] {route.SourceMapId}/{route.ElementId} left to the house handler.");
            }

            _byElement = byElement;
            _byMap = byMap.ToDictionary(x => x.Key, x => (IReadOnlyList<InteractiveTeleport>)x.Value);
            _byCell = byCell;
            _floorByMap = byCell.Values.Where(route => route.SourceVersion == "floor").GroupBy(route => route.SourceMapId)
                .ToDictionary(group => group.Key, group => group.ToArray());
        }

        /// <summary>
        /// The passages a person has decided, on top of the client's.
        /// </summary>
        /// <remarks>
        /// It is replaced per element, not added: an element is a door and a door leads to one
        /// place. And if our version changes the origin cell, the old entry has to be removed
        /// from the per-cell index or two routes remain for the same cell and the start blows up,
        /// which is exactly what the exception above checks.
        /// </remarks>
        private static void AplicarLosNuestros(Dictionary<(long, int), InteractiveTeleport> byElement,
                                               Dictionary<long, List<InteractiveTeleport>> byMap,
                                               Dictionary<(long, int), InteractiveTeleport> byCell)
        {
            var nuestros = TeleportContent.Load(Paths.ContentFile(TeleportContent.AuthoredFile),
                                                mensaje => Console.WriteLine("[Teleports] " + mensaje));

            int puestos = 0;
            int quitados = 0;

            void Descolgar(long mapa, int elemento)
            {
                if (!byElement.TryGetValue((mapa, elemento), out var vieja)) return;

                byElement.Remove((mapa, elemento));
                if (byMap.TryGetValue(mapa, out var lista)) lista.RemoveAll(r => r.ElementId == elemento);

                // Only if the cell still points to THIS route: two elements can share a
                // cell and deleting blindly would wipe out the other's.
                if (byCell.TryGetValue((mapa, vieja.SourceCellId), out var enLaCasilla) &&
                    ReferenceEquals(enLaCasilla, vieja))
                {
                    byCell.Remove((mapa, vieja.SourceCellId));
                }
            }

            foreach (var key in nuestros.ErasedKeys)
            {
                Descolgar(key.SourceMapId, (int)key.ElementId);
                quitados++;
            }

            static InteractiveTeleport Route(Passage passage) => new()
            {
                SourceMapId = passage.SourceMapId,
                ElementId = (int)passage.ElementId,
                NpcId = passage.NpcId,
                SourceCellId = passage.SourceCell,
                GfxId = passage.GfxId,
                InteractiveType = passage.InteractiveType,
                SkillId = passage.SkillId,
                MarkerSkills = passage.MarkerSkills,
                DestinationMapId = passage.DestinationMapId,
                DestinationCellId = passage.DestinationCell,
                AllowBorderLanding = passage.AllowBorderLanding,
                Criterion = passage.Criterion ?? "",
                InsteadMapId = passage.InsteadMapId,
                InsteadCellId = passage.InsteadCell,
                InsteadWhen = passage.InsteadWhen ?? "",
                Refusal = passage.Refusal,
                RefusalType = passage.RefusalType,
                SourceVersion = "Vulbis Studio",
                Confidence = "authored",
            };

            // A row of another client version: a map, the NPC or the element it names is not in this world
            // (the Source of client 3.8 on a 3.6 base). It is left out, and all of them named in one line;
            // an element's other rows still lead. Nothing read at all (a base without maps, templates or
            // elements) judges nothing.
            var templates = NpcTemplateIds(nuestros.Rows.Any(r => r.Value.Value.NpcId != 0));
            var absent = new List<string>();
            bool InThisWorld(Passage passage)
            {
                var maps = MapManager.Maps;
                bool Here(long map) => map == 0 || maps.Count == 0 || maps.ContainsKey(map);
                bool present = Here(passage.SourceMapId) && Here(passage.DestinationMapId) && Here(passage.InsteadMapId) &&
                               (passage.NpcId == 0 || templates.Count == 0 || templates.Contains(passage.NpcId)) &&
                               (passage.NpcId != 0 || Interactives.ElementsOf(passage.SourceMapId).Count == 0 ||
                                Interactives.ElementsOf(passage.SourceMapId).Any(e => e.Id == passage.ElementId));
                if (!present) absent.Add($"{passage.SourceMapId}/{passage.ElementId}->{passage.DestinationMapId}");
                return present;
            }

            foreach (var fila in nuestros.Rows)
            {
                var filas = new[] { fila.Value.Value }.Concat(fila.Value.Value.Alternatives ?? Array.Empty<Passage>())
                    .Where(InThisWorld).ToList();
                if (filas.Count == 0) continue;
                var passage = filas[0];
                int elemento = (int)passage.ElementId;

                var ruta = Route(passage);

                // The element's further rows, each with its criterion: the first that holds leads.
                var cola = ruta;
                foreach (var otra in filas.Skip(1))
                {
                    cola.Otherwise = Route(otra);
                    cola = cola.Otherwise;
                }

                Descolgar(ruta.SourceMapId, elemento);
                byElement[(ruta.SourceMapId, ruta.ElementId)] = ruta;

                if (!byMap.TryGetValue(ruta.SourceMapId, out var lista))
                {
                    byMap.Add(ruta.SourceMapId, lista = new List<InteractiveTeleport>());
                }

                lista.Add(ruta);

                // Another element on the same cell is left without its per-cell shortcut, and that is
                // right: the one that rules is the one decided by hand.
                // An actor's cell can be unwalkable: Incarnam's portal stands on 430. Only its
                // dialogue may take the passage; it is neither an iwo target nor a floor trigger.
                if (ruta.NpcId == 0) byCell[(ruta.SourceMapId, ruta.SourceCellId)] = ruta;
                puestos++;
            }

            if (puestos > 0 || quitados > 0)
            {
                Console.WriteLine($"[Teleports] {puestos} passage(s) placed by hand and {quitados} removed, " +
                                  "from content/interactives/teleports.json.");
            }
            if (absent.Count > 0)
            {
                Console.WriteLine($"[Teleports] {absent.Count} passage(s) left out, a map, NPC or element of theirs " +
                                  $"is not in this world: {string.Join(", ", absent)}.");
            }
        }

        /// <summary>
        /// The NPC templates of this world, when some passage is an NPC's; none if not needed or if the
        /// table cannot be read (a test base without it), and then no NPC is judged absent.
        /// </summary>
        private static HashSet<long> NpcTemplateIds(bool needed)
        {
            var ids = new HashSet<long>();
            if (!needed) return ids;
            try
            {
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT Id FROM NpcTemplates;";
                using var reader = command.ExecuteReader();
                while (reader.Read()) ids.Add(reader.GetInt64(0));
            }
            catch (SqliteException ex)
            {
                Console.WriteLine($"[Teleports] The NPC templates could not be read: {ex.Message}");
                ids.Clear();
            }
            return ids;
        }

        /// <summary>
        /// The guild raids' lifts and floor passages, read off the client's maps (GuildRaidPassages):
        /// the world's data has no route between those floors. A route the data already has wins.
        /// </summary>
        private static void AddRaidPassages(Dictionary<(long, int), InteractiveTeleport> byElement,
                                            Dictionary<long, List<InteractiveTeleport>> byMap,
                                            Dictionary<(long, int), InteractiveTeleport> byCell)
        {
            int added = 0;
            foreach (var route in GuildRaidPassages.Derive())
            {
                if (byElement.ContainsKey((route.SourceMapId, route.ElementId))) continue;
                if (MapManager.GetMapInfo(route.DestinationMapId) == null) continue;
                byElement[(route.SourceMapId, route.ElementId)] = route;
                if (!byMap.TryGetValue(route.SourceMapId, out var list))
                    byMap.Add(route.SourceMapId, list = new List<InteractiveTeleport>());
                list.Add(route);
                byCell.TryAdd((route.SourceMapId, route.SourceCellId), route);
                added++;
            }
            if (added > 0) Console.WriteLine($"[Teleports] {added} guild raid lift(s) and passage(s) between floors.");
        }

        /// <summary>
        /// The floor passages (<see cref="FloorPassages"/>): cells that move whoever stops on
        /// them, with no element.
        /// </summary>
        /// <remarks>
        /// Only in the index by cell, which is what WorldMoveHandler asks when a walk ends; not by
        /// element nor by map, so nothing is declared to the client for them. A cell that already
        /// has an element's passage keeps it: the element is what the map shows. And one leading to
        /// a map the world does not have is left out, as Validate leaves out an element's.
        /// </remarks>
        private static void AddFloorPassages(Dictionary<(long, int), InteractiveTeleport> byCell)
        {
            Action<string> report = message => Console.WriteLine("[Teleports] " + message);
            string authoredFile = Paths.ContentFile(FloorPassages.AuthoredFile);
            int authored = AddFloorPassages(byCell, FloorPassages.Load(authoredFile, report),
                                            "authored", loud: true);
            // Then the graph's, the dungeons' and caves' stairs and holes: an authored one or an
            // element's passage on the same cell wins, and the cells the authored file removes --
            // a place rebuilt since -- keep none.
            var removed = FloorPassages.LoadRemoved(authoredFile, report);
            var fromGraph = FloorPassages.Load(Paths.FloorPassagesJson, report)
                                         .Where(p => !removed.Contains((p.SourceMapId, p.SourceCell)))
                                         .ToList();
            int graph = AddFloorPassages(byCell, fromGraph, "graph", loud: false);

            if (authored + graph > 0)
                Console.WriteLine($"[Teleports] {authored} floor passage(s) from content/interactives/floor_passages.json, " +
                                  $"{graph} from the client's world graph.");
        }

        private static int AddFloorPassages(Dictionary<(long, int), InteractiveTeleport> byCell,
                                            IReadOnlyList<FloorPassage> passages, string confidence, bool loud)
        {
            int added = 0;
            foreach (var floor in passages)
            {
                byCell.TryGetValue((floor.SourceMapId, floor.SourceCell), out var there);
                // Floor passages that each ask for a criterion share the cell: the first one that
                // holds leads. An element's passage, or one open to anybody, keeps the cell.
                bool chained = there != null && there.SourceVersion == "floor" &&
                               there.Criterion.Length > 0 && !string.IsNullOrEmpty(floor.Criterion);
                if (there != null && !chained)
                {
                    if (loud) Console.WriteLine($"[Teleports] Floor passage {floor}: the cell has an element's passage already; left out.");
                    continue;
                }
                if (MapManager.GetMapInfo(floor.DestinationMapId) == null)
                {
                    if (loud) Console.WriteLine($"[Teleports] Floor passage {floor}: the world has no map {floor.DestinationMapId}; left out.");
                    continue;
                }

                var route = new InteractiveTeleport
                {
                    SourceMapId = floor.SourceMapId,
                    SourceCellId = floor.SourceCell,
                    DestinationMapId = floor.DestinationMapId,
                    DestinationCellId = floor.DestinationCell,
                    SourceVersion = "floor",
                    Confidence = confidence,
                    Criterion = floor.Criterion ?? "",
                };
                if (chained)
                {
                    var last = there!;
                    while (last.Otherwise != null) last = last.Otherwise;
                    last.Otherwise = route;
                }
                else
                {
                    byCell[(floor.SourceMapId, floor.SourceCell)] = route;
                }
                added++;
            }
            return added;
        }
    }
}
