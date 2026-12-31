using System.Reflection;
using Vulbis.Server.Bots;
using Vulbis.Server.Managers;
using Xunit;

namespace Vulbis.Server.Tests;

[Collection("Playerbot matchmaking")]
public sealed class PlayerbotActivityPreemptionTests
{
    private static SimulatedPlayer Bot(long character, bool managed = true)
    {
        var bot = new SimulatedPlayer(1, 8_200_000_001) { IsPlayerbotManaged = managed };
        typeof(SimulatedPlayer).GetField("_characterId", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(bot, character);
        return bot;
    }

    [Fact]
    public void An_invitation_between_route_segments_unwinds_only_the_autonomous_errand()
    {
        const long character = 8_200_000_002, human = 8_200_000_003;
        var bot = Bot(character);
        var party = Parties.Create(human);
        var completed = new List<int>();
        bool closed = false;
        try
        {
            Assert.Throws<SimulatedPlayer.PlayerbotActivityPreemptedException>(() =>
            {
                using var activity = bot.BeginPlayerbotActivity(autonomous: true);
                try
                {
                    for (int segment = 0; segment < 3; segment++)
                    {
                        bot.ThrowIfAutonomousPartyPriority();
                        completed.Add(segment);
                        if (segment == 0) Assert.True(Parties.Invite(party, character, human));
                    }
                }
                finally { closed = true; }
            });
            Assert.Equal(new[] { 0 }, completed);
            Assert.True(closed);
            Assert.True(bot.HasPartyCommitment);
            // Unwinding restores the non-autonomous context needed by the next party turn.
            bot.ThrowIfAutonomousPartyPriority();
            using (bot.BeginPlayerbotActivity(autonomous: false))
                bot.ThrowIfAutonomousPartyPriority();
        }
        finally { Parties.Dissolve(party); }
    }

    [Fact]
    public void A_reserved_key_purchase_can_complete_without_preempting_itself()
    {
        const long character = 8_200_000_012, human = 8_200_000_013;
        var bot = Bot(character);
        var party = Parties.Create(human);
        try
        {
            Assert.True(Parties.Invite(party, character, human));
            using var activity = bot.BeginPlayerbotActivity(autonomous: true);
            Assert.Throws<SimulatedPlayer.PlayerbotActivityPreemptedException>(bot.ThrowIfAutonomousPartyPriority);
            using (bot.BeginPlayerbotActivity(autonomous: false))
                for (int nativeStep = 0; nativeStep < 5; nativeStep++) bot.ThrowIfAutonomousPartyPriority();
            Assert.Throws<SimulatedPlayer.PlayerbotActivityPreemptedException>(bot.ThrowIfAutonomousPartyPriority);
        }
        finally { Parties.Dissolve(party); }
    }

    [Fact]
    public void Optional_preemption_never_changes_the_legacy_simulator()
    {
        const long character = 8_200_000_022, human = 8_200_000_023;
        var bot = Bot(character, managed: false);
        var party = Parties.Create(human);
        try
        {
            Assert.True(Parties.Invite(party, character, human));
            using var activity = bot.BeginPlayerbotActivity(autonomous: true);
            bot.ThrowIfAutonomousPartyPriority();
        }
        finally { Parties.Dissolve(party); }
    }

    [Fact]
    public void A_route_budget_stops_expansion_while_a_larger_one_keeps_its_reach()
    {
        int expanded = 0;
        const long target = SimulatedPlayer.ManagedRouteSearchLimit + 5;
        IEnumerable<WorldWays.Step> Steps(WorldWays.Spot at)
        {
            expanded++;
            return at.Map < target
                ? [new(WorldWays.StepKind.Border, at.Map + 1, [0], 0, 0, 0)]
                : [];
        }
        var managed = WorldWays.Search(new(1), at => at.Map == target, Steps,
            SimulatedPlayer.ManagedRouteSearchLimit);
        Assert.Null(managed);
        Assert.Equal(SimulatedPlayer.ManagedRouteSearchLimit, expanded);
        expanded = 0;
        var legacy = WorldWays.Search(new(1), at => at.Map == target, Steps, 40_000);
        Assert.NotNull(legacy);
        Assert.Equal(target - 1, legacy.Count);
        Assert.Equal(target, legacy[^1].To);
        Assert.Equal(target - 1, expanded);
    }
}
