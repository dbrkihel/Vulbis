using System;
using System.Collections.Generic;
using System.Linq;
using Vulbis.Server.Bots;
using Vulbis.ServerMods;
using Xunit;

namespace Vulbis.Server.Tests;

/// <summary>How many bots there are at each hour, who takes turns, and how they call people together.</summary>
public sealed class PlayerbotPopulationTests
{
    private static readonly PlayerbotPopulationOptions Live = new()
    {
        Population = 1200, QuietPopulation = 620,
        LevelTiers = [new(3, 1, 1), new(1, 60, 130, 300_000), new(1, 170, 200, 4_000_000)],
    };

    /// <summary>Brasília, all year three hours behind.</summary>
    private static int At(double hour) => PopulationHours.Target(Live, new DateTimeOffset(2026, 12, 29, 0, 0, 0, TimeSpan.FromHours(-3)).AddHours(hour));

    [Fact]
    public void Lunchtime_and_the_evening_are_crowded_and_the_rest_of_the_day_is_not_empty()
    {
        foreach (double hour in new[] { 12.0, 12.5, 13, 13.75, 18, 19, 20, 21, 22, 23 }) Assert.InRange(At(hour), 1000 - 80, 1200);
        foreach (double hour in new[] { 2.0, 4, 6, 8, 10, 11, 15, 16, 17 }) Assert.InRange(At(hour), 600, 830);
        Assert.Equal(1200, At(21));
        Assert.True(At(4) < At(10) && At(10) < At(13) && At(16) < At(13));
        // Nowhere does a crowd vanish between one minute and the next.
        for (double hour = 0; hour < 24; hour += 0.1) Assert.True(Math.Abs(At(hour) - At(hour + 0.1)) < 40, $"{hour}");
        Assert.Equal(700, PopulationHours.Target(new PlayerbotPopulationOptions(), DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Some_play_an_hour_some_two_and_a_few_five()
    {
        var dice = new Random(7);
        var hours = Enumerable.Range(0, 4000).Select(_ => PopulationHours.SessionLength(dice).TotalHours).ToArray();
        Assert.InRange(hours.Count(h => h < 1.5), 1600, 2000);
        Assert.InRange(hours.Count(h => h is > 1.5 and < 3), 1300, 1700);
        Assert.InRange(hours.Count(h => h > 3.9), 600, 850);
        Assert.InRange(hours.Max(), 5, 5.6);
    }

    [Fact]
    public void Whoever_comes_after_the_founders_starts_from_nothing()
    {
        Assert.Equal(1800, Live.Founders);
        Assert.Contains(Enumerable.Range(1, 1800), n => Live.InitialLevelOf(n) >= 170 && Live.InitialKamasOf(n) > 0);
        Assert.All(Enumerable.Range(1801, 50), n => Assert.Equal((1, 0L), (Live.InitialLevelOf(n), Live.InitialKamasOf(n))));
    }

    /// <summary>A day of comings and goings: every range of levels has somebody in the world, and all get their turn.</summary>
    [Fact]
    public void Every_level_is_played_at_every_moment()
    {
        var roster = new PopulationRoster(new Dictionary<int, int>(), Live.InitialLevelOf);
        var now = new DateTime(2026, 12, 29, 0, 0, 0, DateTimeKind.Utc);
        roster.Grow(300, 10_000, now);
        var inside = new Dictionary<int, DateTime>();
        var played = new HashSet<int>();
        var dice = new Random(3);
        for (int minute = 0; minute < 24 * 60; minute += 2, now = now.AddMinutes(2))
        {
            foreach (var gone in inside.Where(i => i.Value <= now).ToArray()) { inside.Remove(gone.Key); roster.Rests(gone.Key, now.AddSeconds(20)); }
            while (inside.Count < 200 && roster.Next(inside.Keys, _ => false, now) is > 0 and var next)
            {
                Assert.True(inside.TryAdd(next, now + PopulationHours.SessionLength(dice)));
                played.Add(next);
            }
            Assert.Equal(200, inside.Count);
            var ranges = inside.Keys.GroupBy(n => PopulationRoster.RangeOf(Live.InitialLevelOf(n))).ToDictionary(g => g.Key, g => g.Count());
            Assert.True(ranges.Count == 4 && ranges.Values.Min() >= 12, string.Join(" ", ranges));
        }
        Assert.Equal(300, played.Count);
    }

    /// <summary>Temperament and tastes are dealt by multiples of the number: who comes in first must not follow them.</summary>
    [Fact]
    public void The_first_to_come_are_of_every_kind()
    {
        var roster = new PopulationRoster(new Dictionary<int, int>(), _ => 1);
        roster.Grow(1800, 10_000, DateTime.UtcNow);
        var inside = new HashSet<int>();
        while (inside.Count < 500) inside.Add(roster.Next(inside, _ => false, DateTime.UtcNow));
        var tenths = inside.GroupBy(n => (int)(unchecked((uint)(n * 2_654_435_761u)) / (double)(1L << 32) * 10)).Select(g => g.Count()).ToArray();
        Assert.Equal(10, tenths.Length);
        Assert.InRange(tenths.Min(), 30, 50);
        Assert.InRange(inside.Count(n => n % 5 == 0), 75, 125);
    }

    [Fact]
    public void Newcomers_start_when_they_have_become_few()
    {
        var now = new DateTime(2026, 12, 29, 0, 0, 0, DateTimeKind.Utc);
        var grown = new PopulationRoster(Enumerable.Range(1, 100).ToDictionary(n => n, n => n <= 10 ? 5 : 120), _ => 1);
        for (int minute = 0; minute < 60; minute++) grown.Grow(100, 10_000, now.AddMinutes(minute));
        // From ten in a hundred to fifteen in every hundred, and no further.
        Assert.InRange(grown.Size, 105, 107);
        Assert.InRange(grown.Next([], _ => false, now), 1, grown.Size);
        Assert.Equal(0, grown.Next([], _ => true, now));

        var young = new PopulationRoster(new Dictionary<int, int>(), _ => 1);
        for (int minute = 0; minute < 60; minute++) young.Grow(100, 10_000, now.AddMinutes(minute));
        Assert.Equal(100, young.Size);
    }

    [Theory]
    [InlineData("pt")]
    [InlineData("en")]
    public void The_recruitment_line_says_what_for_what_level_and_how_to_join(string language)
    {
        foreach (bool monster in new[] { true, false })
            for (int wording = -3; wording < 3; wording++)
            {
                string line = Recruiting.Line(new("Nadie", 87, 0, monster, 2, 4), language, wording);
                Assert.Contains("Nadie", line);
                Assert.Contains("87", line);
                Assert.DoesNotContain("{", line);
                Assert.InRange(line.Length, 20, 200);
            }
        Assert.Equal(4, Enum.GetValues<Recruiting.Answer>().Select(a => Recruiting.Reply(a, "Efrim", language)).Distinct().Count());
    }

    [Fact]
    public void The_bots_mix_portuguese_and_english_in_every_tier()
    {
        for (int part = 0; part < 5; part++)
        {
            var spoken = Enumerable.Range(0, 240).Select(five => PlayerbotCharacter.LanguageOf(five * 5 + part + 1)).ToArray();
            Assert.Equal(160, spoken.Count(l => l == "pt"));
            Assert.Equal(80, spoken.Count(l => l == "en"));
        }
    }

    [Fact]
    public void The_recruitment_channel_is_not_flooded()
    {
        var now = DateTime.UtcNow.AddDays(1);
        Assert.True(Recruiting.MaySpeak(now));
        Assert.False(Recruiting.MaySpeak(now.AddSeconds(5)));
        Assert.True(Recruiting.MaySpeak(now.AddSeconds(25)));
    }
}
