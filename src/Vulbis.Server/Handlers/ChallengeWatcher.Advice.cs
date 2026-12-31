using System;
using System.Collections.Generic;
using System.Linq;
using Vulbis.Server.Managers;
using Vulbis.World.Fights;
using Vulbis.World.Maps;

namespace Vulbis.Server.Handlers
{
    /// <summary>What a bot keeps to on its turn so that the challenges of the fight are not broken by it.</summary>
    internal sealed class ChallengeAdvice
    {
        /// <summary>Whether a cast (spell, from, aim) leaves every challenge standing.</summary>
        public required Func<MonsterTactics.Spell, int, int, bool> Permits { get; init; }

        /// <summary>How many of the position challenges ending the turn on a cell, so many steps away, would break.</summary>
        public required Func<int, int, int> EndMisses { get; init; }

        /// <summary>Whether any challenge looks at where the turn ends.</summary>
        public bool LooksAtTheEnd { get; init; }

        /// <summary>Nobody may lose life: keep away and out of sight.</summary>
        public bool KeepAway { get; init; }
    }

    /// <summary>
    /// The same rules this watcher judges by, read BEFORE playing: a companion bot asks for them at
    /// each step of its turn. Nothing here breaks or meets a challenge.
    /// </summary>
    public static partial class ChallengeWatcher
    {
        /// <summary>Below this share of the side's life the fight comes first and the challenges second.</summary>
        internal const double LosingShare = 0.35;

        /// <summary>A blow is taken for a killing one from this share of the life left: criticals and high rolls.</summary>
        private const double KillMargin = 1.35;

