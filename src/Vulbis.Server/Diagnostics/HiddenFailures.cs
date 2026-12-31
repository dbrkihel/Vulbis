using System.Collections.Concurrent;

namespace Vulbis.Server.Diagnostics;

/// <summary>
/// A failure the server goes on from, but that leaves something out: told on the console once for each place and
/// cause, so that a bad row read a thousand times does not fill the log.
/// </summary>
internal static class HiddenFailures
{
    /// <summary>Past this many different ones nothing new is told: something bigger is wrong and the log already says so.</summary>
    internal const int Most = 500;

    private static readonly ConcurrentDictionary<string, byte> Told = new();

    /// <param name="what">What was being done and what is missing because of it.</param>
    /// <returns>Whether it was told now.</returns>
    internal static bool Tell(string what, Exception ex)
    {
        string line = $"[Failure] {what}: {ex.GetType().Name}, {ex.Message}";
        if (Told.Count >= Most || !Told.TryAdd(line, 0)) return false;
        Console.WriteLine(line);
        return true;
    }
}
