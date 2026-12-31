using System.Text.Json;
using Vulbis.ServerMods;

namespace Vulbis.SimulatedMarket.Living;

/// <summary>
/// How dear everything is in this world, against the servers the reference prices come from. Nobody is born with kamas:
/// they have to be earned first. So a new world opens at a part of the real prices, and they rise with the kamas its
/// characters own, and fall with them: not because time goes by.
/// </summary>
/// <remarks>
/// A character of level 200 needs and earns more than one of level 20, so what counts is how much they own against what is
/// usual at their level, and that against what it was at the beginning: a world whose characters only grow has as much
/// more to buy as it has kamas, and its prices stay.
/// </remarks>
public sealed class PriceLevel
{
    /// <summary>The real prices, for ever.</summary>
    public static readonly PriceLevel Real = new(1, 0);

    /// <summary>How prices answer to money, how many days people take to notice, and the most one purse counts for, in usual ones.</summary>
    private const double Answer = 0.7, NoticeDays = 4, FullestPurse = 20;
    private const double Dearest = 2, Cheapest = 0.5;
    /// <summary>While its first characters are still arriving a world has no price history: that day tells what its money is at birth.</summary>
    private const double BirthDays = 1;
    /// <summary>With fewer characters than this one purse would say too much.</summary>
    private const int FewestCharacters = 30;

    private sealed class Saved
    {
        public double Level { get; set; }
        public double WealthAtBirth { get; set; }
        public long Born { get; set; }
        public long At { get; set; }
    }

    private readonly double _birth, _inflation;
    private readonly string? _path;
    private Saved _saved;

    /// <param name="birth">The part of the real prices a world opens at.</param>
    /// <param name="inflation">How strongly prices follow the money, 1 being the usual; 0 for prices that stay as they were born.</param>
    /// <param name="directory">Where it is kept from one start to the next; null for nowhere.</param>
    public PriceLevel(double birth, double inflation, string? directory = null)
    {
        (_birth, _inflation) = (birth, inflation);
        _path = directory == null ? null : Path.Combine(directory, "price-level.json");
        _saved = _path != null && File.Exists(_path) ? JsonSerializer.Deserialize<Saved>(File.ReadAllText(_path)) ?? new() : new();
    }

    /// <summary>How dear things are now, 1 being the real prices.</summary>
    public double Now => _inflation > 0 && Volatile.Read(ref _saved).Level is > 0 and var level ? level : _birth;

    /// <summary>What a character of that level usually has in kamas in a world that has just opened.</summary>
    public static double Usual(int level) => 500 + 4_000_000 * Math.Pow(level / 200.0, 5);

    /// <summary>How much these characters own against what is usual at their levels.</summary>
    public static double WealthOf(IReadOnlyList<CharacterWealth> people)
        => people.Sum(p => Math.Min(p.Kamas, FullestPurse * Usual(p.Level))) / people.Sum(p => Usual(p.Level));

    /// <summary>The money has been counted: prices go a little way to where it takes them.</summary>
    public void Follow(IReadOnlyList<CharacterWealth> people, DateTimeOffset now)
    {
        if (_inflation <= 0 || people.Count < FewestCharacters) return;
        double wealth = Math.Max(WealthOf(people), 1e-4);
        long time = now.ToUnixTimeSeconds();
        var before = _saved;
        long born = before.Born > 0 ? before.Born : time;
        var next = new Saved { Level = _birth, WealthAtBirth = wealth, Born = born, At = time };
        if (time - born > BirthDays * 86400)
        {
            double due = Math.Clamp(_birth * Math.Pow(wealth / before.WealthAtBirth, Answer * _inflation), _birth * Cheapest, Math.Max(Dearest, _birth));
            double part = 1 - Math.Exp(-Math.Max(0, time - before.At) / 86400.0 / NoticeDays);
            next = new Saved { Level = before.Level * Math.Pow(due / before.Level, part), WealthAtBirth = before.WealthAtBirth, Born = born, At = time };
        }
        Volatile.Write(ref _saved, next);
        if (_path == null) return;
        File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(next));
        File.Move(_path + ".tmp", _path, true);
    }
}
