namespace Vulbis.ServerMods;

/// <summary>Optional autonomous population. The host remains authoritative for every game action.</summary>
public interface IPlayerbotsWorld
{
    IDisposable StartPopulation(PlayerbotPopulationOptions options, IPlayerbotDirector director);
    void UpdatePopulation(PlayerbotPopulationOptions options);
    PlayerbotPopulationStatus ReadStatus(int maximumDetails = 30);
    bool IsAdministrator(long accountId);
}

/// <summary>The package chooses intentions; native sessions execute them with ordinary game rules.</summary>
public interface IPlayerbotDirector
{
    PlayerbotDecision Decide(PlayerbotObservation observation);
    void Observe(PlayerbotOutcome outcome);
}

public enum PlayerbotActivity
{
    Rest, Explore, Quest, Gather, Equipment, Monsters, Duel, Koliseum, Social, Group,
    Craft, Smith, Almanax, Dungeon, Breeding,
    /// <summary>A rare monster it calls people together for.</summary>
    Quarry,
    Treasure
}

/// <summary>Something a character has a reason to do now, read off its own situation by the host.</summary>
/// <param name="Goal">What it is after, the same from one observation to the next ("quest:1234"), so that it can be stuck to.</param>
/// <param name="Need">How much it matters, from 0 (an idle fancy) to 1 (nothing matters more).</param>
/// <param name="Motive">Why, in words: what the status and the journal show.</param>
public sealed record PlayerbotDesire(PlayerbotActivity Activity, string Goal, double Need, string Motive);

/// <summary>A part of the population born between two levels: <paramref name="Share"/> parts out of the sum of all shares.</summary>
/// <param name="Kamas">The usual savings of the tier's highest level: an experienced character has some.</param>
public sealed record PlayerbotLevelTier(int Share, int Minimum, int Maximum, long Kamas = 0);

public sealed record PlayerbotPopulationOptions
{
    public const int MaximumPopulation = 10_000;
    /// <summary>The most that may be allowed at something, or fighting on their own, at a time.</summary>
    public const int MaximumActivities = 2_048, MaximumFights = 1_024;
    /// <summary>The most that are in the world at a time.</summary>
    public int Population { get; init; } = 700;
    /// <summary>How many are in at the quietest hour of the day; 0 for as many at any hour.</summary>
    public int QuietPopulation { get; init; }
    /// <summary>How many characters take turns to be in the world; 0 for half as many again as fit when the hour counts, and otherwise as many.</summary>
    public int Roster { get; init; }
    /// <summary>The time zone whose evening is the busiest hour.</summary>
    public string TimeZone { get; init; } = "America/Sao_Paulo";
    /// <summary>The characters there are from the beginning. Who comes after them starts from nothing.</summary>
    public int Founders => Roster > 0 ? Roster : QuietPopulation > 0 ? Math.Min(MaximumPopulation, Population * 3 / 2) : Population;
    public int DecisionsPerSecond { get; init; } = 24;
    public int ConcurrentActivities { get; init; } = 32;
    public int AutonomousFights { get; init; } = 16;
    public int SpawnIntervalMilliseconds { get; init; } = 500;
    public int MinimumThinkMilliseconds { get; init; } = 5_000;
    public int DistantThinkMilliseconds { get; init; } = 30_000;
    public int DungeonReservePercent { get; init; } = 20;
    public int DungeonResponseSeconds { get; init; } = 10;
    // An invitation from level 100 accepts at 104 and is refused at 105.
    public int MaximumLevelAdvantage => 4;
    public int InitialMinimumLevel { get; init; } = 1;
    public int InitialMaximumLevel { get; init; } = 200;
    /// <summary>When any, they take the place of the two initial levels above.</summary>
    public IReadOnlyList<PlayerbotLevelTier> LevelTiers { get; init; } = [];

    /// <summary>The level a bot is born at, always the same for its number and spread over its tier.</summary>
    public int InitialLevelOf(int number)
    {
        if (number > Founders && LevelTiers.Count > 0) return 1;
        int index = Math.Max(0, number - 1);
        if (TierOf(number) is not { } place) return InitialMinimumLevel + index % (InitialMaximumLevel - InitialMinimumLevel + 1);
        return place.Tier.Minimum + (int)(place.Rank * 37 % (place.Tier.Maximum - place.Tier.Minimum + 1));
    }

    /// <summary>
    /// The savings a bot is born with: what its tier gives its highest level, less for the levels
    /// below it, and from a half to one and a half times that, for some save and others spend.
    /// </summary>
    public long InitialKamasOf(int number)
    {
        if (number > Founders || TierOf(number) is not { Tier.Kamas: > 0 } place) return 0;
        double level = InitialLevelOf(number) / (double)place.Tier.Maximum, thrift = 0.5 + place.Rank * 61 % 101 / 100.0;
        return Math.Max(1, (long)(place.Tier.Kamas * level * level * thrift));
    }

