using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Vulbis.Server.Handlers;
using Vulbis.Server.Managers;
using Vulbis.Server.Network;
using Vulbis.World.Maps;
using Game = Vulbis.Protocol.Game;

namespace Vulbis.Server.Bots;

/// <summary>
/// How a bot gets hold of an item it needs, for a quest, a recipe or the day's offering: picked,
/// hunted, made or bought, whichever it reckons takes least of its time.
/// </summary>
internal sealed partial class SimulatedPlayer
{
    private enum Way { Gather, Hunt, Make, Buy, Shop }

    /// <summary>One way to an item, and the minutes it should take.</summary>
    private sealed record Source(Way Way, double Minutes, int Monster = 0, RecipeDefinition? Recipe = null, int House = 0, Merchants.Offer? Vendor = null);

    private const double MinutesPerHarvest = 0.25, MinutesPerFight = 2.5, MinutesToGetThere = 3, MinutesAtTheBench = 5;

    /// <summary>Longer than this and it is not worth the trouble: something else is done meanwhile.</summary>
    private const double PatienceMinutes = 150;

    /// <summary>How deep it follows ingredients that have to be made themselves.</summary>
    private const int RecipeDepth = 2;

    private readonly Dictionary<(int Item, long Map), DateTime> _dryResources = new();

    private static bool Reaches(GameSession session, Resources.Resource resource)
        => session.State.JobLevel(resource.JobId) >= resource.LevelMin;

    /// <summary>What a minute of its time brings in, roughly: what it weighs a price against.</summary>
    private static double KamasPerMinute(GameSession session) => 25 + 12.0 * session.State.CharacterLevel;

    /// <summary>The quickest way to so many of an item, or null when it has none in reach.</summary>
    private Source? SourceOf(GameSession session, int item, int count, int depth = 0)
    {
        var ways = new List<Source>();
        if (PlayerbotOptions?.EnableGathering == true && QuestResources.Value.TryGetValue(item, out var plants)
            && plants.Any(r => Reaches(session, r)))
            ways.Add(new(Way.Gather, MinutesToGetThere + count * MinutesPerHarvest));

        if (PlayerbotOptions?.AutonomousFights > 0 && PreyFor(session, item) is { } prey)
            ways.Add(new(Way.Hunt, MinutesToGetThere + count * 100 / prey.Percent * MinutesPerFight, Monster: prey.Monster));

        if (PlayerbotOptions?.EnableEconomy == true && HouseFor(item) is > 0 and var house
            && CheapestOffer(house, item, 1, Spendable(session)) is { } offer && offer.Price * count <= Spendable(session))
            ways.Add(new(Way.Buy, MinutesToGetThere + offer.Price * count / KamasPerMinute(session), House: house));

        if (VendorOf(session, item, count) is { } vendor)
            ways.Add(new(Way.Shop, MinutesToGetThere + vendor.Price * count / KamasPerMinute(session), Vendor: vendor));

        if (depth < RecipeDepth && PlayerbotOptions?.EnableCrafting == true && RecipeManager.TryGetByResult(item, out var recipe)
            && session.State.JobLevel(recipe.JobId) >= recipe.ResultLevel && recipe.JobId != Handlers.WorkshopHandler.BaseJob
            && MinutesToMake(session, recipe, count, depth) is { } minutes)
            ways.Add(new(Way.Make, minutes, Recipe: recipe));

        return ways.Where(w => w.Minutes <= PatienceMinutes).MinBy(w => w.Minutes);
    }

    /// <summary>The minutes a recipe takes with everything it lacks, or null when some of it is out of reach.</summary>
    private double? MinutesToMake(GameSession session, RecipeDefinition recipe, int count, int depth)
    {
        double minutes = MinutesAtTheBench;
        foreach (var ingredient in recipe.Ingredients)
        {
            int missing = ingredient.Quantity * count - HowMany(session, ingredient.ItemId);
            if (missing <= 0) continue;
            if (SourceOf(session, ingredient.ItemId, missing, depth + 1) is not { } source) return null;
            minutes += source.Minutes;
        }
        return minutes;
    }

