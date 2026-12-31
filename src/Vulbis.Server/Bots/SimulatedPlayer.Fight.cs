using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Game = Vulbis.Protocol.Game;
using Vulbis.Server.Handlers;
using Vulbis.Server.Managers;
using Vulbis.Server.Network;
using Vulbis.World.Fights;

namespace Vulbis.Server.Bots
{
    /// <summary>
    /// A simulated player's fights: against monsters, in the Koliseo or in a duel, played by the
    /// client's own messages.
    /// </summary>
    /// <remarks>
    /// The shared protocol acknowledges turns and sequences even while the bot is thinking.
    /// Play is decided by the server's own tactics (<see cref="MonsterTactics.PlanTurn"/>), the ones the
    /// Koliseo's VulbisBots play with, over its class's spells at its level; every step and cast then
    /// goes through the socket and is checked by the fight as any player's.
    /// </remarks>
    internal sealed partial class SimulatedPlayer
    {
        /// <summary>Prevent duplicate turn announcements from starting another worker.</summary>
        private int _playing;

        /// <summary>Acknowledge arena statistics once the fight is over.</summary>
        private volatile bool _koliseoFight;

        /// <summary>Its pick of each pair of its class's spells, made once.</summary>
        private Dictionary<int, int>? _choices;

        private const int MostStepsPerTurn = 12;

        private FightInstance? Fight => _characterId == 0 ? null : FightHandler.FightOf(_characterId);

        private async Task ReadyAsync()
        {
            await Task.Delay(_dice.Next(1500, 4000));
            var fight = Fight;
            if (fight == null || fight.State != FightState.Placement) return;
            if (fight.KoliseoMode >= 0) _koliseoFight = true;
            // A group's fight does not start without those of the group who are there and coming in.
            for (int waited = 0; waited < PlayersTakeSeconds && fight.State == FightState.Placement
                 && LacksCompanions(fight, playersOnly: waited >= CompanionsTakeSeconds); waited++)
                await Task.Delay(1000);
            await ChooseChallengesAsync(fight);
            await SendAsync(new Game.FightReadyRequest(true));
        }

        /// <summary>How long another bot is waited for, and a person, who has to see the fight and click on it.</summary>
        private const int CompanionsTakeSeconds = 15, PlayersTakeSeconds = 35;

        /// <summary>
        /// Whoever opened the fight picks its challenges, as a player does: opens the choice, weighs
        /// the pair and settles on one, until none is left to pick.
        /// </summary>
        private async Task ChooseChallengesAsync(FightInstance fight)
        {
            if (!IsPlayerbotManaged || PlayerbotOptions?.FollowChallenges == false || fight.OpenerId != _characterId) return;
            for (int left = fight.ChallengesToPick; left > 0 && fight.State == FightState.Placement; left--)
            {
                await SendAsync(new Game.ChallengeReadyRequest());
                await Task.Delay(_dice.Next(1000, 2500));
                int choice = 0;
                await FightHandler.InTurnAsync(fight, () =>
                {
                    choice = ChallengeWatcher.WorthTaking(fight, fight.ChallengesOffered);
                    return Task.CompletedTask;
                });
                if (choice == 0) return;
                await SendAsync(new Game.ChallengeValidateRequest(choice));
                await Task.Delay(_dice.Next(300, 800));
            }
        }

        /// <summary>Whether another bot of its party stands on the fight's map and is not in it yet.</summary>
        private bool LacksCompanions(FightInstance fight, bool playersOnly)
        {
            if (!IsPlayerbotManaged || fight.KoliseoMode >= 0 || Parties.Of(_characterId) is not { } party) return false;
            long[] members;
            lock (party.Gate) members = party.Members.ToArray();
            return members.Any(id => id != _characterId && fight.Buscar(id) == null && (!playersOnly || SimulatedPlayers.ManagedBot(id) == null)
                && SessionRegistry.FindByCharacter(id) is { IsInWorld: true } other
                && !other.State.IsInFight && other.State.MapId == fight.RoleplayMapId);
        }

