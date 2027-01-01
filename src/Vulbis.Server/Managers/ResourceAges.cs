using Vulbis.Launcher;

namespace Vulbis.Server.Managers;

/// <summary>
/// The bonus of a resource nobody gathers: it grows with the hours it has been whole, adds its percent
/// to the quantity and to the job experience, and starts from nothing once it is gathered.
/// </summary>
/// <remarks>
/// The client only writes the number it is sent (InteractiveElement's age bonus). The rule and the limit
/// of 200 are the devblog's of the version that brought it (2.9), which gave 4 percent an hour. The 3.8.4.9
/// captures give another pace: of some 4,000 times the same plant was seen again, none already waiting stood
/// still for more than 28.8 minutes, and none climbed faster than one every 30.3 minutes (1 to 10 in 244
/// minutes, two steps in 31). One every half hour, two an hour.
/// </remarks>
internal static class ResourceAges
{
    internal const int PercentPerHour = 2;
    internal const int MostPercent = 200;

    private static readonly object Gate = new();
    /// <summary>Since when each one is whole; what is not here, since this world began to count.</summary>
    private static readonly Dictionary<(long Map, int Element), DateTime> Since = [];
    private static DateTime _began = DateTime.UtcNow;

    internal static int Percent(DateTime since, DateTime now)
        => (int)Math.Clamp((now - since).TotalHours * PercentPerHour, 0, MostPercent);

    internal static int Of((long, int) key, DateTime now)
    {
        lock (Gate) return Percent(Since.TryGetValue(key, out var since) ? since : _began, now);
    }

    /// <summary>
    /// What it adds to a harvest's quantity or to its experience, each with a roll of its own: the whole part,
    /// and one more as often as the fraction left says.
    /// </summary>
    /// <remarks>
    /// DEDUCED from the captures. Experience of 10 at 1 percent paid 10, 10, 10 and 11, and at 8 percent 11, 11 and
    /// 10; 26 at 1 percent, 27. Quantities: 11 at 1 percent gave one more, 9 and 5 at 8 percent one more each, and
    /// 8 at 8 percent, 7 at 2, and 1, 5 and 6 at 1 percent, none. Neither rounding down nor always one more fits.
    /// </remarks>
    /// <param name="roll">From 0 up to 1, without reaching it.</param>
    internal static int Extra(long amount, int percent, double roll)
    {
        if (amount <= 0 || percent <= 0) return 0;
        long hundredths = amount * percent;
        return checked((int)(hundredths / 100 + (roll * 100 < hundredths % 100 ? 1 : 0)));
    }

    internal static int Extra(long amount, int percent) => Extra(amount, percent, Random.Shared.NextDouble());

    /// <summary>Gathered: it counts again from when it is back.</summary>
    internal static void Restart((long Map, int Element) key, DateTime back)
    {
        lock (Gate) Since[key] = back;
        try
        {
            using var connection = Open();
            Write(connection, key, back);
        }
        catch (DbException ex) { Console.WriteLine($"[Resources] The age of {key} is not kept: {ex.Message}"); }
    }

    /// <summary>The ages kept in the world's database, so a restart does not take them back to nothing.</summary>
    internal static void Load()
    {
        lock (Gate)
        {
            Since.Clear();
            _began = DateTime.UtcNow;
            if (!DatabaseManager.PlayersExist) return;
            try
            {
                using var connection = Open();
                using var read = connection.CreateCommand();
                read.CommandText = "SELECT MapId, ElementId, Since FROM ResourceAges;";
                bool began = false;
                using (var rows = read.ExecuteReader())
                    while (rows.Read())
                    {
                        var key = (rows.GetInt64(0), rows.GetInt32(1));
                        var since = DateTimeOffset.FromUnixTimeSeconds(rows.GetInt64(2)).UtcDateTime;
                        if (key == Beginning) (_began, began) = (since, true);
                        else Since[key] = since;
                    }
                if (!began) Write(connection, Beginning, _began);
            }
            catch (DbException ex) { Console.WriteLine($"[Resources] The resources' ages could not be read: {ex.Message}"); }
        }
    }

    /// <summary>The row that says when this world began to count.</summary>
    private static readonly (long, int) Beginning = (0, 0);

    private static SqlConnection Open()
    {
        var connection = new SqlConnection(DatabaseManager.PlayersConnectionString);
        connection.Open();
        using var create = connection.CreateCommand();
        create.CommandText = "CREATE TABLE IF NOT EXISTS ResourceAges (MapId INTEGER NOT NULL, ElementId INTEGER NOT NULL, " +
                             "Since INTEGER NOT NULL, PRIMARY KEY (MapId, ElementId));";
        create.ExecuteNonQuery();
        return connection;
    }

    private static void Write(SqlConnection connection, (long Map, int Element) key, DateTime since)
    {
        using var write = connection.CreateCommand();
        write.CommandText = "INSERT INTO ResourceAges (MapId, ElementId, Since) VALUES ($map, $element, $since) " +
                            "ON CONFLICT (MapId, ElementId) DO UPDATE SET Since = excluded.Since;";
        write.Parameters.AddWithValue("$map", key.Map);
        write.Parameters.AddWithValue("$element", key.Element);
        write.Parameters.AddWithValue("$since", new DateTimeOffset(since).ToUnixTimeSeconds());
        write.ExecuteNonQuery();
    }
}
