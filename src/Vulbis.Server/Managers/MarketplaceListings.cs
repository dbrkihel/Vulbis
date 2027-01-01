using System;
using System.Collections.Generic;
using System.Linq;
using Vulbis.Server.Network;
using Vulbis.Server.Handlers;
using Vulbis.Server.Mods;
using Vulbis.ServerMods;
using ItemEffect = Vulbis.Server.Managers.Equipment.ItemEffect;

namespace Vulbis.Server.Managers
{
    /// <summary>
    /// What is on sale in the marketplaces: every lot, who sells it, and the offers buyers see.
    /// Shared by every session and every counter of a kind (see <see cref="Marketplaces"/>).
    /// </summary>
    /// <remarks>
    /// ─── Listings and offers ──────────────────────────────────────────────────────────────
    ///
    /// A LISTING is one lot one seller put on sale: an item with its effects, a lot size, a
    /// price. The seller sees it by its own id, the f1 of kes's item: 3,386,955 for the ring
    /// of the equipment capture, whose uid in the bag had been 536,837,845.
    ///
    /// An OFFER is what the buyer sees: every listing of one item with the SAME effects, and
    /// for each lot size the cheapest of them. The runes capture shows it lot by lot: offer
    /// 6473 of rune 1523 at [198, 2150, 21760, 217979], a lot of 1 bought for 198, and the kgp
    /// that follows says [199, 2150, 21760, 217979] -- the next lot of 1 was 199, under the
    /// same offer id. An item with other effects is another offer: the equipment capture's
    /// ring 853 has three, 3316, 147239 and 3315, one per roll.
    ///
    /// Offer ids are this process's own, handed out as offers appear. Nothing persists them
    /// and nothing needs to: a client only holds one between a kbt and the kbm it answers.
    ///
    /// ─── Persistence ──────────────────────────────────────────────────────────────────────
    ///
    /// MarketplaceListings and MarketplaceSales in world.db, created at start. A lot leaves the
    /// seller's inventory when it goes on sale, so its row here is the only place it exists
    /// until someone buys it, its seller takes it back or its time runs out.
    ///
    /// MarketplaceHistory is the seller's side of it: every lot of an account that was sold or
    /// that came back unsold, for the client's sales history window (see <see cref="HistoryOf"/>).
    /// MarketplaceSales stays the buyers' side, the one average prices are read from.
    /// </remarks>
    public static class MarketplaceListings
    {
        public sealed class Listing
        {
            public int Id { get; init; }
            public int House { get; init; }
            public long SellerCharacterId { get; init; }
            public long SellerAccountId { get; init; }
            public int Gid { get; init; }
            public int ItemType { get; init; }

            /// <summary>The lot size: 1, 10, 100 or 1000 of the item.</summary>
            public int Quantity { get; init; }

            /// <summary>The effects as CharacterItems stores them.</summary>
            public string Effects { get; init; } = "";

            /// <summary>The price of the whole lot.</summary>
            public long Price { get; init; }

            public DateTime ListedUtc { get; init; }
            public DateTime ExpiresUtc { get; init; }

            /// <summary>
            /// The seconds it has left on sale, rounded up: a lot just put on sale has the whole
            /// 2,419,200 of E's kes, not one less for the milliseconds since.
            /// </summary>
            public long SecondsLeft(DateTime nowUtc)
                => Math.Max(0, (long)Math.Ceiling((ExpiresUtc - nowUtc).TotalSeconds));
        }

        /// <summary>An offer as a buyer sees it at one moment: what a kbt, kgp or kfi carries.</summary>
        public sealed class OfferView
        {
            public int Id { get; init; }
            public int Gid { get; init; }
            public int ItemType { get; init; }
            public IReadOnlyList<ItemEffect> Effects { get; init; } = Array.Empty<ItemEffect>();

            /// <summary>The cheapest lot of each size, in the marketplace's lot order; 0 for none.</summary>
            public IReadOnlyList<long> Prices { get; init; } = Array.Empty<long>();

            /// <summary>No listing left: the offer is gone.</summary>
            public bool Gone { get; init; }
        }

        /// <summary>
        /// One line of a seller's sales history: a lot sold, or come back unsold, and when. What
        /// a laq of the client's las carries.
        /// </summary>
        public sealed class HistoryEntry
        {
            public int House { get; init; }
            public int Gid { get; init; }
            public int Quantity { get; init; }
            public string Effects { get; init; } = "";

            /// <summary>What the lot was on sale for: the kamas of a sale.</summary>
            public long Kamas { get; init; }

            public bool Sold { get; init; }
            public DateTime AtUtc { get; init; }
        }

        /// <summary>How far back a history goes when it is sent. INFERRED: no capture has one.</summary>
        public static readonly TimeSpan HistoryDepth = TimeSpan.FromDays(30);

        /// <summary>The most lines a history is sent with, the newest. INFERRED as well.</summary>
        public const int HistoryLimit = 1000;

        private sealed class Offer
        {
            public int Id { get; init; }
            public int House { get; init; }
            public int Gid { get; init; }
            public int ItemType { get; init; }
            public string EffectsKey { get; init; } = "";
            public IReadOnlyList<ItemEffect> Effects { get; init; } = Array.Empty<ItemEffect>();
            public List<Listing> Listings { get; } = new List<Listing>();
        }

        private static readonly object Gate = new object();
        private static readonly Dictionary<int, Listing> _listings = new Dictionary<int, Listing>();
        private static readonly Dictionary<(int House, int Gid, string Effects), Offer> _offers =
            new Dictionary<(int, int, string), Offer>();
        private static readonly Dictionary<int, Offer> _offersById = new Dictionary<int, Offer>();

        /// <summary>The offers of each item, the oldest first: what everybody who looks at a price asks for.</summary>
        private static readonly Dictionary<(int House, int Gid), List<Offer>> _offersOfItem = new();
        private static readonly Dictionary<int, int> _offerOfListing = new Dictionary<int, int>();

