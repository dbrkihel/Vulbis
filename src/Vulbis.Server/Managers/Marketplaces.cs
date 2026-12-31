using Vulbis.Launcher;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Vulbis.Server.Managers
{
    /// <summary>
    /// The marketplaces of the world: the seven kinds, what each one takes and on what terms, and
    /// the counter that opens each one, city by city.
    /// </summary>
    /// <remarks>
    /// ─── One marketplace per kind, for the whole world ────────────────────────────────────
    ///
    /// The client's AuctionHousesDataRoot has seven rows, 1261 to 1267, one per kind, and the
    /// real server sends that id in the f4 of every kdw: 1262 opening the equipment counter of
    /// Bonta, 1264 the runes', 1265 the creatures', 1266 the souls', 1267 the cosmetics'. There is
    /// no id per city to tell Bonta's equipment from Astrub's, so the listings are SHARED: what is
    /// put on sale at one counter of a kind is on sale at every counter of that kind.
    ///
    /// ─── Where it comes from ──────────────────────────────────────────────────────────────
    ///
    /// imported/marketplaces.json, which the importer makes from the client's auction houses, item types
    /// and hints: the hints name the marketplaces of each city and their maps, and the counter is the
    /// drawing found at those maps and nowhere else. The terms of sale are the server's, below.
    /// </remarks>
    public static class Marketplaces
    {
        /// <summary>One marketplace, as its kdw describes it.</summary>
        public sealed class House
        {
            /// <summary>The id of AuctionHousesDataRoot, and the kdw's f4.</summary>
            public int Id { get; init; }

            /// <summary>The interactive type its counters are declared with in the jss (f6).</summary>
            public int InteractiveType { get; init; }

            public string Name { get; init; } = "";

            /// <summary>The lot sizes on sale, in the order prices travel: 1, 10, 100, 1000.</summary>
            public IReadOnlyList<int> Lots { get; init; } = Array.Empty<int>();

            /// <summary>The item types it takes, in the kdw's order.</summary>
            public IReadOnlyList<int> ItemTypes { get; init; } = Array.Empty<int>();

            /// <summary>Who keeps it, on the wire (kdw f1): nobody, a counter being no NPC.</summary>
            public int NpcContextualId => -1;

            /// <summary>The highest item level taken (kdw f2).</summary>
            public int MaxItemLevel => 200;

            /// <summary>How many lots an account may have on sale here (kdw f3).</summary>
            public int MaxListings => 708;

            /// <summary>The percentage of the price paid to put a lot on sale (kdw f5).</summary>
            public float TaxPercentage => 2;

            /// <summary>Four weeks on sale (kdw f6).</summary>
            public int HoursOnSale => 672;

            /// <summary>The percentage paid to change a price (kdw f7).</summary>
            public float TaxModificationPercentage => Vulbis.Launcher.GameVersion.Compiled.MarketModificationTax ?? 1;

            private HashSet<int>? _types;

            public bool Accepts(int itemType) => (_types ??= new HashSet<int>(ItemTypes)).Contains(itemType);

            /// <summary>The index of a lot size in the price lists, or -1 when it is not one.</summary>
            public int LotIndex(int quantity)
            {
                for (int i = 0; i < Lots.Count; i++) if (Lots[i] == quantity) return i;
                return -1;
            }

            /// <summary>
            /// The tax to put a lot on sale, as the client works it out to show it
            /// (AuctionHouseSell.UpdateTax): the price times the percentage over a hundred, in
            /// single precision, rounded to the nearest with halves to even, and never under 1 --
            /// nothing at all when the percentage is 0. 999 kamas cost 20 in the equipment capture,
            /// the one measurement, which this matches.
            /// </summary>
            public long Tax(long price) => TaxAt(price, TaxPercentage);

            /// <summary>
            /// The tax to change the price of a lot on sale, the same window's other branch: the
            /// whole tax on what it goes up by, the modification percentage (kdw f7, 1.0) on the
            /// new price when it stays or goes down.
            /// </summary>
            public long ModificationTax(long oldPrice, long newPrice)
                => oldPrice < newPrice ? TaxAt(newPrice - oldPrice, TaxPercentage) : TaxAt(newPrice, TaxModificationPercentage);

            private static long TaxAt(long price, float percentage)
            {
                if (percentage == 0f || price <= 0) return 0;
                float share = (float)price * percentage / 100f;
                return (long)Math.Max(Math.Round((double)share, MidpointRounding.ToEven), 1.0);
            }

            public TimeSpan OnSale => TimeSpan.FromHours(HoursOnSale);
        }

        /// <summary>The seven marketplaces with their item types, and which one each counter opens.</summary>
        public const string DataFile = "marketplaces.json";

        private static readonly Dictionary<int, House> _houses = new Dictionary<int, House>();
        /// <summary>The marketplace of each counter, by its element.</summary>
        private static readonly Dictionary<int, int> _counters = new Dictionary<int, int>();

        /// <summary>
        /// The skill every counter is declared and used with: «Consult».
        /// </summary>
        public static int Skill { get; private set; }

        public static IReadOnlyCollection<House> All => _houses.Values;

        public static void Initialize()
        {
            _houses.Clear();
            _counters.Clear();
            Skill = 0;

            string path = Paths.Resolve(DataFile);
            if (!File.Exists(path))
            {
                Console.WriteLine($"[Marketplaces] {Path.GetFileName(path)} is missing; no marketplace " +
                                  "can be opened.");
                return;
            }

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                var root = doc.RootElement;
                Skill = root.GetProperty("skill").GetInt32();

                foreach (var entry in root.GetProperty("marketplaces").EnumerateObject())
                {
                    if (!int.TryParse(entry.Name, out int id)) continue;
                    var v = entry.Value;
                    _houses[id] = new House
                    {
                        Id = id,
                        InteractiveType = v.GetProperty("type").GetInt32(),
                        Name = v.GetProperty("name").GetString() ?? "",
                        Lots = Ints(v.GetProperty("lots")),
                        ItemTypes = Ints(v.GetProperty("itemTypes")),
                    };
                }

                foreach (var entry in root.GetProperty("counters").EnumerateObject())
                {
                    if (!int.TryParse(entry.Name, out int element)) continue;
                    int house = entry.Value.GetInt32();
                    if (_houses.ContainsKey(house)) _counters[element] = house;
                }

                Console.WriteLine($"[Marketplaces] {_houses.Count} marketplaces, {_counters.Count} counters.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Marketplaces] Could not read {Path.GetFileName(path)}: {ex.Message}");
            }
        }

        private static IReadOnlyList<int> Ints(JsonElement array)
        {
            var list = new List<int>();
            foreach (var n in array.EnumerateArray()) list.Add(n.GetInt32());
            return list;
        }

        public static bool TryGet(int houseId, out House house) => _houses.TryGetValue(houseId, out house!);

        /// <summary>How many counters open a marketplace, all cities together.</summary>
        public static int CountersOf(int houseId) => _counters.Values.Count(house => house == houseId);

        /// <summary>The marketplace a counter opens, by its element.</summary>
        public static bool TryGetByElement(int elementId, out House house)
        {
            house = null!;
            return _counters.TryGetValue(elementId, out int id) && _houses.TryGetValue(id, out house!);
        }

        /// <summary>The counters standing on a map, with the element each one is.</summary>
        /// <remarks>
        /// By element and not by graphic: Brakmar's five counters share one graphic and each opens
        /// another marketplace. An element seen from two maps -- 522691 stands on the border of
        /// 212600837 and 212600325 -- is a counter on both, as the real jss declares it on both.
        /// </remarks>
        public static IEnumerable<(Interactives.Element Element, House House)> On(long mapId)
        {
            foreach (var element in Interactives.ElementsOf(mapId))
            {
                if (TryGetByElement(element.Id, out var house)) yield return (element, house);
            }
        }
    }
}
