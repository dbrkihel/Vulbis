using System;
using System.Collections.Concurrent;
using System.Linq;

namespace Vulbis.Server.Bots;

/// <summary>What the population has achieved since the server started, for its journal and status.</summary>
internal static class PlayerbotTally
{
    private static readonly TimeSpan Every = TimeSpan.FromMinutes(5);
    private static readonly ConcurrentDictionary<string, long> Counts = new();
    private static TimeSpan _pausedBefore;
    private static long _nextTicks = DateTime.UtcNow.Add(Every).Ticks;

    internal static void Count(string what, long times = 1) => Counts.AddOrUpdate(what, times, (_, had) => had + times);

    internal static string Read() => string.Join(", ", Counts.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => $"{c.Key} {c.Value}"));

    /// <summary>A line in the journal every few minutes, whoever asks.</summary>
    internal static void JournalWhenDue(DateTime now)
    {
        long due = System.Threading.Interlocked.Read(ref _nextTicks);
        if (now.Ticks < due || System.Threading.Interlocked.CompareExchange(ref _nextTicks, now.Add(Every).Ticks, due) != due) return;
        if (SimulatedPlayers.PopulationNow() is { } population) SimulatedPlayers.Journal(population);
        if (!Counts.IsEmpty) SimulatedPlayers.Journal("Playerbots so far: " + Read() + ".");
        var paused = GC.GetTotalPauseDuration();
        SimulatedPlayers.Journal($"Memory: {Environment.WorkingSet >> 20} MB, cleaned {GC.CollectionCount(0)} times " +
            $"({GC.CollectionCount(2)} in full), everybody waiting for it {(paused - _pausedBefore) / Every:P1} of these {Every.TotalMinutes:0} minutes.");
        _pausedBefore = paused;
    }
}