    /// <summary>The most it would part with for something it really needs: more than on a whim, never all it has.</summary>
    private static long Spendable(GameSession session) => session.State.Kamas * 2 / 5;

    /// <summary>The likeliest dropper of an item, to it as things stand, among the monsters it can take on.</summary>
    private HuntingGrounds.Dropper? PreyFor(GameSession session, int item)
    {
        int most = DaresLevels(session);
        foreach (var dropper in HuntingGrounds.DroppersOf(item))
            if (HuntingGrounds.LevelOf(dropper.Monster) <= most * 0.6
                && (dropper.Criterion.Length == 0 || PlayerCriteria.Met(dropper.Criterion, session.State.MapId))
                && HuntingGrounds.Of(dropper.Monster).Any(g => !_unreachable.Contains(g.SubArea)))
                return dropper;
        return null;
    }

    /// <summary>
    /// One step towards so many of an item. True while it is getting somewhere; what is still
    /// missing is looked at again next time, so an errand can be left and taken up again.
    /// </summary>
    private async Task<bool> ProcureAsync(GameSession session, int item, int count, CancellationToken stop, int depth = 0)
    {
        int missing = count - HowMany(session, item);
        if (missing <= 0) return true;
        Source? way;
        using (await session.EnterTurnAsync())
        using (SessionContext.Push(session))
            way = SourceOf(session, item, missing, depth);
        if (way is not { } source) return false;
        switch (source.Way)
        {
            case Way.Gather:
                return await GatherItemAsync(session, item, missing, stop);
            case Way.Hunt:
                return await HuntMonsterAsync(session, source.Monster, 1, stop);
            case Way.Buy:
                BeginMarketVisit(session, Spendable(session));
                int had = HowMany(session, item);
                await AtCounterAsync(session, source.House, () => BuyLotsAsync(session, source.House, item, missing, stop, share: 1), stop);
                return HowMany(session, item) > had;
            case Way.Shop:
                return await BuyFromVendorAsync(session, source.Vendor!, item, missing, stop);
            default:
                return await MakeAsync(session, source.Recipe!, missing, stop, depth);
        }
    }

    /// <summary>The merchant it can afford so many of an item from, if one sells it for kamas.</summary>
    private Merchants.Offer? VendorOf(GameSession session, int item, int count)
        => Merchants.Of(item).FirstOrDefault(o => o.Price * count <= Spendable(session) && !_uselessVendors.Contains((o.Npc, item)));

    /// <summary>The merchants that turned out not to sell it something: they ask for conditions it does not meet.</summary>
    private readonly HashSet<(int Npc, int Item)> _uselessVendors = new();

    private async Task<bool> BuyFromVendorAsync(GameSession session, Merchants.Offer vendor, int item, int count, CancellationToken stop)
    {
        int had = HowMany(session, item);
        if (await GoToAsync(session, map => map == vendor.MapId, stop, ManagedErrandSearchLimit)
            && Npcs.OnMap(vendor.MapId).FirstOrDefault(n => n.NpcId == vendor.Npc) is { } npc)
        {
            await WalkUpToAsync(session, npc.Cell, stop);
            await SendAsync(new Game.NpcGenericActionRequest(Npcs.Trade, vendor.MapId, checked((int)npc.ContextualId)));
            await Task.Delay(_dice.Next(1200, 3000), stop);
            await SendAsync(new Game.ExchangeBuyRequest(item, count));
            await Task.Delay(500, stop);
            await SendAsync(new Game.DialogLeaveRequest());
        }
        if (HowMany(session, item) > had)
        {
            PlayerbotTally.Count("bought from merchants", HowMany(session, item) - had);
            return true;
        }
        _uselessVendors.Add((vendor.Npc, item));
        return false;
    }

    /// <summary>One step towards a recipe made so many times: the first ingredient it lacks, then the bench.</summary>
    private async Task<bool> MakeAsync(GameSession session, RecipeDefinition recipe, int count, CancellationToken stop, int depth = 0)
    {
        foreach (var ingredient in recipe.Ingredients)
            if (HowMany(session, ingredient.ItemId) < ingredient.Quantity * count)
                return await ProcureAsync(session, ingredient.ItemId, ingredient.Quantity * count, stop, depth + 1);
        return await CraftBatchAsync(session, recipe, count, stop);
    }

