using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Vulbis.Launcher;

namespace Vulbis.Server.Managers
{
    /// <summary>
    /// The zones the world map's anomalies panel lists, read off an official server's answer
    /// (content/anomalies/bonus_zones.json): the panel fills itself with every one of them, and the
    /// window of the map would not open on a list holding the anomalies' zones alone.
    /// </summary>
    public static class AnomalyZones
    {
        public const string AuthoredFile = "anomalies/bonus_zones.json";

        private static IReadOnlyList<int>? _subAreas;
        private static readonly object _lock = new();

        public static IReadOnlyList<int> SubAreas
        {
            get
            {
                if (_subAreas != null) return _subAreas;
                lock (_lock)
                {
                    if (_subAreas != null) return _subAreas;
                    var list = new List<int>();
                    try
                    {
                        using var doc = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile(AuthoredFile)));
                        list.AddRange(doc.RootElement.GetProperty("subareas").EnumerateArray().Select(v => v.GetInt32()));
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[Anomalies] Could not read {AuthoredFile}: {ex.Message}");
                    }
                    _subAreas = list;
                    return _subAreas;
                }
            }
        }

        /// <summary>The most a zone's bonus rises to on its own.</summary>
        public const int HighestBonus = 80;

        /// <summary>The bonus from which an anomaly may open in a zone.</summary>
        public const int OpensFrom = 70;

        /// <summary>The bonus while an anomaly is open, and for the hour after it.</summary>
        public const int AnomalyBonus = 120;

        /// <summary>How long a closed anomaly's zone keeps its bonus, in hours.</summary>
        public const int ResidualHours = 1;

        /// <summary>How long, on average, a zone that has reached <see cref="OpensFrom"/> waits for its anomaly, in hours.</summary>
        private const double MeanWait = 8.5;
        private const double LongestWait = 72;

        /// <summary>
        /// What a zone's bonus gains an hour, by the zone's level.
        /// </summary>
        /// <remarks>
        /// Measured on the official server, client 3.8.4.9: its list of 299 zones at 23:15 and again 4 h 28
        /// later (29 and 30/12/2026). Every zone is a whole number between 0 and 80, but 120 where an anomaly
        /// is open and where one has closed within the hour. Between the two lists the zones below level 60
        /// gained 0.30 an hour, those below 160 0.375, those below 200 0.61 and the rest 0.665; the fewer the
        /// fights the faster, up to one an hour. Four anomalies were open in both, one of them in a zone that
        /// read 69 four hours before. The thresholds of 70 %, two hours and one more are «Dofus pour les noobs»'.
        ///
        /// INFERRED: the official averages stand in for the fights won in each zone, which are not counted
        /// here, and the wait past 70 is drawn for about two openings an hour, the pace of the captures.
        /// Together they keep three to four open at a time.
        /// </remarks>
        internal static double RisePerHour(int level)
            => level < 60 ? 0.30 : level < 160 ? 0.375 : level < 200 ? 0.61 : 0.665;

        /// <summary>A zone at an instant: its bonus, whether its anomaly is open and until when, and which of its rounds it is in.</summary>
        internal readonly record struct State(int Bonus, bool Open, DateTimeOffset Closes, long Round);

        /// <summary>
        /// A zone's state, worked out from its id and the clock alone: a restart moves nothing. Its round is
        /// the rise, its anomaly and the residual hour, and then 0 again.
        /// </summary>
        internal static State At(int subAreaId, int level, DateTimeOffset now)
        {
            double rise = RisePerHour(level);
            double wait = Math.Min(LongestWait, -Math.Log(1 - Share(subAreaId, 1)) * MeanWait);
            double opens = OpensFrom / rise + wait, closes = opens + Math.Max(0, Anomalies.Duration) / 60.0;
            double round = closes + ResidualHours;
            double since = now.ToUnixTimeMilliseconds() / 3_600_000.0 + Share(subAreaId, 2) * round;
            long rounds = (long)Math.Floor(since / round);
            double hours = since - rounds * round;
            bool open = hours >= opens && hours < closes;
            int bonus = hours >= opens ? AnomalyBonus : Math.Min(HighestBonus, (int)(hours * rise));
            return new(bonus, open, open ? now.AddHours(closes - hours) : default, rounds);
        }

        /// <summary>A number of a zone's own in [0, 1), always the same.</summary>
        private static double Share(int subAreaId, ulong salt)
        {
            unchecked
            {
                ulong x = (ulong)subAreaId * 0x9E3779B97F4A7C15UL + salt * 0xD1B54A32D192ED03UL;
                x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
                x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
                return ((x ^ (x >> 31)) >> 11) / (double)(1UL << 53);
            }
        }

        private static volatile bool _running;

        /// <summary>Whether the zones' bonuses rise: from the server's start, never in a bare fight of the tests.</summary>
        public static bool Running => _running;

        /// <summary>Sets the zones going, and tells <paramref name="changed"/> of every anomaly that opens or closes.</summary>
        public static void Start(Func<Anomalies.Anomaly, bool, Task> changed)
        {
            _running = true;
            _ = Task.Run(async () =>
            {
                var open = Anomalies.All.ToDictionary(a => a.SubAreaId);
                while (true)
                {
                    await Task.Delay(TimeSpan.FromSeconds(5));
                    try
                    {
                        var now = Anomalies.All.ToDictionary(a => a.SubAreaId);
                        foreach (var gone in open.Values.Where(a => !now.ContainsKey(a.SubAreaId))) await changed(gone, false);
                        foreach (var come in now.Values.Where(a => !open.ContainsKey(a.SubAreaId))) await changed(come, true);
                        open = now;
                    }
                    catch (Exception ex) { Console.WriteLine($"[Anomalies] Could not tell of a change: {ex.Message}"); }
                }
            });
        }

        /// <summary>A listed zone's bonus now, 0 for any other zone.</summary>
        public static int BonusAt(int subAreaId, DateTimeOffset now)
            => subAreaId > 0 && SubAreas.Contains(subAreaId) ? At(subAreaId, Interactives.LevelOfSubArea(subAreaId), now).Bonus : 0;
    }
}
