using System.Diagnostics;
using System.Text.Json;
using Vulbis.ServerMods;
using Xunit;
using Xunit.Abstractions;

namespace Vulbis.Playerbots.Tests;

public sealed class PlayerbotsTests(ITestOutputHelper output)
{
    private static readonly DateTime Now = new(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);
    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();
    private static readonly PlayerbotDesire Quest = new(PlayerbotActivity.Quest, "quest:1", 0.6, "a quest in hand"),
        Hunt = new(PlayerbotActivity.Monsters, "level:20", 0.5, "a level short of the next quest"),
        Gather = new(PlayerbotActivity.Gather, "gather:303", 0.35, "ash for a recipe");

    private static PlayerbotObservation Bot(int number, bool grouped = false, DateTime? now = null, params PlayerbotDesire[] desires)
        => new(number, number + 10_000, 100, 1, 100_000, false, grouped, false, now ?? Now,
            desires.Length > 0 ? desires : [Quest, Hunt, Gather]);

    [Fact]
    public void Optional_by_default_with_700_real_character_target_and_hard_10000_ceiling()
    {
        var settings = PlayerbotSettings.Read(Json("{}"));
        Assert.False(settings.Enabled);
        Assert.Equal(700, settings.Population.Population);
        Assert.Equal(10_000, PlayerbotPopulationOptions.MaximumPopulation);
        Assert.Equal(4, settings.Population.MaximumLevelAdvantage);
        Assert.Throws<ArgumentException>(() => PlayerbotSettings.Read(Json("{\"Population\":10001}")));
        Assert.Throws<ArgumentException>(() => PlayerbotSettings.Read(Json("{\"Population\":0}")));
        Assert.Equal(10_000, PlayerbotSettings.Read(Json("{\"Population\":10000}")).Population.Population);
    }

    [Theory]
    [InlineData("{\"DecisionsPerSecond\":0}")]
    [InlineData("{\"ConcurrentActivities\":2049}")]
    [InlineData("{\"AutonomousFights\":-1}")]
    [InlineData("{\"MarketBudgetPercent\":100}")]
    [InlineData("{\"SpawnIntervalMilliseconds\":0}")]
    [InlineData("{\"MinimumThinkMilliseconds\":5000,\"DistantThinkMilliseconds\":4000}")]
    [InlineData("{\"InitialMinimumLevel\":200,\"InitialMaximumLevel\":100}")]
    [InlineData("{\"MarketActionsPerMinute\":0}")]
    public void Invalid_budgets_are_refused_instead_of_silently_clamped(string json)
        => Assert.Throws<ArgumentException>(() => PlayerbotSettings.Read(Json(json)));

    [Fact]
    public void Human_group_preempts_every_personality_and_far_distance_delay()
    {
        var director = new PlayerbotDirector(new(), "");
        for (int n = 1; n <= 700; n++)
        {
            director.Decide(Bot(n));
            var urgent = director.Decide(Bot(n, grouped: true));
            Assert.Equal(PlayerbotActivity.Group, urgent.Activity);
            Assert.Equal(1000, urgent.ThinkMilliseconds);
        }
    }

    [Fact]
    public void A_goal_that_keeps_failing_is_left_for_later_and_longer_each_time()
    {
        var director = new PlayerbotDirector(new(), "");
        var now = Now;
        TimeSpan SetAside()
        {
            Assert.Equal(Quest.Goal, director.Decide(Bot(1, now: now, desires: Quest)).Goal);
            for (int i = 0; i < 3; i++) director.Observe(new(1, Quest.Activity, false, now, "blocked prerequisite", Quest.Goal));
            var from = now;
            while (director.Decide(Bot(1, now: now, desires: Quest)).Goal != Quest.Goal) now += TimeSpan.FromMinutes(1);
            return now - from;
        }
        var first = SetAside();
        Assert.InRange(first.TotalMinutes, 4, 7);
        Assert.InRange(SetAside(), first + TimeSpan.FromMinutes(1), TimeSpan.FromHours(3));
    }

    [Fact]
    public void Without_a_reason_to_do_anything_it_rests()
    {
        var director = new PlayerbotDirector(new(), "");
        Assert.Equal(PlayerbotActivity.Rest, director.Decide(new(1, 1, 100, 1, 0, false, false, false, Now)).Activity);
    }