        /// <summary>A turn has started: if it is its own, or a summon's it plays, it plays it.</summary>
        private async Task TurnAsync(long whose)
        {
            bool claimed = false;
            try
            {
                var fight = Fight;
                if (fight == null) return;
                claimed = await TryClaimFightTurnAsync(fight, whose);
                // The one before it can be on its last line still when the next is announced: against a foe
                // that does nothing they come one upon the other, and a turn let go by is waited out whole.
                for (int waited = 0; !claimed && waited < 40 && IsAnotherTurn(fight, whose); waited++)
                {
                    await Task.Delay(100);
                    claimed = await TryClaimFightTurnAsync(fight, whose);
                }
                if (!claimed) return;
                _turnPlayed = (fight.FightId, fight.RoundNumber, whose);
                if (fight.KoliseoMode >= 0) _koliseoFight = true;
                await PlayAsync(fight, whose);
            }
            catch (OperationCanceledException) when (_closed || _playerbotLifetime.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (IsPlayerbotManaged)
                {
                    SimulatedPlayers.ManagedActivityFailed();
                    SimulatedPlayers.JournalFailure("fight turn", _name, ex);
                }
                else Program.LogDebug($"[Bots] {_name}'s turn failed: {ex.Message}");
            }
            finally { if (claimed) Interlocked.Exchange(ref _playing, 0); }
        }

        /// <summary>The last turn it took up: the fight, the round and whose it was.</summary>
        private (long Fight, int Round, long Whose) _turnPlayed;

        private bool IsAnotherTurn(FightInstance fight, long whose)
            => StillPlaying(fight, whose) && fight.Buscar(whose)?.ControlledBy(_characterId) == true && _turnPlayed != (fight.FightId, fight.RoundNumber, whose);

        private (long Fight, FightState State, int Round, long Whose, DateTime Since) _fightSeen;
        private static readonly TimeSpan FightStandsStill = TimeSpan.FromSeconds(75);

