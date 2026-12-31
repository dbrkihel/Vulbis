using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Game = Vulbis.Protocol.Game;
using Vulbis.Server.Network;
using Vulbis.Server.Handlers;
using Vulbis.Server.Managers;
using Vulbis.ServerMods;

namespace Vulbis.Server.Bots;

internal sealed partial class SimulatedPlayer
{
    internal bool IsPlayerbotManaged { get; init; }
    internal bool IsLobbyBot { get; init; }
    internal int? LobbyStartingLevel { get; init; }
    internal int? LobbyStartingBreed { get; init; }
    internal long LobbyStartingMap { get; init; }
    internal int LobbyStartingCell { get; init; }
    private bool _lobbyOutfitted;
    internal PlayerbotPopulationOptions? PlayerbotOptions => SimulatedPlayers.PlayerbotOptions;
    internal int Number => _number;
    internal long CharacterId => _characterId;
    private volatile string _playerbotActivity = "connecting";
    private volatile string _playerbotReason = "native session handshake";
    private readonly SemaphoreSlim _playerbotWake = new(0, 1);
    /// <summary>
    /// How many think a turn over at once, and a couple of places kept for who fights beside people. A thought
    /// keeps one thread of the machine to itself, so more of them than threads would only make each slower:
    /// three in five are theirs, and the rest stays for the server and the game.
    /// </summary>
    private static readonly SemaphoreSlim PlayerbotPlanners = new(Math.Max(2, Environment.ProcessorCount * 3 / 5)), PlannersBesidePeople = new(2);
    private CancellationToken _playerbotLifetime;
    private DateTime _playerbotFightPendingUntil;
    private bool _playerbotAutonomousTurn;

    // Only the serialized activity loop enters these scopes. The socket reader may accept a
    // group meanwhile; checkpoints stop the old autonomous errand at a native action boundary.
    internal IDisposable BeginPlayerbotActivity(bool autonomous)
    {
        bool previous = _playerbotAutonomousTurn;
        _playerbotAutonomousTurn = IsPlayerbotManaged && autonomous;
        return new PlayerbotActivityContext(this, previous);
    }

    internal void ThrowIfAutonomousPartyPriority()
    {
        if (_playerbotAutonomousTurn && HasPartyCommitment)
            throw new PlayerbotActivityPreemptedException();
    }

    internal sealed class PlayerbotActivityPreemptedException : OperationCanceledException { }

