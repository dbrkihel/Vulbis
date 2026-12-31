using System.Globalization;
using Vulbis.SimulatedMarket.Hosting;
using Vulbis.ServerMods;

namespace Vulbis.SimulatedMarket.Living;

/// <summary>
/// The whole living market of the marketplaces: what things are worth (<see cref="MarketBalance"/>), the people who trade by
/// the lot (<see cref="LivingCatalog"/>) and those who trade gear (<see cref="LivingEquipment"/>).
/// </summary>
public sealed class LivingMarket
{
    public sealed class Settings
    {
        public bool Enabled { get; set; } = true;
        /// <summary>How much people change their minds about what to buy and to produce, against the usual.</summary>
        public double Volatility { get; set; } = 1;
        /// <summary>How many people buy and sell, against the usual: how fast lots sell and come back.</summary>
        public double Activity { get; set; } = 1;

        /// <summary>The part of the real prices this world opened at, and how strongly they follow its money from there; 0 to stay as it was born.</summary>
        public double BirthLevel { get; set; } = 0.3;
        public double Inflation { get; set; } = 1;

        public PriceLevel Level(string directory) => new(BirthLevel, Inflation, directory);

        public void Validate()
        {
            if (BirthLevel is not (>= 0.05 and <= 2) || Inflation is not (>= 0 and <= 3))
                throw new InvalidDataException("Invalid living market settings: birthLevel 0.05-2, inflation 0-3.");
            if (Volatility is not (>= 0 and <= 5) || Activity is not (>= 0.1 and <= 10))
                throw new InvalidDataException("Invalid living market settings: volatility 0-5, activity 0.1-10.");
        }
    }

    private static readonly TimeSpan Beat = TimeSpan.FromSeconds(30), AveragesEvery = TimeSpan.FromMinutes(10), SaveEvery = TimeSpan.FromMinutes(5);
    private readonly MarketBalance _balance;
    private readonly LivingCatalog _catalog;
    private readonly ulong _world;
    private readonly long _seller;
    private readonly PriceLevel _level;
    private readonly IWorldEconomy? _economy;
    private readonly Action<string> _log;
    private DateTimeOffset _nextBeat, _nextAverages, _nextSave;
    private int _reopen;

    public LivingMarket(string directory, ILivingHouses houses, long sellerAccount, Settings settings, ulong world, PriceLevel level, Action<string> log,
        IWorldEconomy? economy = null)
    {
        (_world, _seller, _level, _economy, _log) = (world, sellerAccount, level, economy, log);
        _balance = new MarketBalance(directory, world, settings.Volatility, level, economy == null ? null : economy.Offerings);
        _catalog = new LivingCatalog(directory, houses, _balance, sellerAccount, settings.Activity, log);
        Equipment = new LivingEquipment(directory, houses, _balance, sellerAccount, settings.Activity, log);
    }

    public LivingEquipment Equipment { get; }
    public int Listings(int house) => _catalog.Listings(house);
    public string Status { get; private set; } = "—";

    /// <summary>What is on sale and what it is worth, at the start and whenever the prices of the real servers have been read again.</summary>
    public void Use(CatalogBootstrap? catalog, EquipmentFamilyStock? equipment, IResourceBootstrapNative templates,
        IReadOnlyList<MarketRecipe> recipes, IReadOnlySet<int> harvested, DateTimeOffset now)
    {
        var known = templates.ResourceTemplates().ToDictionary(t => t.Id);
        var uses = recipes.SelectMany(r => r.Ingredients.Select(i => i.ItemId).Distinct()).GroupBy(i => i).ToDictionary(g => g.Key, g => g.Count());
        Good Of(int gid, int house, int type, double unit)
            => Goods.Of(gid, house, type, known.GetValueOrDefault(gid)?.Level ?? 1, unit, uses.GetValueOrDefault(gid), harvested.Contains(gid), _world, known.GetValueOrDefault(gid)?.VendorPays ?? 0);
        var (kinds, units) = catalog?.Offer() ?? ([], new Dictionary<int, (int House, int Type, double Unit)>());
        var gear = equipment?.Items() ?? [];
        _balance.Use(units.Select(u => Of(u.Key, u.Value.House, u.Value.Type, u.Value.Unit))
            .Concat(gear.Select(g => Of(g.Gid, LivingEquipment.House, g.Type, g.Unit))), recipes, now);
        _catalog.Use(kinds, catalog?.Houses ?? [], _world);
        if (equipment != null) Equipment.Use(equipment.Appraise);
    }

