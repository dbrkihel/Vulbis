namespace Vulbis.Launcher;

/// <summary>Something the player has to know, already in their language.</summary>
public sealed class LauncherException(string message) : Exception(message);
