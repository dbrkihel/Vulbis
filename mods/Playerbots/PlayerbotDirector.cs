using System.Text.Json;
using Vulbis.ServerMods;

namespace Vulbis.Playerbots;

/// <summary>
/// Chooses between the reasons a character has to do things. The host says what each one is after
/// and how much it matters; this weighs that by the bot's temperament, by how long it has been at
/// the same kind of thing and by what has lately gone wrong, and sticks to what it chose until it
/// is done, fails, or enough time has gone by. No language model, network API or per-bot thread.
/// </summary>
internal sealed class PlayerbotDirector : IPlayerbotDirector
{
    /// <summary>What is being done is worth this much more than starting something else.</summary>
    internal const double Commitment = 1.6;

    /// <summary>The most an activity loses to having been done for long.</summary>
    internal const double FullSatiety = 0.7;

    /// <summary>How full of quests or hunting somebody can already be on the first day.</summary>
    private const double MostDoneBefore = 0.6;

    /// <summary>Failures in a row on a goal before it is left for later.</summary>
    internal const int PatienceForFailures = 3;

    /// <summary>Goals set aside that are remembered; the ones that come back soonest go first.</summary>
    private const int RememberedSetbacks = 24;

    private const int StateVersion = 2;
    private static readonly TimeSpan LongestTurn = TimeSpan.FromMinutes(3), FirstSetback = TimeSpan.FromMinutes(5),
        LongestSetback = TimeSpan.FromHours(3), SatietyFades = TimeSpan.FromMinutes(45), RestTakes = TimeSpan.FromMinutes(4);

    private readonly object _gate = new();
    private readonly Dictionary<int, Profile> _profiles = new();
    private readonly string _file;
    private PlayerbotPopulationOptions _options;
    private bool _dirty;

