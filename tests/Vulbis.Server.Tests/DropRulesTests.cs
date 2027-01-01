using System.Text;
using Vulbis.Server.Handlers;
using Vulbis.Server.Managers;
using Vulbis.World.Content;
using Xunit;

namespace Vulbis.Server.Tests;

/// <summary>What falls off a monster and how likely, each figure from the client's table, a capture or a guide.</summary>
public sealed class DropRulesTests
{
    private static MonsterTemplate Monster(string json) => MonsterTemplate.Read(1, 1, "", Encoding.UTF8.GetBytes(json))!;

    private static MonsterTemplate WithGlobal(string row) => Monster("{\"globalDrops\":{\"Array\":[" + row + "]}}");

    [Fact]
    public void A_global_row_gives_each_grade_its_own_chance()
    {
        // Monster 8378's row of item 34752: nothing at its sixth grade, so its minimum says 0.
        var drop = Assert.Single(WithGlobal("""
            {"objectId":34752,"receiverCriterion":"","disableDropModificator":1,"minPercentDrop":0.0,"maxPercentDrop":0.01,
             "percentDropsForGrades":{"Array":[0.01,0.01,0.01,0.01,0.01,0.0]}}
            """).GlobalDrops);
        Assert.Equal(0.01, drop.Percent(0));
        Assert.Equal(0.01, drop.Percent(4));
        Assert.Equal(0, drop.Percent(5));
        Assert.True(drop.NoProspecting);
    }

    [Fact]
    public void A_global_row_without_grades_keeps_its_single_figure_and_an_empty_one_is_left_out()
    {
        Assert.Equal(3, Assert.Single(WithGlobal("""{"objectId":5,"minPercentDrop":3,"maxPercentDrop":3}""").GlobalDrops).Percent(4));
        Assert.Empty(WithGlobal("""{"objectId":5,"minPercentDrop":0,"maxPercentDrop":0,"percentDropsForGrades":{"Array":[0,0]}}""").GlobalDrops);
    }

    [Fact]
    public void Nothing_raises_a_fixed_chance()
        => Assert.Equal(0.01, FightHandler.DropChance(0.01, isFixed: true, 2.5, 120, 50, 200, 100));

    [Fact]
    public void Every_bonus_multiplies_the_others_up_to_a_hundred()
    {
        Assert.Equal(2, FightHandler.DropChance(2, isFixed: false, 1, 0, 0, 0), 6);
        // 10 % at ×1.05, a zone's 120 % and a challenge's 50 %.
        Assert.Equal(10 * 1.05 * 2.2 * 1.5, FightHandler.DropChance(10, isFixed: false, 1.05, 120, 50), 6);
        Assert.Equal(100, FightHandler.DropChance(58, isFixed: false, 1.05, 110));
    }

    [Fact]
    public void A_hundred_of_prospecting_changes_nothing_and_the_curve_stops_at_two_and_a_half()
    {
        Assert.Equal(1, FightHandler.DropMultiplier(100), 2);
        Assert.Equal(2.5, FightHandler.DropMultiplier(700), 1);
        Assert.True(FightHandler.DropMultiplier(5000) <= 2.5);
    }

    [Fact]
    public void The_sets_pieces_fall_on_this_server_to_whoever_is_within_their_levels()
    {
        // The switch is off whatever the day; the rows say «Sc!629».
        Assert.True(SeasonalEvents.IsKnown(SeasonalEvents.NoSetPieces));
        Assert.False(SeasonalEvents.IsOn(629, new DateTime(2026, 12, 31)));
        Assert.True(PlayerCriteria.Met("Sc!629", 0, null, 0));
        Assert.False(PlayerCriteria.Met("Sc=629", 0, null, 0));
    }

    [Theory]
    [InlineData("2026-01-05", false)]
    [InlineData("2026-01-06", true)]
    [InlineData("2026-01-21", true)]
    [InlineData("2026-01-22", false)]
    [InlineData("2027-01-10", true)]
    [InlineData("2027-07-10", false)]
    public void The_kings_cake_runs_from_the_epiphany_to_the_twenty_first(string day, bool on)
        => Assert.Equal(on, SeasonalEvents.OnTheCalendar(947, DateTime.Parse(day, System.Globalization.CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData(147, 1)]    // Royal Gobball
    [InlineData(2995, 2)]   // Kwakwa
    [InlineData(180, 3)]    // Wa Wabbit
    [InlineData(382, 7)]    // Royal Tofu
    [InlineData(2848, 9)]   // Mansot Royal
    [InlineData(2967, 14)]  // Tengu Givrefoux
    [InlineData(2864, 18)]
    [InlineData(3648, 20)]  // King Nidas
    public void Each_king_gives_his_beans(int boss, int beans) => Assert.Equal(beans, RoyalBeans.QuantityOf(boss));

    /// <summary>Plants the captures show twice: the minutes between, and how far the bonus had climbed.</summary>
    [Theory]
    [InlineData(28.8, 0, 1)]
    [InlineData(31.1, 1, 2)]
    [InlineData(244, 8, 9)]
    public void A_plant_left_alone_gains_one_percent_each_half_hour(double minutes, int least, int most)
    {
        var since = new DateTime(2026, 12, 30, 0, 0, 0, DateTimeKind.Utc);
        int climbed = ResourceAges.Percent(since, since.AddMinutes(minutes));
        Assert.InRange(climbed, least, most);
        Assert.Equal(ResourceAges.MostPercent, ResourceAges.Percent(since, since.AddDays(30)));
    }
}
