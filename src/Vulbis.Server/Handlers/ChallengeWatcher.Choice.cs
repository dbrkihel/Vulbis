using System;
using System.Collections.Generic;
using System.Linq;
using Vulbis.Server.Managers;
using Vulbis.World.Fights;
using Vulbis.World.Maps;

namespace Vulbis.Server.Handlers
{
    /// <summary>Which of the challenges offered a bot would rather take on, before the fight starts.</summary>
    public static partial class ChallengeWatcher
    {
        /// <summary>
        /// The one worth most for what it is likely to bring: its bonus times the odds of meeting it.
        /// 0 with nothing offered.
        /// </summary>
        internal static int WorthTaking(FightInstance fight, IEnumerable<int> offered)
            => offered.OrderByDescending(id => ChallengeHandler.PercentOf(fight, id) * Odds(fight, id)).FirstOrDefault();

        /// <summary>
        /// How likely this side is to meet a challenge, judged from where everybody stands. The shares
        /// come from how bots fared in fights whose challenges were drawn for them.
        /// </summary>
        internal static double Odds(FightInstance fight, int challenge)
        {
            var side = fight.Azul.Where(a => !a.EsInvocado).ToList();
            var enemies = fight.Rojo.Where(e => !e.EsInvocado).ToList();
            return challenge switch
            {
                Barbaro => 0,                                    // a bot holds no weapon
                // Beside an enemy from the first turn on: whoever cannot walk up to one fails it at once.
                Audaz => side.All(a => Nearest(a, enemies) <= a.MaxMP + 1) ? 0.7 : 0.05,
                Pegajoso => side.All(a => Nearest(a, side) <= a.MaxMP + 1) ? 0.4 : 0.05,
                Dum => 0.1,                                      // all of them within one round
                DosPorUno or CadaUnoConSuMonstruo or Reparto => 0.2,
                Conquistador => 0.3,
                Intocable or AsesinoASueldo or Ultimo or MerecidoPin => 0.4,
                EntreLasSombras or AsesinoAOjo or Estatua => 0.55,
                _ => 0.8,
            };
        }

        private static int Nearest(Fighter from, IEnumerable<Fighter> among)
            => among.Where(f => f.Id != from.Id).Select(f => MapGeometry.Distance(from.CellId, f.CellId))
                    .DefaultIfEmpty(int.MaxValue).Min();
    }
}