    internal PlayerbotDirector(PlayerbotPopulationOptions options, string directory)
    {
        _options = options;
        _file = string.IsNullOrEmpty(directory) ? "" : Path.Combine(directory, "agendas.json");
        if (_file.Length == 0 || !File.Exists(_file)) return;
        // Do not read an unbounded or corrupt file into the server process.
        if (new FileInfo(_file).Length > 32 * 1024 * 1024)
            throw new InvalidDataException("Playerbots agendas file exceeds 32 MiB.");
        var saved = JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(_file));
        // Version 1 held positions in fixed agendas, which mean nothing here: those bots start afresh.
        if (saved is null || saved.Version is not (1 or StateVersion))
            throw new InvalidDataException("Unsupported Playerbots agendas version.");
        if (saved.Version != StateVersion) return;
        foreach (var profile in saved.Profiles.Take(PlayerbotPopulationOptions.MaximumPopulation))
            if (profile.Number is >= 1 and <= PlayerbotPopulationOptions.MaximumPopulation)
                _profiles[profile.Number] = profile;
    }

    internal void Configure(PlayerbotPopulationOptions options)
    {
        lock (_gate) _options = options;
    }

    public PlayerbotDecision Decide(PlayerbotObservation o)
    {
        lock (_gate)
        {
            if (o.Number is < 1 or > PlayerbotPopulationOptions.MaximumPopulation)
                return new(PlayerbotActivity.Rest, 60_000, "outside configured roster");
            if (o.GroupCommitted)
                return new(PlayerbotActivity.Group, 1_000, "the group comes first until the outing ends");
            if (o.QueuedForKoliseum)
                return new(PlayerbotActivity.Rest, 5_000, "waiting for the Koliseum offer");

            var profile = ProfileOf(o.Number, o.UtcNow);
            Age(profile, o.UtcNow);
            var temperament = Temperament.All[profile.Temperament];

            PlayerbotDesire? chosen = null;
            double best = 0;
            foreach (var desire in (o.Desires ?? []).Append(RestDesire(profile)))
            {
                if (!Enabled(desire.Activity) || profile.Setbacks.ContainsKey(desire.Goal)) continue;
                double score = ScoreOf(profile, temperament, desire, o.UtcNow);
                if (score <= best) continue;
                best = score;
                chosen = desire;
            }
            chosen ??= new PlayerbotDesire(PlayerbotActivity.Rest, "rest", 0, "nothing it can do here");

            if (chosen.Goal != profile.Goal)
            {
                profile.Goal = chosen.Goal;
                profile.Failures = 0;
                profile.Until = o.UtcNow + StayOn(chosen.Activity, o.Number);
            }
            profile.Activity = chosen.Activity;
            _dirty = true;

            int delay = o.NearHuman ? _options.MinimumThinkMilliseconds : _options.DistantThinkMilliseconds;
            // Spread timers over time, including when thousands of characters are restored at startup.
            delay += o.Number * 137 % Math.Max(1, delay / 3);
            return new(chosen.Activity, delay, $"{temperament.Name}: {chosen.Motive}", chosen.Goal);
        }
    }

    public void Observe(PlayerbotOutcome outcome)
    {
        lock (_gate)
        {
            if (!_profiles.TryGetValue(outcome.Number, out var profile)) return;
            string goal = outcome.Goal.Length > 0 ? outcome.Goal : profile.Goal;
            profile.LastResult = outcome.Detail.Length <= 160 ? outcome.Detail : outcome.Detail[..160];
            _dirty = true;
            if (outcome.Succeeded)
            {
                profile.Actions++;
                if (goal == profile.Goal) profile.Failures = 0;
                profile.Misfortunes.Remove(goal);
                return;
            }
            if (goal != profile.Goal || goal.Length == 0 || ++profile.Failures < PatienceForFailures) return;
            SetAside(profile, goal, outcome.UtcNow);
        }
    }

    // ─── Weighing ────────────────────────────────────────────────────────────────────────────

    private double ScoreOf(Profile profile, Temperament temperament, PlayerbotDesire desire, DateTime now)
    {
        double score = Math.Clamp(desire.Need, 0, 1)
            * temperament.AppealOf(desire.Activity) * Temperament.TasteOf(profile.Number, desire.Activity)
            * (1 - FullSatiety * profile.Satiety.GetValueOrDefault(desire.Activity));
        return desire.Goal == profile.Goal && now < profile.Until ? score * Commitment : score;
    }

    /// <summary>Tiredness asks for rest more and more: after a couple of hours it beats all but the pressing.</summary>
    private static PlayerbotDesire RestDesire(Profile profile)
        => new(PlayerbotActivity.Rest, "rest", 0.05 + 0.75 * profile.Fatigue * profile.Fatigue,
            profile.Fatigue > 0.5 ? "taking a break after a long stretch" : "looking around");

    /// <summary>How long something is stuck to before it has to win again on its merits.</summary>
    private static TimeSpan StayOn(PlayerbotActivity activity, int number)
    {
        int minutes = activity switch
        {
            PlayerbotActivity.Rest => 2,
            PlayerbotActivity.Social or PlayerbotActivity.Duel or PlayerbotActivity.Koliseum => 4,
            PlayerbotActivity.Equipment or PlayerbotActivity.Explore => 8,
            PlayerbotActivity.Almanax or PlayerbotActivity.Dungeon or PlayerbotActivity.Quarry or PlayerbotActivity.Treasure
                or PlayerbotActivity.Quest => 25,
            _ => 14,
        };
        return TimeSpan.FromMinutes(minutes * (0.8 + number % 5 * 0.1));
    }

    /// <summary>How long of an activity in a row fills a player up.</summary>
    private static double MinutesToFill(PlayerbotActivity activity) => activity switch
    {
        PlayerbotActivity.Quest => 60,
        PlayerbotActivity.Social or PlayerbotActivity.Duel => 8,
        PlayerbotActivity.Koliseum or PlayerbotActivity.Explore or PlayerbotActivity.Equipment => 20,
        _ => 40,
    };

    /// <summary>Time goes by: what it has been doing fills it and tires it, the rest wears off.</summary>
    private static void Age(Profile profile, DateTime now)
    {
        var passed = now - profile.LastSeen;
        profile.LastSeen = now;
        if (passed <= TimeSpan.Zero) return;
        // A long gap is an absence: it only counts as time off.
        double spent = passed <= LongestTurn ? passed.TotalMinutes : 0, fade = Math.Exp(-passed / SatietyFades);
        foreach (var activity in profile.Satiety.Keys.Where(a => a != profile.Activity || spent == 0).ToArray())
        {
            double left = profile.Satiety[activity] * fade;
            if (left < 0.01) profile.Satiety.Remove(activity); else profile.Satiety[activity] = left;
        }
        if (profile.Activity == PlayerbotActivity.Rest || spent == 0)
            profile.Fatigue = Math.Max(0, profile.Fatigue - passed / RestTakes);
        else
        {
            profile.Fatigue = Math.Min(1, profile.Fatigue + spent / 75);
            profile.Satiety[profile.Activity] = Math.Min(1,
                profile.Satiety.GetValueOrDefault(profile.Activity) + spent / MinutesToFill(profile.Activity));
        }
        foreach (string goal in profile.Setbacks.Where(s => s.Value <= now).Select(s => s.Key).ToArray()) profile.Setbacks.Remove(goal);
    }

    /// <summary>What keeps failing is left for later, twice as long each time.</summary>
    private static void SetAside(Profile profile, string goal, DateTime now)
    {
        int times = Math.Min(8, profile.Misfortunes.GetValueOrDefault(goal));
        var pause = TimeSpan.FromTicks(Math.Min(LongestSetback.Ticks, FirstSetback.Ticks << times));
        profile.Misfortunes[goal] = times + 1;
        profile.Setbacks[goal] = now + pause;
        profile.Goal = "";
        profile.Failures = 0;
        while (profile.Setbacks.Count > RememberedSetbacks) profile.Setbacks.Remove(profile.Setbacks.MinBy(s => s.Value).Key);
        while (profile.Misfortunes.Count > RememberedSetbacks * 2)
            profile.Misfortunes.Remove(profile.Misfortunes.Keys.First(g => !profile.Setbacks.ContainsKey(g)));
    }

    private bool Enabled(PlayerbotActivity activity) => activity switch
    {
        PlayerbotActivity.Quest => _options.EnableQuests,
        PlayerbotActivity.Almanax => _options.EnableQuests && _options.EnableAlmanax,
        PlayerbotActivity.Gather => _options.EnableGathering,
        PlayerbotActivity.Equipment => _options.EnableEconomy,
        PlayerbotActivity.Craft => _options.EnableCrafting,
        PlayerbotActivity.Treasure => _options.EnableQuests && _options.EnableTreasureHunts,
        PlayerbotActivity.Smith => _options.EnableSmithmagic,
        PlayerbotActivity.Breeding => _options.EnableBreeding,
        PlayerbotActivity.Explore => _options.EnableWorldTravel,
        PlayerbotActivity.Koliseum => _options.EnableKoliseum && _options.AutonomousFights > 0,
        PlayerbotActivity.Duel => _options.EnableDuels && _options.AutonomousFights > 0,
        PlayerbotActivity.Dungeon or PlayerbotActivity.Quarry => _options.EnableExpeditions && _options.AutonomousFights > 0,
        PlayerbotActivity.Monsters => _options.AutonomousFights > 0,
        PlayerbotActivity.Social => _options.EnableGuilds || _options.EnableChat,
        PlayerbotActivity.Group => false,
        _ => true,
    };

    // ─── State ───────────────────────────────────────────────────────────────────────────────

    private Profile ProfileOf(int number, DateTime now)
    {
        if (_profiles.TryGetValue(number, out var known)) return known;
        // A population that starts together does not tire together, nor has it all been doing the same:
        // some have had their fill of quests or hunting for today and look for something else.
        return _profiles[number] = new Profile
        {
            Number = number, Temperament = Temperament.IndexFor(number), LastSeen = now,
            Fatigue = number * 37 % 50 / 100.0, LastResult = "new agenda",
            Satiety = new[] { PlayerbotActivity.Quest, PlayerbotActivity.Monsters }
                .ToDictionary(a => a, a => MostDoneBefore * Temperament.Stable(number, 100 + (int)a)),
        };
    }

    internal void Save()
    {
        if (_file.Length == 0) return;
        string json;
        lock (_gate)
        {
            if (!_dirty) return;
            json = JsonSerializer.Serialize(new Snapshot(StateVersion, _profiles.Values.OrderBy(p => p.Number).ToArray()));
            _dirty = false;
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            string temp = _file + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, _file, overwrite: true);
        }
        catch
        {
            lock (_gate) _dirty = true;
            throw;
        }
    }

    internal int ProfileCount { get { lock (_gate) return _profiles.Count; } }

    /// <summary>What a bot carries from one decision to the next. Only touched under the gate.</summary>
    public sealed class Profile
    {
        public int Number { get; init; }
        public int Temperament { get; init; }
        public PlayerbotActivity Activity { get; set; }
        public string Goal { get; set; } = "";
        public DateTime Until { get; set; }
        public DateTime LastSeen { get; set; }
        public int Failures { get; set; }
        public long Actions { get; set; }
        public double Fatigue { get; set; }
        public string LastResult { get; set; } = "";
        /// <summary>How full it is of each activity, 0 to 1.</summary>
        public Dictionary<PlayerbotActivity, double> Satiety { get; init; } = new();
        /// <summary>Goals set aside, and until when.</summary>
        public Dictionary<string, DateTime> Setbacks { get; init; } = new();
        /// <summary>How many times each goal has been set aside since it last went well.</summary>
        public Dictionary<string, int> Misfortunes { get; init; } = new();
    }

    public sealed record Snapshot(int Version, IReadOnlyList<Profile> Profiles);
}