        /// <summary>
        /// A fight that has not moved for longer than any turn lasts is waiting for a word that got lost:
        /// it is said again -- ready to begin, ready for the next turn, or its own turn played.
        /// </summary>
        private void MindTheFight()
        {
            if (!IsPlayerbotManaged || Fight is not { } fight) return;
            var now = DateTime.UtcNow;
            long whose = fight.CurrentFighter?.Id ?? 0;
            if (_fightSeen.Fight != fight.FightId || _fightSeen.State != fight.State || _fightSeen.Round != fight.RoundNumber || _fightSeen.Whose != whose)
            {
                _fightSeen = (fight.FightId, fight.State, fight.RoundNumber, whose, now);
                return;
            }
            if (now - _fightSeen.Since < FightStandsStill) return;
            _fightSeen.Since = now;
            PlayerbotTally.Count("fights stirred");
            SimulatedPlayers.Journal($"{_name}'s fight {fight.FightId} on {fight.RoleplayMapId} stands still: {fight.State}, round {fight.RoundNumber}, " +
                $"turn of {whose} ({(whose == _characterId ? "its own" : "another's")}), playing {_playing}, last played {_turnPlayed}, ending {fight.FinPendiente}.");
            _ = Task.Run(async () =>
            {
                if (fight.State == FightState.Placement) await ReadyAsync();
                else if (fight.State == FightState.Ongoing)
                {
                    await SendAsync(new Game.FightTurnReadyRequest(true));
                    await TurnAsync(whose);
                }
            });
        }

        /// <summary>
        /// Ownership depends on summon-control buffs. Read it after pending fight mutations,
        /// under the same turn as those mutations, and claim only the current live actor.
        /// A notification for another fighter must not consume this bot's duplicate-turn guard.
        /// </summary>
        internal async Task<bool> TryClaimFightTurnAsync(FightInstance fight, long whose)
        {
            bool claimed = false;
            await FightHandler.InTurnAsync(fight, () =>
            {
                if (_closed || fight.State != FightState.Ongoing || fight.CurrentFighter?.Id != whose)
                    return Task.CompletedTask;
                var fighter = fight.Buscar(whose);
                if (fighter is { IsAlive: true } && fighter.ControlledBy(_characterId))
                    claimed = Interlocked.CompareExchange(ref _playing, 1, 0) == 0;
                return Task.CompletedTask;
            });
            return claimed;
        }

        private bool StillPlaying(FightInstance fight, long who)
            => !_closed && fight.State == FightState.Ongoing && fight.CurrentFighter?.Id == who;

        /// <summary>
        /// Its turn: the plan for the whole turn, each step checked again before it is taken -- the
        /// way the server plays a VulbisBot's -- walked and cast through the socket, a placing step
        /// at the end, and the turn passed.
        /// </summary>
        private async Task PlayAsync(FightInstance fight, long who)
        {
            bool party = IsPlayerbotManaged && !_koliseoFight && fight.KoliseoMode < 0
                && (IsLobbyBot || HasPartyCommitment);
            // The challenges of a fight against monsters are kept to as long as they leave something to
            // do: after a couple of turns with its hands tied it lets them go, as anybody would.
            bool heeds = IsPlayerbotManaged && !_koliseoFight && fight.KoliseoMode < 0 && _tiedTurns < TurnsWithTiedHands;
            var (width, depth, branch, budget) = PlanningFor(party);
            bool tied = false, cast = false;
            await Task.Delay(ThinkingTime(party, opening: true));
            if (IsPlayerbotManaged) await ThrowNetAsync(fight, who);
            List<MonsterTactics.Action>? plan = null;
            int next = 0;
            // What the fight turned down this turn -- a summon over the limit -- is not tried again in it.
            var refused = new HashSet<int>();

            for (int step = 0; step < MostStepsPerTurn && StillPlaying(fight, who); step++)
            {
                MonsterTactics.Action? action = null;
                int castsBefore = 0;
                await FightHandler.InTurnAsync(fight, async () =>
                {
                    var me = fight.Buscar(who);
                    if (_closed || me == null || !me.IsAlive || fight.CurrentFighter?.Id != who
                        || !me.ControlledBy(_characterId)) return;
                    var spells = SpellsOf(me);
                    var board = FightHandler.BoardOf(fight);
                    if (party) board = board with { PartyBot = true };
                    if (heeds && AdviceIn(fight, me, board) is { } advice && (tied = true))
                        board = board with { Permits = (caster, spell, from, aim) => caster.Id != me.Id || advice.Permits(spell, from, aim) };
                    if (fight.Todos.Any(f => f.MonsterId == TreasureFight.Treasure && f.IsAlive))
                    {
                        // At the end of a treasure hunt only the chest on legs is worth a blow.
                        var others = board.Permits;
                        bool singleLines = spells.Any(s => TreasureFight.LinesOf(s.Id, s.Grade) == 1);
                        board = board with { Permits = (caster, spell, from, aim) => (others == null || others(caster, spell, from, aim))
                            && (caster.Id != me.Id || TreasureFight.MayStrike(fight, me, spell.Id, spell.Grade, from, aim, singleLines)) };
                    }
                    bool Allowed(MonsterTactics.Spell s) => !refused.Contains(s.Id) && SpellCriteria.Allows(me, s.Id, s.Grade);
                    if (plan != null && next < plan.Count)
                    {
                        action = MonsterTactics.Revalidate(board, me, plan[next]);
                        if (action != null && !Allowed(action.Spell)) action = null;
                    }
                    if (CastsWaves(spells)) action = PassTheWave(board, me, fight.TurnOrder, spells, Allowed);
                    else if (action == null)
                    {
                        // A place among those who think only once the fight is its own, and for as long
                        // as it thinks: taken before, it was held through every wait for the fight.
                        using var place = IsPlayerbotManaged ? await EnterPlayerbotPlannerAsync() : null;
                        plan = IsPlayerbotManaged
                            ? MonsterTactics.PlanTurn(board, me, spells, Allowed, width: width, depth: depth, branch: branch, budgetMs: budget)
                            : MonsterTactics.PlanTurn(board, me, spells, Allowed);
                        next = 0;
                        action = plan.Count > 0 ? plan[0] : null;
                        // Called to fight, it strikes even when the plan would rather keep its distance.
                        if (action == null && Orders.Leader > 0) action = StrikeAnyway(board, me, spells, Allowed);
                    }
                    if (action != null) castsBefore = me.LanzadosEsteTurno.GetValueOrDefault(action.Spell.Id);
                    next++;
                });
                if (action == null) break;

                var fighter = fight.Buscar(who);
                if (fighter == null) return;
                // Where it did not get to, or what it could not cast, is thought over from where it stands.
                if (action.Path.Count > 1 && !await WalkInFightAsync(fight, fighter, action.Path)) { plan = null; continue; }
                if (fighter.CellId != action.From) { plan = null; continue; }
                if (!StillPlaying(fight, who)) return;
                if (!await CastInFightAsync(fight, fighter, action.Spell.Id, action.TargetCell, party, castsBefore))
                {
                    refused.Add(action.Spell.Id);
                    plan = null;
                }
                else cast = true;
            }
            if (who == _characterId) _tiedTurns = tied && !cast ? _tiedTurns + 1 : heeds ? 0 : _tiedTurns;

            if (!StillPlaying(fight, who)) return;
            List<int>? place = null;
            await FightHandler.InTurnAsync(fight, async () =>
            {
                var me = fight.Buscar(who);
                if (!_closed && me != null && me.IsAlive && fight.CurrentFighter?.Id == who
                    && me.ControlledBy(_characterId))
                {
                    var board = FightHandler.BoardOf(fight);
                    var spells = SpellsOf(me);
                    // A link of the chain of waves stays where the others count on it.
                    if (!CastsWaves(spells))
                    {
                        using var thinking = IsPlayerbotManaged ? await EnterPlayerbotPlannerAsync() : null;
                        var advice = heeds ? AdviceIn(fight, me, board) : null;
                        place = MonsterTactics.Reposition(party ? board with { PartyBot = true } : board, me, spells,
                                                          retreat: advice?.KeepAway == true);
                        if (advice is { LooksAtTheEnd: true })
                            place = PlaceKeeping(advice, MonsterTactics.Reachable(board, me), place);
                    }
                }
            });
            var self = fight.Buscar(who);
            if (place != null && place.Count > 1 && self != null) await WalkInFightAsync(fight, self, place);

            if (StillPlaying(fight, who)) await SendAsync(new Game.FightTurnFinishRequest(false));
        }

        /// <summary>The turns in a row it had nothing to do for the sake of the challenges, and how many it puts up with.</summary>
        private int _tiedTurns;
        private const int TurnsWithTiedHands = 2;

        /// <summary>
        /// How well it plays, from 0 to 1: some are good at it from the start and everybody gets
        /// better with the levels.
        /// </summary>
        internal static double SkillOf(int number, int level)
            => Math.Clamp((number * 37 % 101) / 100.0 * 0.6 + Math.Min(level, 200) / 200.0 * 0.4, 0, 1);

        /// <summary>
        /// How far ahead it thinks: a beginner sees the obvious cast, a good player whole
        /// combinations. With people in the group it takes the trouble to think a little further.
        /// </summary>
        private (int Width, int Depth, int Branch, int BudgetMs) PlanningFor(bool party)
        {
            double skill = SkillOf(_number, Session?.State.CharacterLevel ?? 1);
            if (party) skill = 0.5 + skill / 2;
            return (2 + (int)Math.Round(4 * skill), 2 + (int)Math.Round(3 * skill), 3 + (int)Math.Round(3 * skill), party ? 120 : 30 + (int)(40 * skill));
        }

        /// <summary>A moment to look at the board before the first move, and less between one cast and the next; now and then it hesitates.</summary>
        private int ThinkingTime(bool party, bool opening)
        {
            int time = opening ? _dice.Next(700, 2200) : _dice.Next(450, 1200);
            if (_dice.Next(8) == 0) time += _dice.Next(800, 2500);
            return party ? time * 2 / 3 : time;
        }

        private ChallengeAdvice? AdviceIn(FightInstance fight, Fighter me, MonsterTactics.Board board)
            => PlayerbotOptions?.FollowChallenges == false ? null : ChallengeWatcher.AdviceFor(fight, me, board);

        /// <summary>
        /// The cell that breaks the fewest position challenges, and of those the one nearest to
        /// where the tactics wanted to stand.
        /// </summary>
        internal static List<int> PlaceKeeping(ChallengeAdvice advice, Dictionary<int, List<int>> reach, List<int> wanted)
            => reach.Count == 0 ? wanted
                : reach.OrderBy(kv => advice.EndMisses(kv.Key, Math.Max(0, kv.Value.Count - 1)))
                       .ThenBy(kv => Vulbis.World.Maps.MapGeometry.Distance(kv.Key, wanted[^1]))
                       .ThenBy(kv => kv.Value.Count).First().Value;

        /// <summary>
        /// What it casts as the tactics weigh it: its class's spells at its level, with its picks; a
        /// summon of its, the summon's own.
        /// </summary>
        private List<MonsterTactics.Spell> SpellsOf(Fighter me)
        {
            if (me.Id != _characterId) return FightHandler.TacticsOf(me);
            // Changed into a monster by a map, it casts that monster's spells and not its class's.
            if (Post != null && Session is { } changed && Mutations.Current(changed) is { } mutation)
                return FightHandler.TacticsFor(me, Mutations.SpellsOf(mutation), Fight?.RoundNumber);
            // The game session owns the unlocked variants. A second random selection
            // can make the planner spend the turn retrying spells the server refuses.
            if (IsPlayerbotManaged && Session is { } player)
            {
                var knownBot = SpellTable.KnownFor(me.Breed, me.Level, player.State.ChosenSpells,
                    LearnedSpells.Of(me.Id)).Select(k => (k.SpellId, k.Grade));
                return FightHandler.TacticsFor(me, knownBot, Fight?.RoundNumber);
            }
            if (_choices == null)
            {
                var pick = new Random(_number * 7919);
                _choices = SpellTable.PairsOf(me.Breed).ToDictionary(p => p.Id, p => pick.Next(2) == 0 ? p.Base : p.Variant);
            }
            var known = SpellTable.KnownFor(me.Breed, me.Level, _choices).Select(k => (k.SpellId, k.Grade));
            return FightHandler.TacticsFor(me, known, Fight?.RoundNumber);
        }

        /// <summary>Send the path's corners and allow time to walk it.</summary>
        private async Task<bool> WalkInFightAsync(FightInstance fight, Fighter fighter, IReadOnlyList<int> path)
        {
            long arena = fight.ArenaMapId != 0 ? fight.ArenaMapId : fight.MapId;
            int target = path[^1];
            await MoveAsync(arena, path);
            for (int waited = 0; waited < 40 && fighter.CellId != target && StillPlaying(fight, fighter.Id); waited++)
                await Task.Delay(100);
            await Task.Delay(path.Count * 250);
            return fighter.CellId == target;
        }

        /// <summary>Cast at a cell and allow time for the spell to land.</summary>
        private async Task<bool> CastInFightAsync(FightInstance fight, Fighter fighter, int spell, int cell, bool party, int castsBefore)
        {
            int ap = fighter.CurrentAP;
            await SendAsync(new Game.GameActionFightCastRequest(cell, spell));
            // Free and refunded casts do not necessarily change AP. Read the spell
            // counter under the fight lock, never concurrently with the cast handler.
            bool recorded = false;
            for (int waited = 0; waited < 30 && fighter.CurrentAP == ap && StillPlaying(fight, fighter.Id); waited++)
            {
                await Task.Delay(100);
                if (fighter.CurrentAP != ap || waited % 3 != 0) continue;
                await FightHandler.InTurnAsync(fight, () =>
                {
                    recorded = fighter.LanzadosEsteTurno.GetValueOrDefault(spell) > castsBefore;
                    return Task.CompletedTask;
                });
                if (recorded) break;
            }
            await Task.Delay(ThinkingTime(party, opening: false));
            return recorded || fighter.CurrentAP != ap;
        }

        /// <summary>
        /// The fight is over: back in the world it says so to the Koliseo if it was there, and
        /// spends whatever levels it won.
        /// </summary>
        private async Task AfterTheFightAsync()
        {
            bool koliseo = _koliseoFight;
            _koliseoFight = false;
            _tiedTurns = 0;
            for (int waited = 0; waited < 150 && Session?.State.IsInFight == true; waited++) await Task.Delay(100);
            await Task.Delay(_dice.Next(1000, 3000));
            if (koliseo) await SendAsync(new Game.ArenaFightStatisticsAcknowledgementRequest());
            await SpendCapitalAsync();
            if (IsPlayerbotManaged)
            {
                _playerbotFightPendingUntil = default;
                SimulatedPlayers.ReleaseAutonomousFight(_number);
                WakePlayerbot();
            }
        }
    }
}