        /// <summary>The lots of each account and of each house, and the first moment one of them can run out.</summary>
        private static readonly Dictionary<long, Dictionary<int, Listing>> _ofAccount = new();
        private static readonly Dictionary<int, Dictionary<int, Listing>> _inHouse = new();
        private static DateTime _firstToExpire = DateTime.MaxValue;
        private static int _lastOffer;
        private static bool _loaded;
        private static bool _schema;

        /// <summary>Creates the tables and reads what is on sale. At start, and again for tests.</summary>
        public static void Initialize()
        {
            lock (Gate)
            {
                _loaded = false;
                Load();
            }
            Console.WriteLine($"[Marketplaces] {_listings.Count} lot(s) on sale in {_offersById.Count} offer(s).");
        }

        private static void Load()
        {
            if (_loaded) return;
            _listings.Clear();
            _ofAccount.Clear();
            _inHouse.Clear();
            _firstToExpire = DateTime.MaxValue;
            _offers.Clear();
            _offersById.Clear();
            _offersOfItem.Clear();
            _offerOfListing.Clear();
            try
            {
                using var connection = Open();
                using var command = connection.CreateCommand();
                command.CommandText =
                    "SELECT Id, House, SellerCharacterId, SellerAccountId, Gid, ItemType, Quantity, " +
                    "Effects, Price, ListedAt, ExpiresAt FROM MarketplaceListings ORDER BY Id;";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    var listing = new Listing
                    {
                        Id = reader.GetInt32(0),
                        House = reader.GetInt32(1),
                        SellerCharacterId = reader.GetInt64(2),
                        SellerAccountId = reader.GetInt64(3),
                        Gid = reader.GetInt32(4),
                        ItemType = reader.GetInt32(5),
                        Quantity = reader.GetInt32(6),
                        Effects = reader.IsDBNull(7) ? "" : reader.GetString(7),
                        Price = reader.GetInt64(8),
                        ListedUtc = DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(9)).UtcDateTime,
                        ExpiresUtc = DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(10)).UtcDateTime,
                    };
                    Index(listing);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Marketplaces] Could not read the listings: {ex.Message}");
            }
            _loaded = true;
        }

        /// <summary>
        /// The three tables. Created here and not in DatabaseManager's migration because a world.db
        /// fresh out of imported/world.zip -- the CI's -- has never met them, and whatever touches
        /// the marketplaces first must find them.
        /// </summary>
        private static SqlConnection Open()
        {
            var connection = new SqlConnection(DatabaseManager.PlayersConnectionString);
            connection.Open();
            if (_schema) return connection;
            using var create = connection.CreateCommand();
            create.CommandText = @"
                CREATE TABLE IF NOT EXISTS MarketplaceListings (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    House INTEGER NOT NULL,
                    SellerCharacterId INTEGER NOT NULL,
                    SellerAccountId INTEGER NOT NULL,
                    Gid INTEGER NOT NULL,
                    ItemType INTEGER NOT NULL,
                    Quantity INTEGER NOT NULL,
                    Effects TEXT,
                    Price INTEGER NOT NULL,
                    ListedAt INTEGER NOT NULL,
                    ExpiresAt INTEGER NOT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_marketplace_listings_seller
                    ON MarketplaceListings(SellerAccountId, House);
                CREATE TABLE IF NOT EXISTS MarketplaceSales (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    House INTEGER NOT NULL,
                    Gid INTEGER NOT NULL,
                    Quantity INTEGER NOT NULL,
                    Price INTEGER NOT NULL,
                    SellerAccountId INTEGER NOT NULL,
                    BuyerCharacterId INTEGER NOT NULL,
                    SoldAt INTEGER NOT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_marketplace_sales_gid ON MarketplaceSales(Gid);
                CREATE TABLE IF NOT EXISTS MarketplaceSystemPurchaseQuota (
                    ListingId INTEGER PRIMARY KEY,
                    BuyerCharacterId INTEGER NOT NULL,
                    House INTEGER NOT NULL,
                    SellerAccountId INTEGER NOT NULL,
                    Purpose TEXT NOT NULL,
                    At INTEGER NOT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_marketplace_system_quota
                    ON MarketplaceSystemPurchaseQuota(BuyerCharacterId, House, SellerAccountId, Purpose, At);
                CREATE TABLE IF NOT EXISTS MarketplaceHistory (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    SellerAccountId INTEGER NOT NULL,
                    House INTEGER NOT NULL,
                    Gid INTEGER NOT NULL,
                    Quantity INTEGER NOT NULL,
                    Effects TEXT,
                    Kamas INTEGER NOT NULL,
                    Sold INTEGER NOT NULL,
                    At INTEGER NOT NULL
                );
                CREATE INDEX IF NOT EXISTS idx_marketplace_history_seller
                    ON MarketplaceHistory(SellerAccountId, At);";
            create.ExecuteNonQuery();
            _schema = true;
            return connection;
        }

        private static string KeyOf(string effects)
            => Forgemagic.Serialize(Equipment.ParseEffects(effects));

        private static Offer Index(Listing listing)
        {
            string key = KeyOf(listing.Effects);
            var at = (listing.House, listing.Gid, key);
            if (!_offers.TryGetValue(at, out var offer))
            {
                offer = new Offer
                {
                    Id = ++_lastOffer,
                    House = listing.House,
                    Gid = listing.Gid,
                    ItemType = listing.ItemType,
                    EffectsKey = key,
                    Effects = Equipment.ParseEffects(listing.Effects),
                };
                _offers[at] = offer;
                _offersById[offer.Id] = offer;
                if (!_offersOfItem.TryGetValue((offer.House, offer.Gid), out var same)) _offersOfItem[(offer.House, offer.Gid)] = same = new();
                same.Add(offer);
            }
            offer.Listings.Add(listing);
            Keep(listing);
            _offerOfListing[listing.Id] = offer.Id;
            return offer;
        }

        /// <summary>A lot into every list it is looked up by, in the place of what had its id.</summary>
        private static void Keep(Listing listing)
        {
            _listings[listing.Id] = listing;
            if (!_ofAccount.TryGetValue(listing.SellerAccountId, out var theirs)) _ofAccount[listing.SellerAccountId] = theirs = new();
            theirs[listing.Id] = listing;
            if (!_inHouse.TryGetValue(listing.House, out var here)) _inHouse[listing.House] = here = new();
            here[listing.Id] = listing;
            if (listing.ExpiresUtc < _firstToExpire) _firstToExpire = listing.ExpiresUtc;
        }

        private static void Drop(Listing listing)
        {
            _listings.Remove(listing.Id);
            if (_ofAccount.TryGetValue(listing.SellerAccountId, out var theirs) && theirs.Remove(listing.Id) && theirs.Count == 0)
                _ofAccount.Remove(listing.SellerAccountId);
            if (_inHouse.TryGetValue(listing.House, out var here)) here.Remove(listing.Id);
        }

        private static IEnumerable<Listing> LotsOf(long accountId)
            => _ofAccount.TryGetValue(accountId, out var theirs) ? theirs.Values : Enumerable.Empty<Listing>();

        /// <summary>Takes a listing out of memory; says what its offer looks like after.</summary>
        private static OfferView Unindex(Listing listing, IReadOnlyList<int> lots)
        {
            Drop(listing);
            if (!_offerOfListing.Remove(listing.Id, out int offerId) || !_offersById.TryGetValue(offerId, out var offer))
                return new OfferView { Gid = listing.Gid, ItemType = listing.ItemType, Gone = true };
            offer.Listings.RemoveAll(l => l.Id == listing.Id);
            if (offer.Listings.Count == 0)
            {
                _offersById.Remove(offer.Id);
                _offers.Remove((offer.House, offer.Gid, offer.EffectsKey));
                if (_offersOfItem.TryGetValue((offer.House, offer.Gid), out var same) && same.Remove(offer) && same.Count == 0)
                    _offersOfItem.Remove((offer.House, offer.Gid));
            }
            return View(offer, lots);
        }

        private static OfferView View(Offer offer, IReadOnlyList<int> lots)
        {
            var prices = new long[lots.Count];
            foreach (var listing in offer.Listings)
            {
                int i = IndexOf(lots, listing.Quantity);
                if (i < 0) continue;
                if (prices[i] == 0 || listing.Price < prices[i]) prices[i] = listing.Price;
            }
            return new OfferView
            {
                Id = offer.Id,
                Gid = offer.Gid,
                ItemType = offer.ItemType,
                Effects = offer.Effects,
                Prices = prices,
                Gone = offer.Listings.Count == 0,
            };
        }

        private static int IndexOf(IReadOnlyList<int> lots, int quantity)
        {
            for (int i = 0; i < lots.Count; i++) if (lots[i] == quantity) return i;
            return -1;
        }

        // ─── What a buyer sees ──────────────────────────────────────────────────────────────

        /// <summary>The items of one type with something on sale in a marketplace, by id.</summary>
        public static IReadOnlyList<int> ItemsOf(int house, int itemType)
        {
            lock (Gate)
            {
                Load();
                return _offersById.Values
                    .Where(o => o.House == house && o.ItemType == itemType)
                    .Select(o => o.Gid).Distinct().OrderBy(g => g).ToList();
            }
        }

        /// <summary>Every offer of one item in a marketplace, oldest first.</summary>
        public static IReadOnlyList<OfferView> OffersOf(Marketplaces.House house, int gid)
        {
            lock (Gate)
            {
                Load();
                return _offersOfItem.TryGetValue((house.Id, gid), out var offers)
                    ? offers.Select(o => View(o, house.Lots)).ToList() : new List<OfferView>();
            }
        }

        /// <summary>
        /// The lowest price of each lot size of an item, over every offer of it: kcq's f5. The
        /// equipment capture asks for ring 853 while its offers are 2599 and 2000 for one, and
        /// gets [2000, 0, 0, 0].
        /// </summary>
        public static IReadOnlyList<long> LowestPrices(Marketplaces.House house, int gid)
        {
            var lowest = new long[house.Lots.Count];
            foreach (var offer in OffersOf(house, gid))
            {
                for (int i = 0; i < lowest.Length; i++)
                {
                    long p = offer.Prices[i];
                    if (p > 0 && (lowest[i] == 0 || p < lowest[i])) lowest[i] = p;
                }
            }
            return lowest;
        }

        /// <summary>
        /// How far back the average price looks: the last seven days, where it was thirty before
        /// update 3.8.
        /// </summary>
        public const int AverageDays = 7;

        private static long AverageSince => DateTimeOffset.UtcNow.AddDays(-AverageDays).ToUnixTimeSeconds();

        /// <summary>
        /// The average price of one of an item, over the sales of the last <see cref="AverageDays"/>
        /// days: kcq's f4. INFERRED: each sale weighs by how many it was. Zero, and left out of kcq,
        /// when none sold in them.
        /// </summary>
        public static long AveragePrice(int gid)
        {
            try
            {
                lock (Gate)
                {
                    using var connection = Open();
                    using var command = connection.CreateCommand();
                    command.CommandText = "SELECT SUM(Price), SUM(Quantity) FROM MarketplaceSales WHERE Gid = $g AND SoldAt >= $s;";
                    command.Parameters.AddWithValue("$g", gid);
                    command.Parameters.AddWithValue("$s", AverageSince);
                    using var reader = command.ExecuteReader();
                    if (!reader.Read() || reader.IsDBNull(0) || reader.IsDBNull(1)) return 0;
                    long price = reader.GetInt64(0), quantity = reader.GetInt64(1);
                    return quantity > 0 ? price / quantity : 0;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Marketplaces] Could not read the sales of {gid}: {ex.Message}");
                return 0;
            }
        }

        /// <summary>
        /// The average price of one of every item sold here in those days, reckoned as
        /// <see cref="AveragePrice"/> does it: what the client's item tooltips show.
        /// </summary>
        public static IReadOnlyList<(int Gid, long Price)> AveragePrices()
        {
            var prices = new List<(int, long)>();
            try
            {
                lock (Gate)
                {
                    using var connection = Open();
                    using var command = connection.CreateCommand();
                    command.CommandText = "SELECT Gid, SUM(Price), SUM(Quantity) FROM MarketplaceSales WHERE SoldAt >= $s GROUP BY Gid ORDER BY Gid;";
                    command.Parameters.AddWithValue("$s", AverageSince);
                    using var reader = command.ExecuteReader();
                    while (reader.Read())
                    {
                        if (reader.IsDBNull(1) || reader.IsDBNull(2)) continue;
                        long price = reader.GetInt64(1), quantity = reader.GetInt64(2);
                        if (quantity > 0 && price / quantity > 0) prices.Add((reader.GetInt32(0), price / quantity));
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Marketplaces] Could not read the average prices: {ex.Message}");
            }
            return prices;
        }

        /// <summary>One item's sales since <paramref name="sinceUtc"/>, oldest first: when, how many, the lot's price.</summary>
        public static List<(long At, int Quantity, long Price)> SalesOf(int gid, DateTime sinceUtc)
        {
            var rows = new List<(long, int, long)>();
            try
            {
                lock (Gate)
                {
                    using var connection = Open();
                    using var command = connection.CreateCommand();
                    command.CommandText = "SELECT SoldAt, Quantity, Price FROM MarketplaceSales WHERE Gid = $g AND SoldAt >= $s ORDER BY SoldAt;";
                    command.Parameters.AddWithValue("$g", gid);
                    command.Parameters.AddWithValue("$s", new DateTimeOffset(DateTime.SpecifyKind(sinceUtc, DateTimeKind.Utc)).ToUnixTimeSeconds());
                    using var reader = command.ExecuteReader();
                    while (reader.Read()) rows.Add((reader.GetInt64(0), reader.GetInt32(1), reader.GetInt64(2)));
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Marketplaces] Could not read the sales of {gid}: {ex.Message}");
            }
            return rows;
        }

        // ─── Selling ────────────────────────────────────────────────────────────────────────

        /// <summary>The lots an account has on sale in a marketplace, oldest first.</summary>
        public static IReadOnlyList<Listing> OfAccount(int house, long accountId)
        {
            lock (Gate)
            {
                Load();
                return LotsOf(accountId).Where(l => l.House == house)
                                       .OrderBy(l => l.Id).ToList();
            }
        }

        /// <summary>
        /// Puts a lot on sale, written before it is known: nothing is in memory that the database
        /// does not have. Null when it could not be written.
        /// </summary>
        public static (Listing Listing, OfferView Offer, bool NewOffer)? Add(
            Marketplaces.House house, long sellerCharacterId, long sellerAccountId,
            int gid, int itemType, int quantity, string effects, long price, DateTime nowUtc)
        {
            lock (Gate)
            {
                Load();
                var listed = new DateTime(nowUtc.Ticks - nowUtc.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
                var expires = listed + house.OnSale;
                int id;
                try
                {
                    using var connection = Open();
                    using var command = connection.CreateCommand();
                    command.CommandText =
                        "INSERT INTO MarketplaceListings (House, SellerCharacterId, SellerAccountId, Gid, " +
                        "ItemType, Quantity, Effects, Price, ListedAt, ExpiresAt) VALUES ($h, $c, $a, $g, $t, " +
                        "$q, $e, $p, $l, $x); SELECT last_insert_rowid();";
                    command.Parameters.AddWithValue("$h", house.Id);
                    command.Parameters.AddWithValue("$c", sellerCharacterId);
                    command.Parameters.AddWithValue("$a", sellerAccountId);
                    command.Parameters.AddWithValue("$g", gid);
                    command.Parameters.AddWithValue("$t", itemType);
                    command.Parameters.AddWithValue("$q", quantity);
                    command.Parameters.AddWithValue("$e", effects ?? "");
                    command.Parameters.AddWithValue("$p", price);
                    command.Parameters.AddWithValue("$l", new DateTimeOffset(listed).ToUnixTimeSeconds());
                    command.Parameters.AddWithValue("$x", new DateTimeOffset(expires).ToUnixTimeSeconds());
                    id = Convert.ToInt32(command.ExecuteScalar());
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Marketplaces] Could not put {gid} x{quantity} on sale: {ex.Message}");
                    return null;
                }

                var listing = new Listing
                {
                    Id = id,
                    House = house.Id,
                    SellerCharacterId = sellerCharacterId,
                    SellerAccountId = sellerAccountId,
                    Gid = gid,
                    ItemType = itemType,
                    Quantity = quantity,
                    Effects = effects ?? "",
                    Price = price,
                    ListedUtc = listed,
                    ExpiresUtc = expires,
                };
                bool isNew = !_offers.ContainsKey((house.Id, gid, KeyOf(listing.Effects)));
                var offer = Index(listing);
                return (listing, View(offer, house.Lots), isNew);
            }
        }

        /// <summary>
        /// Takes one of an account's lots off sale, to go back to its seller. Null when it is not
        /// theirs, not in this marketplace, or already gone.
        /// </summary>
        public static (Listing Listing, OfferView Offer)? Withdraw(Marketplaces.House house, long accountId, int listingId)
        {
            lock (Gate)
            {
                Load();
                if (!_listings.TryGetValue(listingId, out var listing)) return null;
                if (listing.House != house.Id || listing.SellerAccountId != accountId) return null;
                if (!Delete(listing.Id)) return null;
                return (listing, Unindex(listing, house.Lots));
            }
        }

        /// <summary>A lot to put on sale with <see cref="AddMany"/>.</summary>
        public sealed record NewLot(Marketplaces.House House, long SellerCharacterId, long SellerAccountId, int Gid, int ItemType,
                                    int Quantity, string Effects, long Price);

        /// <summary>
        /// Puts many lots on sale in one transaction, the way <see cref="Add"/> puts one: same columns, same dates. Either
        /// every lot is written or none is (empty result). Each result carries its offer as it stands once all are indexed.
        /// </summary>
        public static IReadOnlyList<(Listing Listing, OfferView Offer, bool NewOffer)> AddMany(IReadOnlyList<NewLot> lots, DateTime nowUtc)
        {
            if (lots.Count == 0) return Array.Empty<(Listing, OfferView, bool)>();
            lock (Gate)
            {
                Load();
                var listed = new DateTime(nowUtc.Ticks - nowUtc.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
                var written = new List<Listing>(lots.Count);
                try
                {
                    using var connection = Open();
                    using var transaction = connection.BeginTransaction();
                    using var command = connection.CreateCommand();
                    command.Transaction = transaction;
                    command.CommandText =
                        "INSERT INTO MarketplaceListings (House, SellerCharacterId, SellerAccountId, Gid, " +
                        "ItemType, Quantity, Effects, Price, ListedAt, ExpiresAt) VALUES ($h, $c, $a, $g, $t, " +
                        "$q, $e, $p, $l, $x); SELECT last_insert_rowid();";
                    var p = new[] { "$h", "$c", "$a", "$g", "$t", "$q", "$e", "$p", "$l", "$x" }
                        .Select(name => command.Parameters.Add(name)).ToArray();
                    foreach (var lot in lots)
                    {
                        var expires = listed + lot.House.OnSale;
                        p[0].Value = lot.House.Id; p[1].Value = lot.SellerCharacterId; p[2].Value = lot.SellerAccountId;
                        p[3].Value = lot.Gid; p[4].Value = lot.ItemType; p[5].Value = lot.Quantity; p[6].Value = lot.Effects ?? "";
                        p[7].Value = lot.Price; p[8].Value = new DateTimeOffset(listed).ToUnixTimeSeconds();
                        p[9].Value = new DateTimeOffset(expires).ToUnixTimeSeconds();
                        written.Add(new Listing
                        {
                            Id = Convert.ToInt32(command.ExecuteScalar()),
                            House = lot.House.Id,
                            SellerCharacterId = lot.SellerCharacterId,
                            SellerAccountId = lot.SellerAccountId,
                            Gid = lot.Gid,
                            ItemType = lot.ItemType,
                            Quantity = lot.Quantity,
                            Effects = lot.Effects ?? "",
                            Price = lot.Price,
                            ListedUtc = listed,
                            ExpiresUtc = expires,
                        });
                    }
                    transaction.Commit();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Marketplaces] Could not put {lots.Count} lot(s) on sale: {ex.Message}");
                    return Array.Empty<(Listing, OfferView, bool)>();
                }

                var fresh = new HashSet<(int, int, string)>();
                var offers = new List<(Listing Listing, Offer Offer, IReadOnlyList<int> Lots)>(written.Count);
                for (int i = 0; i < written.Count; i++)
                {
                    var listing = written[i];
                    var key = (listing.House, listing.Gid, KeyOf(listing.Effects));
                    if (!_offers.ContainsKey(key)) fresh.Add(key);
                    offers.Add((listing, Index(listing), lots[i].House.Lots));
                }
                return offers.Select(o => (o.Listing, View(o.Offer, o.Lots),
                    fresh.Remove((o.Listing.House, o.Listing.Gid, o.Offer.EffectsKey)))).ToArray();
            }
        }

        /// <summary>
        /// Takes many of an account's lots off sale in one transaction. Ids that are gone or not the account's are
        /// skipped. Each result carries its offer as it stands once all are removed.
        /// </summary>
        public static IReadOnlyList<(Listing Listing, OfferView Offer)> WithdrawMany(long accountId, IReadOnlyList<int> listingIds)
        {
            lock (Gate)
            {
                Load();
                var owned = listingIds.Distinct().Select(id => _listings.GetValueOrDefault(id))
                    .Where(l => l != null && l.SellerAccountId == accountId).Select(l => l!).ToList();
                if (owned.Count == 0) return Array.Empty<(Listing, OfferView)>();
                try
                {
                    using var connection = Open();
                    using var transaction = connection.BeginTransaction();
                    using var command = connection.CreateCommand();
                    command.Transaction = transaction;
                    command.CommandText = "DELETE FROM MarketplaceListings WHERE Id = $i;";
                    var id = command.Parameters.Add("$i");
                    foreach (var listing in owned) { id.Value = listing.Id; command.ExecuteNonQuery(); }
                    transaction.Commit();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Marketplaces] Could not take {owned.Count} lot(s) off sale: {ex.Message}");
                    return Array.Empty<(Listing, OfferView)>();
                }
                // Several lots of one offer: the view returned with the last of them is the offer's final state.
                var removed = new List<(Listing, OfferView)>(owned.Count);
                foreach (var listing in owned)
                    removed.Add((listing, Unindex(listing, Marketplaces.TryGet(listing.House, out var house) ? house.Lots : Array.Empty<int>())));
                return removed;
            }
        }

        /// <summary>
        /// Buys exactly this listing at this price, as <see cref="Buy"/> buys the cheapest lot of an offer: the sale and
        /// the seller's history are recorded. Delivery and payment stay with the caller.
        /// </summary>
        public static (Listing Listing, OfferView Offer)? BuyListing(int listingId, long price, long buyerCharacterId,
                                                                    DateTime nowUtc, out Refusal refusal)
        {
            refusal = Refusal.None;
            lock (Gate)
            {
                Load();
                if (!_listings.TryGetValue(listingId, out var listing) || listing.ExpiresUtc <= nowUtc
                    || !Marketplaces.TryGet(listing.House, out var house))
                {
                    refusal = Refusal.NoSuchOffer;
                    return null;
                }
                if (listing.Price != price)
                {
                    refusal = Refusal.PriceChanged;
                    return null;
                }
                if (!Delete(listing.Id))
                {
                    refusal = Refusal.NoSuchOffer;
                    return null;
                }
                Record(listing, buyerCharacterId, nowUtc);
                Remember(listing, sold: true, nowUtc);
                return (listing, Unindex(listing, house.Lots));
            }
        }

        internal static int PurchaseCount(long buyerCharacterId, int house, long sellerAccountId, string purpose, DateTimeOffset since)
        {
            lock (Gate)
            {
                using var connection = Open();
                return PurchaseCount(connection, null, buyerCharacterId, house, sellerAccountId, purpose, since);
            }
        }

        private static int PurchaseCount(SqlConnection connection, SqlTransaction? transaction,
            long buyerCharacterId, int house, long sellerAccountId, string purpose, DateTimeOffset since)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT COUNT(*) FROM MarketplaceSystemPurchaseQuota " +
                "WHERE BuyerCharacterId=$buyer AND House=$house AND SellerAccountId=$seller AND Purpose=$purpose AND At >= $since;";
            command.Parameters.AddWithValue("$buyer", buyerCharacterId);
            command.Parameters.AddWithValue("$house", house);
            command.Parameters.AddWithValue("$seller", sellerAccountId);
            command.Parameters.AddWithValue("$purpose", purpose);
            command.Parameters.AddWithValue("$since", since.ToUnixTimeSeconds());
            return Convert.ToInt32(command.ExecuteScalar());
        }

        internal static (Listing Listing, OfferView Offer)? BuyAndPayForMarket(int listingId, long price, MarketplaceSeller buyer,
            DateTime nowUtc, MarketplacePurchaseQuota? quota)
        {
            Bank.EnsureTables();
            lock (Gate)
            {
                Load();
                if (!_listings.TryGetValue(listingId, out var listing) || listing.ExpiresUtc <= nowUtc
                    || listing.Price != price || listing.SellerAccountId == buyer.AccountId
                    || buyer.CharacterId <= 0 || !Marketplaces.TryGet(listing.House, out var house))
                    return null;

                using var connection = Open();
                using var transaction = connection.BeginTransaction();
                if (quota != null && !UsePurchaseQuota(connection, transaction, buyer.CharacterId, listing, quota, nowUtc))
                    return null;
                using var remove = connection.CreateCommand();
                remove.Transaction = transaction;
                remove.CommandText = "DELETE FROM MarketplaceListings WHERE Id=$id AND Price=$price;";
                remove.Parameters.AddWithValue("$id", listing.Id);
                remove.Parameters.AddWithValue("$price", price);
                if (remove.ExecuteNonQuery() != 1 || !Bank.TryAddKamas(connection, transaction, listing.SellerAccountId, price))
                    return null;
                WriteSale(connection, transaction, listing, buyer.CharacterId, nowUtc);
                WriteHistory(connection, transaction, listing, sold: true, nowUtc);
                transaction.Commit();
                System.Threading.Interlocked.Increment(ref _salesVersion);
                return (listing, Unindex(listing, house.Lots));
            }
        }

        private static bool UsePurchaseQuota(SqlConnection connection, SqlTransaction transaction, long buyerCharacterId,
            Listing listing, MarketplacePurchaseQuota quota, DateTime nowUtc)
        {
            if (quota.Limit <= 0 || string.IsNullOrWhiteSpace(quota.Purpose)
                || PurchaseCount(connection, transaction, buyerCharacterId, listing.House, listing.SellerAccountId, quota.Purpose, quota.Since) >= quota.Limit)
                return false;
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "INSERT INTO MarketplaceSystemPurchaseQuota " +
                "(ListingId, BuyerCharacterId, House, SellerAccountId, Purpose, At) VALUES ($id, $buyer, $house, $seller, $purpose, $at);";
            command.Parameters.AddWithValue("$id", listing.Id);
            command.Parameters.AddWithValue("$buyer", buyerCharacterId);
            command.Parameters.AddWithValue("$house", listing.House);
            command.Parameters.AddWithValue("$seller", listing.SellerAccountId);
            command.Parameters.AddWithValue("$purpose", quota.Purpose);
            command.Parameters.AddWithValue("$at", new DateTimeOffset(nowUtc).ToUnixTimeSeconds());
            return command.ExecuteNonQuery() == 1;
        }

        /// <summary>One listing by id, or null when it is not on sale.</summary>
        public static Listing? Find(int listingId)
        {
            lock (Gate)
            {
                Load();
                return _listings.GetValueOrDefault(listingId);
            }
        }

        /// <summary>Every listing of one marketplace, all sellers included.</summary>
        public static IReadOnlyList<Listing> InHouse(int house)
        {
            lock (Gate)
            {
                Load();
                return _inHouse.TryGetValue(house, out var here) ? here.Values.ToList() : new List<Listing>();
            }
        }

        /// <summary>Every listing of one seller account, in all marketplaces.</summary>
        public static IReadOnlyList<Listing> OfSeller(long accountId)
        {
            lock (Gate)
            {
                Load();
                return LotsOf(accountId).ToList();
            }
        }

        /// <summary>
        /// A new price for one of an account's lots, written before it is known. The lot keeps its
        /// id, its lot size and its time on sale. Null when it is not theirs, not in this
        /// marketplace, gone, or could not be written.
        /// </summary>
        public static (Listing Before, Listing After, OfferView Offer)? ChangePrice(
            Marketplaces.House house, long accountId, int listingId, long newPrice)
        {
            lock (Gate)
            {
                Load();
                if (newPrice <= 0 || !_listings.TryGetValue(listingId, out var before)) return null;
                if (before.House != house.Id || before.SellerAccountId != accountId) return null;
                try
                {
                    using var connection = Open();
                    using var command = connection.CreateCommand();
                    command.CommandText = "UPDATE MarketplaceListings SET Price = $p WHERE Id = $i;";
                    command.Parameters.AddWithValue("$p", newPrice);
                    command.Parameters.AddWithValue("$i", listingId);
                    if (command.ExecuteNonQuery() == 0) return null;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Marketplaces] Could not change the price of listing {listingId}: {ex.Message}");
                    return null;
                }

                var after = new Listing
                {
                    Id = before.Id,
                    House = before.House,
                    SellerCharacterId = before.SellerCharacterId,
                    SellerAccountId = before.SellerAccountId,
                    Gid = before.Gid,
                    ItemType = before.ItemType,
                    Quantity = before.Quantity,
                    Effects = before.Effects,
                    Price = newPrice,
                    ListedUtc = before.ListedUtc,
                    ExpiresUtc = before.ExpiresUtc,
                };
                Keep(after);
                if (_offerOfListing.TryGetValue(after.Id, out int offerId) && _offersById.TryGetValue(offerId, out var offer))
                {
                    int at = offer.Listings.FindIndex(l => l.Id == after.Id);
                    if (at >= 0) offer.Listings[at] = after;
                    return (before, after, View(offer, house.Lots));
                }
                return (before, after, new OfferView { Gid = after.Gid, ItemType = after.ItemType, Gone = true });
            }
        }

        // ─── Buying ─────────────────────────────────────────────────────────────────────────

        public enum Refusal { None, NoSuchOffer, PriceChanged, OwnLot }

        /// <summary>
        /// Buys the cheapest lot of a size in an offer, if its price is still the one the buyer
        /// was shown. The lot leaves the book only after the sale, item and both payments commit.
        /// </summary>
        /// <remarks>
        /// The buyer's own lot is refused (<see cref="Refusal.OwnLot"/>): bought back it only cost the
        /// tax, and its sale went into the averages, so a player could set an item's average price at will.
        /// It stays in the offer as the buyer sees it: the real server sends the seller his own lot
        /// in the offer (kgp, E 257), and an offer is the cheapest lot of each size, whoever sells it.
        /// </remarks>
        internal static (Listing Listing, OfferView Offer, TradeHandler.ReceivedStack Stack)? Buy(
            Marketplaces.House house, int offerId, int lot, long price, GameSession buyer, long buyerAccountId,
            DateTime nowUtc, out Refusal refusal)
        {
            refusal = Refusal.None;
            Bank.EnsureTables();
            lock (Gate)
            {
                Load();
                if (!_offersById.TryGetValue(offerId, out var offer) || offer.House != house.Id)
                {
                    refusal = Refusal.NoSuchOffer;
                    return null;
                }
                var cheapest = offer.Listings.Where(l => l.Quantity == lot && l.ExpiresUtc > nowUtc)
                                             .OrderBy(l => l.Price).ThenBy(l => l.Id).FirstOrDefault();
                if (cheapest == null)
                {
                    refusal = Refusal.NoSuchOffer;
                    return null;
                }
                if (cheapest.Price != price)
                {
                    refusal = Refusal.PriceChanged;
                    return null;
                }
                if (cheapest.SellerAccountId == buyerAccountId)
                {
                    refusal = Refusal.OwnLot;
                    return null;
                }
                TradeSettlement changes;
                TradeHandler.ReceivedStack stack;
                try
                {
                    string effects = MarketplaceEvents.PurchasedEffects(cheapest);
                    using var connection = Open();
                    using var transaction = connection.BeginTransaction();
                    using var remove = connection.CreateCommand();
                    remove.Transaction = transaction;
                    remove.CommandText = "DELETE FROM MarketplaceListings WHERE Id=$id AND Price=$price";
                    remove.Parameters.AddWithValue("$id", cheapest.Id);
                    remove.Parameters.AddWithValue("$price", price);
                    if (remove.ExecuteNonQuery() != 1) throw new InvalidOperationException("The offer changed.");
                    changes = new(connection, transaction);
                    changes.Pay(buyer, price, 0);
                    stack = changes.Receive(buyer, cheapest.Gid, lot, effects);
                    if (!Bank.TryAddKamas(connection, transaction, cheapest.SellerAccountId, price))
                        throw new InvalidOperationException("The seller cannot be credited.");
                    WriteHistory(connection, transaction, cheapest, sold: true, nowUtc);
                    WriteSale(connection, transaction, cheapest, buyer.CharacterId, nowUtc);
                    transaction.Commit();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Marketplaces] Purchase failed: {ex.Message}");
                    refusal = Refusal.NoSuchOffer;
                    return null;
                }
                System.Threading.Interlocked.Increment(ref _salesVersion);
                changes.Publish();
                return (cheapest, Unindex(cheapest, house.Lots), stack);
            }
        }

        // ─── Time ───────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// The lots whose time on sale is over, off the book, each with what its offer looks like
        /// after. The marketplace's own 672 hours: kdw's f6, and the 2,419,200 seconds of kes.
        /// </summary>
        public static IReadOnlyList<(Listing Listing, OfferView Offer)> TakeExpired(DateTime nowUtc)
        {
            var gone = new List<(Listing, OfferView)>();
            lock (Gate)
            {
                Load();
                if (nowUtc < _firstToExpire) return gone;
                foreach (var listing in _listings.Values.Where(l => l.ExpiresUtc <= nowUtc).ToList())
                {
                    if (!Marketplaces.TryGet(listing.House, out var house)) continue;
                    if (!Delete(listing.Id)) continue;
                    Remember(listing, sold: false, nowUtc);
                    gone.Add((listing, Unindex(listing, house.Lots)));
                }
                _firstToExpire = _listings.Count == 0 ? DateTime.MaxValue : _listings.Values.Min(l => l.ExpiresUtc);
            }
            return gone;
        }

        // ─── A seller's history ─────────────────────────────────────────────────────────────

        /// <summary>
        /// An account's sales history, newest first: what was sold and what came back unsold since
        /// <paramref name="sinceUtc"/>, at most <see cref="HistoryLimit"/> lines.
        /// </summary>
        public static IReadOnlyList<HistoryEntry> HistoryOf(long accountId, DateTime sinceUtc)
        {
            var lines = new List<HistoryEntry>();
            try
            {
                using var connection = Open();
                using var command = connection.CreateCommand();
                command.CommandText =
                    "SELECT House, Gid, Quantity, Effects, Kamas, Sold, At FROM MarketplaceHistory " +
                    "WHERE SellerAccountId = $a AND At >= $s ORDER BY At DESC, Id DESC LIMIT $n;";
                command.Parameters.AddWithValue("$a", accountId);
                command.Parameters.AddWithValue("$s", new DateTimeOffset(DateTime.SpecifyKind(sinceUtc, DateTimeKind.Utc)).ToUnixTimeSeconds());
                command.Parameters.AddWithValue("$n", HistoryLimit);
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    lines.Add(new HistoryEntry
                    {
                        House = reader.GetInt32(0),
                        Gid = reader.GetInt32(1),
                        Quantity = reader.GetInt32(2),
                        Effects = reader.IsDBNull(3) ? "" : reader.GetString(3),
                        Kamas = reader.GetInt64(4),
                        Sold = reader.GetInt64(5) != 0,
                        AtUtc = DateTimeOffset.FromUnixTimeSeconds(reader.GetInt64(6)).UtcDateTime,
                    });
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Marketplaces] Could not read the sales history of account {accountId}: {ex.Message}");
            }
            return lines;
        }

        /// <summary>For tests: an account's lots and sales, gone from the book and the database.</summary>
        internal static void EraseAccount(long accountId)
        {
            lock (Gate)
            {
                Load();
                using (var connection = Open())
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = "DELETE FROM MarketplaceListings WHERE SellerAccountId = $a; " +
                                          "DELETE FROM MarketplaceSales WHERE SellerAccountId = $a; " +
                                          "DELETE FROM MarketplaceHistory WHERE SellerAccountId = $a;";
                    command.Parameters.AddWithValue("$a", accountId);
                    command.ExecuteNonQuery();
                }
                foreach (var listing in LotsOf(accountId).ToList())
                {
                    if (Marketplaces.TryGet(listing.House, out var house)) Unindex(listing, house.Lots);
                    else Drop(listing);
                }
            }
        }

        // ─── The database ───────────────────────────────────────────────────────────────────

        private static bool Delete(int listingId)
        {
            try
            {
                using var connection = Open();
                using var command = connection.CreateCommand();
                command.CommandText = "DELETE FROM MarketplaceListings WHERE Id = $i;";
                command.Parameters.AddWithValue("$i", listingId);
                return command.ExecuteNonQuery() > 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Marketplaces] Could not take listing {listingId} off sale: {ex.Message}");
                return false;
            }
        }

        /// <summary>A line of the seller's history: the lot, sold or back unsold, and when.</summary>
        private static void Remember(Listing listing, bool sold, DateTime nowUtc)
        {
            try
            {
                using var connection = Open();
                WriteHistory(connection, null, listing, sold, nowUtc);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Marketplaces] Could not remember listing {listing.Id} in its seller's history: {ex.Message}");
            }
        }

        private static void WriteHistory(SqlConnection connection, SqlTransaction? transaction, Listing listing, bool sold, DateTime nowUtc)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText =
                "INSERT INTO MarketplaceHistory (SellerAccountId, House, Gid, Quantity, Effects, Kamas, Sold, At) " +
                "VALUES ($a, $h, $g, $q, $e, $k, $s, $t);";
            command.Parameters.AddWithValue("$a", listing.SellerAccountId);
            command.Parameters.AddWithValue("$h", listing.House);
            command.Parameters.AddWithValue("$g", listing.Gid);
            command.Parameters.AddWithValue("$q", listing.Quantity);
            command.Parameters.AddWithValue("$e", listing.Effects ?? "");
            command.Parameters.AddWithValue("$k", listing.Price);
            command.Parameters.AddWithValue("$s", sold ? 1 : 0);
            command.Parameters.AddWithValue("$t", new DateTimeOffset(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc)).ToUnixTimeSeconds());
            command.ExecuteNonQuery();
        }

        private static void Record(Listing listing, long buyerCharacterId, DateTime nowUtc)
        {
            try
            {
                using var connection = Open();
                WriteSale(connection, null, listing, buyerCharacterId, nowUtc);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Marketplaces] Could not record the sale of listing {listing.Id}: {ex.Message}");
            }
        }

        private static long _salesVersion;

        /// <summary>
        /// Goes up with every sale recorded or undone, so whoever keeps a copy of the average prices
        /// (<see cref="AveragePrices"/>, the client's ivi table) can tell it is out of date.
        /// </summary>
        public static long SalesVersion => System.Threading.Interlocked.Read(ref _salesVersion);

        private static void WriteSale(SqlConnection connection, SqlTransaction? transaction, Listing listing, long buyerCharacterId, DateTime nowUtc)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText =
                "INSERT INTO MarketplaceSales (House, Gid, Quantity, Price, SellerAccountId, BuyerCharacterId, " +
                "SoldAt) VALUES ($h, $g, $q, $p, $a, $b, $t);";
            command.Parameters.AddWithValue("$h", listing.House);
            command.Parameters.AddWithValue("$g", listing.Gid);
            command.Parameters.AddWithValue("$q", listing.Quantity);
            command.Parameters.AddWithValue("$p", listing.Price);
            command.Parameters.AddWithValue("$a", listing.SellerAccountId);
            command.Parameters.AddWithValue("$b", buyerCharacterId);
            command.Parameters.AddWithValue("$t", new DateTimeOffset(nowUtc).ToUnixTimeSeconds());
            command.ExecuteNonQuery();
            if (transaction == null) System.Threading.Interlocked.Increment(ref _salesVersion);
        }
    }
}
