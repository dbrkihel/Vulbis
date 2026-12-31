using System;
using System.Collections.Generic;
using System.Linq;
using Vulbis.Server.Managers;

namespace Vulbis.Server.Bots;

/// <summary>Which merchants of the world sell what for kamas, and where they stand.</summary>
internal static class Merchants
{
    internal sealed record Offer(int Npc, long MapId, long Price);

    private static readonly Lazy<ILookup<int, Offer>> Offers = new(() =>
        (from spawn in Npcs.AllSpawns.DistinctBy(s => (s.NpcId, s.MapId))
         where NpcShops.Sells(spawn.NpcId) && TokenShops.Of(spawn.NpcId) == null
         from item in NpcShops.CatalogueOf(spawn.NpcId)
         let price = NpcShops.PriceOf(spawn.NpcId, item)
         where price > 0
         select (item, offer: new Offer(spawn.NpcId, spawn.MapId, price))).ToLookup(x => x.item, x => x.offer));

    internal static void Prepare() => _ = Offers.Value;

    /// <summary>The merchants that have an item, the cheapest first.</summary>
    internal static IEnumerable<Offer> Of(int item) => Offers.Value[item].OrderBy(o => o.Price);
}
