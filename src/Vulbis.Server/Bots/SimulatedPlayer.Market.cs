using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Vulbis.Server.Managers;
using Vulbis.Server.Network;
using Vulbis.ServerMods;

namespace Vulbis.Server.Bots;

/// <summary>Why a bot goes to the marketplace: it has outgrown its outfit, it has goods to sell, or it is short of kamas.</summary>
internal sealed partial class SimulatedPlayer
{
    /// <summary>An outfit is looked over again every so many levels; sooner is only for the first ones.</summary>
    private const int LevelsPerOutfit = 5;

    private IEnumerable<Intent> MarketIntents(GameSession session)
    {
        if (PlayerbotOptions?.EnableEconomy != true || _queuedSince != null) yield break;
        int level = session.State.CharacterLevel;
        bool outgrown = level / LevelsPerOutfit != _gearedLevel / LevelsPerOutfit;
        bool due = DateTime.UtcNow >= _nextGearAt;
        if (!due && !outgrown) yield break;
        double poverty = Poverty(session);
        int goods = SpareGear(session).Count() + Bag(session).Count(i => i.Quantity >= 40 && Spare(session, i.Template) >= 40);
        System.Threading.Tasks.Task<bool> Visit(CancellationToken stop) => GearUpAsync(session, stop);
        if (outgrown && poverty < 0.9)
            yield return Wants(PlayerbotActivity.Equipment, "market", 0.48, $"level {level} now: looks for equipment to match", Visit);
        else if (due && goods > 0)
            yield return Wants(PlayerbotActivity.Equipment, "market", 0.26 + 0.05 * Math.Min(4, goods) + 0.15 * poverty,
                $"has {goods} kind(s) of goods to sell", Visit);
        else if (due && poverty < 0.7)
            yield return Wants(PlayerbotActivity.Equipment, "market", 0.24, "has kamas to spend and looks for something better", Visit);
    }
}
