using System.Diagnostics;

namespace Vulbis.Server;

/// <summary>How a run of the server hands over to the next one, to apply its settings.</summary>
internal static class ServerLaunch
{
    /// <summary>The exit code of a run that ends to be restarted by its supervisor (EX_TEMPFAIL).</summary>
    internal const int RestartExitCode = 75;

    /// <summary>
    /// Whether a restart ends this process and leaves starting the next run to its supervisor
    /// (<c>VULBIS_RESTART_MODE=exit</c>). Under systemd a child the server spawned would be ended with it.
    /// </summary>
    internal static bool RestartByExit() => RestartByExit(Environment.GetEnvironmentVariable("VULBIS_RESTART_MODE"));

    internal static bool RestartByExit(string? mode)
        => string.Equals((mode ?? "").Trim(), "exit", StringComparison.OrdinalIgnoreCase);

    internal static ProcessStartInfo Restart(string executable, string assembly, int previous)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            WorkingDirectory = Environment.CurrentDirectory,
        };
        // Framework-dependent `dotnet server.dll` has a different process path from an apphost.
        if (string.Equals(Path.GetFileNameWithoutExtension(executable), "dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(Path.GetFullPath(assembly));
        start.ArgumentList.Add("--restart-after");
        start.ArgumentList.Add(previous.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return start;
    }
}
