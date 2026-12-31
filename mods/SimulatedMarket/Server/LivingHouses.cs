using Vulbis.SimulatedMarket.Living;
using Vulbis.SimulatedMarket.Hosting;
using Vulbis.ServerMods;

namespace Vulbis.SimulatedMarket.Server;

/// <summary>The server's marketplaces for the living market, whose people all sell and buy under the market's own account.</summary>
internal sealed class LivingHouses(NativeMarket market, IMarketplaceWorld world, MarketSeller seller) : ILivingHouses
{
    private readonly MarketplaceSeller _seller = new(seller.AccountId, seller.CharacterId);

    public IReadOnlyList<LotOnSale> Lots(IReadOnlyCollection<int> houses)
        => houses.SelectMany(world.Listings).Select(l => new LotOnSale(l.Id, l.HouseId, l.ItemId, l.Quantity, l.Price, l.SellerAccountId,
            NativeMarket.LevelIn(l.Effects), l.HouseId == LivingEquipment.House ? l.Effects : null)).ToArray();

    public IReadOnlyList<CatalogPublishResult> Publish(IReadOnlyList<CatalogToPublish> lots) => market.PublishCatalogBatch(seller, lots);

    public void Withdraw(IReadOnlyList<int> ids) => world.Withdraw(_seller, ids);

    public bool Buy(int id, long price) => world.BuyForMarket(id, price, _seller) != null;
}

internal sealed partial class NativeMarket
{
    public ILivingHouses LivingHouses(MarketSeller seller) => new LivingHouses(this, world, seller);
}
