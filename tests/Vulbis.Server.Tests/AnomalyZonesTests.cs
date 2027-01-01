using Vulbis.Server.Managers;
using Xunit;

namespace Vulbis.Server.Tests;

/// <summary>The zones' bonuses and anomalies, against the two lists the official server sent (3.8.4.9).</summary>
public sealed class AnomalyZonesTests
{
    private static readonly DateTimeOffset Start = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_round_rises_opens_for_two_hours_keeps_its_bonus_one_more_and_falls_to_zero()
    {
        foreach (int level in new[] { 40, 110, 190, 200 })
        {
            var minutes = Enumerable.Range(0, 60 * 24 * 30).Select(m => AnomalyZones.At(314, level, Start.AddMinutes(m))).ToList();
            int opened = minutes.FindIndex(1, s => s.Open && minutes[0].Round != s.Round);
            Assert.True(opened > 0);
            Assert.InRange(minutes[opened - 1].Bonus, AnomalyZones.OpensFrom - 1, AnomalyZones.HighestBonus);
            int closed = minutes.FindIndex(opened, s => !s.Open), fell = minutes.FindIndex(closed, s => s.Bonus != 120);
            Assert.InRange(closed - opened, 119, 121);
            Assert.InRange(fell - closed, 59, 61);
            Assert.Equal(0, minutes[fell].Bonus);
            Assert.Equal(minutes[opened].Round + 1, minutes[fell].Round);
        }
    }

    [Fact]
    public void Without_an_anomaly_no_zone_passes_eighty()
    {
        for (int zone = 1; zone < 300; zone++)
            for (int hour = 0; hour < 200; hour += 3)
                Assert.True(AnomalyZones.At(zone, 200, Start.AddHours(hour)).Bonus is >= 0 and <= 80 or 120);
    }
}

[Trait("Needs", "ImportedData")]
public sealed class OpenAnomaliesTests
{
    [Fact]
    public void About_four_are_open_at_a_time_each_on_its_zones_zaap()
    {
        Interactives.Initialize();
        Assert.Equal(299, AnomalyZones.SubAreas.Count);
        foreach (var (zone, zaap) in new[] { (314, 88212481L), (178, 84806401L), (952, 207095811L), (852, 161221632L),
                                             (835, 140510467L), (863, 95422468L), (8, 88212746L) })
            Assert.Equal(zaap, Anomalies.ZoneOf(zone)?.MapId);

        var start = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        double open = Enumerable.Range(0, 24 * 60).Average(hour => AnomalyZones.SubAreas
            .Count(zone => AnomalyZones.At(zone, Interactives.LevelOfSubArea(zone), start.AddHours(hour)).Open));
        Assert.InRange(open, 3, 4.5);
    }
}
