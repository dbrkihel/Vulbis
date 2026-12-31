using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Threading;

namespace Vulbis.Server.Bots;

/// <summary>
/// What the bots decide and why, line by line, for whoever wants to follow them: logs/playerbots_diary.log.
/// Written in batches, and started afresh when it grows too big.
/// </summary>
internal static class PlayerbotDiary
{
    private const long LargestFile = 64L * 1024 * 1024;
    private static readonly ConcurrentQueue<string> Lines = new();
    private static readonly Lazy<Timer> Writer = new(() => new Timer(_ => Flush(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2)));
    private static readonly object Gate = new();

    internal static void Write(string line)
    {
        Lines.Enqueue($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {line}");
        _ = Writer.Value;
    }

    private static void Flush()
    {
        if (Lines.IsEmpty || !Monitor.TryEnter(Gate)) return;
        try
        {
            var text = new StringBuilder();
            while (Lines.TryDequeue(out var line)) text.AppendLine(line);
            string file = Path.Combine(Vulbis.Launcher.Paths.LogsDir, "playerbots_diary.log");
            if (File.Exists(file) && new FileInfo(file).Length > LargestFile) File.Move(file, file + ".old", overwrite: true);
            File.AppendAllText(file, text.ToString());
        }
        catch (IOException) { /* A diary is not worth stopping for. */ }
        catch (UnauthorizedAccessException) { }
        finally { Monitor.Exit(Gate); }
    }
}