    [Fact]
    public void What_was_started_is_stuck_to_until_something_matters_clearly_more()
    {
        var director = new PlayerbotDirector(new(), "");
        for (int n = 1; n <= 100; n++)
        {
            string goal = director.Decide(Bot(n)).Goal;
            for (int minute = 1; minute < 5; minute++)
                Assert.Equal(goal, director.Decide(Bot(n, now: Now.AddSeconds(minute * 20))).Goal);
        }
        var weak = new PlayerbotDesire(PlayerbotActivity.Gather, "gather:1", 0.2, "spare wood");
        var pressing = new PlayerbotDesire(PlayerbotActivity.Craft, "bag", 0.95, "the bag is full");
        Assert.Equal("gather:1", director.Decide(Bot(200, desires: weak)).Goal);
        Assert.Equal("bag", director.Decide(Bot(200, now: Now.AddSeconds(20), desires: [weak, pressing])).Goal);
    }

    [Fact]
    public void Nobody_does_one_thing_for_ever_and_everybody_takes_breaks()
    {
        var director = new PlayerbotDirector(new(), "");
        for (int n = 1; n <= 60; n++)
        {
            var seen = new Dictionary<PlayerbotActivity, int>();
            for (int step = 0; step < 6 * 60 * 2; step++)
            {
                var decision = director.Decide(Bot(n, now: Now.AddSeconds(step * 30)));
                seen[decision.Activity] = seen.GetValueOrDefault(decision.Activity) + 1;
                director.Observe(new(n, decision.Activity, true, Now.AddSeconds(step * 30), "done", decision.Goal));
            }
            Assert.True(seen.Count >= 3, $"bot {n} only did {string.Join(", ", seen)}");
            Assert.InRange(seen.GetValueOrDefault(PlayerbotActivity.Rest), 5, 6 * 60);
        }
    }

    [Fact]
    public void Temperaments_follow_their_shares_and_tilt_the_choice()
    {
        int whole = Temperament.All.Sum(t => t.Share);
        var counts = Enumerable.Range(1, 600).GroupBy(Temperament.IndexFor).ToDictionary(g => g.Key, g => g.Count());
        for (int i = 0; i < Temperament.All.Count; i++)
            Assert.InRange(counts[i], 600.0 * Temperament.All[i].Share / whole * 0.85, 600.0 * Temperament.All[i].Share / whole * 1.15);

        var craft = new PlayerbotDesire(PlayerbotActivity.Craft, "craft:1", 0.5, "a belt to sell");
        var arena = new PlayerbotDesire(PlayerbotActivity.Koliseum, "koliseum", 0.5, "rating");
        var director = new PlayerbotDirector(new(), "");
        int Crafting(string temperament) => Enumerable.Range(1, 600).Where(n => Temperament.All[Temperament.IndexFor(n)].Name == temperament)
            .Count(n => director.Decide(Bot(n, desires: [craft, arena])).Activity == PlayerbotActivity.Craft);
        Assert.True(Crafting("artisan") > 90);
        Assert.Equal(0, Crafting("fighter"));
    }

    [Fact]
    public void Disabling_all_autonomous_features_leaves_rest_without_a_busy_loop()
    {
        var options = new PlayerbotPopulationOptions
        {
            EnableQuests = false, EnableGathering = false, EnableCrafting = false, EnableSmithmagic = false, EnableEconomy = false,
            EnableWorldTravel = false, EnableGuilds = false, EnableChat = false,
            EnableKoliseum = false, EnableDuels = false, AutonomousFights = 0,
        };
        var director = new PlayerbotDirector(options, "");
        for (int n = 1; n <= 700; n++) Assert.Equal(PlayerbotActivity.Rest, director.Decide(Bot(n)).Activity);
    }

