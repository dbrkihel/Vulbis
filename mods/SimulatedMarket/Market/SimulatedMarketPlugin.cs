using System.Security.Cryptography;
using System.Text.Json;
using Vulbis.SimulatedMarket.Living;
using Vulbis.SimulatedMarket.Hosting;

namespace Vulbis.SimulatedMarket;

/// <summary>
/// L'économie dynamique : le catalogue des HDV d'empilables (<see cref="CatalogBootstrap"/>), le stock d'équipements du simulateur FM
/// (<see cref="EquipmentFamilyStock"/>) et le rachat des lots des joueurs (<see cref="Buyback"/>), sous un vendeur système durable.
/// Chaque achat d'une annonce du vendeur la fait remettre aussitôt ; un cycle périodique sert de filet de sécurité.
/// </summary>
public sealed class SimulatedMarketPlugin : IPlugin, IDisposable
{
    public string Id => "simulated-market";
    private IPluginContext context = null!;
    private Config config = null!;
    private string statePath = "";
    private State state = null!;
    private Timer? timer;
    private int running;
    private PricingCache? pricing;
    private CatalogBootstrap? catalogBootstrap;
    private EquipmentFamilyStock? equipmentFamilies;
    private IMarketplace? liveMarket;
    private MarketSeller? liveSeller;
    private int again;
    private Buyback? buyback;
    private bool buybackScanned;
    private PriceSync? priceSync;
    private int rebuildRequested;
    private LivingMarket? living;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true, WriteIndented = true };

    public bool IsReadySeller(long accountId, long characterId)
        => !Stopping && Volatile.Read(ref liveSeller) is { } seller && seller.AccountId == accountId && seller.CharacterId == characterId;

    /// <summary>Whether the marketplaces have simulated sellers and buyers at all.</summary>
    private bool MarketOn => config.Enabled && config.Market.Enabled;

    /// <summary>Whether people come and go in this market; its prices are fixed and its stock endless otherwise.</summary>
    public bool Lives => MarketOn && config.Living.Enabled;

    public bool TracksPlayerCrafts => !Stopping && MarketOn && !Lives && config.Buyback.Enabled && config.Buyback.Equipment.Enabled;

    public long? PurchasedEquipmentCeiling(long paidPrice)
        => TracksPlayerCrafts ? Buyback.PaidEquipmentCeiling(paidPrice, config.Buyback.Equipment.PaidPricePercent) : null;

    public void Start(IPluginContext context)
    {
        this.context = context;
        config = ReadConfig();
        statePath = Path.Combine(context.DataDirectory, "state.json");
        state = File.Exists(statePath)
            ? JsonSerializer.Deserialize<State>(File.ReadAllText(statePath), JsonOptions) ?? throw new InvalidDataException("Invalid economy state.")
            : NewState();
        if (string.IsNullOrWhiteSpace(state.SellerLogin) || string.IsNullOrWhiteSpace(state.SellerName))
            throw new InvalidDataException("Invalid seller identity in state; refusing to create listings.");
        if (!File.Exists(statePath)) Save(); // identité durable avant la création du compte natif
        priceSync = new PriceSync(context.DataDirectory, config.PriceSync, context.Log);
        context.WhenMarketplaceReady(Ready);
        context.RegisterChatCommand("economy", (_, arguments) => RouteCommand(arguments));
        // Achat d'une annonce du vendeur : remise immédiate du lot (autres HDV) ou du jet (équipements).
        context.OnMarketplacePurchase(OnPurchase);
        // Mise en vente par un joueur : rachat sous l'offre du plugin, ou message du prix maximal.
        context.OnMarketplaceListed(OnListed);
        context.Log($"Configured: marketplaces={(MarketOn ? "on" : "off")}, exchange={(config.Enabled && config.Exchange.Enabled ? "on" : "off")}, catalog={config.CatalogBootstrapEnabled}, FM stock={config.EquipmentFamilies.Enabled}, buyback={config.Buyback.Enabled}, price sync={config.PriceSync.Enabled}; seller {state.SellerName}.");
    }

    /// <summary>Réglages en vigueur : les derniers appliqués à chaud, sinon ceux de l'hôte, sinon le config.json du dossier.</summary>
    private Config ReadConfig() => Parse(Volatile.Read(ref appliedJson) ?? context.SettingsJson ?? File.ReadAllText(Path.Combine(context.PluginDirectory, "config.json")));

    private static Config Parse(string json)
    {
        var read = JsonSerializer.Deserialize<Config>(json, JsonOptions) ?? throw new InvalidDataException("Invalid economy configuration.");
        read.EquipmentFamilies?.Simulator?.Resolve();
        Validate(read);
        return read;
    }

    /// <summary>Verdict sur des réglages avant leur enregistrement : null s'ils sont valides, sinon la raison.</summary>
    public static string? Check(string json)
    {
        try { Parse(json); return null; }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or ArgumentException) { return ex.Message; }
    }

    /// <summary>Relecture des réglages pour .regen reload : seule la section equipmentFamilies est appliquée, après validation complète.</summary>
    private EquipmentFamilyStock.Settings ReloadFamilySettings() => ReadConfig().EquipmentFamilies;

    private string? appliedJson;

    /// <summary>
    /// Réglages enregistrés pendant que le serveur tourne. La section du stock FM s'applique à chaud (relecture de sa politique,
    /// remplacement des seules annonces non conformes) ; tout autre changement attend le redémarrage : renvoie false.
    /// </summary>
    public bool ApplySettings(string json)
    {
        Config next;
        try { next = Parse(json); }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or ArgumentException)
        {
            context.Log("Settings not applied: " + ex.Message);
            return false;
        }
        var current = config;
        bool familiesChanged = Serialized(next.EquipmentFamilies) != Serialized(current.EquipmentFamilies);
        bool othersChanged = WithoutFamilies(next) != WithoutFamilies(current);
        if (familiesChanged)
        {
            if (equipmentFamilies == null) { context.Log("Settings: FM stock not ready, its changes wait for the restart."); return false; }
            Volatile.Write(ref appliedJson, json);
            context.Log("Settings: " + equipmentFamilies.RequestRegen("reload"));
        }
        if (othersChanged)
        {
            context.Log("Settings: the changes outside the FM stock need the mod to start again (reload, or the next server start).");
            return false;
        }
        config = next;
        return true;
    }

    private static string Serialized(object value) => JsonSerializer.Serialize(value, JsonOptions);

    private static string WithoutFamilies(Config config)
    {
        var copy = JsonSerializer.Deserialize<Config>(Serialized(config), JsonOptions)!;
        copy.EquipmentFamilies = new();
        return Serialized(copy);
    }

    /// <summary>Lignes d'état de la fenêtre de réglages (groupe « general »).</summary>
    public IReadOnlyList<(string Label, string Value)> StatusLines(string group, string language)
    {
        if (group == "prices") return priceSync?.Lines(language) ?? [];
        string L(string fr, string en, string es) => language == "fr" ? fr : language == "es" ? es : en;
        if (group == "living") return living?.StatusLines(language) ?? [];
        var culture = System.Globalization.CultureInfo.GetCultureInfo(language == "fr" ? "fr-FR" : language == "es" ? "es-ES" : "en-GB");
        string N(long n) => n.ToString("N0", culture);
        // Un hôtel : objets prévus et annonces du mod (en-tête de son onglet).
        if (group.StartsWith("house.", StringComparison.Ordinal) && int.TryParse(group[6..], out int house))
            return house == 1262
                ? [(L("Objets", "Items", "Objetos"), equipmentFamilies == null ? "—" : N(equipmentFamilies.ItemCount)), (L("Jets en vente", "Rolls on sale", "Tiradas en venta"), equipmentFamilies == null ? "—" : N(equipmentFamilies.ListingCount))]
                : [(L("Objets", "Items", "Objetos"), catalogBootstrap == null ? "—" : N(catalogBootstrap.Items(house))), (L("Annonces", "Listings", "Anuncios"), catalogBootstrap == null ? "—" : N(Listings(house)))];
        if (group != "general") return [];
        int[] lotHouses = { 1261, 1263, 1264, 1265, 1266, 1267 };
        int managed = (config.CatalogBootstrapEnabled ? lotHouses.Count(h => config.Catalog.Sells(h)) : 0) + (config.EquipmentFamilies.Enabled ? 1 : 0);
        long lots = catalogBootstrap == null ? 0 : lotHouses.Sum(h => (long)Listings(h));
        var sim = config.EquipmentFamilies.Simulator;
        return
        [
            (L("Hôtels de vente gérés", "Marketplaces managed", "Mercadillos gestionados"), $"{managed} / 7"),
            (L("Annonces", "Listings", "Anuncios"), N(lots + (equipmentFamilies?.ListingCount ?? 0))),
            (L("Équipements", "Equipment", "Equipamiento"), equipmentFamilies == null ? "—" : N(equipmentFamilies.ListingCount)),
            (L("Prix de référence", "Reference prices", "Precios de referencia"), catalogBootstrap == null ? "—" : N(catalogBootstrap.ReferencePrices.Count)),
            (L("Vendeur du marché", "Market seller", "Vendedor del mercado"), state.SellerName),
            (L("Derniers prix", "Latest prices", "Últimos precios"), priceSync?.Status ?? "—"),
            (L("Simulateur FM", "Smithmagic simulator", "Simulador de forjamagia"), sim == null ? "—" : $"{sim.Version} · {L("profils actifs", "active profiles", "perfiles activos")} {sim.Profiles.Length - 1 + sim.CustomProfiles.Length}"),
            (L("Dernier cycle", "Last cycle", "Último ciclo"), Lives ? living?.Status ?? "—" : catalogBootstrap?.Status ?? "—"),
        ];
    }

    private int Listings(int house) => living?.Listings(house) ?? catalogBootstrap?.Listings(house) ?? 0;

    private IReadOnlyDictionary<int, string>? itemNames;

    /// <summary>
    /// Libellés de la fenêtre de réglages : « items » donne le nom français d'un objet, lu dans les relevés MizanBot
    /// (prices/extracts) au premier besoin.
    /// </summary>
    public string? Label(string kind, string value)
    {
        // Colonne « Objets » des profils : objets du marché qui reçoivent ce profil.
        if (kind == "profileItems") return equipmentFamilies == null ? null : equipmentFamilies.ProfileItems(value).ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("fr-FR"));
        if (kind != "items" || !int.TryParse(value, out int gid)) return null;
        itemNames ??= ReadItemNames(Path.Combine(context.DataDirectory, "prices", "extracts"));
        return itemNames.TryGetValue(gid, out var name) ? name : null;
    }

    private static IReadOnlyDictionary<int, string> ReadItemNames(string folder)
    {
        var names = new Dictionary<int, string>();
        if (!Directory.Exists(folder)) return names;
        foreach (string file in Directory.EnumerateFiles(folder, "*.json"))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                var rows = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement
                    : doc.RootElement.TryGetProperty("rows", out var r) ? r : default;
                if (rows.ValueKind != JsonValueKind.Array) continue;
                foreach (var row in rows.EnumerateArray())
                    if (row.TryGetProperty("gid", out var g) && g.TryGetInt32(out int gid) && row.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 } name)
                        names.TryAdd(gid, name);
            }
            catch (Exception ex) when (ex is JsonException or IOException) { }
        }
        return names;
    }

    /// <summary>Boutons de la fenêtre de réglages : « prices.update » (relevé des prix) et « regen.all » (tout régénérer).</summary>
    public string? RunAction(string action) => action switch
    {
        "prices.update" => RouteCommand("prices"),
        "regen.all" => RouteCommand("regen"),
        _ => null,
    };

    /// <summary>Aide de la commande d'administration, affichée par .economy ou .economy help.</summary>
    public const string Help =
        ".economy status: how the market is. " +
        ".economy regen: make every lot again; .economy regen resources runes: those marketplaces (resources, equipment, consumables, runes, creatures, souls, cosmetics); " +
        ".economy regen 2469 8463: those items, by number. " +
        ".economy reload: read the equipment settings again and replace only the lots that no longer fit. " +
        ".economy stop: stop making lots again. " +
        ".economy prices: read the reference prices now, then make every lot again.";

    /// <summary>Noms anglais des hôtels pour .economy regen (la commande n'est pas traduite).</summary>
    public static readonly IReadOnlyDictionary<string, int> HouseNames = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
    {
        ["resources"] = 1261, ["equipment"] = 1262, ["consumables"] = 1263, ["runes"] = 1264,
        ["creatures"] = 1265, ["souls"] = 1266, ["cosmetics"] = 1267,
    };

    /// <summary>.economy [status|regen|reload|stop|prices|help] : commande d'administration du mod (rôle vérifié par l'hôte).</summary>
    private string RouteCommand(string arguments)
    {
        string[] words = arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string first = words.Length == 0 ? "help" : words[0].ToLowerInvariant();
        var rest = words.Skip(1).ToArray();
        string Equipment(string args) => equipmentFamilies?.RequestRegen(args) ?? "The equipment marketplace is not ready yet, or is off.";
        string Catalog(IReadOnlyCollection<int> houses) => living?.Reopen() ?? catalogBootstrap?.RequestRegen(houses) ?? "The other marketplaces are off.";
        if (!MarketOn && first != "help") return "The simulated market is off.";
        switch (first)
        {
            case "status":
                return Equipment("status") + " " + (living?.Status ?? catalogBootstrap?.Status ?? "") + " " + (Lives ? "" : buyback?.Status ?? "Buyback is off.") + " " + (priceSync?.Status ?? "");
            case "prices":
                if (rest.Length > 0) return "Usage: .economy prices (reads the prices now). See also: .economy status.";
                return priceSync != null && priceSync.Start(PricesUpdated)
                    ? "Reading the prices in the background; it takes several minutes. Follow it with .economy status."
                    : "The prices are already being read.";
            case "reload":
                return rest.Length == 0 ? Equipment("reload") : "Usage: .economy reload";
            case "stop":
                return rest.Length == 0 ? Equipment("stop") : "Usage: .economy stop";
            case "regen":
                if (rest.Length == 0) return (Equipment("all") + " " + Catalog(Array.Empty<int>())).Trim();
                if (rest.All(w => int.TryParse(w, out int g) && g > 0))
                {
                    var gids = rest.Select(int.Parse).Distinct().ToArray();
                    var lots = gids.Where(g => catalogBootstrap?.Sells(g) == true).ToArray();
                    var forged = gids.Where(g => equipmentFamilies?.Sells(g) == true).ToArray();
                    var unknown = gids.Except(lots).Except(forged).ToArray();
                    var replies = new List<string>();
                    if (lots.Length > 0) replies.Add(living?.Reopen() ?? catalogBootstrap!.RequestItems(lots));
                    if (forged.Length > 0) replies.Add(Equipment(string.Join(' ', forged)));
                    if (unknown.Length > 0) replies.Add($"Items the market does not sell: {string.Join(' ', unknown)}.");
                    return string.Join(" ", replies);
                }
                if (rest.All(w => HouseNames.ContainsKey(w)))
                {
                    var houses = rest.Select(w => HouseNames[w]).Distinct().ToArray();
                    var others = houses.Where(h => h != 1262).ToArray();
                    string reply = others.Length > 0 ? Catalog(others) : "";
                    return houses.Contains(1262) ? (Equipment("all") + " " + reply).Trim() : reply;
                }
                return "Usage: .economy regen [marketplaces | item numbers]. Marketplaces: " + string.Join(", ", HouseNames.Keys) + ".";
            default:
                return Help;
        }
    }

    /// <summary>Relevé des prix terminé (fil de fond) : reconstruction et régénération complète à la prochaine étape.</summary>
    private void PricesUpdated(bool ok)
    {
        if (!ok) return;
        Volatile.Write(ref rebuildRequested, 1);
        Wake();
    }

    /// <summary>Fil réseau de l'acheteur : signale seulement, le travail se fait sur le fil du plugin.</summary>
    private void OnPurchase(MarketPurchase purchase)
    {
        if (Stopping || state.SellerAccountId == 0) return;
        if (Lives) { living?.PlayerBought(purchase, purchase.SellerAccountId == state.SellerAccountId); return; }
        if (purchase.SellerAccountId != state.SellerAccountId) return;
        if (purchase.HouseId == 1262) { equipmentFamilies?.RequestRestock(); Wake(); return; }
        var catalog = catalogBootstrap;
        if (catalog == null) return;
        // Remise directe sur un fil du pool (jamais sur le fil réseau) ; à défaut, comparaison complète immédiate.
        ThreadPool.QueueUserWorkItem(_ =>
        {
            if (Stopping) return;
            bool done = false;
            try { done = catalog.RestockNow(purchase.HouseId, purchase.ItemId, purchase.Quantity, purchase.Price); }
            catch (Exception ex) { context.Log("Catalog restock failed: " + ex.GetBaseException().Message); }
            if (!done) { catalog.RequestRestock(); Wake(); }
        });
    }

    /// <summary>Fil réseau du vendeur : met le lot en attente du délai de rachat.</summary>
    private void OnListed(MarketListed listed)
    {
        if (Stopping) return;
        var current = buyback;
        if (current == null || !current.Accepts(listed)) return;
        current.Enqueue(listed);
        Wake();
    }

    /// <summary>Lance une étape tout de suite (ou juste après celle en cours).</summary>
    private void Wake()
    {
        var market = liveMarket; var seller = liveSeller;
        if (market == null || seller == null || Stopping) return;
        ThreadPool.QueueUserWorkItem(_ => Tick(market, seller));
    }

    private static void Validate(Config c)
    {
        if (c.WorkIntervalSeconds is < 1 or > 60 || c.MaxActionsPerCycle is < 1 or > 500 || c.CatalogMaxListingsPerHouse is < 1 or > 100000 ||
            c.CatalogRefreshSeconds is < 1 or > 86400 || c.MaxUnitPrice is < 1 or > 1_000_000_000)
            throw new InvalidDataException("Invalid economy settings: work interval, actions per cycle, catalog limits or maximum unit price.");
        if (c.PriceExports == null || c.PriceExports.Any(string.IsNullOrWhiteSpace) || (c.PriceExports.Length == 0 && c.PriceSync is not { Enabled: true }))
            throw new InvalidDataException("Prices require price exports or the price sync.");
        (c.PriceSync ?? throw new InvalidDataException("Price sync settings missing.")).Validate();
        if (c.EquipmentFamilies == null || (c.EquipmentFamilies.Enabled && c.EquipmentFamilies.Simulator == null))
            throw new InvalidDataException("The FM stock requires its simulator section.");
        (c.Buyback ?? throw new InvalidDataException("Buyback settings missing.")).Validate();
        (c.Catalog ?? throw new InvalidDataException("Catalog settings missing.")).Validate();
        (c.Living ?? throw new InvalidDataException("Living market settings missing.")).Validate();
        (c.Exchange ?? throw new InvalidDataException("Exchange settings missing.")).Validate();
    }

    private static State NewState()
    {
        byte[] random = RandomNumberGenerator.GetBytes(10);
        string suffix = string.Concat(random.Take(6).Select(x => (char)('a' + x % 26)));
        return new State { SellerLogin = "economy_" + Convert.ToHexString(random).ToLowerInvariant(), SellerName = "Econome" + suffix };
    }

    private void Ready(IMarketplace market)
    {
        if (Stopping) return;
        try
        {
            if (state.World == 0) { state.World = BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(8)) | 1; Save(); }
            // Off, the exchange still takes its first step: it closes the offers its traders had left.
            StartExchange();
            if (!MarketOn) { Leave(market); return; }
            var seller = market.EnsureSeller(state.SellerLogin, state.SellerName);
            if (state.SellerAccountId != 0 && (state.SellerAccountId != seller.AccountId || state.SellerCharacterId != seller.CharacterId))
                throw new InvalidDataException("Seller identity differs from persisted state.");
            state.SellerAccountId = seller.AccountId; state.SellerCharacterId = seller.CharacterId;
            Save();
            context.Log($"Seller ready: character {seller.CharacterId}, account {seller.AccountId}.");
            liveMarket = market;
            Volatile.Write(ref liveSeller, seller);
            if (priceSync is { HasReference: false } && config.PriceExports.Length == 0)
            {
                context.Log("No price reference yet: first price sync started; the market opens when it ends.");
                priceSync.Start(PricesUpdated);
            }
            else Build(market, seller);
            var interval = TimeSpan.FromSeconds(config.WorkIntervalSeconds);
            // Arrêté pendant la préparation : aucun cycle ne démarre.
            if (Stopping) return;
            timer = new Timer(_ => Tick(market, seller), null, TimeSpan.Zero, interval);
        }
        catch (Exception ex) { context.Log("Economy startup failed: " + ex); }
    }

    /// <summary>
    /// The marketplaces are turned off: what the simulated sellers have on sale leaves, and the players' lots stay. Turned
    /// on again, the market opens as a new one.
    /// </summary>
    private void Leave(IMarketplace market)
    {
        if (state.SellerAccountId == 0) return;
        var seller = new MarketSeller(state.SellerAccountId, state.SellerCharacterId);
        int left = 0;
        foreach (var house in ((ICompleteCatalogNative)market).SnapshotCatalogListings(seller.AccountId).GroupBy(l => l.HouseId))
            left += ((ISyntheticListingBatchControl)market).RemoveListings(house.Key, seller,
                house.Select(l => new MarketListing(l.Id, l.ItemId, l.Quantity, l.Price)).ToArray()).Count;
        foreach (string file in new[] { "living-market.json", "living-equipment.json" })
            File.Delete(Path.Combine(context.DataDirectory, file));
        context.Log($"The simulated market is off: {left} of its lots left the marketplaces.");
    }

    /// <summary>
    /// Prix, catalogue, stock FM et rachat construits à partir de la référence de prix courante : au démarrage, puis après chaque
    /// relevé des prix (sous le verrou de l'étape, stock FM au repos).
    /// </summary>
    private void Build(IMarketplace market, MarketSeller seller)
    {
        {
            PriceReference reference;
            if (priceSync is { HasReference: true }) reference = PriceReference.FromStore(priceSync.StorePath);
            else
            {
                string[] paths = config.PriceExports.Select(path =>
                {
                    if (Path.IsPathRooted(path)) return path;
                    string packaged = Path.Combine(context.PluginDirectory, path);
                    return File.Exists(packaged) ? packaged : Path.Combine(context.DataDirectory, path);
                }).ToArray();
                reference = PriceReference.Load(paths, Path.Combine(context.DataDirectory, "price-cache.json"));
            }
            context.Log($"Price reference: {reference.Count} GIDs; cache={reference.CacheHit}.");
            foreach (string source in reference.Sources) context.Log("Price source: " + source);
            if (market is not IRecipeCatalog catalogue) throw new InvalidOperationException("The server adapter does not provide its recipe catalogue.");
            var recipeCatalog = catalogue.Recipes();
            pricing = new PricingCache(Path.Combine(context.DataDirectory, "craft-cost-cache.json"), reference, recipeCatalog);
            context.Log($"Craft cache: hit={pricing.CacheHit}, fingerprint={pricing.Fingerprint}.");
            pricing.Save();
            if (Lives)
            {
                if (market is not ILivingMarketHost host) throw new InvalidOperationException("The server adapter does not open its marketplaces to a living market.");
                living ??= new LivingMarket(context.DataDirectory, host.LivingHouses(seller), seller.AccountId, config.Living, state.World, Level, context.Log, context.Economy);
            }
            Func<int, decimal?>? unitValue = Lives ? new RealValues(reference, pricing, recipeCatalog).Of : null;

            if (config.EquipmentFamilies.Enabled)
            {
                if (market is not ICalibratedEquipmentMarket familyNative || market is not IEquipmentMarket familyMarket)
                    throw new InvalidOperationException("FM stock capabilities unavailable.");
                try
                {
                    equipmentFamilies = new EquipmentFamilyStock(context.DataDirectory, config.EquipmentFamilies, familyNative, familyMarket,
                        seller, reference, recipeCatalog, context.Log, ReloadFamilySettings, packageDirectory: context.PluginDirectory,
                        living: living?.Equipment, unitValue: unitValue);
                    equipmentFamilies.PageExtra = () => catalogBootstrap?.RenderSection() ?? "";
                    equipmentFamilies.BatchReady = Wake;
                }
                catch (Exception ex) { context.Log($"FM simulator disabled: {ex.GetBaseException().Message}"); }
            }

            var evidence = market is ILotSourceCatalog lotSources ? lotSources.LotSources() : new LotSourceEvidence(new HashSet<int>(), new HashSet<int>(), new HashSet<int>());
            var lotPolicy = new LotPolicy(config.LotLimits, evidence, recipeCatalog);
            context.Log($"Lot sources: harvest={evidence.Harvested.Count}, simple_runes={evidence.SimpleRunes.Count}, boss_drops={evidence.BossDrops.Count}.");
            if (config.CatalogBootstrapEnabled)
            {
                if (market is not ICompleteCatalogNative complete || market is not IResourceBootstrapNative templates)
                    throw new InvalidOperationException("Complete catalog capabilities unavailable.");
                catalogBootstrap = new CatalogBootstrap(context.DataDirectory, complete, templates, seller, reference, pricing,
                    config.MaxUnitPrice, config.CatalogMaxListingsPerHouse, config.CatalogRefreshSeconds, context.Log, config.Catalog, lotPolicy,
                    // The simulator owns this house, even when it fails to start. Keep its existing listings in that case.
                    skipEquipment: config.EquipmentFamilies.Enabled && config.EquipmentFamilies.Simulator?.AllItems == true, unitValue: unitValue);
                if (!Lives) context.SetMarketReferencePrices(catalogBootstrap.ReferencePrices);
            }
            if (living != null)
            {
                living.Use(catalogBootstrap, equipmentFamilies, templates: (IResourceBootstrapNative)market, recipeCatalog, evidence.Harvested, DateTimeOffset.UtcNow);
                context.SetMarketReferencePrices(living.Averages(DateTimeOffset.UtcNow));
                context.SetMarketHistory(living.Trades);
            }
            else if (config.Buyback.Enabled && (catalogBootstrap != null || config.Buyback.Equipment.Enabled))
            {
                if (market is IMarketplaceBuyer purchaser)
                {
                    var craftable = recipeCatalog.Select(r => r.ResultId).ToHashSet();
                    var costs = pricing;
                    long? Offer(int house, int gid, int quantity) => catalogBootstrap?.OfferPrice(house, gid, quantity);
                    decimal? Ingredients(int gid) => craftable.Contains(gid) ? costs.Calculate(gid).Cost : null;
                    long? Craft(int gid) => equipmentFamilies?.CraftOfferPrice(gid);
                    if (buyback != null) buyback.Reprice(Offer, Ingredients, Craft);
                    else
                    {
                        buyback = new Buyback(context.DataDirectory, config.Buyback, seller, purchaser, market as IPlayerNotices,
                            Offer, Ingredients, context.Log, equipmentCraftPrice: Craft);
                        context.Log($"Buyback ready: houses={string.Join(',', buyback.Houses.Order())}, delay={(config.Buyback.Instant ? $"instant+{config.Buyback.SafetySeconds}" : $"{config.Buyback.MinDelaySeconds}-{config.Buyback.MaxDelaySeconds}")}s, startup_scan={config.Buyback.ScanOnStartup}, pending={buyback.Pending}, notices={(market is IPlayerNotices)}.");
                    }
                }
                else context.Log("Buyback disabled: the host offers no system purchase.");
            }
        }
    }

    private void Tick(IMarketplace market, MarketSeller seller)
    {
        if (Stopping) return;
        if (Interlocked.Exchange(ref running, 1) != 0) { Volatile.Write(ref again, 1); return; }
        try
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (priceSync != null && priceSync.Due(now)) priceSync.Start(PricesUpdated);
            if (Volatile.Read(ref rebuildRequested) == 1 && equipmentFamilies is not { Busy: true })
            {
                Volatile.Write(ref rebuildRequested, 0);
                context.Log("Prices updated: rebuilding the market and regenerating everything.");
                Build(market, seller);
                // A living market walks to the new prices by itself, as its lots change.
                if (!Lives) { catalogBootstrap?.RequestRegen(Array.Empty<int>()); equipmentFamilies?.RequestRegen("all"); }
            }
            if (living != null) { StepLiving(living, DateTimeOffset.UtcNow); return; }
            equipmentFamilies?.Step(now);
            if (buyback != null)
            {
                if (!buybackScanned && buyback.ScanOnStartup && market is IMarketplaceSnapshot snapshot) buyback.Scan(snapshot.SnapshotListings(buyback.Houses.ToArray()), now);
                buybackScanned = true;
                buyback.Step(now);
            }
            catalogBootstrap?.Step(config.MaxActionsPerCycle);
        }
        catch (Exception ex) { context.Log("Economy step failed; retry pending: " + ex); }
        finally { Volatile.Write(ref running, 0); if (Interlocked.Exchange(ref again, 0) == 1) Wake(); }
    }

    /// <summary>A living market: its people first, then the pieces of gear that are missing.</summary>
    private void StepLiving(LivingMarket market, DateTimeOffset now)
    {
        // Pieces priced before the market lived are replaced once.
        if (market.Equipment.Opening) equipmentFamilies?.RequestRegen("all");
        if (market.Step(now)) context.SetMarketReferencePrices(market.Averages(now));
        equipmentFamilies?.Step(now.ToUnixTimeSeconds());
    }

    /// <summary>The kamas and ogrines exchange has its own rhythm: a slow marketplace never holds it, nor the reverse.</summary>
    private void StartExchange()
    {
        if (context.Exchange is not { } world || exchangeTimer != null) return;
        if (!config.Enabled) config.Exchange.Enabled = false;
        var exchange = new ExchangeMarket(context.DataDirectory, world, config.Exchange, state.World, context.Log, level: Level);
        exchangeTimer = new Timer(_ =>
        {
            if (Stopping || Interlocked.Exchange(ref exchangeRunning, 1) != 0) return;
            try { exchange.Step(DateTimeOffset.UtcNow); }
            catch (Exception ex) { context.Log("Exchange step failed; retry pending: " + ex.GetBaseException().Message); }
            finally { Volatile.Write(ref exchangeRunning, 0); }
        }, null, TimeSpan.Zero, TimeSpan.FromSeconds(25));
    }

    /// <summary>How dear this world is by now; the real prices when its market does not live.</summary>
    private PriceLevel Level => level ??= Lives ? config.Living.Level(context.DataDirectory) : PriceLevel.Real;
    private PriceLevel? level;

    private Timer? exchangeTimer;
    private int exchangeRunning;

    private void Save()
    {
        string temporary = statePath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(state, JsonOptions));
        File.Move(temporary, statePath, true);
    }

    private readonly CancellationTokenSource stopping = new();
    private int disposed;
    private bool Stopping => stopping.IsCancellationRequested;

    /// <summary>
    /// Arrêt propre, exigé par le rechargement à chaud : plus aucun cycle, relevé ou lot lancé ; le cycle en cours, le relevé des
    /// prix et le lot du simulateur sont attendus (bornés). L'état durable est écrit au fil de l'eau : rien n'est perdu.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 1) return;
        stopping.Cancel();
        var limit = TimeSpan.FromSeconds(30);
        bool clean = true;
        if (timer != null)
        {
            using var done = new ManualResetEvent(false);
            if (timer.Dispose(done)) clean &= done.WaitOne(limit);
        }
        if (exchangeTimer != null)
        {
            using var done = new ManualResetEvent(false);
            if (exchangeTimer.Dispose(done)) clean &= done.WaitOne(limit);
        }
        clean &= SpinWait.SpinUntil(() => Volatile.Read(ref running) == 0, limit);
        if (clean) living?.Save();
        clean &= priceSync?.Stop(TimeSpan.FromSeconds(15)) ?? true;
        clean &= equipmentFamilies?.Stop(TimeSpan.FromSeconds(15)) ?? true;
        context?.Log(clean ? "Stopped cleanly." : "Stop timed out: some background work was still running.");
    }

    public sealed class Config
    {
        public bool Enabled { get; set; }
        /// <summary>Exports de prix de référence (MizanBot), chemins absolus ou relatifs au dossier du mod.</summary>
        public string[] PriceExports { get; set; } = Array.Empty<string>();
        public long MaxUnitPrice { get; set; } = 1_000_000_000;
        public int WorkIntervalSeconds { get; set; } = 1;
        public int MaxActionsPerCycle { get; set; } = 500;
        /// <summary>Catalogue des HDV d'empilables (ressources, consommables, runes, créatures, âmes, cosmétiques).</summary>
        public bool CatalogBootstrapEnabled { get; set; } = true;
        public int CatalogMaxListingsPerHouse { get; set; } = 15000;
        /// <summary>Filet de sécurité : délai maximal entre deux comparaisons état visé / annonces des autres HDV (un achat déclenche une comparaison immédiate).</summary>
        public int CatalogRefreshSeconds { get; set; } = 10;
        public EquipmentFamilyStock.Settings EquipmentFamilies { get; set; } = new();
        public LotPolicy.Settings LotLimits { get; set; } = new();
        /// <summary>Autres HDV : réglages par HDV et règles par catégorie ; valeurs par défaut si la section est absente.</summary>
        public CatalogSettings Catalog { get; set; } = CatalogSettings.Default();
        /// <summary>Rachat des lots des joueurs sous l'offre du plugin (HDV d'empilables).</summary>
        public Buyback.Settings Buyback { get; set; } = new();
        /// <summary>Prix de référence relevés sur MizanBot et normalisés ; remplace priceExports dès qu'une référence existe.</summary>
        public PriceSync.Settings PriceSync { get; set; } = new();
        /// <summary>The simulated sellers and buyers of the marketplaces, all of them.</summary>
        public Switch Market { get; set; } = new();
        /// <summary>A market with people in it, in place of fixed prices, endless stock and buyback.</summary>
        public LivingMarket.Settings Living { get; set; } = new();
        /// <summary>The traders of the kamas and ogrines exchange.</summary>
        public ExchangeMarket.Settings Exchange { get; set; } = new();
    }

    public sealed class Switch { public bool Enabled { get; set; } = true; }

    /// <summary>Identité durable du vendeur système (les autres fichiers d'état appartiennent à chaque module).</summary>
    public sealed class State
    {
        public string SellerLogin { get; set; } = "";
        public string SellerName { get; set; } = "";
        public long SellerAccountId { get; set; }
        public long SellerCharacterId { get; set; }
        /// <summary>What makes the movements of this world's prices its own.</summary>
        public ulong World { get; set; }
    }
}
