using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Vulbis.Server.Handlers;
using Vulbis.Server.Managers;
using Vulbis.Server.Network;
using Vulbis.ServerMods;
using Vulbis.World.Fights;
using Vulbis.World.Maps;
using Game = Vulbis.Protocol.Game;

namespace Vulbis.Server.Bots;

/// <summary>
/// The breeder's trade. It catches wild mounts with a net, puts them in the best paddock its level
/// opens, works their love, maturity and stamina up with fuel -- minding their mood, which each of
/// the three asks different --, breeds the pairs that are ready and goes back every so often.
/// </summary>
internal sealed partial class SimulatedPlayer
{
    /// <summary>A paddock gauge's fuel it can make: what it is, which gauge it fills, by how much and up to where.</summary>
    private sealed record Fuel(int Item, int Gauge, int Amount, int Cap, int Level);

    private static readonly Lazy<Fuel[]> Fuels = new(() => RecipeManager.All.Where(r => r.JobId == Breeding.BreederJob)
        .Select(r => BreedingHandler.FuelOf(r.ResultId) is { Amount: > 0 } f ? new Fuel(r.ResultId, f.Gauge, f.Amount, f.Cap, r.ResultLevel) : null)
        .OfType<Fuel>().ToArray());

    private static readonly (int PaddockGauge, int RideGauge)[] Works =
        [(Stable.DragoButt, 1), (Stable.DrinkingTrough, 2), (Stable.Blaster, 3)];

    /// <summary>The mounts it wants to have in hand, and the fuel it brings for a gauge that has run dry.</summary>
    private const int MountsWanted = 6, FuelUnits = 10;

    private static readonly TimeSpan BetweenVisits = TimeSpan.FromMinutes(40);

    private DateTime _nextStableVisit = DateTime.UtcNow.AddMinutes(Random.Shared.Next(1, 15));
    private int _mountsInHand = -1, _fuelLacking;

    private IEnumerable<Intent> BreedingIntents(GameSession session)
    {
        if (PlayerbotOptions?.EnableBreeding != true || !MyVocation.Breeds) yield break;
        int level = session.State.JobLevel(Breeding.BreederJob);
        // Each is the breeder of its own paddock: the best its level opens.
        if (Breeding.Paddocks.Where(p => Breeding.Opens(p, level)).MaxBy(p => p.MinLevel) is not { } paddock) yield break;
        if (_mountsInHand < 0) _mountsInHand = Stable.Of(_characterId).Count(r => Rides.IsFertile(r.Effects));

        int carried = Bag(session).Count(i => Rides.IsRide(i.Template));
        bool due = DateTime.UtcNow >= _nextStableVisit;
        if (_fuelLacking != 0 && HowMany(session, _fuelLacking) < FuelUnits)
            yield return Wants(PlayerbotActivity.Breeding, "breed:fuel", 0.44, $"its paddock needs {NameOf(_fuelLacking)}",
                stop => ProcureAsync(session, _fuelLacking, FuelUnits, stop));
        else if (carried > 0 || _mountsInHand > 0 && (due || _fuelLacking != 0))
            yield return Wants(PlayerbotActivity.Breeding, "breed:tend", carried > 0 ? 0.50 : 0.42,
                carried > 0 ? $"takes {carried} mount(s) to its paddock" : $"sees how its {_mountsInHand} mounts are doing",
                stop => TendPaddockAsync(session, paddock, stop));

        if (_mountsInHand + carried < MountsWanted && NetToUse(session) is { } net && PreyOf(session, net) is { } wild)
            yield return Wants(PlayerbotActivity.Breeding, "breed:catch", 0.40, $"wants to catch {PlayerbotTexts.MonsterName(wild)} for its paddock",
                stop => CatchMountsAsync(session, net, wild, stop));
    }

    // ─── Catching ────────────────────────────────────────────────────────

    /// <summary>The net it carries, or the simplest it can get.</summary>
    private static Breeding.CaptureNet? NetToUse(GameSession session)
    {
        var nets = RecipeManager.All.Where(r => r.JobId == Breeding.BreederJob).Select(r => Breeding.NetByItem(r.ResultId)).OfType<Breeding.CaptureNet>().ToArray();
        return nets.FirstOrDefault(n => Items(session).Any(i => i.Template == n.Item))
            ?? nets.MinBy(n => RecipeManager.TryGetByResult(n.Item, out var recipe) ? recipe.ResultLevel : int.MaxValue);
    }

