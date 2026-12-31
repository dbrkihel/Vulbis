using System;
using System.Linq;
using Vulbis.Server.Managers;
using Vulbis.Server.Network;

namespace Vulbis.Server.Bots;

/// <summary>
/// The recruitment channel, for the bots that look for people: whether anybody human reads it, how
/// often a line may go out, and what is said on it, in the language of whoever says it.
/// </summary>
internal static class Recruiting
{
    /// <summary>The whole population shares one channel: a line every so often, whoever's it is.</summary>
    private static readonly TimeSpan BetweenLines = TimeSpan.FromSeconds(20);

    private static readonly object Gate = new();
    private static DateTime _nextLine;

    /// <summary>What is being looked for.</summary>
    /// <param name="Name">The dungeon or the monster, in the language of the line.</param>
    internal readonly record struct Call(string Name, int Level, long Map, bool Monster, int Members, int Seats);

    /// <summary>Whether anybody would read a line: with nobody but bots about, none is written.</summary>
    internal static bool HasReaders() => SessionRegistry.InWorld().Any(PlayerbotDungeonReserve.IsHuman);

    /// <summary>Whether a line may go out now; the next one then waits its turn.</summary>
    internal static bool MaySpeak(DateTime now)
    {
        lock (Gate)
        {
            if (now < _nextLine) return false;
            _nextLine = now + BetweenLines;
            return true;
        }
    }

    /// <summary>The line that calls people; <paramref name="wording"/> picks one of the ways of saying it.</summary>
    internal static string Line(Call call, string language, int wording)
    {
        var place = MapManager.GetMapInfo(call.Map);
        string where = place == null ? "" : $"[{place.PosX},{place.PosY}]";
        string[] ways = (language, call.Monster) switch
        {
            ("pt", true) =>
            [
                "Achei {0} (nv {1}) em {2}! Procuro gente pra lutar, já começo. Me chama no privado",
                "{0} apareceu em {2}, nv {1}. Alguém vem? Manda mensagem que eu convido ({3}/{4})",
                "Preciso de ajuda com {0} nv {1} em {2}, estou esperando aqui no mapa. Pm pra entrar",
            ],
            ("pt", _) =>
            [
                "Grupo pra {0} (nv {1}), somos {3}/{4}. Me chama no privado",
                "Procuro gente pra {0}, entrada em {2}. Nv {1} mais ou menos, pm!",
                "{0} nv {1}, tem vaga ({3}/{4}). Saindo daqui a pouco, manda mensagem",
            ],
            (_, true) =>
            [
                "Found {0} (lvl {1}) at {2}! Looking for people to fight it, starting soon. Pm me",
                "{0} is at {2}, lvl {1}. Anyone coming? Pm me for an invite ({3}/{4})",
                "Need help with {0} lvl {1} at {2}, waiting on the map. Pm to join",
            ],
            _ =>
            [
                "Group for {0} (lvl {1}), {3}/{4} so far. Pm me",
                "LF people for {0}, entrance at {2}. Around lvl {1}, pm!",
                "{0} lvl {1}, seats left ({3}/{4}). Leaving soon, pm me",
            ],
        };
        return string.Format(ways[(wording & int.MaxValue) % ways.Length], call.Name, call.Level, where, call.Members, call.Seats);
    }

    /// <summary>How a leader takes the message of somebody who wants to come.</summary>
    internal enum Answer { Invited, Full, Started, HasGroup }

    internal static string Reply(Answer answer, string name, string language) => (language, answer) switch
    {
        ("pt", Answer.Invited) => $"Opa {name}, te mandei o convite!",
        ("pt", Answer.Full) => "Poxa, acabou de lotar. Fica pra próxima!",
        ("pt", Answer.Started) => "Já começamos, foi mal! Na próxima te chamo",
        ("pt", _) => "Você já está em um grupo, sai dele e me chama de novo",
        (_, Answer.Invited) => $"Hi {name}, invite sent!",
        (_, Answer.Full) => "Just filled up, sorry. Next time!",
        (_, Answer.Started) => "We already started, sorry!",
        _ => "You are in a group already, leave it and pm me again",
    };
}
