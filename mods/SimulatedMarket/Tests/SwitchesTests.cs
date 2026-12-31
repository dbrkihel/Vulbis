using System.Text.Json;
using Vulbis.ServerMods;
using Vulbis.SimulatedMarket.Hosting;
using Xunit;

namespace Vulbis.SimulatedMarket.Tests;

public sealed class SwitchesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("market-switches-").FullName;
    private readonly FakeExchange _exchange = new(() => DateTimeOffset.UtcNow);
    private readonly Native _native = new();

    public void Dispose() => Directory.Delete(_folder, true);

    /// <summary>One start of the server with these switches, long enough for the exchange's first step.</summary>
    private void Start(bool enabled, bool market, bool exchange, Func<bool> until)
    {
        var context = new Context(_folder, _exchange, JsonSerializer.Serialize(new
        {
            enabled,
            market = new { enabled = market },
            exchange = new { enabled = exchange },
            priceSync = new { enabled = false },
            priceExports = new[] { "none.json" },
        }));
        using var plugin = new SimulatedMarketPlugin();
        plugin.Start(context);
        context.Ready!(_native);
        Assert.True(SpinWait.SpinUntil(until, TimeSpan.FromSeconds(20)), string.Join('\n', context.Messages));
    }

    private void SellerFromBefore()
    {
        File.WriteAllText(Path.Combine(_folder, "state.json"),
            """{"SellerLogin": "economy_a", "SellerName": "Economea", "SellerAccountId": 1, "SellerCharacterId": 2, "World": 5}""");
        foreach (string file in new[] { "living-market.json", "living-equipment.json" }) File.WriteAllText(Path.Combine(_folder, file), "{}");
        _native.Lots.AddRange([new(1261, 1, 11, 289, 100, 500), new(1262, 1, 12, 44, 1, 900), new(1261, 7, 13, 289, 1, 6)]);
    }

    [Fact]
    public void The_exchange_lives_without_the_marketplaces()
    {
        Start(true, market: false, exchange: true, () => _exchange.Offers().Any(offer => offer.Trader > 0));
        Assert.Equal(0, _native.SellersMade);
    }

    [Fact]
    public void Marketplaces_turned_off_lose_the_simulated_lots_and_keep_the_players()
    {
        SellerFromBefore();
        Start(true, market: false, exchange: false, () => _native.Lots.Count == 1);
        Assert.Equal(7, Assert.Single(_native.Lots).AccountId);
        Assert.False(File.Exists(Path.Combine(_folder, "living-market.json")));
        Assert.False(File.Exists(Path.Combine(_folder, "living-equipment.json")));
    }

    [Fact]
    public void The_main_switch_turns_both_off_and_keeps_the_players_offers()
    {
        SellerFromBefore();
        long players = _exchange.PlayerOffers(true, 100, 1000);
        _exchange.Update([new(3, true, 50, 1100)], []);
        Start(false, market: true, exchange: true, () => _exchange.Offers().All(offer => offer.Trader == 0) && _native.Lots.Count == 1);
        Assert.Equal(players, Assert.Single(_exchange.Offers()).Id);
    }

    private sealed class Context(string folder, IKamaExchangeWorld exchange, string settings) : IPluginContext
    {
        public List<string> Messages { get; } = [];
        public Action<IMarketplace>? Ready { get; private set; }
        public string PluginDirectory => folder;
        public string? SettingsJson => settings;
        public IKamaExchangeWorld? Exchange => exchange;
        public void WhenMarketplaceReady(Action<IMarketplace> callback) => Ready = callback;
        public void Log(string message) { lock (Messages) Messages.Add(message); }
        public void TransformWelcomeMessage(Func<string, string> transform) { }
        public void TransformGlobalCooldown(Func<int, int, int> transform) { }
    }

    private sealed class Native : IMarketplace, ICompleteCatalogNative, ISyntheticListingBatchControl
    {
        public List<OwnedCatalogListing> Lots { get; } = [];
        public int SellersMade { get; private set; }

        public MarketSeller EnsureSeller(string login, string characterName) { SellersMade++; return new(1, 2); }
        public IReadOnlyList<OwnedCatalogListing> SnapshotCatalogListings(long accountId) => Lots.Where(lot => lot.AccountId == accountId).ToArray();

        public IReadOnlyList<int> RemoveListings(int houseId, MarketSeller seller, IReadOnlyList<MarketListing> listings)
        {
            var ids = listings.Select(lot => lot.Id).ToArray();
            Lots.RemoveAll(lot => lot.HouseId == houseId && lot.AccountId == seller.AccountId && ids.Contains(lot.Id));
            return ids;
        }

        public IReadOnlyList<MarketListing> Listings(int houseId, long accountId) => throw new NotSupportedException();
        public void Add(int houseId, MarketSeller seller, int itemId, int quantity, long price) => throw new NotSupportedException();
        public void ChangePrice(int houseId, long accountId, int listingId, long price) => throw new NotSupportedException();
        public IReadOnlyList<MarketHouseInfo> CatalogHouses() => throw new NotSupportedException();
        public void PublishCatalogItem(int houseId, MarketSeller seller, int itemId, int quantity, long price, int expectedEffects) => throw new NotSupportedException();
    }
}
