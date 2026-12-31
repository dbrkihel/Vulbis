using System;
using System.Collections.Generic;
using System.Linq;
using Vulbis.Server.Managers;

namespace Vulbis.Server.Bots;

/// <summary>
/// Who a managed bot is, worked out from its number alone so that it never changes: its class,
/// element, professions and looks. They are dealt rather than drawn, so that a population of any
/// size, and each level tier within it, has every class and every trade in equal parts.
/// </summary>
internal static class PlayerbotCharacter
{
    /// <summary>The professions a bot takes seriously; <paramref name="Magus"/> is 0 for the trades that have none.</summary>
    internal sealed record Vocation(int Gathering, int Craft, int Magus)
    {
        internal bool Breeds => Craft == Breeding.BreederJob;
        internal IEnumerable<int> Jobs => new[] { Gathering, Craft, Magus }.Where(j => j > 0).Distinct();
    }

    private const int Lumberjack = 2, Smith = 11, Carver = 13, Shoemaker = 15, Jeweller = 16, Miner = 24, Alchemist = 26,
        Tailor = 27, Farmer = 28, Fisherman = 36, Hunter = 41, Artificer = 60, Handyman = 65;

    /// <summary>
    /// The trades with the gathering that feeds each best, as players pair them. Every gathering
    /// profession comes out twice, so an equal deal of trades is an equal deal of gatherers too.
    /// </summary>
    private static readonly Vocation[] Vocations =
    [
        new(Miner, Smith, 44), new(Lumberjack, Carver, 48), new(Fisherman, Shoemaker, 62), new(Miner, Jeweller, 63),
        new(Farmer, Tailor, 64), new(Lumberjack, Artificer, 74), new(Alchemist, Handyman, 0), new(Alchemist, Alchemist, 0),
        new(Fisherman, Hunter, 0), new(Farmer, Breeding.BreederJob, 0),
    ];

    /// <summary>
    /// The population is told apart in fives (the parts of the level tiers): a bot's part, and which
    /// five it belongs to. What is dealt steps through both, so that no tier misses a class or a trade.
    /// </summary>
    private static (int Part, int Five) PlaceOf(int number)
    {
        int index = Math.Max(0, number - 1);
        return (index % 5, index / 5);
    }

    internal static int ClassOf(int number, IReadOnlyList<int> classes)
    {
        var (part, five) = PlaceOf(number);
        return classes[(7 * five + part) % classes.Count];
    }

    /// <summary>Two in three speak Portuguese, the others English.</summary>
    internal static string LanguageOf(int number)
    {
        var (part, five) = PlaceOf(number);
        return (five + part) % 3 == 0 ? "en" : "pt";
    }

    internal static Vocation VocationOf(int number)
    {
        var (part, five) = PlaceOf(number);
        return Vocations[(3 * five + part + five / 20) % Vocations.Length];
    }

    /// <summary>One of the elements its class can be played in, the class's strongest somewhat more often.</summary>
    internal static Outfitter.Element ElementOf(int number, int breed)
    {
        var playable = ClassElements.Of(breed);
        var (part, five) = PlaceOf(number);
        // The strongest has one place more than the rest: of three elements, 2 in 4 play it.
        int place = (five / 20 + part + number / 7) % (playable.Count + 1);
        return playable[place % playable.Count];
    }

    /// <summary>How its points go beyond its element: some pile everything up, others would rather last longer.</summary>
    internal static int ElementCeilingOf(int number) => (number * 13 % 5) switch { 0 => 200, 1 or 2 => 300, 3 => 350, _ => 400 };

    /// <summary>
    /// Five colours a player could have picked: skin and hair in human tones or the class's own, and
    /// clothes of one main hue, its shade and one accent. -1 leaves the class's colour.
    /// </summary>
    internal static List<int> ColoursOf(int number)
    {
        var dice = new Random(number * 6007);
        int skin = dice.Next(3) == 0 ? Pick(dice, 0xF2D2B0, 0xE0AC7E, 0xC68642, 0x8D5524, 0x5C3A21, 0xFFE0C4) : -1;
        int hair = dice.Next(3) > 0 ? Pick(dice, 0x2B1B10, 0x4A2C17, 0x8A5A2B, 0xD9B45B, 0xA33A1C, 0xE8E3D5, 0x1C1C24, 0x5B3A6E, 0x2F5D62) : -1;
        if (dice.Next(4) == 0) return [skin, hair, -1, -1, -1];
        double hue = dice.NextDouble() * 360, saturation = 0.25 + dice.NextDouble() * 0.5, light = 0.25 + dice.NextDouble() * 0.35;
        double accent = (hue + Pick(dice, 30, 150, 180, 210)) % 360;
        return [skin, hair, Colour(hue, saturation, light), Colour(hue, saturation * 0.8, light * 0.6), Colour(accent, saturation, 0.5)];
    }

    private static int Pick(Random dice, params int[] among) => among[dice.Next(among.Length)];

    /// <summary>Hue (degrees), saturation and lightness to 0xRRGGBB.</summary>
    internal static int Colour(double hue, double saturation, double light)
    {
        double reach = saturation * Math.Min(light, 1 - light);
        int Channel(int offset)
        {
            double k = (offset + hue / 30) % 12;
            return (int)Math.Round(255 * (light - reach * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1))));
        }
        return Channel(0) << 16 | Channel(8) << 8 | Channel(4);
    }
}
