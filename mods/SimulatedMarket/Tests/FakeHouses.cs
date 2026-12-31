using Vulbis.SimulatedMarket.Living;
using Vulbis.SimulatedMarket.Hosting;

namespace Vulbis.SimulatedMarket.Tests;

/// <summary>The marketplaces in memory.</summary>
internal sealed class FakeHouses : ILivingHouses
{
    public const long Market = 1, Player = 7;
    private readonly Dictionary<int, LotOnSale> _lots = new();
    private int _next;
    public List<LotOnSale> Sold { get; } = [];
    public HashSet<int> Refuses { get; } = [];
    public int Published { get; private set; }

    public IEnumerable<LotOnSale> All => _lots.Values;
    public IEnumerable<LotOnSale> Of(int gid, int quantity) => _lots.Values.Where(l => l.Gid == gid && l.Quantity == quantity).OrderBy(l => l.Price);

    public int Put(int house, int gid, int quantity, long price, long seller = Player, string? effects = null)
    {
        _lots[++_next] = new(_next, house, gid, quantity, price, seller, null, effects);
        return _next;
    }

    /// <summary>The player buys the cheapest.</summary>
    public LotOnSale Take(int gid, int quantity)
    {
        var lot = Of(gid, quantity).First();
        _lots.Remove(lot.Id);
        return lot;
    }

    public IReadOnlyList<LotOnSale> Lots(IReadOnlyCollection<int> houses) => _lots.Values.Where(l => houses.Contains(l.House)).ToArray();

    public IReadOnlyList<CatalogPublishResult> Publish(IReadOnlyList<CatalogToPublish> lots) => lots.Select(l =>
    {
        if (Refuses.Contains(l.ItemId)) return new CatalogPublishResult(0, "no");
        Published++;
        _lots[++_next] = new(_next, l.HouseId, l.ItemId, l.Quantity, l.Price, Market, l.Level);
        return new CatalogPublishResult(_next, null);
    }).ToArray();

    public void Withdraw(IReadOnlyList<int> ids) { foreach (int id in ids) if (!_lots.Remove(id)) throw new InvalidOperationException("Not on sale."); }

    public bool Buy(int id, long price)
    {
        if (!_lots.TryGetValue(id, out var lot) || lot.Price != price) return false;
        _lots.Remove(id);
        Sold.Add(lot);
        return true;
    }
}
