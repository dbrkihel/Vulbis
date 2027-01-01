using Vulbis.Protocol.Game;
using Vulbis.Protocol.Game.Wire;
using Vulbis.Server.Handlers;
using Vulbis.Server.Managers;
using Vulbis.Server.Network;
using Vulbis.World.Fights;
using Xunit;

namespace Vulbis.Server.Tests;

/// <summary>Rules of update 3.8, each with the figure its notes or its client give.</summary>
[Collection("Announcement companion rules")]
public sealed class OfficialRulesTests : IDisposable
{
    private readonly ServerSettings _previous = ServerSettings.Current;
    private static readonly DateTime Now = new(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);

    public OfficialRulesTests() { Reset(); ServerSettings.UseForTests(new ServerSettings()); }
    public void Dispose() { Reset(); ServerSettings.UseForTests(_previous); }
    private static void Reset() { Lobbies.Clear(); Matchmaking.Clear(); }

    private static Lobbies.Player Player(long id) => new(id, Lobbies.UidOf(id), "P" + id, 1, 200, 0, Now);
    private static Lobbies.Spec Search(string text = "") => new(1, 35, 4, false, [], [], 0, text);

    // ─── Recycling ──────────────────────────────────────────────────────

    [Fact]
    public async Task The_inventorys_recycling_goes_through_the_wire_and_is_refused_under_level_fifty()
    {
        var codec = new GameCodec();
        var sent = new List<GameFrame>();
        var session = new GameSession(codec, bytes => { sent.Add(codec.Decode(bytes)); return Task.CompletedTask; });
        session.BindAccount(99_100_001, 1);
        session.State.CharacterId = 99_100_002;
        session.State.CharacterLevel = Recycling.MinimumLevel - 1;
        session.EnterWorld();

        var request = codec.Encode(new(new RecycleObjectsRequest([new(1, 7)]), 41));
        Assert.Equal(GameEntryResult.Handled, await GameNodeProxy.DispatchPacketAsync(session, request,
            new GameEntryService(session, new GameEntryBackend()), () => throw new InvalidOperationException("Unexpected raw dispatcher")));

        var answer = Assert.Single(sent, frame => frame.Content is RecycleObjectsResponse);
        Assert.Equal(41, answer.Uid);
        Assert.IsType<RecycleObjectsCaseError>(((RecycleObjectsResponse)answer.Content).Result);
    }

    [Fact]
    public void Recycling_gives_eighty_from_the_bag_and_sixty_five_and_thirty_five_from_a_tax_collector()
    {
        Assert.Equal((80L, 0L), Recycling.Split(100, RecycleHandler.InventoryShare, 0, 1));
        Assert.Equal((65L, 35L), Recycling.Split(100, RecycleHandler.TaxCollectorPlayerShare, RecycleHandler.TaxCollectorAllianceShare, 1));
    }

    // ─── Breaking ───────────────────────────────────────────────────────

    [Theory]
    [InlineData(18)]
    [InlineData(121)]
    [InlineData(331)]
    [InlineData(332)]
    [InlineData(333)]
    public void Pets_petsmounts_and_mounts_do_not_go_into_the_crusher_but_the_chacha_does(int type)
    {
        Assert.False(Breaking.Breakable(type, 1, [new(118, 50, 0, 0)]));
        Assert.True(Breaking.Breakable(type, Breaking.Chacha, []));
    }

    // ─── Market ─────────────────────────────────────────────────────────

    [Fact]
    public void The_price_history_fills_the_day_the_month_and_the_year()
    {
        long At(double daysAgo) => new DateTimeOffset(Now.AddDays(-daysAgo)).ToUnixTimeSeconds();
        var history = MarketplaceHandler.PriceHistoryOf([(At(200), 1, 100), (At(20), 2, 400), (At(0.1), 1, 300)], Now);
        Assert.Equal([300L], history.HourlyHistory.Select(p => p.AveragePrice));
        Assert.Equal([200L, 300L], history.DailyHistory.Select(p => p.AveragePrice));
        Assert.Equal([100L, 200L, 300L], history.YearlyHistory.Select(p => p.AveragePrice));
    }

    // ─── Announcements ──────────────────────────────────────────────────

    [Fact]
    public void An_announcement_waits_twenty_minutes_for_its_owner()
    {
        var lobby = Lobbies.Create(Player(1), Search(), nowUtc: Now).Lobby!;
        Assert.Same(lobby, Lobbies.OwnerLeft(1, Now));
        Assert.Single(Lobbies.Board(_ => false, Now.AddMinutes(19)));
        Assert.Empty(Lobbies.Board(_ => false, Now.AddMinutes(20)));
        // Back in time: it stays. Gone again meanwhile: the first wait is not the one that counts.
        Assert.False(Lobbies.Lapse(lobby, Now, ownerOnline: true));
        Lobbies.OwnerLeft(1, Now.AddMinutes(15));
        Assert.False(Lobbies.Lapse(lobby, Now, ownerOnline: false));
        Assert.True(Lobbies.Lapse(lobby, Now.AddMinutes(15), ownerOnline: false));
        Assert.Null(Lobbies.OwnedBy(1));
    }

