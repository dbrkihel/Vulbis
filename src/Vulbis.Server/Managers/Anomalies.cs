using Vulbis.Launcher;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Vulbis.Server.Managers
{
    /// <summary>
    /// The temporal anomalies: the tab that appears next to the zaaps list.
    ///
    /// ─── They are not unactivated zaaps ─────────────────────────────────────────────────────
    ///
    /// They look like it: the client's table carries 62 zaaps and marks 15 as not activated, and those
    /// 15 are exactly the ones carrying drawing 74685 instead of 301199. But the drawing is not «another
    /// zaap model», it is the VESTIGE, and the real server declares it with type 359, not 16. What
    /// there is on those maps is not a switched-off zaap: it is the place where an anomaly can appear.
    ///
    /// ─── How they travel on the wire ────────────────────────────────────────────────────────
    ///
    /// In the SAME hjj as the zaaps and in the same repeated field. What tells them apart are two fields
    /// the normal zaap does not send:
    ///
    ///   f3 = 4          the tab. 1 is the zaapi, 4 the anomaly, and the zaap does not send the field.
    ///   f4 { f2, f3 }   the clock: f2 minutes it has left, f3 how long it lasts.
    ///
    /// And on choosing it the client answers <c>hjc { f2: 4, f3: subarea }</c> -- the SUBAREA, not the
    /// map, which is the reverse of the zaap and the zaapi. That is why they are indexed by subarea.
    ///
    /// ─── Which ones are open ────────────────────────────────────────────────────────────────
    ///
    /// Any zone of the bonus list can have one (<see cref="AnomalyZones"/>), three or four at a time, and it
    /// is reached through the zone's zaap: the client's own <c>associatedZaapMapId</c>, which is the map of
    /// the seven anomalies the captures of client 3.8.4.9 list. How long one lasts and the map one lands on
    /// when its place is not written are content/anomalies/places.json.
    /// </summary>
    public static class Anomalies
    {
        /// <summary>The tab where the client puts them. 1 is the zaapi, 4 the anomaly.</summary>
        public const int Kind = 4;

        /// <summary>An anomaly: where its vestige is and which zone it belongs to.</summary>
        public readonly struct Anomaly
        {
            public Anomaly(long mapId, int subAreaId, int level)
            {
                MapId = mapId; SubAreaId = subAreaId; Level = level;
            }

            /// <summary>The map where the vestige is. It is what is charged, like a zaap.</summary>
            public long MapId { get; }

            /// <summary>Which zone the anomaly belongs to. It is what the client sends in the hjc.</summary>
            public int SubAreaId { get; }

            public int Level { get; }
        }

        /// <summary>
        /// Whether the list is read in and safe to use. Volatile because the fast path in
        /// <see cref="Ensure"/> reads it outside the lock, and raised LAST so a reader never
        /// sees the tables half filled.
        /// </summary>
        private static volatile bool _loaded;
        private static readonly object _lock = new object();

        private static int _duration = 120;
        private static long _arrivalMap;

        /// <summary>How many minutes an anomaly lives. From the hjj's f4.f3.</summary>
        public static int Duration { get { Ensure(); return _duration; } }

        /// <summary>Where the server leaves one on travelling to one. Measured from the only capture that does it.</summary>
        /// <remarks>
        /// EVERY reader here goes through Ensure, this one above all: ZaapTravelHandler asks for
        /// the arrival map BEFORE it asks for the list, and bails out when GetMapInfo cannot find
        /// it. Answering zero because nothing had been read in yet would make the whole anomaly
        /// tab vanish, and it would not log a thing on the way out.
        /// </remarks>
        public static long ArrivalMap { get { Ensure(); return _arrivalMap; } }

        /// <summary>The anomalies open now: none before the zones are set going (<see cref="AnomalyZones.Start"/>).</summary>
        public static IReadOnlyList<Anomaly> All => OpenAt(DateTimeOffset.UtcNow);

        internal static IReadOnlyList<Anomaly> OpenAt(DateTimeOffset now)
        {
            if (!AnomalyZones.Running) return Array.Empty<Anomaly>();
            var open = new List<Anomaly>();
            foreach (int zone in AnomalyZones.SubAreas)
                if (ZoneOf(zone) is { } anomaly && AnomalyZones.At(zone, anomaly.Level, now).Open) open.Add(anomaly);
            return open;
        }

        /// <summary>A zone's anomaly, open or not; null for a zone that has none or whose zaap is not known.</summary>
        public static Anomaly? ZoneOf(int subAreaId)
            => ArrivalMap != 0 && Interactives.ZaapOfSubArea(subAreaId) is > 0 and var zaap && AnomalyZones.SubAreas.Contains(subAreaId)
                ? new Anomaly(zaap, subAreaId, Interactives.LevelOfSubArea(subAreaId)) : null;

        /// <summary>
        /// Reads the list, once per run. Kept as a separate call so the server pays for it at
        /// boot, with its log line, instead of on whoever first opens the travel window.
        /// </summary>
        /// <remarks>
        /// Calling it again does nothing, on purpose: the json is a measurement that does not
        /// change while the server is up, and clearing the tables to re-read it was what let a
        /// reader catch them empty.
        /// </remarks>
        public static void Initialize() => Ensure();

        private static void Ensure()
        {
            if (_loaded) return;
            lock (_lock)
            {
                if (_loaded) return;
                try
                {
                    Load();
                }
                finally
                {
                    // In a finally so a missing file counts as tried: the early returns below
                    // would otherwise send every travel request back to the disk.
                    _loaded = true;
                }
            }
        }

        private static void Load()
        {
            try
            {
                using var ours = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("anomalies/places.json")));
                _duration = ours.RootElement.GetProperty("minutes").GetInt32();
                _arrivalMap = ours.RootElement.GetProperty("arrivalMap").GetInt64();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Anomalies] Could not read their places: {ex.Message}");
                return;
            }
            Console.WriteLine($"[Anomalies] {AnomalyZones.SubAreas.Count} zones, {_duration} minutes each, " +
                              $"entered through their places (AnomalyPlaces), map {_arrivalMap} when there is none.");
        }

        /// <summary>A zone's anomaly when it is open now.</summary>
        public static bool TryGet(int subAreaId, out Anomaly anomaly)
        {
            var found = AnomalyZones.Running ? ZoneOf(subAreaId) : null;
            anomaly = found ?? default;
            return found is { } zone && AnomalyZones.At(subAreaId, zone.Level, DateTimeOffset.UtcNow).Open;
        }

        /// <summary>When an open anomaly closes, in milliseconds; 0 for one that is not open.</summary>
        public static long ClosesMs(int subAreaId)
            => AnomalyZones.At(subAreaId, Interactives.LevelOfSubArea(subAreaId), DateTimeOffset.UtcNow) is { Open: true } state
                ? state.Closes.ToUnixTimeMilliseconds() : 0;

        /// <summary>The minutes an open anomaly has left, its last one being 1.</summary>
        public static int MinutesLeft(int subAreaId)
            => ClosesMs(subAreaId) is > 0 and var closes
                ? (int)Math.Ceiling((closes - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) / 60_000.0) : 0;
    }
}