    /// <summary>One of the net's wild mounts that it can beat, always the same for a while.</summary>
    private int? PreyOf(GameSession session, Breeding.CaptureNet net)
    {
        var within = net.Wild.Where(m => HuntingGrounds.LevelOf(m) is > 0 and var l && l <= DaresLevels(session) && HuntingGrounds.Of(m).Any()).ToArray();
        return within.Length == 0 ? null : within[_number % within.Length];
    }

    private async Task<bool> CatchMountsAsync(GameSession session, Breeding.CaptureNet net, int wild, CancellationToken stop)
    {
        if (WornIn(session, RideCapture.ConsumableSlot)?.Template != net.Item)
        {
            if (InBag(session, net.Item) is not { } item) return await ProcureAsync(session, net.Item, 1, stop);
            await EquipAsync(item.Uid, RideCapture.ConsumableSlot);
            await Task.Delay(500, stop);
            if (WornIn(session, RideCapture.ConsumableSlot)?.Template != net.Item) return false;
        }
        return await HuntMonsterAsync(session, wild, 1, stop);
    }

    /// <summary>
    /// With a net on, the first thing in a fight against wild mounts is to throw it over one: it
    /// works once a fight, and what it marks is the catcher's when the fight is won.
    /// </summary>
    private async Task ThrowNetAsync(FightInstance fight, long who)
    {
        if (who != _characterId || !MyVocation.Breeds || Session is not { } session || fight.KoliseoMode >= 0) return;
        if (Breeding.NetByItem(WornIn(session, RideCapture.ConsumableSlot)?.Template ?? 0) is not { } net) return;
        List<int>? path = null;
        int target = -1;
        await FightHandler.InTurnAsync(fight, () =>
        {
            var me = fight.Buscar(who);
            if (me is not { IsAlive: true } || !RideCapture.MayCast(fight, me, net.Spell)) return Task.CompletedTask;
            var spell = FightHandler.TacticsFor(me, [(net.Spell, 1)]).FirstOrDefault();
            if (spell == null || me.CurrentAP < spell.Cost) return Task.CompletedTask;
            var prey = fight.Rojo.Concat(fight.Azul).Where(f => f.IsAlive && f.TeamId != me.TeamId && net.Wild.Contains(f.MonsterId))
                .OrderBy(f => MapGeometry.Distance(me.CellId, f.CellId)).FirstOrDefault();
            if (prey == null) return Task.CompletedTask;
            bool Reaches(int cell) => MapGeometry.Distance(cell, prey.CellId) is var d && d >= spell.MinRange && d <= spell.MaxRange;
            if (Reaches(me.CellId)) target = prey.CellId;
            else if (MonsterTactics.Reachable(FightHandler.BoardOf(fight), me).Where(c => Reaches(c.Key)).OrderBy(c => c.Value.Count)
                         .Select(c => c.Value).FirstOrDefault() is { Count: > 1 } way)
                (path, target) = (way, prey.CellId);
            return Task.CompletedTask;
        });
        if (target < 0 || fight.Buscar(who) is not { } fighter) return;
        if (path != null && !await WalkInFightAsync(fight, fighter, path)) return;
        await CastInFightAsync(fight, fighter, net.Spell, target, party: false, fighter.LanzadosEsteTurno.GetValueOrDefault(net.Spell));
        PlayerbotTally.Count("nets thrown");
    }

    // ─── The paddock ─────────────────────────────────────────────────────

