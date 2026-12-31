namespace Vulbis.Protocol.Game;

public sealed record ConsoleCommand(string Content) : GameRequest;
public sealed record ConsoleMessage(string Content) : GameEvent;
public sealed record ConsoleEnd(bool Success) : GameResponse;
public enum ConsoleMessageType { Text, Info, Error }
