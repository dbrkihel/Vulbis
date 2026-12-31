using System;
using System.Collections.Generic;
using System.Linq;
using Vulbis.Server.Bots;
using Vulbis.Server.Handlers;
using Vulbis.Server.Managers;
using Xunit;

namespace Vulbis.Server.Tests;

/// <summary>Who the managed bots are and how they weigh things up, without any of them logged in.</summary>
public sealed class PlayerbotMindTests
{
    private static readonly int[] Classes = Enumerable.Range(1, 18).ToArray();

    [Theory]
    [InlineData(250)]
    [InlineData(550)]
    public void Classes_and_trades_are_dealt_evenly_in_the_population_and_in_each_level_tier(int population)
    {
        // The tiers of the default configuration: three fifths, one fifth, one fifth.
        foreach (var part in new[] { new[] { 0, 1, 2 }, [3], [4] })
        {
            var bots = Enumerable.Range(1, population).Where(n => part.Contains((n - 1) % 5)).ToArray();
            var classes = bots.GroupBy(n => PlayerbotCharacter.ClassOf(n, Classes)).Select(g => g.Count()).ToArray();
            Assert.Equal(Classes.Length, classes.Length);
            Assert.True(classes.Max() - classes.Min() <= Math.Max(2, classes.Average() * 0.25), $"classes {classes.Min()}..{classes.Max()}");
            var crafts = bots.GroupBy(n => PlayerbotCharacter.VocationOf(n).Craft).ToDictionary(g => g.Key, g => g.Count());
            Assert.Equal(10, crafts.Count);
            Assert.Contains(Breeding.BreederJob, crafts.Keys);
            Assert.True(crafts.Values.Max() - crafts.Values.Min() <= Math.Max(2, crafts.Values.Average() * 0.25), $"trades {crafts.Values.Min()}..{crafts.Values.Max()}");
        }
    }

    [Fact]
    public void Every_class_is_played_in_several_elements_that_it_has_spells_for()
    {
        var builds = Enumerable.Range(1, 550).Select(n => (Breed: PlayerbotCharacter.ClassOf(n, Classes), Number: n))
            .Select(b => (b.Breed, Element: PlayerbotCharacter.ElementOf(b.Number, b.Breed))).ToArray();
        Assert.All(builds, b => Assert.Contains(b.Element, ClassElements.Of(b.Breed)));
        Assert.All(builds.GroupBy(b => b.Breed), c => Assert.Equal(ClassElements.Of(c.Key).Count, c.Select(b => b.Element).Distinct().Count()));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(147)]
    [InlineData(495)]
    [InlineData(995)]
    public void The_capital_is_spent_to_the_last_point_on_purchases_that_come_out_even(int capital)
    {
        foreach (int breed in Classes)
            foreach (var element in Enum.GetValues<Outfitter.Element>())
            {
                var (stat, vitality) = SimulatedPlayer.ShareOut(breed, element, capital, 300);
                Assert.Equal(capital, stat + vitality);
                Assert.True(stat > 0 && vitality >= 0);
            }
    }

    [Fact]
    [Trait("Needs", "ImportedData")]
    public void Two_players_of_the_same_level_and_element_seldom_dress_alike_and_none_is_left_far_behind()
    {
        var pool = Outfitter.Craftable.Value;
        foreach (int level in new[] { 60, 120, 200 })
        {
            var best = Outfitter.Best(level, Outfitter.Element.Strength, pool);
            var plans = Enumerable.Range(1, 8).Select(p => Outfitter.Personal(level, Outfitter.Element.Strength, pool, p)).ToArray();
            Assert.All(plans, p => Assert.True(p.Score >= best.Score * 0.72 && p.Slots.Values.All(piece => piece.Level <= level)));
            int looks = plans.Select(p => string.Join(",", p.Slots.OrderBy(s => s.Key).Select(s => s.Value.Gid))).Distinct().Count();
            Assert.True(looks >= 6, $"level {level}: {looks} different outfits out of 8");
        }
    }

