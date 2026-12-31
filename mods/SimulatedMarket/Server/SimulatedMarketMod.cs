using System.Text.Json;
using Vulbis.SimulatedMarket.Hosting;
using Vulbis.ServerMods;

namespace Vulbis.SimulatedMarket.Server;

/// <summary>
/// SimulatedMarket en paquet natif de Jondo (<c>mods/simulated-market/</c>). Le cœur du plugin est inchangé : ce point d'entrée lui
/// fournit, à la place du chargeur Harmony, un contexte et un marché construits sur les services du contrat
/// (<see cref="IMarketplaceWorld"/>, <see cref="IWorldStorage"/>, <see cref="IAlignmentWorld"/>) et sur le hook
/// <see cref="IMarketplaceEvents"/>. Réglages : fenêtre Mods du serveur (fichier <c>mods/config/simulated-market.json</c>), avec le
/// <c>config.json</c> du paquet comme valeurs par défaut.
/// </summary>
public sealed class SimulatedMarketMod : IServerMod
{
    private IServerModHost host = null!;
    private NativeContext context = null!;
    private SimulatedMarketPlugin? plugin;

    public void Initialize(IServerModHost host)
    {
        this.host = host;
        if (string.IsNullOrEmpty(host.PackageDirectory))
            throw new InvalidOperationException("The host gives no package folder: this server is older than the marketplace extension.");
        IItemWorld? items = null;
        try { items = host.GetService<IItemWorld>(); }
        catch (InvalidOperationException) { host.Log("No item service on this server: forged equipment stays off."); }
        var market = new NativeMarket(host.GetService<IMarketplaceWorld>(), host.GetService<IWorldStorage>(),
            host.GetService<IAlignmentWorld>(), items, host.PackageDirectory, host.Log);
        var economy = new SimulatedMarketPlugin();
        string dataDirectory = host.DataDirectory;
        Directory.CreateDirectory(dataDirectory);
        IKamaExchangeWorld? exchange = null;
        try { exchange = host.GetService<IKamaExchangeWorld>(); }
        catch (InvalidOperationException) { host.Log("No kamas and ogrines exchange on this server."); }
        IWorldEconomy? world = null;
        try { world = host.GetService<IWorldEconomy>(); }
        catch (InvalidOperationException) { host.Log("This server does not tell its calendar nor its money: prices follow neither."); }
        context = new NativeContext(host, market, economy, dataDirectory, exchange, world);
        host.RegisterHook<IMarketplaceEvents>(context);
        host.RegisterHook<IMarketplaceReferencePrices>(context);
        host.RegisterHook<IMarketplaceTradeHistory>(context);
        plugin = economy;
        host.RegisterCleanup(() => plugin?.Dispose());
        plugin.Start(context);
        host.RegisterHook<IMarketplacePurchaseEffects>(context);
        host.RegisterHook<IItemCraftEffects>(context);
        host.RegisterHook<IItemEffectPresentation>(context);
    }

    /// <summary>Services en ligne : la préparation (prix, plan du catalogue, vendeur) tourne en arrière-plan, sans retarder le serveur.</summary>
    public void StartGameplay() => ready = Task.Run(() =>
    {
        try { context.Ready(); }
        catch (Exception ex) { host.Log("Economy startup failed: " + ex); }
    });

    private Task? ready;

    /// <summary>
    /// Arrêt propre (fin du serveur ou rechargement à chaud) : le plugin cesse tout travail, puis la préparation encore en cours est
    /// attendue, bornée, pour que plus rien du paquet ne tourne quand Jondo le décharge.
    /// </summary>
    public void Shutdown()
    {
        plugin?.Dispose();
        if (ready is { IsCompleted: false } pending && !pending.Wait(TimeSpan.FromSeconds(60)))
            host.Log("Stop: the startup preparation was still running after 60 s.");
        plugin = null;
    }

    /// <summary>Réglages enregistrés depuis la fenêtre du serveur : appliqués à chaud quand le plugin le peut.</summary>
    public bool ApplySettings(JsonElement settings) => plugin?.ApplySettings(settings.GetRawText()) == true;

    public string? ValidateSettings(JsonElement settings, string language) => SimulatedMarketPlugin.Check(settings.GetRawText());

    public IReadOnlyList<ServerModStatusLine> Status(string group, string language)
        => plugin?.StatusLines(group, language).Select(line => new ServerModStatusLine(line.Label, line.Value)).ToArray() ?? [];

    public string? RunAction(string action, string language) => plugin?.RunAction(action);

    public string? Label(string kind, string value, string language) => plugin?.Label(kind, value);
}