        /// <summary>
        /// What <paramref name="me"/> must keep to, or null when no challenge is left standing or
        /// the fight is being lost. Call it under the fight's turn.
        /// </summary>
        internal static ChallengeAdvice? AdviceFor(FightInstance fight, Fighter me, MonsterTactics.Board board)
        {
            if (me.TeamId != 0 || !fight.ChallengesFixed.Any(c => !fight.ChallengesBroken.Contains(c.Id))) return null;
            var side = fight.Azul.Where(a => !a.EsInvocado).ToList();
            double most = side.Sum(a => (double)a.MaxHP);
            if (most > 0 && side.Sum(a => (double)Math.Max(0, a.CurrentHP)) / most < LosingShare) return null;

            bool summon = me.EsInvocado;
            var enemies = fight.Rojo.Where(e => e.IsAlive).ToList();
            var standing = enemies.Where(e => !e.EsInvocado).ToList();
            long owner = OwnerOf(me);
            var notes = Notes(fight);

            Fighter? Marked(int challenge)
                => Vivo(fight, challenge) && fight.ChallengeTargets.TryGetValue(challenge, out long id)
                    ? enemies.FirstOrDefault(e => e.Id == id) : null;

            // ─── Whom it may hit ─────────────────────────────────────────────
            var mayHit = new List<Func<Fighter, bool>>();
            if (!summon)
            {
                foreach (int challenge in new[] { Imprevisible, AsesinoAOjo, Elitista })
                    if (Marked(challenge) is { } marked) mayHit.Add(e => e.Id == marked.Id);
                if (Vivo(fight, Focalizacion) && enemies.Any(e => e.Id == fight.ChallengeFocus))
                {
                    long focus = fight.ChallengeFocus;
                    mayHit.Add(e => e.Id == focus);
                }
                if (Vivo(fight, Blitzkrieg) && enemies.Any(e => fight.Wounded.Contains(e.Id)))
                    mayHit.Add(e => fight.Wounded.Contains(e.Id));
                if (Vivo(fight, Duelo))
                    mayHit.Add(e => !fight.FirstAttacker.TryGetValue(e.Id, out long first) || first == me.Id);
            }
            if (Vivo(fight, CadaUnoConSuMonstruo))
                mayHit.Add(e => !notes.Claims.TryGetValue(e.Id, out long had) || had == owner);
            foreach (int id in WithRule(fight, Challenges.BossRule.OnlyDamageBossUntilItDies))
                mayHit.Add(e => !OtherThanLivingBoss(fight, e, id));

            // ─── Whom it may finish off ──────────────────────────────────────
            var mayKill = new List<Func<Fighter, bool>>();
            if (Marked(Primero) is { } first) mayKill.Add(e => e.EsInvocado || e.Id == first.Id);
            if (Marked(AsesinoASueldo) is { } hired) mayKill.Add(e => e.EsInvocado || e.Id == hired.Id);
            if (Marked(Ultimo) is { } last) mayKill.Add(e => e.Id != last.Id || standing.Count <= 1);
            if (Vivo(fight, Cruel))
                mayKill.Add(e => e.EsInvocado || LevelOrderTargets(fight, increasing: true).Contains(e));
            if (Vivo(fight, Ordenado))
                mayKill.Add(e => e.EsInvocado || LevelOrderTargets(fight, increasing: false).Contains(e));
            if (Vivo(fight, Barbaro)) mayKill.Add(_ => false);           // a bot holds no weapon: whoever does finishes it
            if (Vivo(fight, ManosLimpias) && !summon) mayKill.Add(_ => false);
            if (Vivo(fight, MerecidoPin)) mayKill.Add(e => JuntoAObstaculo(fight, e.CellId));
            if (Vivo(fight, LosPequenosAntes) && !EsDeLosMasBajos(fight, me)) mayKill.Add(_ => false);
            if (Vivo(fight, Reparto) && fight.Killers.Contains(owner))
            {
                // It has its own already: as many are left for the ones who have none yet.
                int waiting = side.Count(a => a.IsAlive && !fight.Killers.Contains(a.Id));
                if (waiting > 0 && standing.Count <= waiting) mayKill.Add(e => e.EsInvocado);
            }
            foreach (var (id, _) in fight.ChallengesFixed)
            {
                if (fight.ChallengesBroken.Contains(id) || Challenges.Get(id) is not { } boss) continue;
                if (boss.KillFirst.Count > 0 && standing.Any(e => boss.KillFirst.Contains(e.MonsterId))
                    && !fight.Rojo.Any(e => !e.IsAlive && !e.EsInvocado && boss.KillFirst.Contains(e.MonsterId)))
                    mayKill.Add(e => e.EsInvocado || boss.KillFirst.Contains(e.MonsterId));
                if (boss.KillLast.Count > 0 && standing.Any(e => !boss.KillLast.Contains(e.MonsterId)))
                    mayKill.Add(e => e.EsInvocado || !boss.KillLast.Contains(e.MonsterId));
            }

            // ─── What it may cast ────────────────────────────────────────────
            bool oncePerTurn = !summon && Vivo(fight, Versatil);
            bool oncePerFight = !summon && Vivo(fight, Ahorrador);
            bool healsNobodyElse = Vivo(fight, SinCorazon);
            bool oneElement = Vivo(fight, Elemental) && fight.DamageElement > 0;
            bool still = !summon && (Vivo(fight, Estatua) || Vivo(fight, Zombi));
            bool finishesWhatItStarts = Vivo(fight, Blitzkrieg);

            bool Permits(MonsterTactics.Spell spell, int from, int aim)
            {
                if (still && from != me.CellId) return false;
                // A trap goes off when the enemy pleases, who then plays on with its wound.
                if (finishesWhatItStarts && (spell.PlacesTrap || spell.LaysTraps)) return false;
                int cast = me.LanzadosEsteTurno.GetValueOrDefault(spell.Id);
                if (oncePerTurn && cast > 0) return false;
                if (oncePerFight && (cast > 0 || fight.SpellsEverUsed.Contains(spell.Id))) return false;
                if (oneElement && spell.Damage > 0 && spell.Element != ElementType.Neutral
                    && (int)spell.Element != fight.DamageElement) return false;
                if (healsNobodyElse && spell.Heal > 0
                    && board.Fighters.Any(a => a.IsAlive && a.TeamId == me.TeamId && a.Id != me.Id
                                               && MapGeometry.Distance(a.CellId, aim) <= Math.Max(0, spell.Zone))) return false;
                if (mayHit.Count == 0 && mayKill.Count == 0 && !finishesWhatItStarts) return true;
                foreach (var enemy in board.Fighters)
                {
                    if (!enemy.IsAlive || enemy.TeamId == me.TeamId) continue;
                    bool aimed = enemy.CellId == aim;
                    if (!aimed && !(spell.Damage > 0 && MonsterTactics.Touches(board, spell, me, from, aim, enemy))) continue;
                    if (mayHit.Any(rule => !rule(enemy))) return false;
                    if (finishesWhatItStarts && spell.Damage > 0 && !fight.Wounded.Contains(enemy.Id) && !FallsInTime(fight, me, spell, enemy)) return false;
                    if (spell.Damage > 0 && mayKill.Any(rule => !rule(enemy))
                        && MonsterTactics.Blow(spell, me, enemy) * KillMargin >= enemy.CurrentHP) return false;
                }
                return true;
            }

            // ─── Where it may end ────────────────────────────────────────────
            var ends = new List<Func<int, int, bool>>();
            if (!summon)
            {
                bool Beside(IEnumerable<Fighter> of, int cell)
                    => of.Any(f => f.IsAlive && f.Id != me.Id && MapGeometry.Distance(cell, f.CellId) == 1);
                bool Aligned(int cell, bool diagonal)
                {
                    var (x, y) = MapGeometry.CellToPoint(cell);
                    return fight.Azul.Where(a => a.IsAlive && a.Id != me.Id).Any(a =>
                    {
                        var (ax, ay) = MapGeometry.CellToPoint(a.CellId);
                        return diagonal ? ax != x && Math.Abs(ax - x) == Math.Abs(ay - y) : ax == x || ay == y;
                    });
                }
                MapManager.LosBlockingCells.TryGetValue(fight.MapId, out var walls);
                bool Seen(int cell) => enemies.Any(e => MapGeometry.HasLineOfSight(e.CellId, cell, walls));

                if (Vivo(fight, Estatua)) ends.Add((cell, _) => cell == fight.TurnStartCell);
                if (Vivo(fight, Zombi)) ends.Add((_, steps) => fight.TurnUsedMp + steps == 1);
                if (Vivo(fight, Nomada)) ends.Add((_, steps) => steps >= me.CurrentMP);
                if (Vivo(fight, Audaz)) ends.Add((cell, _) => Beside(fight.Rojo, cell));
                if (Vivo(fight, Prudente)) ends.Add((cell, _) => !Beside(fight.Rojo, cell));
                if (Vivo(fight, Pegajoso)) ends.Add((cell, _) => Beside(fight.Azul, cell));
                if (Vivo(fight, Anacoreta)) ends.Add((cell, _) => !Beside(fight.Azul, cell));
                if (Vivo(fight, MismoLinaje)) ends.Add((cell, _) => Aligned(cell, diagonal: false));
                if (Vivo(fight, Diagonal)) ends.Add((cell, _) => Aligned(cell, diagonal: true));
                if (Vivo(fight, EntreLasSombras)) ends.Add((cell, _) => JuntoAObstaculo(fight, cell));
                if (Vivo(fight, LineaDeMira)) ends.Add((cell, _) => Seen(cell));
                if (Vivo(fight, SiNoSeVe)) ends.Add((cell, _) => !Seen(cell));
                if (Vivo(fight, Conquistador) && fight.KillCells.Count > 0)
                    ends.Add((cell, _) => fight.KillCells.Contains(cell));
            }

            return new ChallengeAdvice
            {
                Permits = Permits,
                EndMisses = (cell, steps) => ends.Count(end => !end(cell, steps)),
                LooksAtTheEnd = ends.Count > 0,
                KeepAway = Vivo(fight, Intocable),
            };
        }

        /// <summary>
        /// Whether an enemy can be brought down before it plays: by this spell as often as it can still
        /// be cast, with those of the side who play before that enemy counted on for as much again.
        /// </summary>
        internal static bool FallsInTime(FightInstance fight, Fighter me, MonsterTactics.Spell spell, Fighter enemy)
        {
            int casts = me.CurrentAP / Math.Max(1, spell.Cost);
            if (spell.PerTurn > 0) casts = Math.Min(casts, spell.PerTurn - me.LanzadosEsteTurno.GetValueOrDefault(spell.Id));
            if (spell.PerTarget > 0) casts = Math.Min(casts, spell.PerTarget);
            int count = fight.TurnOrder.Count, mine = fight.TurnOrder.IndexOf(me), helpers = 0;
            for (int next = 1; mine >= 0 && next < count; next++)
            {
                var fighter = fight.TurnOrder[(mine + next) % count];
                if (fighter == enemy) break;
                if (fighter.IsAlive && !fighter.EsInvocado && fighter.TeamId == me.TeamId) helpers++;
            }
            return MonsterTactics.Blow(spell, me, enemy) * Math.Max(1, casts) * (1 + helpers) >= enemy.CurrentHP;
        }
    }
}
