using System.Text;
using System.Text.RegularExpressions;

namespace Vulbis.Server.Diagnostics;

/// <summary>What a line of the log is about: the tag it is shown under.</summary>
internal enum LogKind { Server, World, Player, Fight, Market, Bots, Anomaly, Quest, Dungeon, Guild, Command, Network, Database, Module, Packet }

/// <summary>How much a line matters, by the numbers systemd's journal keeps them under.</summary>
internal enum LogLevel { Error = 3, Warning = 4, Notice = 5, Info = 6, Detail = 7 }

/// <summary>
/// How the log looks live: the time, a tag of one width and the message, one thing per line.
/// </summary>
/// <remarks>
/// The server writes its lines as <c>[Subject] what happened</c>, from some two hundred subjects. Here each goes
/// under one of a few tags and gets a level. Nothing is dropped: under systemd the level goes to the journal, and
/// whoever reads it chooses how much to see (<c>vulbis log</c>); logs/emulator_console.log keeps every line as written.
/// </remarks>
internal static partial class ConsoleView
{
    internal readonly record struct Line(LogLevel Level, LogKind Kind, string Text);

    /// <summary>Under systemd each line starts with its level, which the journal takes off and keeps.</summary>
    private static readonly bool ToJournal = Environment.GetEnvironmentVariable("JOURNAL_STREAM") is { Length: > 0 };

    private static readonly bool InColour = !ToJournal && !Console.IsOutputRedirected
        && Environment.GetEnvironmentVariable("NO_COLOR") is not { Length: > 0 };

    private static readonly (string Subjects, LogKind Kind)[] Table =
    [
        ("Database DatabaseManager MariaDB SQLite Storage Autosave", LogKind.Database),
        ("Marketplaces Shops Shop Trade Barter Commission Bank Lottery Exchange", LogKind.Market),
        ("Bots LobbyBots Playerbots Idles", LogKind.Bots),
        ("Anomalies", LogKind.Anomaly),
        ("Quests Quest QuestHarvests QuestFollowers Achievements Almanax Hunts Tutorial", LogKind.Quest),
        ("Dungeon Dungeons DungeonManager Dreams Expeditions Raid Raids Tower PlateGates VictoryGates AbyssalBase Gargandias Kanojedo Osatopia", LogKind.Dungeon),
        ("Guild Alliance Conquest Prism TaxCollector AllianceFights Alignment", LogKind.Guild),
        ("Commands Panel Control Sanctions Jail Headless", LogKind.Command),
        ("HAAPI Thrift Protocol Packets Net Connection Entry Auth Sessions Launches Launcher Anti-DDoS Chat ChatStatus", LogKind.Network),
        ("Fight FightHandler Combat Combo Spells AI Aggression Koliseo Matchmaking Effects Challenges Souls Bombs Breaking ScriptedFight "
            + "WeaponZones SummonCaps SpellStates SpellGates Summons Steals Standoffs Rewards RandomLoot", LogKind.Fight),
        ("NPC Items Equipment Move Travel Workshop Jobs Characters Character Inventory Pets Mounts Breeding Presets Contacts Friends Party "
            + "Gifts Titles Cosmetics Alterations Remodel Experience JobExperience Nuggets Recycling Energy Outfits", LogKind.Player),
        ("Settings Paths World+ Temporis Service StartupTiming Events", LogKind.Server),
    ];

    private static readonly Dictionary<string, LogKind> Kinds =
        Table.SelectMany(row => row.Subjects.Split(' ').Select(subject => (subject, row.Kind))).ToDictionary(x => x.subject, x => x.Kind);

    [GeneratedRegex(@"^\[\d{4}-\d\d-\d\d [\d:.]+\] ")] private static partial Regex Stamp();
    [GeneratedRegex(@"^\[([A-Za-z!+][^\]\r\n]{0,40})\]\s*")] private static partial Regex Subject();
    [GeneratedRegex(@"^(?<id>[a-z0-9-]+) \([^)]*\):? ")] private static partial Regex ModLabel();
    [GeneratedRegex(@"^\s*\d+ \[(client>server|server>client)\] ")] private static partial Regex Packet();
    [GeneratedRegex(@"\bfailed\b|\bFAILED\b|\b[Cc]ould not\b|Exception\b|\b[Ee]rror\b")] private static partial Regex Failure();
    [GeneratedRegex(@"^FM simulator (listed|craft only|batch timing)")] private static partial Regex MarketDetail();

    /// <summary>A message as the lines it is shown in: the ones after the first belong to it, a step to the right.</summary>
    internal static List<Line> Read(string message)
    {
        var lines = new List<Line>();
        LogKind kind = LogKind.Server;
        LogLevel level = LogLevel.Info;
        foreach (string raw in message.Split('\n'))
        {
            string text = raw.TrimEnd();
            if (text.Trim(' ', '=').Length == 0) continue;
            if (Packet().IsMatch(text))
            {
                lines.Add(new(LogLevel.Detail, LogKind.Packet, text.Trim()));
                continue;
            }
            text = Stamp().Replace(text, "");
            if (lines.Count > 0 && Subject().Match(text) is not { Success: true })
            {
                lines.Add(new(MarketDetail().IsMatch(text) ? LogLevel.Detail : level, kind, "  " + text.Trim()));
                continue;
            }
            (kind, level, text) = One(text.Trim());
            lines.Add(new(level, kind, text));
        }
        return lines;
    }

