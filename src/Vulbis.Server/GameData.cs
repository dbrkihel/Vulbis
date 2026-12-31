namespace Vulbis.Server;

/// <summary>The data built from a client, which no copy of the server brings.</summary>
internal static class GameData
{
    /// <summary>Starting again changes nothing: the service manager does not try (EX_CONFIG of sysexits.h).</summary>
    internal const int MissingExitCode = 78;

    /// <summary>What to do when there is no world to open, or null when there is one.</summary>
    internal static string? Missing(string world, string packed)
        => File.Exists(world) || File.Exists(packed) ? null
            : $"There is no game data in {Path.GetDirectoryName(packed)}. Build it from your client with tools/importer, "
              + "as docs/en/importing.md explains, and start the server again.";
}
