using System;
using System.Linq;

namespace Vulbis.Server.Managers;

internal static class MercenaryRewards
{
    internal const int Bonus = 30;
    private static readonly TimeZoneInfo Paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");

    internal static bool Active(long character, long map) =>
        Parties.Of(character) is { } party && DungeonManager.OfRoom(map) is { } dungeon &&
        Matchmaking.Mercenary(party.Id, character, dungeon.Id);

    /// <summary>
    /// The random search's choices by dungeon level, as the 3.8.4.9 client lists them
    /// (DungeonMatchmaking.s_levelSlices): 10 to 40, 50 to 80, 90 to 120, 130 and 140, 150 and 160,
    /// 170 and 180, 190, and 200. Minus one for no level.
    /// </summary>
    internal static int Tier(int level) => level switch
    {
        < 1 or > 200 => -1,
        <= 40 => 0,
        <= 80 => 1,
        <= 120 => 2,
        <= 140 => 3,
        <= 160 => 4,
        <= 180 => 5,
        < 200 => 6,
        _ => 7,
    };

    /// <summary>Each choice's chest, in its order: the client's ConstantsDataRoot, 146.</summary>
    private static readonly int[] Chests = { 34285, 34287, 34289, 34290, 34291, 34292, 34293, 34294 };

    internal static int Chest(int level) => Tier(level) is >= 0 and var tier ? Chests[tier] : 0;

    internal static bool IsChest(int item) => item is >= 34284 and <= 34294;

    internal static bool Resource(TravelData.ChoiceOption option, out int item)
    {
        item = 0;
        return option.RewardType == 4 && option.RewardValue?.Split(',') is [var gid, "1"]
            && int.TryParse(gid, out item) && item > 0;
    }

    // Reopening the same stack must not reroll the three options.
    internal static TravelData.Choice? Offer(int item, long uid, int count, TravelData.Choice choice)
    {
        if (!IsChest(item) || choice.Id != item - 34185 || count <= 0) return null;
        var options = choice.Options.Where(o => Resource(o, out _)).DistinctBy(o => o.RewardValue).ToArray();
        if (options.Length < 3) return null;
        var random = new Random(unchecked(uid.GetHashCode() * 397 ^ count));
        random.Shuffle(options);
        return choice with { Options = options.Take(3).ToArray() };
    }

    internal static int Finish(long character, DungeonManager.Dungeon dungeon)
    {
        int item = Chest(dungeon.OptimalLevel);
        if (item == 0 || Parties.Of(character) is not { } party ||
            !Matchmaking.Mercenary(party.Id, character, dungeon.Id, finish: true) ||
            TravelData.ChoiceOf(item - 34185) is not { } choice || Offer(item, 1, 1, choice) == null ||
            DatabaseManager.GetItemTemplateType(item) != 172) return 0;
        return SpendSlot(character) ? item : 0;
    }

    // Tuesday 07:00 in France, including both daylight-saving transitions.
    internal static int Week(DateTimeOffset now)
    {
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, Paris).DateTime.AddHours(-7));
        return day.DayNumber - ((int)day.DayOfWeek + 5) % 7;
    }

    internal static bool SpendSlot(long character)
    {
        try
        {
            using var db = new SqlConnection(DatabaseManager.PlayersConnectionString);
            db.Open();
            return SpendSlot(db, character, DateTimeOffset.UtcNow);
        }
        catch (DbException error)
        {
            Console.WriteLine($"[Matchmaking] Cannot record weekly chest for {character}: {SqlErrors.Code(error)}");
            return false;
        }
    }

    internal static bool SpendSlot(SqlConnection db, long character, DateTimeOffset now)
    {
        using var command = db.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS CharacterMercenaryWeeks (
                CharacterId INTEGER PRIMARY KEY, Week INTEGER NOT NULL, Spent INTEGER NOT NULL);
            """;
        command.ExecuteNonQuery();
        command.CommandText = """
            INSERT INTO CharacterMercenaryWeeks(CharacterId, Week, Spent) VALUES ($who,$week,1)
            ON CONFLICT(CharacterId) DO UPDATE SET
                Week=excluded.Week, Spent=CASE WHEN Week=excluded.Week THEN Spent+1 ELSE 1 END
            WHERE Week<excluded.Week OR (Week=excluded.Week AND Spent<3);
            """;
        command.Parameters.AddWithValue("$who", character);
        command.Parameters.AddWithValue("$week", Week(now));
        return command.ExecuteNonQuery() == 1;
    }
}
