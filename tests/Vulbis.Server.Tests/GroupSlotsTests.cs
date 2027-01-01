using Vulbis.Server.Managers;
using Xunit;

namespace Vulbis.Server.Tests;

/// <summary>The groups of an outdoor map, against the ones the official server showed (3.8.4.9).</summary>
public sealed class GroupSlotsTests
{
    private static bool Fits(int[] sizes, bool incarnam)
        => sizes.Length == GroupSlots.PerMap && sizes.Order().Select((size, slot) => (size, GroupSlots.Bounds(slot, incarnam)))
            .All(x => x.size >= x.Item2.Least && x.size <= x.Item2.Most);

    [Theory]
    [InlineData(1, 2, 4, 8)]
    [InlineData(1, 3, 4, 5)]
    [InlineData(1, 2, 5, 8)]
    [InlineData(4, 6, 1, 3)]
    [InlineData(4, 5, 1, 2)]
    [InlineData(1, 2, 5, 7)]
    [InlineData(1, 2, 5, 6)]
    [InlineData(1, 3, 4, 7)]
    public void Every_full_map_of_Astrub_fits(params int[] sizes) => Assert.True(Fits(sizes, incarnam: false));

    [Theory]
    [InlineData(1, 2, 4, 1)]
    [InlineData(1, 1, 1, 2)]
    [InlineData(1, 1, 3, 4)]
    [InlineData(3, 3, 1, 2)]
    [InlineData(2, 2, 2, 1)]
    [InlineData(4, 2, 2, 1)]
    [InlineData(3, 3, 1, 1)]
    public void Every_full_map_of_Incarnam_fits(params int[] sizes) => Assert.True(Fits(sizes, incarnam: true));

    [Fact]
    public void A_drawn_size_stays_in_its_place_and_reaches_both_ends()
    {
        var dice = new Random(7);
        foreach (bool incarnam in new[] { false, true })
            for (int slot = 0; slot < GroupSlots.PerMap; slot++)
            {
                var drawn = Enumerable.Range(0, 500).Select(_ => GroupSlots.Size(slot, incarnam, dice)).ToList();
                Assert.Equal(GroupSlots.Bounds(slot, incarnam), (drawn.Min(), drawn.Max()));
            }
    }

    [Fact]
    public void A_beaten_group_leaves_its_own_place_open()
    {
        Assert.Equal(2, GroupSlots.Open([3, 0, 1]));
        Assert.Equal(-1, GroupSlots.Open([0, 1, 2, 3, -1]));
        Assert.Equal(0, GroupSlots.Open([-1, -1]));
    }
}

/// <summary>The whole world's groups once loaded, over the imported game data.</summary>
[Trait("Needs", "ImportedData")]
public sealed class LoadedGroupSlotsTests
{
    [Fact]
    public void Every_group_read_from_the_database_has_its_places_size()
    {
        MobSpawnManager.InitializeAndSpawnAll();
        var groups = MobSpawnManager.PlacedGroups();
        Assert.True(groups.Count > 20_000);
        var wrong = groups.Where(g =>
        {
            var (least, most) = GroupSlots.Bounds(g.Slot, g.Incarnam);
            return g.Size < least || g.Size > most;
        }).ToList();
        // Rare members are never cut nor invented, so a handful may be off.
        Assert.True(wrong.Count * 200 < groups.Count, $"{wrong.Count} of {groups.Count}: {string.Join("; ", wrong.Take(8))}");
        Assert.True(groups.Where(g => g.Incarnam).Max(g => g.TopGrade) <= 2);
        Assert.Equal(4, groups.Where(g => !g.Incarnam).Max(g => g.TopGrade));
        Assert.All(groups.GroupBy(g => g.Map), map => Assert.Equal(map.Count(), map.Select(g => g.Slot).Distinct().Count()));
    }

    [Fact]
    public async Task A_map_of_Astrub_stands_with_its_four_and_a_beaten_one_comes_back_after_its_wait()
    {
        const long Map = 191106048;
        MobSpawnManager.InitializeAndSpawnAll();
        var standing = MobSpawnManager.GetMobsForMap(Map);
        Assert.Equal([0, 1, 2, 3], standing.Select(g => g.Slot).Order());

        MobSpawnManager.RemoveMobGroup(Map, standing.First(g => g.Slot == 3).MobId);
        var back = new TaskCompletionSource<MobSpawnManager.MobGroup>();
        MobSpawnManager.RespawnLater(Map, TimeSpan.FromMilliseconds(200), group => { back.SetResult(group); return Task.CompletedTask; });
        Assert.Equal(3, MobSpawnManager.GetMobsForMap(Map).Count);

        var newcomer = await back.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(3, newcomer.Slot);
        Assert.InRange(newcomer.Members.Count, 5, 8);
        Assert.Equal(4, MobSpawnManager.GetMobsForMap(Map).Count);
        Assert.Null(MobSpawnManager.RespawnOneGroup(Map));

        // The wanted, unique and rare ones drawn and taken out again never leave a group short.
        for (int i = 0; i < 400; i++)
        {
            var beaten = MobSpawnManager.GetMobsForMap(Map)[i % 4];
            MobSpawnManager.RemoveMobGroup(Map, beaten.MobId);
            var next = MobSpawnManager.RespawnOneGroup(Map);
            Assert.NotNull(next);
            Assert.Equal(beaten.Slot, next.Slot);
            var (least, most) = GroupSlots.Bounds(next.Slot, incarnam: false);
            Assert.InRange(next.Members.Count, least, most);
        }
    }
}