/// <summary>Contexte attendu par le plugin, construit sur l'hôte natif ; relaie aussi les événements HDV du contrat.</summary>
internal sealed class NativeContext(IServerModHost host, NativeMarket market, SimulatedMarketPlugin economy, string dataDirectory, IKamaExchangeWorld? exchange,
    IWorldEconomy? world)
    : IPluginContext, IMarketplaceEvents, IMarketplaceReferencePrices, IMarketplaceTradeHistory, IMarketplacePurchaseEffects, IItemCraftEffects, IItemEffectPresentation
{
    private Action<IMarketplace>? ready;
    private IReadOnlyDictionary<int, long> references = new Dictionary<int, long>();
    private readonly List<Action<MarketPurchase>> purchases = new();
    private readonly List<Action<MarketListed>> listed = new();
    private readonly Lazy<HashSet<int>> equipmentTypes = new(market.EquipmentTypes);
    private readonly Func<long, long?> purchasedCeiling = economy.PurchasedEquipmentCeiling;

    public string PluginDirectory => host.PackageDirectory;
    public string DataDirectory => dataDirectory;
    /// <summary>Réglages tenus par Jondo (mods/config/simulated-market.json par-dessus le config.json du paquet).</summary>
    public string? SettingsJson => host.Settings.ValueKind == JsonValueKind.Object ? host.Settings.GetRawText() : null;
    public void Log(string message) => host.Log(message);
    public void WhenMarketplaceReady(Action<IMarketplace> callback) => ready = callback;
    public void Ready() => ready?.Invoke(market);
    public void OnMarketplacePurchase(Action<MarketPurchase> handler) => purchases.Add(handler);
    public void OnMarketplaceListed(Action<MarketListed> handler) => listed.Add(handler);
    /// <summary>Commande du plugin, réservée à l'administrateur (rôle vérifié par Jondo, comme pour ses propres commandes).</summary>
    public void RegisterChatCommand(string name, Func<long, string, string> handler)
        => host.RegisterCommand("." + name, Vulbis.Launcher.Roles.Administrador, request => handler(request.AccountId, request.Arguments));
    public void SetMarketReferencePrices(IReadOnlyDictionary<int, long> prices) => Volatile.Write(ref references, prices);
    public IReadOnlyDictionary<int, long> ReferencePrices() => Volatile.Read(ref references);
    public bool FollowSales => economy.Lives;
    private Func<int, DateTimeOffset, IReadOnlyList<(DateTimeOffset At, int Quantity, long Price)>>? history;
    public void SetMarketHistory(Func<int, DateTimeOffset, IReadOnlyList<(DateTimeOffset At, int Quantity, long Price)>> trades) => Volatile.Write(ref history, trades);
    public IReadOnlyList<MarketplaceTrade> Trades(int itemId, DateTimeOffset since)
        => Volatile.Read(ref history)?.Invoke(itemId, since).Select(t => new MarketplaceTrade(t.At, t.Quantity, t.Price)).ToArray() ?? [];
    public IKamaExchangeWorld? Exchange => exchange;
    public IWorldEconomy? Economy => world;
    public void TransformWelcomeMessage(Func<string, string> transform) { }
    public void TransformGlobalCooldown(Func<int, int, int> transform) { }

    public string? PurchasedEffects(MarketplaceListing listing, string effects)
        => !economy.Lives && listing.HouseId == EquipmentProvenance.House && listing.Quantity == 1 && listing.Price > 0
           && economy.IsReadySeller(listing.SellerAccountId, listing.SellerCharacterId)
            ? EquipmentProvenance.MarkPurchase(effects, listing.Price)
            : null;

    public string? CraftedEffects(int itemId, int itemType, string effects)
        => economy.TracksPlayerCrafts && equipmentTypes.Value.Contains(itemType) ? EquipmentProvenance.MarkCraft(effects) : null;

    public ItemEffectPresentation? Present(int action, long value, string? text, string language)
        => EquipmentProvenance.Present(action, value, text, language, purchasedCeiling);

    public void ListingBought(MarketplaceListing listing, long buyerCharacterId)
    {
        var purchase = new MarketPurchase(listing.HouseId, listing.Id, listing.SellerAccountId, listing.ItemId, listing.Quantity, listing.Price, buyerCharacterId);
        foreach (var handler in purchases) handler(purchase);
    }

    public void ListingAdded(MarketplaceListing listing) => Raise(listing, false);
    public void ListingPriceChanged(MarketplaceListing listing, long previousPrice) => Raise(listing, true);

    private void Raise(MarketplaceListing listing, bool changed)
    {
        var origin = listing.HouseId == EquipmentProvenance.House ? EquipmentProvenance.Read(listing.Effects) : default;
        var e = new MarketListed(listing.HouseId, listing.Id, listing.SellerAccountId, listing.SellerCharacterId, listing.ItemId, listing.Quantity, listing.Price, changed,
            origin.PaidToMarket, origin.PlayerCrafted);
        foreach (var handler in listed) handler(e);
    }
}