    private static (LogKind, LogLevel, string) One(string text)
    {
        var kind = LogKind.Server;
        var level = LogLevel.Info;
        if (Subject().Match(text) is { Success: true } match)
        {
            string subject = match.Groups[1].Value;
            string rest = text[match.Length..];
            if (subject is "+") text = rest;
            else if (subject is "!" or "WARN") (level, text) = (LogLevel.Warning, rest);
            else if (subject is "Server mods")
            {
                (kind, text) = (LogKind.Module, rest);
                if (ModLabel().Match(rest) is { Success: true } mod)
                {
                    kind = mod.Groups["id"].Value switch { "simulated-market" => LogKind.Market, "playerbots" => LogKind.Bots, _ => LogKind.Module };
                    text = kind == LogKind.Module ? $"{mod.Groups["id"].Value}: {rest[mod.Length..]}" : rest[mod.Length..];
                }
            }
            else
            {
                string first = subject.Split(' ')[0];
                kind = Kinds.TryGetValue(subject, out var found) || Kinds.TryGetValue(first, out found) ? found
                    : first is "Game" or "Zaap" && subject.Contains(' ') ? LogKind.Network : LogKind.World;
                text = $"{subject}: {rest}";
            }
        }
        if (MarketDetail().IsMatch(text)) level = LogLevel.Detail;
        else if (Failure().IsMatch(text)) level = LogLevel.Error;
        return (kind, level, text);
    }

    /// <summary>The tag a line goes under: what went wrong first, what it is about otherwise.</summary>
    internal static string Tag(LogLevel level, LogKind kind, bool portuguese) => (level, kind) switch
    {
        (LogLevel.Error, _) => portuguese ? "ERRO" : "ERROR",
        (LogLevel.Warning, _) => portuguese ? "AVISO" : "WARNING",
        (_, LogKind.Server) => portuguese ? "SERVIDOR" : "SERVER",
        (_, LogKind.World) => portuguese ? "MUNDO" : "WORLD",
        (_, LogKind.Player) => portuguese ? "JOGADOR" : "PLAYER",
        (_, LogKind.Fight) => portuguese ? "LUTA" : "FIGHT",
        (_, LogKind.Market) => portuguese ? "MERCADO" : "MARKET",
        (_, LogKind.Bots) => "BOTS",
        (_, LogKind.Anomaly) => portuguese ? "ANOMALIA" : "ANOMALY",
        (_, LogKind.Quest) => portuguese ? "MISSÃO" : "QUEST",
        (_, LogKind.Dungeon) => portuguese ? "MASMORRA" : "DUNGEON",
        (_, LogKind.Guild) => portuguese ? "GUILDA" : "GUILD",
        (_, LogKind.Command) => portuguese ? "COMANDO" : "COMMAND",
        (_, LogKind.Network) => portuguese ? "REDE" : "NETWORK",
        (_, LogKind.Database) => portuguese ? "BANCO" : "DATABASE",
        (_, LogKind.Module) => portuguese ? "MÓDULO" : "MODULE",
        _ => portuguese ? "PACOTE" : "PACKET",
    };

    private static string Colour(LogLevel level, LogKind kind) => level switch
    {
        LogLevel.Error => "1;91",
        LogLevel.Warning => "1;93",
        _ => kind switch
        {
            LogKind.Server => "1;92", LogKind.World => "32", LogKind.Player => "1;96", LogKind.Fight => "95", LogKind.Market => "33",
            LogKind.Bots => "34", LogKind.Anomaly => "1;95", LogKind.Quest => "93", LogKind.Dungeon => "35", LogKind.Guild => "94",
            LogKind.Command => "1;97", LogKind.Network => "36", LogKind.Database => "94", LogKind.Module => "96", _ => "90",
        },
    };

    /// <summary>One line as it is written out. <c>vulbis log</c> colours the tags of the journal's.</summary>
    internal static string Format(Line line, DateTime now, bool portuguese, bool journal, bool colour)
    {
        // A tag of one width, so that the messages start in one column.
        string tag = $"[{Tag(line.Level, line.Kind, portuguese)}]".PadRight(11);
        string time = now.ToString("HH:mm:ss");
        if (colour)
        {
            string ink = Colour(line.Level, line.Kind);
            string text = line.Level <= LogLevel.Warning ? $"\x1b[{ink}m{line.Text}\x1b[0m" : line.Text;
            return $"\x1b[90m{time}\x1b[0m \x1b[{ink}m{tag}\x1b[0m {text}";
        }
        return (journal ? $"<{(int)line.Level}>" : "") + $"{time} {tag} {line.Text}";
    }

    internal static bool Portuguese { get; set; }

    internal static string Show(string message) => Show(Read(message));

    private static string Show(IEnumerable<Line> lines)
    {
        var shown = new StringBuilder();
        var now = DateTime.Now;
        foreach (var line in lines)
            shown.Append(Format(line, now, Portuguese, ToJournal, InColour)).Append('\n');
        return shown.ToString();
    }

    /// <summary>What every administrator wants to see, in the server's language and in the shortest of the modes too.</summary>
    internal static void Notice(LogKind kind, string english, string portuguese)
    {
        string text = Portuguese ? portuguese : english;
        ConsoleLogBuffer.WriteShown($"[{kind}] {text}", Show([new Line(LogLevel.Notice, kind, text)]));
    }
}
