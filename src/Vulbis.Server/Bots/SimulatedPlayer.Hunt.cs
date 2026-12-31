using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Vulbis.Server.Handlers;
using Vulbis.Server.Managers;
using Vulbis.Server.Network;
using Vulbis.World.Fights;
using Game = Vulbis.Protocol.Game;

namespace Vulbis.Server.Bots;

/// <summary>
/// Hunting as a player does it: go to where the monsters live, walk from map to map until a group
/// worth the risk turns up, fight it, catch one's breath, and dare a little more or less next time.
/// </summary>
internal sealed partial class SimulatedPlayer
{
    /// <summary>Sitting down: the one emote every character is born with.</summary>
    private const int SitEmote = 1;

    private const double TimidNerve = 0.5, BoldNerve = 1.8;
    private static readonly TimeSpan CombedFor = TimeSpan.FromMinutes(6);

    /// <summary>What it dares, against the usual level and a half: up with each win, down with each defeat.</summary>
    private double _nerve = 1;

    /// <summary>The share of its life the last fight cost it, until it has rested.</summary>
    private double _wounds;

    /// <summary>The last fight against monsters it heard the end of: where, whether it was won, and when.</summary>
    private (long Map, bool Won, DateTime At) _lastFight;

    /// <summary>The maps it has lately looked over without finding what it was after.</summary>
    private readonly Dictionary<long, DateTime> _combed = new();

    /// <summary>The most levels a group may add up to for it to attack alone; whoever begins tries the small groups of Incarnam, and learns from it.</summary>
    private int DaresLevels(GameSession session) => (int)(Math.Max(20, session.State.CharacterLevel * 1.5) * _nerve);

    /// <summary>
    /// One leg of a hunt: a group of the kind wanted here is attacked; otherwise it goes on to look
    /// at the nearest map of the grounds it has not been over. False when there is nowhere to look.
    /// </summary>
    private async Task<bool> HuntAsync(GameSession session, Func<MobSpawnManager.MobGroup, bool> wanted, Func<long, bool> ground, CancellationToken stop)
    {
        if (await CatchBreathAsync(session, stop)) return true;
        if (!MayStartAutonomousFight()) return false;
        long here = session.State.MapId;
        if (ground(here) && await WantedGroupHereAsync(session, wanted) is { } group) return await AttackAsync(session, group, stop);

        var now = DateTime.UtcNow;
        foreach (long map in _combed.Where(c => c.Value <= now).Select(c => c.Key).ToArray()) _combed.Remove(map);
        _combed[here] = now + CombedFor;
        return await GoToAsync(session, map => ground(map) && !_combed.ContainsKey(map), stop, ManagedErrandSearchLimit);
    }

    /// <summary>The group of the map it would rather fight: the biggest it dares, for more comes out of it.</summary>
    private async Task<MobSpawnManager.MobGroup?> WantedGroupHereAsync(GameSession session, Func<MobSpawnManager.MobGroup, bool> wanted)
    {
        long map = session.State.MapId;
        int most = DaresLevels(session);
        using (await session.EnterTurnAsync())
        using (SessionContext.Push(session))
            return MobSpawnManager.GetMobsForMap(map)
                .Where(g => g.Members.Count > 0 && MobSpawnManager.SeenBy(session, g, map) && wanted(g)
                            && (TutorialCombatGate.IsGuided(map, g.Members.Select(m => m.Monster.Id))
                                || g.Members.Sum(m => m.Level) <= most && !FightHandler.IsGroupFighting(g.MobId)))
                .MaxBy(g => g.Members.Sum(m => m.Level));
    }

    private async Task<bool> AttackAsync(GameSession session, MobSpawnManager.MobGroup group, CancellationToken stop)
    {
        long map = session.State.MapId;
        await WalkNextToAsync(session, group.CellId, stop);
        if (session.State.MapId != map || session.State.IsInFight || HasPartyCommitment && Parties.Of(_characterId)?.LeaderId != _characterId)
            return session.State.IsInFight;
        await SendAsync(new Game.AttackMonsterRequest(group.MobId));
        for (int waited = 0; waited < 50 && !session.State.IsInFight; waited++) await Task.Delay(100, stop);
        return session.State.IsInFight;
    }

