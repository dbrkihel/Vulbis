using System;
using System.Collections.Generic;
using System.Linq;

namespace Vulbis.Server.Bots;

/// <summary>
/// All who play here, in or out of the world: whose turn it is to come in, so that there is somebody
/// at every level at any time, and when somebody new starts, so that there is always company from the
/// first level on. Only the population's own loop uses it.
/// </summary>
internal sealed class PopulationRoster
{
    /// <summary>The highest level of each range; the first is the newcomers'.</summary>
    private static readonly int[] Ranges = [20, 50, 100, 150, int.MaxValue];

    /// <summary>The part of all players that newcomers never go below for long.</summary>
    private const double Newcomers = 0.15;
    private static readonly TimeSpan BetweenNewcomers = TimeSpan.FromMinutes(2);

    private readonly Dictionary<int, int> _levels;
    private readonly Dictionary<int, DateTime> _restingUntil = new();
    private readonly Func<int, int> _bornAt;
    private DateTime _nextNewcomer;

    /// <param name="levels">The level of those who have a character already, by their number.</param>
    /// <param name="bornAt">The level a number would start at.</param>
    internal PopulationRoster(IReadOnlyDictionary<int, int> levels, Func<int, int> bornAt)
    {
        _levels = new(levels);
        _bornAt = bornAt;
        Size = _levels.Keys.DefaultIfEmpty(0).Max();
    }

    /// <summary>How many there are.</summary>
    internal int Size { get; private set; }

    internal static int RangeOf(int level) => Array.FindIndex(Ranges, top => level <= top);

    private int RangeOfNumber(int number) => RangeOf(_levels.TryGetValue(number, out int level) ? level : _bornAt(number));

    internal void Knows(int number, int level) => _levels[number] = level;

    internal void Rests(int number, DateTime until) => _restingUntil[number] = until;

    /// <summary>Makes it as large as configured, and lets somebody new start when newcomers have become few.</summary>
    internal void Grow(int configured, int most, DateTime now)
    {
        Size = Math.Min(Math.Max(Size, configured), most);
        if (now < _nextNewcomer || Size == 0 || Size >= most) return;
        if (Enumerable.Range(1, Size).Count(n => RangeOfNumber(n) == 0) >= Size * Newcomers) return;
        Size++;
        _nextNewcomer = now + BetweenNewcomers;
    }

    /// <summary>
    /// Those who have not been in yet come in no order, and in none that has to do with what else is
    /// dealt by their number: a plain multiple of it once brought in all the questers and nobody else.
    /// </summary>
    private static uint Shuffled(int number)
    {
        ulong x = unchecked((ulong)number * 0xD6E8FEB86659FD93UL);
        x = unchecked((x ^ (x >> 32)) * 0xD6E8FEB86659FD93UL);
        return (uint)(x ^ (x >> 32));
    }

    /// <summary>
    /// Who comes in next, or 0 when nobody can: of the range of levels furthest below its part, half
    /// of which is what the range has of all players and half the same for all, the one out for longest.
    /// </summary>
    internal int Next(IReadOnlyCollection<int> inWorld, Func<int, bool> busy, DateTime now)
    {
        var players = new int[Ranges.Length];
        var inside = new int[Ranges.Length];
        var best = new (int Number, DateTime Since, uint Mix)[Ranges.Length];
        var online = inWorld as IReadOnlySet<int> ?? inWorld.ToHashSet();
        for (int number = 1; number <= Size; number++)
        {
            int range = RangeOfNumber(number);
            players[range]++;
            if (online.Contains(number)) { inside[range]++; continue; }
            if (busy(number)) continue;
            _restingUntil.TryGetValue(number, out var rested);
            if (rested > now) continue;
            uint mix = Shuffled(number);
            if (best[range].Number == 0 || (rested, mix).CompareTo((best[range].Since, best[range].Mix)) < 0) best[range] = (number, rested, mix);
        }
        int all = players.Sum(), peopled = players.Count(p => p > 0), inAll = inside.Sum() + 1;
        double Lacks(int range) => 0.5 * players[range] / all + 0.5 / peopled - inside[range] / (double)inAll;
        return Enumerable.Range(0, Ranges.Length).Where(r => best[r].Number != 0).OrderByDescending(Lacks).Select(r => best[r].Number).FirstOrDefault();
    }
}
