using Vulbis.ServerMods;

namespace Vulbis.Playerbots;

/// <summary>
/// What kind of player a bot is: how much each activity appeals to it, whatever the need. Needs
/// come from its situation; its temperament only tilts the choice between them.
/// </summary>
internal sealed record Temperament(string Name, int Share, IReadOnlyDictionary<PlayerbotActivity, double> Appeal)
{
    /// <summary>Most players play for the quests; the shares follow that.</summary>
    internal static readonly IReadOnlyList<Temperament> All =
    [
        new("quester", 34, Likes((PlayerbotActivity.Quest, 1.35), (PlayerbotActivity.Almanax, 1.25), (PlayerbotActivity.Dungeon, 1.05), (PlayerbotActivity.Quarry, 1.1),
            (PlayerbotActivity.Koliseum, 0.6), (PlayerbotActivity.Duel, 0.6), (PlayerbotActivity.Smith, 0.8))),
        new("artisan", 18, Likes((PlayerbotActivity.Craft, 1.4), (PlayerbotActivity.Smith, 1.4), (PlayerbotActivity.Gather, 1.35),
            (PlayerbotActivity.Breeding, 1.3), (PlayerbotActivity.Equipment, 1.15), (PlayerbotActivity.Koliseum, 0.5), (PlayerbotActivity.Duel, 0.5))),
        new("fighter", 15, Likes((PlayerbotActivity.Monsters, 1.3), (PlayerbotActivity.Dungeon, 1.35), (PlayerbotActivity.Quarry, 1.35), (PlayerbotActivity.Koliseum, 1.35),
            (PlayerbotActivity.Duel, 1.3), (PlayerbotActivity.Gather, 0.7), (PlayerbotActivity.Craft, 0.75))),
        new("explorer", 13, Likes((PlayerbotActivity.Explore, 1.6), (PlayerbotActivity.Treasure, 1.4), (PlayerbotActivity.Quest, 1.2), (PlayerbotActivity.Gather, 1.1),
            (PlayerbotActivity.Koliseum, 0.6), (PlayerbotActivity.Smith, 0.8))),
        new("companion", 11, Likes((PlayerbotActivity.Social, 1.5), (PlayerbotActivity.Dungeon, 1.35), (PlayerbotActivity.Quarry, 1.35), (PlayerbotActivity.Duel, 1.1),
            (PlayerbotActivity.Almanax, 1.1))),
        new("merchant", 9, Likes((PlayerbotActivity.Equipment, 1.4), (PlayerbotActivity.Craft, 1.25), (PlayerbotActivity.Smith, 1.25),
            (PlayerbotActivity.Gather, 1.2), (PlayerbotActivity.Breeding, 1.2), (PlayerbotActivity.Dungeon, 0.8), (PlayerbotActivity.Koliseum, 0.6))),
    ];

    private static IReadOnlyDictionary<PlayerbotActivity, double> Likes(params (PlayerbotActivity Activity, double Appeal)[] likes)
        => likes.ToDictionary(l => l.Activity, l => l.Appeal);

    internal double AppealOf(PlayerbotActivity activity) => Appeal.GetValueOrDefault(activity, 1.0);

    /// <summary>A bot's temperament, the same for its number and spread by the shares over any stretch of numbers.</summary>
    internal static int IndexFor(int number)
    {
        // Multiplying by the golden ratio spreads neighbouring numbers evenly over the whole range.
        int roll = (int)(Stable(number, 0) * All.Sum(t => t.Share));
        for (int index = 0; index < All.Count; index++)
            if ((roll -= All[index].Share) < 0) return index;
        return All.Count - 1;
    }

    /// <summary>A bot's own liking for an activity, 0.85 to 1.15: two of the same temperament are not twins.</summary>
    internal static double TasteOf(int number, PlayerbotActivity activity)
        => 0.85 + 0.3 * Stable(number, 1 + (int)activity);

    /// <summary>A number in [0, 1) that never changes for its two seeds.</summary>
    internal static double Stable(int number, int salt)
        => unchecked((uint)(number * 2_654_435_761u + salt * 1_013_904_223u)) / (double)(1L << 32);
}