    [Fact]
    public void Agenda_survives_restart_and_out_of_range_ids_do_not_grow_state()
    {
        string dir = Path.Combine(Path.GetTempPath(), "playerbots-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var first = new PlayerbotDirector(new(), dir);
            var expected = first.Decide(Bot(25));
            first.Observe(new(25, expected.Activity, true, Now, "native action completed", expected.Goal));
            first.Save();
            var second = new PlayerbotDirector(new(), dir);
            Assert.Equal(expected, second.Decide(Bot(25, now: Now.AddSeconds(1))));
            second.Decide(Bot(10_001));
            second.Decide(Bot(-1));
            Assert.Equal(1, second.ProfileCount);
            Assert.False(File.Exists(Path.Combine(dir, "agendas.json.tmp")));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void Administrator_authorization_is_checked_before_returning_population_details()
    {
        var host = new Host();
        var mod = new PlayerbotsMod();
        mod.Initialize(host);
        var route = host.Routes["/api/playerbots/status"];
        Assert.Equal(403, route(new(1, "GET", "")).StatusCode);
        host.World.Administrator = true;
        Assert.Equal(405, route(new(1, "POST", "{}")).StatusCode);
        Assert.Equal(200, route(new(1, "GET", "")).StatusCode);
        Assert.Equal(5, host.CommandRole);
        mod.Shutdown();
    }

    [Fact]
    public void Enabling_resizing_disabling_and_shutdown_own_exactly_one_population()
    {
        var host = new Host();
        var mod = new PlayerbotsMod();
        mod.Initialize(host);
        mod.StartGameplay();
        Assert.Equal(0, host.World.Started);
        mod.ApplySettings(Json("{\"Enabled\":true}"));
        Assert.Equal(1, host.World.Started);
        mod.ApplySettings(Json("{\"Enabled\":true,\"Population\":10000}"));
        Assert.Equal(1, host.World.Started);
        Assert.Equal(10_000, host.World.Options!.Population);
        mod.ApplySettings(Json("{\"Enabled\":false}"));
        Assert.Equal(1, host.World.Stopped);
        mod.Shutdown();
        mod.Shutdown();
        Assert.Equal(1, host.World.Stopped);
    }

    [Fact]
    public void Planner_benchmark_700_and_10000_profiles_is_not_a_live_server_capacity_claim()
    {
        foreach (int population in new[] { 700, 10_000 })
        {
            var director = new PlayerbotDirector(new() { Population = population }, "");
            for (int n = 1; n <= population; n++) director.Decide(Bot(n));
            long before = GC.GetAllocatedBytesForCurrentThread();
            var clock = Stopwatch.StartNew();
            for (int pass = 0; pass < 10; pass++)
                for (int n = 1; n <= population; n++) director.Decide(Bot(n, now: Now.AddSeconds(pass + 1)));
            clock.Stop();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(population, director.ProfileCount);
            output.WriteLine($"PLANNER ONLY population={population}, decisions={population * 10}, elapsed_ms={clock.Elapsed.TotalMilliseconds:F3}, allocated_bytes={allocated}");
        }
    }

    private sealed class World : IPlayerbotsWorld
    {
        internal int Started, Stopped;
        internal bool Administrator;
        internal PlayerbotPopulationOptions? Options;
        public IDisposable StartPopulation(PlayerbotPopulationOptions options, IPlayerbotDirector director)
        { Started++; Options = options; return new Lease(this); }
        public void UpdatePopulation(PlayerbotPopulationOptions options) => Options = options;
        public bool IsAdministrator(long accountId) => Administrator;
        public PlayerbotPopulationStatus ReadStatus(int maximumDetails = 30)
            => new(Started > Stopped, Options?.Population ?? 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, []);
        private sealed class Lease(World world) : IDisposable
        {
            private bool _disposed;
            public void Dispose() { if (!_disposed) { _disposed = true; world.Stopped++; } }
        }
    }

    private sealed class Host : IServerModHost
    {
        internal World World = new();
        internal Dictionary<string, Func<AuthenticatedControlRequest, ServerModControlResponse>> Routes = new();
        internal int CommandRole;
        public JsonElement Settings => Json("{}");
        public void Log(string message) { }
        public T GetService<T>() where T : class => (T)(object)World;
        public void RegisterCleanup(Action cleanup) { }
        public void RegisterHook<T>(T hook) where T : class { }
        public void RegisterAuthenticatedControlRoute(string path, Func<AuthenticatedControlRequest, ServerModControlResponse> handler) => Routes.Add(path, handler);
        public void RegisterCommandAlias(string alias, string command) { }
        public void RegisterCommand(string command, int minimumRole, Func<ModCommandRequest, string?> handler) => CommandRole = minimumRole;
    }
}