    [Fact]
    public void A_good_hunting_ground_is_a_little_below_ones_level()
    {
        Assert.True(HuntingGrounds.Suits(30, 50) > HuntingGrounds.Suits(45, 50));
        Assert.True(HuntingGrounds.Suits(30, 50) > HuntingGrounds.Suits(15, 50));
        Assert.Equal(0, HuntingGrounds.Suits(60, 50));
        Assert.Equal(0, HuntingGrounds.Suits(5, 50));
        Assert.True(HuntingGrounds.Suits(2, 1) > 0);
    }

    [Fact]
    public void Everybody_plays_better_with_the_levels_and_nobody_perfectly_from_the_start()
    {
        for (int n = 1; n <= 200; n++)
        {
            Assert.InRange(SimulatedPlayer.SkillOf(n, 1), 0, 0.65);
            Assert.True(SimulatedPlayer.SkillOf(n, 200) > SimulatedPlayer.SkillOf(n, 1));
        }
        Assert.True(Enumerable.Range(1, 200).Select(n => SimulatedPlayer.SkillOf(n, 100)).Distinct().Count() > 50);
    }

    [Fact]
    public void Founders_have_names_the_guild_registry_takes_and_there_is_one_for_every_taste()
    {
        var founders = Enumerable.Range(1, 600).Where(SimulatedPlayer.FoundsGuilds).ToArray();
        Assert.InRange(founders.Length, 25, 40);
        var names = founders.Select(f => SimulatedPlayer.GuildNameOf(f)).ToArray();
        Assert.Equal(names.Length, names.Distinct().Count());
        Assert.All(names, name => Assert.True(GuildHandler.IsValidGuildName(name), name));
        Assert.Equal(SimulatedPlayer.GuildThemes.Count, founders.Select(SimulatedPlayer.GuildTasteOf).Distinct().Count());
        Assert.All(founders, f => Assert.InRange(SimulatedPlayer.GuildSizeOf(f), 8, 45));
    }

    [Theory]
    [InlineData("Olá Welinvin", true)]
    [InlineData("bom dia, welinvin!", true)]
    [InlineData("salut Welinvin", true)]
    [InlineData("Welinvin vende trigo?", false)]
    [InlineData("olá gente", false)]
    public void It_answers_a_greeting_that_names_it(string text, bool greets)
        => Assert.Equal(greets, SimulatedPlayer.IsGreeting(text, "Welinvin"));

    // ─── The paddock ─────────────────────────────────────────────────────

    private static IReadOnlyList<Equipment.ItemEffect> Mount(int mood, int love = 0, int maturity = 0, int stamina = 0)
    {
        IEnumerable<Equipment.ItemEffect> effects = [];
        foreach (var (id, value) in new[] { (Rides.Mood, mood), (Rides.Love, love), (Rides.Maturity, maturity), (Rides.Stamina, stamina) })
            effects = Rides.With(effects, id, value);
        return effects.ToList();
    }

    [Fact]
    [Trait("Needs", "ImportedData")]
    public void Gauges_are_picked_by_what_the_mounts_lack_and_the_mood_they_are_in()
    {
        int full = Breeding.RideGauges.Max(g => g.Max);
        Assert.Empty(SimulatedPlayer.GaugesFor([Mount(0, full, full, full)]));
        // Only stamina missing and too serene for it: it has to be worked together with the slapper.
        Assert.Equal([Stable.Blaster, Stable.Slapper], SimulatedPlayer.GaugesFor([Mount(500, full, full)]));
        Assert.Equal([Stable.Blaster], SimulatedPlayer.GaugesFor([Mount(-500, full, full)]));
        Assert.Equal([Stable.DragoButt, Stable.Patter], SimulatedPlayer.GaugesFor([Mount(-3000, 0, full, full)]));
        Assert.All([-4000, -1000, 0, 1000, 4000], mood => Assert.InRange(SimulatedPlayer.GaugesFor([Mount(mood)]).Count, 1, Breeding.ActiveGauges));
    }