    /// <summary>The market lives up to now; true when the average prices it shows are to be read again.</summary>
    public bool Step(DateTimeOffset now)
    {
        if (now < _nextBeat) return false;
        _nextBeat = now + Beat;
        if (Interlocked.Exchange(ref _reopen, 0) == 1) _catalog.Restart();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        _balance.Step(now);
        _catalog.Step(now);
        Equipment.Step(now);
        Status = $"{now.ToLocalTime():HH:mm:ss}, {clock.ElapsedMilliseconds} ms";
        if (now >= _nextSave) { _nextSave = now + SaveEvery; _balance.Save(); }
        if (now < _nextAverages) return false;
        _nextAverages = now + AveragesEvery;
        if (_economy != null)
        {
            var people = _economy.Wealth().Where(w => w.AccountId != _seller).ToArray();
            _level.Follow(people, now);
            _balance.Peopled(people.Select(p => p.Level).ToArray());
        }
        _log($"Living market: {_catalog.Listings()} lots on sale, {_catalog.SoldForPlayers + Equipment.SoldForPlayers} kamas paid to players so far, prices at {_level.Now:F3} of the real ones, last step {Status}.");
        return true;
    }

    public void Save() => _balance.Save();

    /// <summary>A player (or a bot) has bought a lot, of the market or of another player. Called on the buyer's network thread.</summary>
    public void PlayerBought(MarketPurchase purchase, bool ofTheMarket)
    {
        // What one player sells another never was in the market's stock.
        if (!ofTheMarket) return;
        _balance.Traded(purchase.ItemId, purchase.Quantity);
        if (purchase.HouseId == LivingEquipment.House) Equipment.Bought(purchase.ItemId, DateTimeOffset.UtcNow);
    }

    public IReadOnlyDictionary<int, long> Averages(DateTimeOffset now) => _balance.Averages(now);

    public IReadOnlyList<(DateTimeOffset At, int Quantity, long Price)> Trades(int gid, DateTimeOffset since)
        => _balance.Trades(gid, since, DateTimeOffset.UtcNow);

    /// <summary>All the market's own lots leave and a market of three days takes their place, at the next beat.</summary>
    public string Reopen()
    {
        Volatile.Write(ref _reopen, 1);
        return "Les annonces des hôtels à lots seront renouvelées dans la minute.";
    }

    public IReadOnlyList<(string Label, string Value)> StatusLines(string language)
    {
        string L(string pt, string fr, string en, string es) => language switch { "pt" => pt, "fr" => fr, "es" => es, _ => en };
        string K(long kamas) => kamas.ToString("N0", CultureInfo.GetCultureInfo(language switch { "pt" => "pt-BR", "fr" => "fr-FR", "es" => "es-ES", _ => "en-GB" }));
        return
        [
            (L("Lotes à venda", "Lots en vente", "Lots on sale", "Lotes en venta"), K(new[] { 1261, 1263, 1264, 1265, 1266, 1267 }.Sum(h => (long)_catalog.Listings(h)))),
            (L("Preços diante dos servidores reais", "Prix face aux serveurs réels", "Prices against the real servers", "Precios frente a los servidores reales"), $"{_level.Now:P0}"),
            (L("Pago a jogadores e bots", "Payé aux joueurs et aux bots", "Paid to players and bots", "Pagado a jugadores y bots"), K(_catalog.SoldForPlayers + Equipment.SoldForPlayers)),
            (L("Último passo", "Dernier passage", "Last step", "Último paso"), Status),
        ];
    }
}