    /// <summary>Hurt, it sits down until it feels better, longer the worse it came out. False when it is well.</summary>
    private async Task<bool> CatchBreathAsync(GameSession session, CancellationToken stop)
    {
        if (_wounds < 0.35 || session.State.IsInFight) return false;
        double wounds = _wounds;
        _wounds = 0;
        if (session.State.Emotes.Contains(SitEmote)) await SendAsync(new Game.EmotePlayRequest(SitEmote, false));
        await Task.Delay(TimeSpan.FromSeconds(wounds * _dice.Next(15, 35)), stop);
        return true;
    }

    private void TellHowItDid(Game.ChallengeResultEvent challenge)
    {
        PlayerbotTally.Count(challenge.Success ? "challenges met" : "challenges missed");
        if (PlayerbotOptions?.KeepDiary == true)
            PlayerbotDiary.Write($"{_name} {(challenge.Success ? "met" : "missed")} the challenge {challenge.ChallengeId}.");
    }

    /// <summary>A fight against monsters is over: what it cost and how it went, kept for the next one.</summary>
    private void LearnFrom(FightInstance? fight, Game.FightEndEvent end)
    {
        if (!IsPlayerbotManaged || fight == null || fight.KoliseoMode >= 0 || !fight.Rojo.Any(f => f.IsMonster)) return;
        var me = fight.Buscar(_characterId);
        var mine = end.Results.FirstOrDefault(r => r.Fighter.FighterId == _characterId);
        if (me == null || mine == null) return;
        bool won = mine.Outcome == Game.FightOutcome.ResultVictory;
        double left = me.MaxHP > 0 ? Math.Clamp(me.CurrentHP / (double)me.MaxHP, 0, 1) : 1;
        _lastFight = (fight.RoleplayMapId, won, DateTime.UtcNow);
        _wounds = won ? 1 - left : 1;
        // A comfortable win teaches more boldness than a narrow one.
        _nerve = Math.Clamp(_nerve + (won ? 0.06 * left : -0.2), TimidNerve, BoldNerve);
        PlayerbotTally.Count(won ? "fights won" : "fights lost");
    }

    // ─── Growing stronger ────────────────────────────────────────────────

    private HuntingGrounds.Ground? _ground;
    private int _groundLevel;

    /// <summary>The ground it trains on: one of those that suit its level, kept to until it outgrows it.</summary>
    private HuntingGrounds.Ground? TrainingGround(GameSession session)
    {
        int level = session.State.CharacterLevel;
        if (_ground != null && _groundLevel == level) return _ground;
        _groundLevel = level;
        if (_ground != null && HuntingGrounds.Suits(_ground.Level, level) > 0.5) return _ground;
        int area = AreaOf(session.State.MapId);
        // Drawn among the best few, near ones first, so that a level does not send everybody to one place.
        var fitting = HuntingGrounds.All.Where(g => !_unreachable.Contains(g.SubArea))
            .Select(g => (Ground: g, Worth: HuntingGrounds.Suits(g.Level, level) * (AreaOf(g.Maps.First()) == area ? 1.3 : 1)))
            .Where(g => g.Worth > 0).OrderByDescending(g => g.Worth).Take(8).ToArray();
        return _ground = fitting.Length == 0 ? null : fitting[_dice.Next(fitting.Length)].Ground;
    }

    private readonly HashSet<int> _unreachable = new();

    private async Task<bool> TrainAsync(GameSession session, CancellationToken stop)
    {
        if (TrainingGround(session) is not { } ground) return false;
        if (await HuntAsync(session, _ => true, ground.Maps.Contains, stop)) return true;
        // No way there, or nothing left to look at: another ground next time.
        if (!ground.Maps.Contains(session.State.MapId)) _unreachable.Add(ground.SubArea);
        _ground = null;
        return false;
    }
}