    /// <summary>Goes to where a resource grows and picks what is ripe of it there.</summary>
    private async Task<bool> GatherItemAsync(GameSession session, int item, int wanted, CancellationToken stop)
    {
        var now = DateTime.UtcNow;
        foreach (var dry in _dryResources.Where(d => d.Value <= now).Select(d => d.Key).ToArray()) _dryResources.Remove(dry);
        var maps = QuestResources.Value[item].Where(r => Reaches(session, r) && !_dryResources.ContainsKey((item, r.MapId)))
            .Select(r => r.MapId).ToHashSet();
        if (maps.Count == 0 || !await GoToAsync(session, maps.Contains, stop, ManagedErrandSearchLimit)) return false;

        long map = session.State.MapId;
        int had = HowMany(session, item);
        for (int picked = 0; picked < GatheredAtOnce && HowMany(session, item) - had < wanted; picked++)
        {
            ThrowIfAutonomousPartyPriority();
            if (!await GatherAsync(session, stop, item) || session.State.MapId != map || session.State.IsInFight) break;
        }
        if (HowMany(session, item) == had) _dryResources[(item, map)] = now + Resources.Regrowth / 2;
        // Finding a place already picked is part of the search, not a failure of it.
        return true;
    }

    /// <summary>
    /// How far out of its way it goes for a resource it did not come for: a few steps, and a little
    /// more for one of the profession it lives by.
    /// </summary>
    private const int StepsAside = 5, StepsAsideForItsTrade = 10;

    /// <summary>How many of them it takes on one visit to a map: the errand comes first.</summary>
    private const int PickedInPassing = 2;

    /// <summary>What it has picked in passing on the map it stands on.</summary>
    private (long Map, int Picked) _inPassing;

    /// <summary>The nearest full resource beside it that its professions reach, or null.</summary>
    internal static Resources.Resource? AtHand(IEnumerable<Resources.Resource> onMap, int cell, Func<int, int> levelIn,
        int trade, Func<Resources.Resource, bool> full)
        => onMap.Where(r => !r.IsCopy && levelIn(r.JobId) >= r.LevelMin
                && MapGeometry.Distance(cell, r.Cell) <= (r.JobId == trade ? StepsAsideForItsTrade : StepsAside) && full(r))
            .MinBy(r => MapGeometry.Distance(cell, r.Cell));

    /// <summary>
    /// Whoever is somewhere for a quest or a fight picks up the ore or the plant beside them before
    /// going on, as players do.
    /// </summary>
    private async Task PickWhatIsAtHandAsync(GameSession session, CancellationToken stop)
    {
        if (PlayerbotOptions?.EnableGathering != true || OverloadRestriction.IsOverloaded(session.State)) return;
        long map = session.State.MapId;
        if (_inPassing.Map != map) _inPassing = (map, 0);
        while (_inPassing.Picked < PickedInPassing)
        {
            ThrowIfAutonomousPartyPriority();
            if (_closed || session.State.IsInFight || session.State.MapId != map) return;
            var resource = AtHand(Resources.On(map), session.State.CellId, session.State.JobLevel, MyVocation.Gathering,
                r => Resources.StateOf(map, r.ElementId) == ResourceState.Full);
            if (resource == null) return;
            // Counted before the walk: one it cannot get to is not tried again and again.
            _inPassing.Picked++;
            int had = HowMany(session, resource.ItemId);
            await PickAsync(session, resource, stop);
            if (HowMany(session, resource.ItemId) > had) PlayerbotTally.Count("picked in passing");
        }
    }

    /// <summary>Looks for a monster over the grounds it roams, and fights a group that has enough of them.</summary>
    private Task<bool> HuntMonsterAsync(GameSession session, int monster, int atOnce, CancellationToken stop)
    {
        var maps = HuntingGrounds.Of(monster).SelectMany(g => g.Maps).ToHashSet();
        return maps.Count == 0 ? Task.FromResult(false)
            : HuntAsync(session, g => g.Members.Count(m => m.Monster.Id == monster) >= atOnce, maps.Contains, stop);
    }
}
