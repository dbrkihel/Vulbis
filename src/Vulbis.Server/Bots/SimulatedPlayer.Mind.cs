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
/// What a bot has reason to do: each side of its life looks at its own situation and says what it
/// is after, how much that matters and how it would go about it. The director chooses among them.
/// </summary>
internal sealed partial class SimulatedPlayer
{
    /// <summary>A desire and the step that serves it: true while the step got somewhere.</summary>
    /// <param name="Here">Whether it is served on the map it is on.</param>
    private sealed record Intent(PlayerbotDesire Desire, Func<CancellationToken, Task<bool>> Step, bool Here = false);

    private static Intent Wants(PlayerbotActivity activity, string goal, double need, string motive, Func<CancellationToken, Task<bool>> step)
        => new(new PlayerbotDesire(activity, goal, Math.Clamp(need, 0, 1), motive), step);

    private IReadOnlyList<Intent> ReadIntents(GameSession session)
    {
        var options = PlayerbotOptions;
        if (options == null) return [];
        // Read under the session's context: quests, criteria and visibility are this character's.
        // Alone in a dungeon there is nothing for it but what a quest has it do in that very room.
        if (InsideDungeon(session.State.MapId))
            return QuestIntents(session).Where(i => i.Here).DefaultIfEmpty(Wants(PlayerbotActivity.Explore, "leave", 0.9,
                "is alone in a dungeon: goes back out", stop => LeaveDungeonAsync(session))).ToArray();
        if (Quests.InTheTutorial()) return TutorialIntents(session).ToArray();
        return new[]
            {
                QuestIntents(session), AlmanaxIntents(session), TrainingIntents(session), CraftIntents(session),
                SmithIntents(session), GatheringIntents(session), MarketIntents(session), BreedingIntents(session),
                ExpeditionIntents(session), QuarryIntents(session), TreasureIntents(session), DiscoveryIntents(session), CompanyIntents(session),
            }.SelectMany(intents => intents).ToArray();
    }

    // ─── Growing ─────────────────────────────────────────────────────────

    private IEnumerable<Intent> TrainingIntents(GameSession session)
    {
        int level = session.State.CharacterLevel;
        if (_queuedSince != null || TrainingGround(session) == null) yield break;
        Task<bool> Train(CancellationToken stop) => TrainAsync(session, stop);
        if (level >= 200)
        {
            yield return Wants(PlayerbotActivity.Monsters, "loot", 0.26, "hunts for what the monsters leave", Train);
            yield break;
        }
        // Somebody new grows fast and wants to; later each level is longer and other things call.
        double eager = 0.40 + 0.18 * Math.Max(0, 1 - level / 60.0);
        if (_heldBackBy != 0)
            yield return Wants(PlayerbotActivity.Monsters, $"level:{level + 1}", eager + 0.12, $"needs more level for «{PlayerbotTexts.QuestName(_heldBackBy)}»", Train);
        else if (NextOutfitLevel(level) is { } next && next - level <= 3)
            yield return Wants(PlayerbotActivity.Monsters, $"level:{level + 1}", eager + 0.06, $"close to level {next} and its new equipment", Train);
        else
            yield return Wants(PlayerbotActivity.Monsters, $"level:{level + 1}", eager, $"growing towards level {level + 1}", Train);
    }

    /// <summary>The next level that opens a set of equipment worth changing to: every tenth.</summary>
    private static int? NextOutfitLevel(int level) => level >= 200 ? null : (level / 10 + 1) * 10;

    // ─── Seeing the world ────────────────────────────────────────────────

    private IEnumerable<Intent> DiscoveryIntents(GameSession session)
    {
        if (NextZaapToFind(session) is { } zaap)
            yield return Wants(PlayerbotActivity.Explore, $"zaap:{zaap.Map}", 0.30, $"has never been to the zaap of {zaap.Area}",
                stop => GoToAsync(session, map => map == zaap.Map, stop, ManagedErrandSearchLimit));
        else
            yield return Wants(PlayerbotActivity.Explore, "stroll", 0.16, "stretching its legs", stop => ExploreWorldAsync(session, stop));
    }

    private (long Map, string Area)? _zaapSought;
    private DateTime _nextZaapLook;

    /// <summary>The nearest zaap it does not know in a region its level can walk through.</summary>
    private (long Map, string Area)? NextZaapToFind(GameSession session)
    {
        var now = DateTime.UtcNow;
        if (now < _nextZaapLook) return _zaapSought is { } known && ZaapsKnown().Contains(known.Map) ? null : _zaapSought;
        _nextZaapLook = now.AddMinutes(10);
        var zaaps = ZaapsKnown();
        var here = MapManager.GetMapInfo(session.State.MapId);
        var place = here == null ? null : Interactives.Waypoints
            .Where(w => w.Activated && !zaaps.Contains(w.MapId))
            .Select(w => MapManager.GetMapInfo(w.MapId)).Where(m => m != null && m.WorldMap == here.WorldMap)
            .Where(m => HuntingGrounds.All.FirstOrDefault(g => g.SubArea == m.SubAreaId) is not { } ground
                        || ground.Level <= session.State.CharacterLevel * 1.3 + 5)
            .MinBy(m => Math.Abs(m.PosX - here.PosX) + Math.Abs(m.PosY - here.PosY));
        return _zaapSought = place == null ? null : (place.MapId, $"[{place.PosX},{place.PosY}]");
    }

    // ─── Company ─────────────────────────────────────────────────────────

    private IEnumerable<Intent> CompanyIntents(GameSession session)
    {
        int level = session.State.CharacterLevel;
        foreach (var intent in GuildIntents(session)) yield return intent;
        if (_queuedSince != null || level < 20) yield break;
        yield return Wants(PlayerbotActivity.Koliseum, "koliseum", 0.27, "feels like a round of Koliseum", async _ => await EnrolAsync());
        if (HasRivalHere(session))
            yield return Wants(PlayerbotActivity.Duel, "duel", 0.2, "somebody of its level is around", _ => ChallengeAsync(session));
    }

    /// <summary>Another bot of about its level on its map, free for a friendly duel.</summary>
    private bool HasRivalHere(GameSession session) => Rivals(session).Any();
}