    /// <summary>A visit: brings what it caught, breeds who is ready, and leaves the gauges working for the rest.</summary>
    private async Task<bool> TendPaddockAsync(GameSession session, Breeding.Paddock paddock, CancellationToken stop)
    {
        if (!await GoToAsync(session, m => m == paddock.MapId, stop, ManagedErrandSearchLimit)) return false;
        var gate = InteractiveRegistry.OnMap(paddock.MapId).SelectMany(i => i.Actions.Select(a => (i.Element, Action: a)))
            .FirstOrDefault(i => i.Action.Kind == InteractiveActionKind.PaddockGate);
        if (gate.Action == null) return false;
        await WalkNextToAsync(session, gate.Element.Cell, stop);
        await UseInteractiveAsync(gate.Action.SkillInstanceId, gate.Element.Id);
        await Task.Delay(800, stop);
        await SendAsync(new Game.PaddockBreedingInitRequest());
        await SendAsync(new Game.PaddockTabOpenRequest());
        await SendAsync(new Game.PaddockSelectRequest(new Game.PaddockSelectionCasePaddockNumber(paddock.Id)));
        try
        {
            await Task.Delay(_dice.Next(800, 1600), stop);
            await BreedPairsAsync(stop);
            await FillPaddockAsync(session, paddock.Id, stop);
            await SetGaugesAsync(session, paddock.Id, stop);
        }
        finally
        {
            await SendAsync(new Game.PaddockTabCloseRequest());
            await SendAsync(new Game.DialogLeaveRequest());
        }
        _mountsInHand = Stable.Of(_characterId).Count(r => Rides.IsFertile(r.Effects));
        _nextStableVisit = DateTime.UtcNow + BetweenVisits * (0.7 + 0.6 * _dice.NextDouble());
        return true;
    }

    private async Task BreedPairsAsync(CancellationToken stop)
    {
        var used = new HashSet<long>();
        while (true)
        {
            var ready = Stable.Of(_characterId).Where(r => !used.Contains(r.Uid) && Rides.IsFecund(r.Effects)).ToArray();
            // Of the matches it can make, one whose colours cross into a new one is the better.
            var pair = (from a in ready from b in ready where a.Uid < b.Uid && Mating.Check(a, b) == Mating.Refusal.None select (a, b))
                .OrderByDescending(p => Mating.TargetOf(Breeding.RideByItem(p.a.Gid)?.Id ?? 0, Breeding.RideByItem(p.b.Gid)?.Id ?? 0) != 0).FirstOrDefault();
            if (pair.a == null) return;
            used.Add(pair.a.Uid);
            used.Add(pair.b.Uid);
            int before = Stable.Of(_characterId).Count;
            await SendAsync(new Game.PaddockMatingRequest(pair.a.Uid.ToString(), pair.b.Uid.ToString(), null));
            await Task.Delay(_dice.Next(1200, 2500), stop);
            int born = Stable.Of(_characterId).Count - before;
            if (born <= 0) return;
            PlayerbotTally.Count("mounts born", born);
            SimulatedPlayers.Journal($"{_name} bred {NameOf(pair.a.Gid)} with {NameOf(pair.b.Gid)}: {born} born.");
        }
    }

    /// <summary>The fertile ones that still have to grow go in, as many as fit; the rest come out to the stable.</summary>
    private async Task FillPaddockAsync(GameSession session, int paddock, CancellationToken stop)
    {
        static bool Growing(Stable.StoredRide ride) => Rides.IsFertile(ride.Effects) && !Rides.IsFecund(ride.Effects);
        var rides = Stable.Of(_characterId);
        var done = rides.Where(r => r.Place == paddock && !Growing(r)).Select(r => r.Uid.ToString()).ToArray();
        if (done.Length > 0)
        {
            await SendAsync(new Game.PaddockRideMoveRequest(done, Game.PaddockLine.Stable));
            await Task.Delay(600, stop);
        }
        int room = Breeding.RidesPerPaddock - rides.Count(r => r.Place == paddock) + done.Length;
        var caught = Bag(session).Where(i => Rides.IsRide(i.Template)).Select(i => checked((int)i.Uid)).ToArray();
        if (caught.Length > 0)
        {
            await SendAsync(new Game.PaddockRideInsertRequest(caught.Take(room).ToArray(), Game.PaddockLine.Paddock));
            await Task.Delay(800, stop);
            room -= Math.Min(room, caught.Length);
        }
        var waiting = rides.Where(r => r.Place == Stable.StablePlace && Growing(r)).Take(room).Select(r => r.Uid.ToString()).ToArray();
        if (waiting.Length == 0) return;
        await SendAsync(new Game.PaddockRideMoveRequest(waiting, Game.PaddockLine.Paddock));
        await Task.Delay(600, stop);
    }

