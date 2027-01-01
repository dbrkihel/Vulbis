using System;
using System.Collections.Generic;
using System.Linq;

namespace Vulbis.Server.Managers
{
    /// <summary>
    /// How many monster groups an outdoor map holds, how big each is and when a beaten one comes back.
    /// </summary>
    /// <remarks>
    /// Measured on the official server, client 3.8.4.9 (captures of 29 and 30/12/2026). A map holds four
    /// groups and their sizes are not one draw: each group has a place of its own, from the lone monster
    /// to the crowd, so there is always one for whoever comes alone.
    ///
    ///   Astrub, twelve maps     1, 2-3, 4-5 and 5-8, without an exception: 1 2 4 8, 1 3 4 5, 1 2 5 7...
    ///   Incarnam, 41 full maps  always a lone one and never above four; 1, 1-2, 1-3 and 1-4 would be 52, 27,
    ///                           15 and 6 % of ones, twos, threes and fours, and were 50, 30, 14 and 5
    ///
    /// The game's forum describes the same places with other bounds for an older version, three groups of
    /// 1-2, 3-4 and 5-8. INFERRED: that every outdoor zone past Incarnam is like Astrub, and that sizes
    /// within a place are equally likely.
    /// </remarks>
    internal static class GroupSlots
    {
        internal const int PerMap = 4;

        private static readonly (int Least, int Most)[] Outdoors = [(1, 1), (2, 3), (4, 5), (5, 8)];
        private static readonly (int Least, int Most)[] Incarnam = [(1, 1), (1, 2), (1, 3), (1, 4)];

        internal static (int Least, int Most) Bounds(int slot, bool incarnam) => (incarnam ? Incarnam : Outdoors)[slot];

        internal static int Size(int slot, bool incarnam, Random dice)
        {
            var (least, most) = Bounds(slot, incarnam);
            return dice.Next(least, most + 1);
        }

        /// <summary>
        /// How many of a monster's grades roam: the first three in Incarnam, where the 675 members of the
        /// captures' groups are 222, 220 and 233 of them, and five elsewhere (27, 29, 26, 39 and 32 in Astrub).
        /// </summary>
        internal static int Grades(bool incarnam) => incarnam ? 3 : MobSpawnManager.MobMember.MaxGradesPerMonster;

        /// <summary>The first place nobody holds, or -1 when the map is full.</summary>
        internal static int Open(IEnumerable<int> held)
        {
            var taken = held.ToHashSet();
            for (int slot = 0; slot < PerMap; slot++)
                if (!taken.Contains(slot)) return slot;
            return -1;
        }

        /// <summary>
        /// How long a beaten group's place stays empty, counted from the start of its fight. Groups came
        /// back in sight 34, 65 and 70 seconds after one left and another between 66 and 95, and others
        /// were still missing at 53, 62 and 66. INFERRED: anything from half a minute to a minute and a half.
        /// </summary>
        internal static TimeSpan Return(Random dice) => TimeSpan.FromSeconds(dice.Next(30, 91));
    }
}