    private sealed class PlayerbotActivityContext(SimulatedPlayer owner, bool previous) : IDisposable
    {
        private int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) owner._playerbotAutonomousTurn = previous;
        }
    }

    /// <summary>The nearest maps under the open sky that anybody walks to from Astrub's zaap, each with a cell to stand on.</summary>
    private static readonly Lazy<(long Map, int Cell)[]> PlacesInAstrub = new(() =>
    {
        const int Enough = 128;
        long start = CharacterCreationHandler.StartingMap;
        var first = WorldWays.SpotOf(start, MapManager.GetNearestWalkableCell(start, TeleportHandler.MapCentre));
        var queue = new Queue<WorldWays.Spot>([first]);
        var seen = new HashSet<WorldWays.Spot> { first };
        var places = new Dictionary<long, int>();
        while (places.Count < Enough && queue.TryDequeue(out var at))
        {
            var cells = MobSpawnManager.GetInnerWalkableCells(at.Map).Where(c => WorldWays.SpotOf(at.Map, c) == at).ToList();
            if (cells.Count > 0 && MapManager.GetMapInfo(at.Map)?.Outdoor == true) places.TryAdd(at.Map, cells[cells.Count / 2]);
            foreach (var step in WorldWays.StepsFrom(at))
                if (step.Kind != WorldWays.StepKind.Zaap && step.OpenTo(_ => false) && AreaOf(step.To) == HomeArea.Value && seen.Add(step.Arrival))
                    queue.Enqueue(step.Arrival);
        }
        if (places.Count == 0) places.Add(start, MapManager.GetNearestWalkableCell(start, TeleportHandler.MapCentre));
        return places.Select(p => (p.Key, p.Value)).ToArray();
    });

    /// <summary>Where a bot with a past is first seen. Who begins stays where every new character wakes up, before the tutorial's statue.</summary>
    internal static (long Map, int Cell)? BirthplaceOf(int number, int level)
        => level <= 1 ? null : PlacesInAstrub.Value[(number - 1) % PlacesInAstrub.Value.Length];

    internal void WakePlayerbot()
    {
        try { _playerbotWake.Release(); } catch (SemaphoreFullException) { }
    }

    private async Task WaitManagedThinkAsync(int milliseconds, CancellationToken stop)
        => await _playerbotWake.WaitAsync(Math.Clamp(milliseconds, 1_000, 300_000), stop);

    private async Task<IDisposable> EnterPlayerbotPlannerAsync()
    {
        var places = ServesPeople ? PlannersBesidePeople : PlayerbotPlanners;
        PlayerbotTally.Count("thoughts in fights");
        if (!places.Wait(0))
        {
            var since = System.Diagnostics.Stopwatch.StartNew();
            await places.WaitAsync(_playerbotLifetime);
            PlayerbotTally.Count("thoughts that queued");
            PlayerbotTally.Count("milliseconds queued to think", since.ElapsedMilliseconds);
        }
        return new PlannerLease(places);
    }

    private sealed class PlannerLease(SemaphoreSlim places) : IDisposable
    {
        private int _released;
        public void Dispose() { if (Interlocked.Exchange(ref _released, 1) == 0) places.Release(); }
    }

    internal PlayerbotStatus ReadPlayerbotStatus()
    {
        var s = Session;
        return new(_number, _characterId, s?.State.CharacterName ?? _characterName, s?.State.CharacterLevel ?? 0,
            s?.State.MapId ?? 0, _playerbotActivity, _playerbotReason, QuestGoalDescription,
            QuestProgressCount, s?.State.IsInFight == true, HasPartyCommitment);
    }

    /// <summary>Whether a fight was put off for there being as many as may go on at once: nothing wrong with what it was doing.</summary>
    private bool _fightHeldBack;

    internal bool MayStartAutonomousFight()
    {
        bool may = !IsPlayerbotManaged || HasPartyCommitment || SimulatedPlayers.TryReserveAutonomousFight(_number);
        _fightHeldBack = !may;
        return may;
    }

    private async Task<int> ManagedActAsync(GameSession session, CancellationToken stop)
    {
        if (IsLobbyBot)
        {
            // Room companions neither compete with the autonomous activity budget nor leave
            // their leader to shop. Their kit is provisioned in place on the native session.
            try
            {
                if (!_lobbyOutfitted)
                {
                    if (session.State.IsInFight) return 1_000;
                    // Tried once: a kit that keeps failing must not keep the companion from following its leader.
                    _lobbyOutfitted = true;
                    await OutfitLobbyAsync(session, stop);
                    _lobbyOutfitted = !session.State.IsInFight && _cosmeticsOutfitted;
                }
                await TryPartyAsync(session, stop);
                _playerbotActivity = "dungeon group";
                _playerbotReason = PartyActivity;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { throw; }
            catch (Exception ex) { SimulatedPlayers.Journal($"{_name}: lobby activity: {ex}"); }
            return 1_000;
        }
        var options = PlayerbotOptions;
        var director = SimulatedPlayers.PlayerbotDirector;
        if (options == null || director == null) return 5_000;
        bool priority = HasPartyCommitment;
        using var work = SimulatedPlayers.TryManagedWork(priority);
        if (work == null)
        {
            _playerbotReason = priority ? "waiting for reserved group work budget" : "resting while the world activity budget is busy";
            return priority ? 1_000 : (SimulatedPlayers.NearPlayer(session.State.MapId)
                ? options.MinimumThinkMilliseconds : options.DistantThinkMilliseconds) + _number % 5_000;
        }
        PlayerbotDecision decision = default;
        bool succeeded = false;
        try
        {
            // Lazy and under the existing work budget: no mass wardrobe writes at server boot.
            if (!_cosmeticsOutfitted && !session.State.IsInFight
                && (priority || SimulatedPlayers.NearPlayer(session.State.MapId)))
                await OutfitCosmeticsAsync(session, stop);
            await SpendCapitalAsync();
            await ChooseSpellsAsync(session, stop);
            if (HasPartyCommitment && !_managedDungeonStyled && !session.State.IsInFight)
                await OutfitManagedDungeonStyleAsync(session, stop);
            if (await TryPartyAsync(session, stop))
            {
                _playerbotActivity = "group";
                _playerbotReason = PartyActivity;
                return 1_000;
            }
            // If an immediate group invitation interrupted the initial outfit,
            // retry only when free and only once per two minutes. This uses the
            // existing bounded world-work budget, not an extra per-bot background loop.
            if (!_starterKitComplete && !HasPartyCommitment && !session.State.IsInFight
                && DateTime.UtcNow >= _nextStarterKitAttempt)
                await EnsureStarterEquipmentAsync(session, stop);
            if (!_mountOutfitted && !HasPartyCommitment && !session.State.IsInFight
                && session.State.CharacterLevel >= 60)
                await OutfitMountAsync(session, stop);

            if (_queuedSince is DateTime since && (!options.EnableKoliseum || DateTime.UtcNow - since > TimeSpan.FromMinutes(6)))
            {
                await SendAsync(new Game.ArenaUnregisterRequest());
                _queuedSince = null;
            }
            long started = Stopwatch.GetTimestamp();
            IReadOnlyList<Intent> intents;
            using (await session.EnterTurnAsync())
            using (SessionContext.Push(session))
            {
                _reserved = QuestReservedItems();
                LearnOpenWays(Volatile.Read(ref _questChanged) != 0);
                intents = ReadIntents(session);
            }
            decision = director.Decide(new(_number, _characterId, session.State.CharacterLevel,
                session.State.MapId, session.State.Kamas, SimulatedPlayers.NearPlayer(session.State.MapId),
                HasPartyCommitment, _queuedSince != null, DateTime.UtcNow, intents.Select(i => i.Desire).ToArray()));
            SimulatedPlayers.DecisionTime(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            _playerbotActivity = decision.Activity.ToString().ToLowerInvariant();
            _playerbotReason = decision.Reason;
            Remember(session, decision);
            using var activity = BeginPlayerbotActivity(decision.Activity != PlayerbotActivity.Group);
            ThrowIfAutonomousPartyPriority();
            var intent = intents.FirstOrDefault(i => i.Desire.Activity == decision.Activity && i.Desire.Goal == decision.Goal);
            if (decision.Activity is not (PlayerbotActivity.Gather or PlayerbotActivity.Rest)) await PickWhatIsAtHandAsync(session, stop);
            if (session.State.IsInFight) return 1_000;
            succeeded = intent != null ? await intent.Step(stop) : await IdleAsync(session, stop);
            director.Observe(new(_number, decision.Activity, succeeded, DateTime.UtcNow,
                decision.Activity == PlayerbotActivity.Quest ? QuestGoalDescription : succeeded ? "native action completed" : "no eligible action here",
                decision.Goal));
            // What goes well is carried on with at once; what does not is thought over.
            bool carryOn = succeeded && decision.Activity != PlayerbotActivity.Rest;
            return Math.Clamp(carryOn ? decision.ThinkMilliseconds / 5 : decision.ThinkMilliseconds, 1_000, 300_000);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { throw; }
        catch (PlayerbotActivityPreemptedException)
        {
            // This is a normal handover, not an action failure or a cancelled native movement.
            _playerbotActivity = "group";
            _playerbotReason = "autonomous errand yielded to party priority";
            return 1_000;
        }
        catch (Exception ex)
        {
            SimulatedPlayers.ManagedActivityFailed();
            _playerbotReason = "activity deferred: " + ex.GetType().Name;
            SimulatedPlayers.JournalFailure(decision.Activity.ToString(), _name, ex);
            director.Observe(new(_number, decision.Activity, false, DateTime.UtcNow, ex.GetType().Name, decision.Goal ?? ""));
            return 30_000;
        }
        finally
        {
            if (!session.State.IsInFight && _queuedSince == null && DateTime.UtcNow >= _playerbotFightPendingUntil)
                SimulatedPlayers.ReleaseAutonomousFight(_number);
        }
    }

    private string _rememberedGoal = "", _rememberedReason = "";

    /// <summary>A change of mind, for the population's count and the diary when one is kept.</summary>
    private void Remember(GameSession session, PlayerbotDecision decision)
    {
        if (decision.Reason == _rememberedReason) return;
        _rememberedReason = decision.Reason;
        if (decision.Goal != _rememberedGoal) PlayerbotTally.Count("chose " + _playerbotActivity);
        _rememberedGoal = decision.Goal;
        if (PlayerbotOptions?.KeepDiary == true)
            PlayerbotDiary.Write($"{session.State.CharacterName} (level {session.State.CharacterLevel}, map {session.State.MapId}) {_playerbotActivity}: {decision.Reason}");
    }

    /// <summary>Between two things: a few steps, a seat, or simply standing there for a while.</summary>
    private async Task<bool> IdleAsync(GameSession session, CancellationToken stop)
    {
        int mood = _dice.Next(10);
        if (mood < 4) await WanderAsync(session, stop);
        else if (mood < 6 && session.State.Emotes.Contains(SitEmote)) await SendAsync(new Game.EmotePlayRequest(SitEmote, false));
        return true;
    }

    private long _previousExplorationMap;
    private async Task<bool> ExploreWorldAsync(GameSession session, CancellationToken stop)
    {
        // Discover the world through its real exits. Do not reset everyone to Astrub, reveal locked
        // islands, or teleport to an arbitrary map. One segment bounds work and keeps groups responsive.
        long here = session.State.MapId;
        var open = StepsItCanTake(session, WorldWays.SpotOf(here, session.State.CellId))
            .Where(s => StepsItCanTake(session, s.Arrival).Any()).ToArray();
        var steps = open.Where(s => s.To != _previousExplorationMap).ToArray();
        if (steps.Length == 0) steps = open;
        if (steps.Length == 0) return await WanderAsync(session, stop);
        var step = steps[_dice.Next(steps.Length)];
        bool moved = await TakeAsync(session, step, stop);
        if (moved) _previousExplorationMap = here;
        return moved;
    }
}
