using Vulbis.Server.Handlers;
using Vulbis.Server.Managers;
using Xunit;
using static Vulbis.Server.Managers.Challenges;

namespace Vulbis.Server.Tests;

/// <summary>What a fight's challenges promise and when they are offered, against the official server's own offers.</summary>
public sealed class ChallengeBonusTests
{
    private static Forces Alone(int level, params int[] monsters) => new(1, monsters.Length, level, monsters);

    /// <summary>The character's level, the monsters' levels, and the two challenges offered with their percentages (3.8.4.9).</summary>
    [Theory]
    [InlineData(15, new[] { 5, 7 }, 4, 85, 31, 90)]
    [InlineData(15, new[] { 3, 3, 3, 4 }, 32, 80, 969, 115)]
    [InlineData(15, new[] { 4, 6, 6 }, 32, 85, 17, 130)]
    [InlineData(15, new[] { 4, 6, 6 }, 1, 115, 973, 120)]
    [InlineData(16, new[] { 5 }, 2, 100, 8, 85)]
    [InlineData(17, new[] { 3, 4 }, 6, 120, 10, 90)]
    [InlineData(18, new[] { 1 }, 8, 85, 40, 65)]
    [InlineData(18, new[] { 4, 4 }, 2, 130, 974, 150)]
    [InlineData(18, new[] { 5 }, 40, 65, 970, 90)]
    [InlineData(18, new[] { 3 }, 40, 65, 971, 80)]
    [InlineData(18, new[] { 1, 2, 2, 5 }, 2, 130, 973, 115)]
    [InlineData(6, new[] { 5 }, 2, 100, 971, 80)]
    [InlineData(7, new[] { 5 }, 6, 90, 40, 65)]
    [InlineData(7, new[] { 6, 7 }, 973, 145, 31, 120)]
    [InlineData(8, new[] { 5 }, 8, 85, 971, 80)]
    [InlineData(8, new[] { 6 }, 8, 85, 40, 65)]
    [InlineData(11, new[] { 30 }, 2, 130, 40, 95)]
    [InlineData(12, new[] { 7 }, 2, 100, 970, 90)]
    [InlineData(14, new[] { 3, 4 }, 2, 130, 10, 90)]
    [InlineData(18, new[] { 2, 3 }, 25, 95, 971, 110)]
    [InlineData(21, new[] { 3, 3 }, 969, 115, 970, 120)]
    [InlineData(21, new[] { 2, 4, 4, 6 }, 3, 75, 25, 95)]
    [InlineData(21, new[] { 4, 4, 4 }, 8, 115, 969, 115)]
    [InlineData(21, new[] { 4 }, 1, 80, 2, 100)]
    [InlineData(21, new[] { 3, 4, 5 }, 17, 125, 967, 100)]
    [InlineData(21, new[] { 7 }, 1, 80, 2, 100)]
    [InlineData(22, new[] { 8, 8 }, 40, 95, 971, 110)]
    [InlineData(22, new[] { 5, 6, 6, 7 }, 970, 125, 31, 95)]
    [InlineData(23, new[] { 8 }, 2, 100, 40, 65)]
    [InlineData(23, new[] { 9 }, 6, 90, 970, 90)]
    [InlineData(23, new[] { 6, 7 }, 17, 125, 8, 115)]
    [InlineData(23, new[] { 6, 8 }, 8, 115, 42, 115)]
    [InlineData(25, new[] { 7, 7, 8, 9 }, 8, 125, 31, 100)]
    [InlineData(25, new[] { 7, 7, 8, 9 }, 967, 110, 40, 105)]
    [InlineData(25, new[] { 7, 8, 8, 8 }, 2, 140, 971, 120)]
    [InlineData(25, new[] { 7, 8, 8, 8 }, 969, 125, 42, 125)]
    [InlineData(25, new[] { 8, 8, 9, 9 }, 970, 140, 974, 170)]
    [InlineData(25, new[] { 8, 8, 9, 9 }, 3, 95, 967, 120)]
    [InlineData(25, new[] { 9, 9, 10, 10 }, 8, 145, 42, 145)]
    [InlineData(25, new[] { 9, 9, 10, 10 }, 40, 125, 969, 145)]
    [InlineData(28, new[] { 10, 10, 11, 11 }, 2, 160, 970, 150)]
    [InlineData(28, new[] { 10, 10, 11, 11 }, 17, 155, 6, 150)]
    [InlineData(28, new[] { 10, 10, 11, 11 }, 2, 160, 974, 180)]
    [InlineData(28, new[] { 10, 10, 11, 11 }, 6, 150, 31, 120)]
    [InlineData(28, new[] { 10, 10, 11, 11 }, 2, 160, 3, 105)]
    [InlineData(28, new[] { 10, 10, 11, 11 }, 971, 140, 31, 120)]
    [InlineData(28, new[] { 10, 10, 11, 11 }, 3, 105, 969, 145)]
    [InlineData(28, new[] { 10, 10, 11, 11 }, 40, 125, 31, 120)]
    [InlineData(32, new[] { 9 }, 40, 65, 971, 80)]
    [InlineData(35, new[] { 4 }, 1, 80, 6, 90)]
    [InlineData(35, new[] { 2 }, 17, 95, 969, 85)]
    [InlineData(35, new[] { 1, 2, 3 }, 8, 115, 971, 110)]
    [InlineData(36, new[] { 15 }, 6, 90, 969, 85)]
    public void Every_offer_of_the_captures_comes_out(int level, int[] monsters, int first, int percent, int second, int other)
    {
        int extra = Extra(Alone(level, monsters));
        Assert.Equal((percent, other), (ChallengeWatcher.Watched[first] + extra, ChallengeWatcher.Watched[second] + extra));
    }