    /// <summary>Turns on what the mounts inside need most, and what brings their mood to where it works.</summary>
    private async Task SetGaugesAsync(GameSession session, int paddock, CancellationToken stop)
    {
        _fuelLacking = 0;
        var wanted = GaugesFor(Stable.In(_characterId, paddock).Select(r => r.Effects).ToArray());
        var now = Stable.GaugesOf(_characterId, paddock);
        foreach (int gauge in now.Active.Except(wanted).ToArray())
        {
            await SendAsync(new Game.PaddockGaugeDisableRequest((Game.PaddockGauge)(gauge - 1)));
            await Task.Delay(300, stop);
        }
        int level = session.State.JobLevel(Breeding.BreederJob);
        foreach (int gauge in wanted)
        {
            var fuels = Fuels.Value.Where(f => f.Gauge == gauge && now.ValueOf(gauge) < f.Cap).OrderByDescending(f => f.Amount).ToArray();
            var carried = fuels.Select(f => (Fuel: f, Item: InBag(session, f.Item))).FirstOrDefault(f => f.Item != null);
            if (carried.Item != null)
            {
                await SendAsync(new Game.PaddockGaugeFillRequest(new Dictionary<int, int> { [checked((int)carried.Item.Uid)] = carried.Item.Quantity }));
                await Task.Delay(500, stop);
                PlayerbotTally.Count("paddock refuels");
            }
            else if (now.ValueOf(gauge) == 0) _fuelLacking = fuels.FirstOrDefault(f => f.Level <= level)?.Item ?? 0;
            if (now.Active.Contains(gauge)) continue;
            await SendAsync(new Game.PaddockGaugeEnableRequest((Game.PaddockGauge)(gauge - 1)));
            await Task.Delay(300, stop);
        }
    }

    /// <summary>
    /// The one or two gauges a paddock should have on for these mounts: the work most of them can do
    /// in the mood they are in; and, while some are out of it, what moves their mood that way.
    /// </summary>
    internal static IReadOnlyList<int> GaugesFor(IReadOnlyList<IReadOnlyList<Equipment.ItemEffect>> mounts)
    {
        var works = Works.Select(w => (w.PaddockGauge, Data: Breeding.RideGaugeOf(w.RideGauge), Effect: Rides.GaugeEffect[w.RideGauge]))
            .Where(w => w.Data != null)
            .Select(w => (w.PaddockGauge, Data: w.Data!, Lacking: mounts.Where(m => Rides.GaugeOf(m, w.Effect) < w.Data!.Max).Select(Rides.MoodOf).ToArray()))
            .Where(w => w.Lacking.Length > 0)
            .OrderByDescending(w => w.Lacking.Count(mood => mood >= w.Data.MinMood && mood <= w.Data.MaxMood)).ThenByDescending(w => w.Lacking.Length).ToArray();
        if (works.Length == 0) return [];
        var work = works[0];
        int low = work.Lacking.Count(mood => mood < work.Data.MinMood), high = work.Lacking.Count(mood => mood > work.Data.MaxMood);
        return low == 0 && high == 0 ? [work.PaddockGauge] : [work.PaddockGauge, low >= high ? Stable.Patter : Stable.Slapper];
    }

    // ─── Before its first day ────────────────────────────────────────────

    /// <summary>A breeder born experienced has mounts already: some young, some nearly ready, as its level would have.</summary>
    internal static void StockStableOffline(long character, int number, int level)
    {
        if (level < MountsFromLevel || !PlayerbotCharacter.VocationOf(number).Breeds || Stable.Of(character).Count > 0) return;
        var dice = new Random(number * 8111);
        // The colours that are caught wild, and from half way up their first crossings too.
        var colours = Breeding.AllRides.Where(r => r.Item > 0 && r.Generation >= 1 && r.Generation <= (level >= 100 ? 3 : 1)).ToArray();
        if (colours.Length == 0) return;
        int species = colours[dice.Next(colours.Length)].Species;
        var own = colours.Where(r => r.Species == species).ToArray();
        for (int i = 0, count = 3 + level / 40; i < count; i++)
        {
            int item = own[dice.Next(own.Length)].Item;
            var effects = Rides.Fresh(item, dice);
            foreach (var gauge in Breeding.RideGauges)
                effects = Rides.With(effects, Rides.GaugeEffect[gauge.Id], i < 2 ? gauge.Max : dice.Next(gauge.Max));
            Stable.Save(new Stable.StoredRide { Uid = DatabaseManager.NextItemUid(), CharacterId = character, Place = Stable.StablePlace, Gid = item, Effects = effects });
        }
    }

    private const int MountsFromLevel = 60;
}