    [Fact]
    public void A_paddock_kept_as_the_breeder_keeps_it_ends_with_the_mount_ready_to_breed()
    {
        var mount = new Stable.StoredRide { Effects = Rides.With(Mount(0), Rides.Fertile, 1) };
        int visits = 0;
        for (; visits < 40 && !Rides.IsFecund(mount.Effects); visits++)
        {
            var on = SimulatedPlayer.GaugesFor([mount.Effects]);
            for (int tick = 0; tick < 60 * 6; tick++)
                foreach (int gauge in on) mount.Effects = Stable.Worked(mount, gauge, 20);
        }
        Assert.True(Rides.IsFecund(mount.Effects), $"after {visits} visits");
    }

    /// <summary>«La prueba» sends a beginner to beat Corporal Mienerva, who is fought by talking to her.</summary>
    [Fact]
    public void A_duel_with_an_npc_is_found_among_the_fights_of_its_replies()
    {
        const int mienerva = 2894, herSelfInAFight = 4098;
        const long guardRoom = 153356292;
        Assert.Contains(NpcFights.ByReply(mienerva, guardRoom), fight => fight.Monsters.Any(m => m.Monster == herSelfInAFight));
        Assert.Empty(NpcFights.ByReply(mienerva, guardRoom + 1));
    }

    /// <summary>A group beaten by the boss was told as done: its leader was outside before it heard how the fight ended.</summary>
    [Fact]
    public void A_dungeon_is_beaten_only_by_winning_its_last_room()
    {
        const long hall = 10, bossRoom = 20;
        var entered = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var dungeon = new DungeonManager.Dungeon { LastRoom = bossRoom };
        var inBossRoom = new SimulatedPlayer.Expedition(dungeon, entered) { Room = bossRoom, RoomSince = entered, OutSince = entered.AddMinutes(1) };
        var now = entered.AddMinutes(1);

        // The room before, won: the boss's fight is still to be heard of, and in the end was not won.
        Assert.Null(inBossRoom.Beaten((hall, true, entered.AddSeconds(-5)), now));
        Assert.Null(inBossRoom.Beaten((bossRoom, true, entered.AddSeconds(-5)), now));
        Assert.False(inBossRoom.Beaten((hall, true, entered.AddSeconds(-5)), now.AddMinutes(1)));

        Assert.True(inBossRoom.Beaten((bossRoom, true, now), now));
        Assert.False(inBossRoom.Beaten((bossRoom, false, now), now));
        Assert.False((inBossRoom with { Room = hall }).Beaten((hall, true, now), now));
    }

    /// <summary>«Allá arriba, en el pico helado...» is given by the keeper who lets one in: alone, a bot ended up shut in there.</summary>
    [Fact]
    [Trait("Needs", "ImportedData")]
    public void A_quest_given_at_a_dungeon_door_is_left_to_the_group_that_enters()
    {
        const int givenAtTheDoor = 626, laPrueba = 1642;
        Quests.Load();
        Assert.True(QuestCompass.StartsAtADoor(Quests.Book!.Of(givenAtTheDoor)!));
        Assert.False(QuestCompass.StartsAtADoor(Quests.Book!.Of(laPrueba)!));
    }

    /// <summary>«Transporte único» only names the words: whoever says them on that map is who to see.</summary>
    [Fact]
    [Trait("Needs", "ImportedData")]
    public void Who_is_told_a_reply_is_found_on_its_map()
    {
        const long xelorasMeadow = 153879813;
        Npcs.Initialize();
        Assert.Equal(2882, SimulatedPlayer.WhoIsTold([25016], xelorasMeadow));
        Assert.Equal(0, SimulatedPlayer.WhoIsTold([25016], xelorasMeadow + 1));
        Assert.Equal(0, SimulatedPlayer.WhoIsTold([], xelorasMeadow));
    }
}