    [Fact]
    public void A_party_earns_the_outnumbered_part_only_when_outnumbered()
    {
        Assert.Equal(0, Extra(new(4, 4, 800, [50, 50, 50, 50])));
        Assert.Equal(30, Extra(new(4, 8, 800, [50, 50, 50, 50, 50, 50, 50, 50])));
    }

    [Fact]
    public void Every_watched_challenge_has_a_base()
        => Assert.All(ChallengeWatcher.Watched, challenge => Assert.InRange(challenge.Value, 45, 120));

    [Theory]
    [InlineData("Gd>1,1", new[] { 3, 4 }, true)]
    [InlineData("Gd>1,1", new[] { 4, 4 }, false)]
    [InlineData("Gl>0.9&Gl<1.25", new[] { 60, 50 }, true)]
    [InlineData("Gl>0.9&Gl<1.25", new[] { 60, 20 }, false)]
    [InlineData("Gl>0.9&Gl<1.25", new[] { 60, 65 }, false)]
    public void The_levels_an_activation_asks_for_are_read(string activation, int[] monsters, bool fits)
        => Assert.Equal(fits, FitsParty(new Challenge { Activation = activation }, Alone(100, monsters)));

    [Theory]
    [InlineData("GB>0,4,0|GB>0,10,0", 10, true)]
    [InlineData("GB>0,4,0|GB>0,10,0", 8, false)]
    [InlineData("GB<1,8,0", 8, false)]
    public void The_class_an_activation_asks_for_is_read(string activation, int breed, bool fits)
        => Assert.Equal(fits, FitsParty(new Challenge { Activation = activation }, new Forces(1, 1, 100, [50], [breed])));

    [Theory]
    [InlineData(3, 30, false)]   // no offer to a level 3 character, whatever he faces
    [InlineData(18, 1, true)]    // and one against a lone level 1 monster
    public void The_characters_level_opens_the_offer_not_the_monsters(int level, int monster, bool offered)
    {
        string table = Path.GetTempFileName();
        try
        {
            File.WriteAllText(table, """{"challenges":{"1":{"category":1,"activation":"GL>4,0","groupLevel":4},"40":{"category":1,"activation":"GL>4,0","groupLevel":4}}}""");
            Initialize(table);
            OnlyOffer(ChallengeWatcher.Watched);
            Assert.Equal(offered ? 2 : 0, Candidates(Alone(level, monster), []).Count);
        }
        finally { File.Delete(table); }
    }
}
