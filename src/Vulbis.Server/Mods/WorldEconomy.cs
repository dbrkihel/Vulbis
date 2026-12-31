using System;
using System.Collections.Generic;
using System.Linq;
using Vulbis.Server.Handlers;
using Vulbis.Server.Managers;
using Vulbis.ServerMods;

namespace Vulbis.Server.Mods;

/// <summary><see cref="IWorldEconomy"/> over the Almanax calendar and the characters of world.db.</summary>
internal sealed class WorldEconomy : IWorldEconomy
{
    public IReadOnlyList<AlmanaxOffering> Offerings(DateTimeOffset from, DateTimeOffset to)
        => Almanax.OfferingsBetween(from, to)
            .Select(day => (day.Begins, Offering: AlmanaxOfferingHandler.OfferingOf(day.Quest)))
            .Where(day => day.Offering is { Bring.ItemId: > 0 })
            .Select(day => new AlmanaxOffering(day.Begins, day.Offering!.Bring.ItemId, Math.Max(1, day.Offering.Bring.ItemCount))).ToArray();

    public IReadOnlyList<CharacterWealth> Wealth()
    {
        var (characters, banks) = DatabaseManager.KamasOwned();
        return characters.GroupBy(c => c.AccountId).SelectMany(account => account.OrderByDescending(c => c.Level)
            .Select((c, place) => new CharacterWealth(c.AccountId, c.Level, c.Kamas + (place == 0 ? banks.GetValueOrDefault(c.AccountId) : 0)))).ToArray();
    }
}