    /// <summary>The tier of a bot and its rank within it, or null without tiers.</summary>
    private (PlayerbotLevelTier Tier, long Rank)? TierOf(int number)
    {
        int index = Math.Max(0, number - 1), parts = LevelTiers.Sum(t => t.Share);
        if (parts <= 0) return null;
        int part = index % parts;
        foreach (var tier in LevelTiers)
        {
            if (part < tier.Share) return (tier, index / parts * (long)tier.Share + part);
            part -= tier.Share;
        }
        return null;
    }

    /// <summary>Why the tiers cannot be used, or null.</summary>
    public string? LevelTiersError()
        => LevelTiers is null ? "LevelTiers must be a list."
            : LevelTiers.Count > 10 || LevelTiers.Any(t => t is null || t.Share is < 1 or > 1_000
                || t.Kamas is < 0 or > 1_000_000_000 || t.Minimum is < 1 or > 200 || t.Maximum < t.Minimum || t.Maximum > 200)
                ? "Each of at most 10 level tiers needs Share 1-1000 and 1 <= Minimum <= Maximum <= 200." : null;

    public bool SpawnInAstrub { get; init; } = true;
    public bool EnableQuests { get; init; } = true;
    // Keep upstream's economy OFF by default to avoid unintentional kama injection.
    // The existing PTS explicitly enables economy, with strict market budgets.
    public bool EnableEconomy { get; init; }
    public bool EnableStarterEquipment { get; init; } = true;
    public bool EnableGuilds { get; init; } = true;
    public bool EnableDuels { get; init; } = true;
    public bool EnableKoliseum { get; init; } = true;
    public bool EnableGathering { get; init; } = true;
    /// <summary>Levelling the professions at the benches with what was gathered, looted or bought.</summary>
    public bool EnableCrafting { get; init; } = true;
    /// <summary>Breaking gear into runes and maging items with them.</summary>
    public bool EnableSmithmagic { get; init; } = true;
    /// <summary>Companions of a human read the fight's challenges and play so as to keep them.</summary>
    public bool FollowChallenges { get; init; } = true;
    public bool EnableWorldTravel { get; init; } = true;
    public bool EnableDungeonReserve { get; init; } = true;
    /// <summary>Bots gather parties of their own for the dungeons they have a reason to go to.</summary>
    public bool EnableExpeditions { get; init; } = true;
    /// <summary>The day's Almanax offering, for those who keep it up.</summary>
    public bool EnableAlmanax { get; init; } = true;
    /// <summary>The breeders catch, raise and mate rides in the paddocks.</summary>
    public bool EnableBreeding { get; init; } = true;
    /// <summary>The day's treasure hunt, map in hand, from level 20.</summary>
    public bool EnableTreasureHunts { get; init; } = true;
    public bool EnableChat { get; init; }
    /// <summary>Writes each change of mind of every bot, and its reason, to logs/playerbots_diary.log.</summary>
    public bool KeepDiary { get; init; }
    public int MarketBudgetPercent { get; init; } = 25;
    public int MaxSalesPerVisit { get; init; } = 3;
    public int MarketVisitMinutes { get; init; } = 30;
    public int MarketActionsPerMinute { get; init; } = 90;
    public int SocialCooldownMinutes { get; init; } = 15;
}

public readonly record struct PlayerbotObservation(
    int Number, long CharacterId, int Level, long MapId, long Kamas,
    bool NearHuman, bool GroupCommitted, bool QueuedForKoliseum, DateTime UtcNow,
    IReadOnlyList<PlayerbotDesire>? Desires = null);

public readonly record struct PlayerbotDecision(PlayerbotActivity Activity, int ThinkMilliseconds, string Reason, string Goal = "");

public readonly record struct PlayerbotOutcome(
    int Number, PlayerbotActivity Activity, bool Succeeded, DateTime UtcNow, string Detail, string Goal = "");

public sealed record PlayerbotPopulationStatus(
    bool Running, int TargetPopulation, int Connected, int InWorld, int InCombat,
    int WithPlayers, int BusyActivities, long Decisions, long DeferredDecisions,
    long FailedActivities, double LastDecisionMilliseconds,
    IReadOnlyList<PlayerbotStatus> Bots);

public sealed record PlayerbotStatus(
    int Number, long CharacterId, string Name, int Level, long MapId,
    string Activity, string Reason, string QuestGoal, int QuestObjectives,
    bool InCombat, bool GroupCommitted);