    [Fact]
    public void Announcements_keep_the_clients_limits()
    {
        Assert.Equal(LobbyWriteResult.InvalidDescription, Lobbies.Create(Player(1), Search(new('x', 201)), nowUtc: Now).Code);
        var first = Lobbies.Create(Player(1), Search(new('x', 200)), nowUtc: Now).Lobby!;
        Lobbies.Delete(1, first.Uid);
        Assert.Equal(LobbyWriteResult.PlayerDelayed, Lobbies.Create(Player(1), Search(), nowUtc: Now.AddSeconds(29)).Code);
        Assert.Equal(LobbyWriteResult.Success, Lobbies.Create(Player(1), Search(), nowUtc: Now.AddSeconds(30)).Code);

        for (long owner = 10; owner < 16; owner++)
        {
            var lobby = Lobbies.Create(Player(owner), Search(), nowUtc: Now).Lobby!;
            Assert.Equal(owner < 15 ? LobbyApplyResult.Pending : LobbyApplyResult.PlayerApplicationsFull, Lobbies.Apply(Player(99), lobby.Uid).Code);
        }
    }

    // ─── The dungeon search ─────────────────────────────────────────────

    [Fact]
    public void Leaving_a_search_group_costs_nothing_the_first_time_and_more_each_time()
    {
        Assert.Equal([0, 600, 3600, 3600], Enumerable.Range(0, 4).Select(_ => Matchmaking.Penalise(5, Now)));
        Assert.Equal(TimeSpan.FromHours(1), Matchmaking.BanLeft(5, Now));
        Assert.Equal(TimeSpan.Zero, Matchmaking.BanLeft(6, Now));
    }

    /// <summary>The client's own list: 10-40, 50-80, 90-120, 130-140, 150-160, 170-180, 190, 200, sent by place.</summary>
    [Theory]
    [InlineData(10, 0, 34285)]
    [InlineData(40, 0, 34285)]
    [InlineData(50, 1, 34287)]
    [InlineData(120, 2, 34289)]
    [InlineData(130, 3, 34290)]
    [InlineData(160, 4, 34291)]
    [InlineData(170, 5, 34292)]
    [InlineData(190, 6, 34293)]
    [InlineData(200, 7, 34294)]
    public void A_random_search_takes_the_dungeons_of_the_clients_choice_and_gives_its_chest(int level, int choice, int chest)
    {
        var dungeon = new DungeonManager.Dungeon { Id = 1, OptimalLevel = level };
        foreach (var slice in Enum.GetValues<DungeonMatchmakingLevelSlice>())
            Assert.Equal((int)slice == choice, MatchmakingHandler.MatchesRandomTier(dungeon, [slice]));
        Assert.Equal(chest, MercenaryRewards.Chest(level));
        Assert.Equal(0, MercenaryRewards.Chest(0));
    }

    [Theory]
    [InlineData("2026-11-30", false)]
    [InlineData("2026-12-01", true)]
    [InlineData("2027-01-06", true)]
    [InlineData("2027-01-07", false)]
    public void Kwismas_island_opens_on_the_published_days(string day, bool open)
        => Assert.Equal(open, SeasonalEvents.OnTheCalendar(SeasonalEvents.Kwismas, DateTime.Parse(day)));

    // ─── Fights ─────────────────────────────────────────────────────────

    [Theory]
    [InlineData(8070, 1, 50)]
    [InlineData(8078, 3, 100)]
    [InlineData(7376, 1, 100)]
    [InlineData(7371, 1, 100)]
    [InlineData(5836, 1, 100)]
    [InlineData(5831, 1, 0)]
    [InlineData(7370, 1, 0)]
    [InlineData(3112, 1, 0)] // a bomb strikes with the Rogue's own numbers
    public void Some_summons_strike_with_their_summoners_final_damage(int template, int cost, int share)
    {
        var owner = new Fighter { Id = 1 };
        owner.Otras[DamagePercentages.Spells] = 20;
        owner.Otras[DamagePercentages.Melee] = 10;
        var summon = new Fighter { Id = -1 };
        Summons.InheritFinalDamage(summon, Summons.FinalDamageShare(template, cost), owner);
        Assert.Equal((20 * share / 100, 10 * share / 100, 0),
            (summon.Otra(DamagePercentages.Spells), summon.Otra(DamagePercentages.Melee), summon.Otra(DamagePercentages.Ranged)));
    }

    [Fact]
    [Trait("Needs", "ImportedData")]
    public async Task A_new_wave_brings_back_whom_domi_reversi_turned()
    {
        var caster = new Fighter { Id = 8_300_000_001, CurrentHP = 1000, MaxHP = 1000, Level = 200, CellId = 300 };
        var enemy = new Fighter { Id = -1, IsMonster = true, CurrentHP = 1000, MaxHP = 1000, Level = 200, CellId = 301 };
        var fight = new FightInstance(8_300_000_101, 154010371);
        fight.AddPlayer(caster);
        fight.AddMonster(enemy);
        fight.StartFight();

        await FightHandler.CastAtAsync(null!, fight, caster, 31791, 1, 301);
        Assert.Equal(1, enemy.TurnsOnTheOtherSide);
        await FightHandler.DispararAsync(null!, fight, enemy, EffectEngine.AlLlegarUnaOleada);
        Assert.Equal(0, enemy.TurnsOnTheOtherSide);
    }
}
