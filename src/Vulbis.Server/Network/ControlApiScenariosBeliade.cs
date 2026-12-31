#nullable enable
using Vulbis.Server.Handlers;
using Vulbis.Server.Managers;
using Vulbis.World.Fights;
using Vulbis.World.Maps;
using System;
using System.Linq;

namespace Vulbis.Server.Network
{
    /// <summary>
    /// The Beliade's belaura played on the board: who is in it, what it gives, how it grows, moves to
    /// somebody else and comes back. The rules are the client's own texts (3.8.4.9), quoted beside each
    /// check, and what the official server sent in fights recorded on 2026-12-29.
    /// </summary>
    public static partial class ControlApi
    {
        private static void BeliadeBelaura(GameSession session, FightInstance fight, Fighter me, Scenario sc)
        {
            const int SirenSong = 33209, AzureLance = 33211, SacredFire = 33215, GlowingHammer = 33217, Brazier = 33218,
                      BlackFire = 33228, Discord = 33236, Concord = 33240, Ouroboros = 33241, WholeField = 33237,
                      StormPeak = 33202, EarthPillars = 33208, IvoryTower = 33227, ShadowRealm = 33233, EarthPillar = 8434;
            const int Size = 33276, FoesInside = 33278, Everybody = 33284;
            int[] belauras = { 11, 12, 13, 14, 15, 16 };
            var lineage = Lineages.For(me.Id, me.Breed)?.Current;
            var foes = fight.Todos.Where(f => f.IsAlive && f.TeamId != me.TeamId && !f.EsInvocado).ToList();
            var ally = fight.Todos.FirstOrDefault(f => f.IsAlive && f.TeamId == me.TeamId && f != me && !f.EsInvocado);
            if (lineage == null || foes.Count < 2 || ally == null)
            {
                sc.Check("a Beliade with a lineage, an ally and two foes", false, $"lineage {lineage?.Name ?? "none"}, {foes.Count} foe(s), ally {ally?.Id.ToString() ?? "none"}");
                return;
            }
            var foe = foes[0];

            HalosFound Now() => SpellHalos.Now(fight);
            int Counter(int id) => Now().Counter(me, id) ?? 0;
            bool Carries(Fighter who) => Now().On(who).Any(h => h.Caster == me.Id && belauras.Contains(h.Id));
            bool Inside(Fighter who) => FightHandler.StandingInHalos(fight).Any(one => one.Caster == me.Id && one.Inside == who.Id && belauras.Contains(one.Halo));
            int Given(Fighter who) => who.Buffs.Puestos.Count(b => b.Quien == me.Id && b.HechizoOrigen is >= 33270 and <= 33275)
                                     + who.Buffs.ActiveSpells.Count(h => h.Lanzador == me.Id && h.Hechizo is >= 33270 and <= 33275);
            string Seen(Fighter who) => $"distance {MapGeometry.Distance(me.CellId, who.CellId)}, inside {Inside(who)}, {Given(who)} row(s) of the belaura, size {Counter(Size)}, foes inside {Counter(FoesInside)}";
            // Somebody put on a cell by the test, and the belaura read again as after any move.
            void Move(Fighter who, int cell)
            {
                PutAt(session, fight, who, cell);
                RunInSession(session, stream => FightHandler.SyncHalosAsync(stream, fight));
            }
            // A clean turn with the foe so many cells from him on a row and everybody else far.
            bool Stage(int foeAt, bool keep = false, int allyAt = 0)
            {
                FreshTurn(session, fight, me, keep);
                if (!ToOpenGround(session, fight, me, 6)) return false;
                var places = new System.Collections.Generic.List<(Fighter, int)> { (foe, Along(me.CellId, 1, 0, foeAt)) };
                var far = Enumerable.Range(0, 560).Where(c => FreeCell(fight, c)).OrderByDescending(c => MapGeometry.Distance(c, me.CellId)).ToList();
                places.Add((foes[1], far[0]));
                places.Add((ally, allyAt > 0 ? Along(me.CellId, -1, 0, allyAt) : far[^1] == far[0] ? far[1] : far.First(c => MapGeometry.Distance(c, far[0]) > 2)));
                bool placed = PutAll(session, fight, places.ToArray());
                RunInSession(session, stream => FightHandler.SyncHalosAsync(stream, fight));
                return placed;
            }

            // «…»
            sc.Check("he has his belaura on from the start, of size 2", Carries(me) && Counter(Size) == 2, $"halos {Cells(Now().On(me).Select(h => h.Id))}, size {Counter(Size)}");
            if (!Stage(3)) { sc.Check("open ground for the belaura", false, $"caster on {me.CellId}, foe on {foe.CellId}"); return; }
            sc.Check("a foe three cells away is out of a belaura of size 2", !Inside(foe) && Given(foe) == 0 && Counter(FoesInside) == 0, Seen(foe));
            Move(foe, Along(me.CellId, 1, 0, 2));
            sc.Check("at two cells he is in it, bears its effect and is counted", Inside(foe) && Given(foe) > 0 && Counter(FoesInside) == 1, Seen(foe));
            Move(me, Along(me.CellId, -1, 0, 1));
            sc.Check("the belaura follows the Beliade: one step away and the foe is out, with nothing left", !Inside(foe) && Given(foe) == 0 && Counter(FoesInside) == 0, Seen(foe));

            // «…»
            Stage(2); CastAt(session, SirenSong, foe.CellId);
            sc.Check("Siren Song pushes a foe in the belaura 2 cells", MapGeometry.Distance(me.CellId, foe.CellId) == 4, Seen(foe));
            Stage(5); CastAt(session, SirenSong, foe.CellId);
            sc.Check("Siren Song pulls a foe out of it 4 cells", MapGeometry.Distance(me.CellId, foe.CellId) == 1, Seen(foe));

            // «…»
            int PowerRows() => me.Buffs.Puestos.Count(b => b.HechizoOrigen == 33432 && b.Cuanto > 0);
            Stage(4); CastAt(session, SacredFire, foe.CellId);
            sc.Check("Sacred Fire on a foe out of the belaura gives the Beliade no power", PowerRows() == 0, $"{PowerRows()} row(s); {Seen(foe)}");
            Stage(2); CastAt(session, SacredFire, foe.CellId);
            sc.Check("Sacred Fire on a foe in the belaura gives him power", PowerRows() == 1, $"{PowerRows()} row(s); {Seen(foe)}");

            // «…»
            int Lost(Action hit) { int before = foe.CurrentHP; hit(); return before - foe.CurrentHP; }
            // Three of each: one roll out of it can beat one roll in it.
            int outside = 0, inside = 0;
            for (int shot = 0; shot < 3; shot++)
            {
                Stage(4); outside += Lost(() => CastAt(session, AzureLance, foe.CellId));
                Stage(2); inside += Lost(() => CastAt(session, AzureLance, foe.CellId));
            }
            sc.Check("Azure Lance hits a foe in the belaura harder", outside > 0 && inside > outside, $"out {outside}, in {inside}");

            // Glowing Hammer makes it grow, Brazier shrink; both last until his turn ends.
            Stage(3); CastAt(session, GlowingHammer, Along(me.CellId, 0, 1, 1));
            sc.Check("Glowing Hammer grows the belaura to 3, onto a foe three cells away", Counter(Size) == 3 && Inside(foe) && Given(foe) > 0, Seen(foe));
            sc.Check("its new size is drawn: one halo of that shape", Now().On(me).Count(h => belauras.Contains(h.Id) && h.ShapeIndex == 2) == 1, Cells(Now().On(me).Select(h => h.ShapeIndex)));
            bool back = PassTurn(session, fight, me);
            sc.Check("a turn later it is of size 2 again", back && Counter(Size) == 2, $"back {back}, size {Counter(Size)}");
            Stage(2); CastAt(session, Brazier, foe.CellId);
            sc.Check("Brazier shrinks it to 1, leaving out a foe two cells away", Counter(Size) == 1 && !Inside(foe) && Given(foe) == 0, Seen(foe));
            back = PassTurn(session, fight, me);
            sc.Check("a turn later it is of size 2 again after shrinking", back && Counter(Size) == 2, $"back {back}, size {Counter(Size)}");

            // «Aplica um veneno de fim de turno»: official, one 3793 and one 2828 under TE to the Beliade's
            // turn two rounds later, on the foe's panel from the cast.
            Stage(4); int whole = Lost(() => CastAt(session, BlackFire, foe.CellId));
            int Shown() => foe.Buffs.ActiveSpells.Where(h => h.Hechizo == BlackFire).Sum(h => h.ShownRows.Count);
            sc.Check("Black Fire on a foe out of the belaura takes nothing at once and shows its two rows on him", whole == 0 && Shown() == 2, $"lost {whole}, {Shown()} row(s) shown");
            var bites = new System.Collections.Generic.List<int>();
            for (int turn = 0; turn < 3; turn++)
            {
                int life = foe.CurrentHP;
                back = PassTurn(session, fight, me);
                bites.Add(life - foe.CurrentHP);
            }
            sc.Check("the poison bites as each of the foe's next two turns ends, and no more", bites[0] > 0 && bites[1] > 0 && bites[2] == 0 && Shown() == 0, $"lost {string.Join(", ", bites)}; {Shown()} row(s) still shown");
            Stage(2); int now = Lost(() => CastAt(session, BlackFire, foe.CellId));
            sc.Check("on a foe in the belaura it also bites at once", now > 0, $"lost {now}");

            // «…»
            Stage(4); CastAt(session, Discord, foe.CellId);
            sc.Check("Discord hands the belaura to the foe", Carries(foe) && !Carries(me), $"Beliade {Carries(me)}, foe {Carries(foe)}");
            back = PassTurn(session, fight, me);
            sc.Check("handed over, it comes back to him", back && Carries(me) && !Carries(foe) && Counter(Size) == 2, $"Beliade {Carries(me)}, foe {Carries(foe)}, size {Counter(Size)}");
            Stage(5, allyAt: 4); CastAt(session, Concord, ally.CellId);
            sc.Check("Concord hands it to the ally", Carries(ally) && !Carries(me), $"Beliade {Carries(me)}, ally {Carries(ally)}");
            PassTurn(session, fight, me);

            // «…»
            Stage(6); CastAt(session, WholeField, me.CellId);
            sc.Check("Domain Expansion spreads it over the whole field", Inside(foe) && Inside(foes[1]) && Given(foe) > 0, $"{Seen(foe)}; the other: {Seen(foes[1])}");
            back = PassTurn(session, fight, me);
            Stage(6, keep: true);
            sc.Check("the turn after, it is back to size 2 and nobody far keeps its effect", back && Carries(me) && Counter(Size) == 2 && !Inside(foe) && Given(foe) == 0, $"back {back}, on him {Carries(me)}, {Seen(foe)}");

            // «…»
            Stage(2); CastAt(session, Ouroboros, me.CellId);
            sc.Check("Ouroboros switches the belaura off", !Inside(foe) && Given(foe) == 0, Seen(foe));
            back = PassTurn(session, fight, me);
            Stage(2, keep: true);
            sc.Check("the turn after, the belaura is on again at size 2", back && Carries(me) && Counter(Size) == 2 && Inside(foe) && Given(foe) > 0, $"back {back}, on him {Carries(me)}, {Seen(foe)}");

            // The four of 6 AP, «a todos os inimigos na Belaura»: the foe in it is hit, the one far away is not.
            foreach (var (spell, name) in new[] { (StormPeak, "Storm Peak"), (EarthPillars, "Earth Pillars"), (IvoryTower, "Ivory Tower"), (ShadowRealm, "Shadow Realm") })
            {
                Stage(2, allyAt: 2);
                ally.CurrentHP = Math.Max(1, ally.MaxHP / 2);
                int foeLife = foe.CurrentHP, farLife = foes[1].CurrentHP, allyLife = ally.CurrentHP;
                CastAt(session, spell, me.CellId);
                int hit = foeLife - foe.CurrentHP, farHit = farLife - foes[1].CurrentHP;
                // The Ivory Tower's text only speaks of those who come in; whether one already there is
                // hurt as it goes up is not known, so nothing is asked of him.
                if (spell == IvoryTower) sc.Check("Ivory Tower hurts nobody out of the belaura", farHit == 0, $"out {farHit}");
                else sc.Check($"{name} hits the foe in the belaura and nobody out of it", hit > 0 && farHit == 0, $"in {hit}, out {farHit}");
                bool State(Fighter who, int state) => who.Buffs.TieneEstado(state);
                int Pillars() => fight.Todos.Count(f => f.IsAlive && f.EsInvocado && f.MonsterId == EarthPillar);
                switch (spell)
                {
                    case StormPeak:
                        sc.Check("Storm Peak shields the ally in it and gives him its state", State(ally, 7260) && ally.Buffs.Puestos.Any(b => b.EffectId == EffectEngine.ShieldPanelEffect && b.Cuanto > 0), $"state {State(ally, 7260)}, {ally.Buffs.Puestos.Count(b => b.EffectId == EffectEngine.ShieldPanelEffect)} shield row(s)");
                        break;
                    case EarthPillars:
                        // «…»: the free cells beside each.
                        int beside = Enumerable.Range(0, 560).Count(c => fight.Todos.Any(f => f.IsAlive && f.EsInvocado && f.MonsterId == EarthPillar && f.CellId == c)
                                                                         && new[] { me, foe, ally }.Any(who => MapGeometry.Distance(c, who.CellId) == 1));
                        int around = Enumerable.Range(0, 560).Count(c => new[] { me, foe, ally }.Any(who => MapGeometry.Distance(c, who.CellId) == 1)
                                                                         && FightHandler.BoardOf(fight).Walkable(c));
                        sc.Check("Earth Pillars raises a pillar on every free cell beside each body in the belaura", beside == around && Pillars() == beside, $"{Pillars()} pillar(s), {beside} beside them, {around} cell(s)");
                        back = PassTurn(session, fight, me);
                        sc.Check("the pillars are gone by his next turn, and the counter has lost them", back && Pillars() == 0 && Counter(Everybody) == 3, $"{Pillars()} left, {Counter(Everybody)} counted in the belaura");
                        break;
                    case IvoryTower:
                        sc.Check("Ivory Tower heals the ally in it", ally.CurrentHP > allyLife, $"{allyLife} -> {ally.CurrentHP}");
                        int entering = foes[1].CurrentHP;
                        Move(foes[1], Along(me.CellId, 0, 1, 2));
                        sc.Check("under it, a foe who enters the belaura is hurt", foes[1].CurrentHP < entering, $"{entering} -> {foes[1].CurrentHP}");
                        break;
                    case ShadowRealm:
                        sc.Check("Shadow Realm makes the ally in it invisible", ally.Buffs.Puestos.Any(b => b.EffectId == 150), $"{ally.Buffs.Puestos.Count(b => b.EffectId == 150)} row(s)");
                        int leaving = foe.CurrentHP;
                        Move(foe, Along(me.CellId, 1, 0, 5));
                        sc.Check("under it, a foe who leaves the belaura is hurt", foe.CurrentHP < leaving, $"{leaving} -> {foe.CurrentHP}");
                        break;
                }
            }
        }
    }
}
