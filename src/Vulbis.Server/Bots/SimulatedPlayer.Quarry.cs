using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Vulbis.Server.Managers;
using Vulbis.Server.Network;
using Vulbis.ServerMods;

namespace Vulbis.Server.Bots;

/// <summary>
/// The monsters one tells others about: the criminals of the wanted posters, the archmonsters and
/// the lesser bosses that roam the world. Whoever finds one stays beside it and calls people before
/// starting the fight.
/// </summary>
internal sealed partial class SimulatedPlayer
{
    /// <summary>A rare monster it has found and waits beside for company.</summary>
    internal sealed record Quarry(int Monster, long Map, long Group, int MonsterLevel, DateTime Since) : Outing(Since)
    {
        internal override long Meeting => Map;
        internal override string NameIn(string language) => PlayerbotTexts.MonsterName(Monster, language);
        internal override int Level => MonsterLevel;
        internal override bool Gathering => StruckAt == default;

        /// <summary>When the group went for it; the default before.</summary>
        internal DateTime StruckAt { get; init; }
    }

    /// <summary>The monster a quest of its asks for that is a matter for a group; zero when there is none.</summary>
    private int _quarryWanted;

    /// <summary>The share of what it dares alone from which a rare monster is worth calling people for.</summary>
    private const double WorthSharing = 0.5;

    /// <summary>Whether players tell each other when they come across this monster.</summary>
    internal static bool IsQuarry(int monster)
        => WantedPosters.Is(monster) || Archimonsters.Is(monster) || MonsterFlags.IsLesserBoss(monster);

    private IEnumerable<Intent> QuarryIntents(GameSession session)
    {
        if (!MayGoOut) yield break;
        if (_quarryWanted != 0 && Whereabouts(session, _quarryWanted) is { } asked)
            yield return Wants(PlayerbotActivity.Quarry, $"quarry:{asked.Monster}", AskedByAQuest, $"a quest of its wants {asked.Name} beaten: goes to find it and calls for help",
                stop => StalkAsync(session, asked, stop));
        else if (SightedHere(session) is { } sighted)
            yield return Wants(PlayerbotActivity.Quarry, $"quarry:{sighted.Monster}", 0.58, $"has come across {sighted.Name} and calls people to beat it",
                stop => StalkAsync(session, sighted, stop));
    }

    /// <summary>Where the monster of a quest stands, or null while it is nowhere to be found.</summary>
    private static Quarry? Whereabouts(GameSession session, int monster)
    {
        if (WantedPosters.Is(monster)) return WantedPosters.WhereIs(monster) is { } at ? OnMap(session, at.Map, m => m == monster) : null;
        return HuntingGrounds.Of(monster).SelectMany(g => g.Maps).Where(MobSpawnManager.HasGroups)
            .Select(map => OnMap(session, map, m => m == monster)).FirstOrDefault(q => q != null);
    }

    /// <summary>A rare monster on its own map that four of its level could beat and it alone hardly would.</summary>
    private Quarry? SightedHere(GameSession session)
        => InsideDungeon(session.State.MapId) || OnMap(session, session.State.MapId, m => IsQuarry(m) && !WantedPosters.Is(m)) is not { } seen
            || seen.MonsterLevel < DaresLevels(session) * WorthSharing || seen.MonsterLevel > DaresLevels(session) * CompanySize ? null : seen;

    /// <summary>The group of a map with such a monster, nobody fighting it yet.</summary>
    private static Quarry? OnMap(GameSession session, long map, Func<int, bool> wanted)
    {
        foreach (var group in MobSpawnManager.GetMobsForMap(map))
            if (group.Members.FirstOrDefault(m => wanted(m.Monster.Id)) is { } found
                && !Handlers.FightHandler.IsGroupFighting(group.MobId) && MobSpawnManager.SeenBy(session, group, map))
                return new Quarry(found.Monster.Id, map, group.MobId, group.Members.Sum(m => m.Level), DateTime.UtcNow);
        return null;
    }

    /// <summary>Goes to where it stands and, once beside it, calls for company.</summary>
    private async Task<bool> StalkAsync(GameSession session, Quarry quarry, CancellationToken stop)
    {
        if (session.State.MapId != quarry.Map) return await GoToAsync(session, m => m == quarry.Map, stop, ManagedErrandSearchLimit);
        return await CallCompanyAsync(session, quarry with { Since = DateTime.UtcNow }, CompanyFor(session, 1, _ => true, _ => true), stop);
    }

    /// <summary>What came of the fight it led the group into. False while there has been none.</summary>
    private async Task<bool> SettleQuarryAsync(GameSession session, Parties.Party party, Quarry plan, CancellationToken stop)
    {
        if (plan.StruckAt == default) return false;
        if (_lastFight.Map == plan.Map && _lastFight.At >= plan.StruckAt)
        {
            if (_lastFight.Won && plan.Monster == _quarryWanted) _quarryWanted = 0;
            await EndOutingAsync(session, party, _lastFight.Won ? "done" : "lost", stop);
        }
        else if (DateTime.UtcNow - plan.StruckAt > LaggardsTake) await EndOutingAsync(session, party, "it got away", stop);
        return true;
    }

    /// <summary>The company is there: the fight.</summary>
    private async Task StrikeAsync(GameSession session, Parties.Party party, Quarry plan, CancellationToken stop)
    {
        MobSpawnManager.MobGroup? group;
        using (await session.EnterTurnAsync())
        using (SessionContext.Push(session))
            group = MobSpawnManager.GetMobsForMap(plan.Map).FirstOrDefault(g => g.MobId == plan.Group && !Handlers.FightHandler.IsGroupFighting(g.MobId));
        if (group == null)
        {
            await EndOutingAsync(session, party, "somebody else got it", stop);
            return;
        }
        PartyActivity = $"Attacking {plan.Name}";
        var now = DateTime.UtcNow;
        if (await AttackAsync(session, group, stop)) _outing = plan with { StruckAt = now };
    }
}
