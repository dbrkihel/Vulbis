namespace Vulbis.Launcher;

/// <summary>Where Ankama's CDN keeps a client: the game, the branch of its releases, and the build of the version.</summary>
public sealed record CdnSource(string Game, string Release, string? Build = null);

/// <summary>
/// A version of the game the emulator is built for: the protocol its server speaks, the clients that speak it and
/// what the launcher does with them.
/// </summary>
/// <remarks>
/// The server is one code base compiled once per protocol (see docs/protocol-targets.md), so each version has an
/// executable of its own. What differs between them is written here as data; nothing else asks which one it is.
/// </remarks>
public sealed record GameVersion(string Key, string Protocol, IReadOnlyList<string> Clients, bool UsesClientMods)
{
    /// <summary>The version everything is written and played on.</summary>
    public static GameVersion Stable { get; } = new("stable", "3.6.10.10", ["3.6.10.11", "3.6.10.10"], UsesClientMods: true);

    // The build for 3.8.4.9 speaks that client's names; every other build still offers 3.8.2.5.
#if VULBIS_PROTOCOL_3_8_4_9
    private const string ExperimentalClient = "3.8.4.9";
#else
    private const string ExperimentalClient = "3.8.2.5";
#endif

    /// <summary>The newer client, still being tried. Its client is pointed at the emulator by its own settings, and its mods come in its own folder.</summary>
    public static GameVersion Experimental { get; } = new("experimental", ExperimentalClient, [ExperimentalClient], UsesClientMods: false)
    {
        FreeTravel = true,
        ZaapsFromAnywhere = true,
        FreeBank = true,
        PortalBonusOnlyForEliotropes = true,
        MarketModificationTax = 2f,
        TurnTimeReserve = true,
        SpellCounterEvents = true,
        SummonCountEvents = true,
        HarvestBonusEvent = true,
    };

    // Its TeleportRequest carries three teleporter types and which one is the source is not known (no client to
    // read), so a trip with no window open stays refused there.
    private static GameVersion November { get; } = new("november", "3.8.1.2", ["3.8.1.2"], UsesClientMods: false)
    {
        FreeTravel = true,
    };

    public CdnSource Cdn { get; init; } = new("dofus", "dofus3");

    /// <summary>What the folder of a downloaded client is called, before its number.</summary>
    public string FolderPrefix { get; init; } = "Cliente ";

    /// <summary>When its client came out, shown beside its number; empty for the current ones.</summary>
    public string ReleasedIn { get; init; } = "";

    /// <summary>Its number as the launcher shows it: «2.07 (August 2012)».</summary>
    public string Title => ReleasedIn.Length > 0 ? $"{Client} ({ReleasedIn})" : Client;

    /// <summary>
    /// Zaap, zaapi, kart, prism and anomaly trips cost nothing. From 3.8 the client has no price for them anywhere:
    /// no zaap price request or answer, no cost in the wire destination nor in the client's own destination model,
    /// and its autopilot dropped the price cache the 3.6 one kept.
    /// </summary>
    public bool FreeTravel { get; init; }

    /// <summary>
    /// A known zaap may be travelled to with no teleporter open: the 3.8.2.5 autopilot and world map send the
    /// TeleportRequest straight away, with the Unknown5 teleporter type as its source.
    /// </summary>
    public bool ZaapsFromAnywhere { get; init; }

    /// <summary>
    /// A spell's counter is told by an event of its own with where it stands: in the official fights of 3.8.4.9 only
    /// the row that opens it (4070) is an effect, and none of its 293 moves (4071, 4072) is (capture of 2026-12-30).
    /// </summary>
    public bool SpellCounterEvents { get; init; }

    /// <summary>
    /// How many summons a fighter has goes out before each one comes in and after each one falls: all 7 of the
    /// official fights of 3.8.4.9 (capture of 2026-12-30). Not read yet in the captures of the other clients.
    /// </summary>
    public bool SummonCountEvents { get; init; }

    /// <summary>
    /// What a resource's age adds to a harvest is told apart from the harvest: 9 and 1, 5 and 1, 11 and 1 in the three
    /// that gave more on the official 3.8.4.9 (captures of 2026-12-29 and 30).
    /// </summary>
    public bool HarvestBonusEvent { get; init; }

    /// <summary>
    /// The bank opens for nothing: the official 3.8.4.9 banker's greeting carries no fee, and the reply opens the
    /// bank with neither the message of the fee paid nor a change in the purse (capture of 2026-12-30).
    /// </summary>
    public bool FreeBank { get; init; }

    /// <summary>
    /// The percentage a listing pays when its price goes down, where it is not the one of the captures the
    /// marketplaces' data come from: 2 on the official 3.8.4.9 (its SellingConditions, capture of 2026-12-29), 1 before.
    /// </summary>
    public float? MarketModificationTax { get; init; }

    /// <summary>
    /// Only an Eliotrope's spells grow through the portals: «…» (the 3.8.4.9 client's own help, text 1183258).
    /// </summary>
    public bool PortalBonusOnlyForEliotropes { get; init; }

    /// <summary>
    /// Whether a character's turn is the same thirty seconds for everybody plus a reserve of their own, which every
    /// turn fills again, instead of an allowance that grows with the level, the AP and the MP. Measured on the 3.8.4.9
    /// official server (FightProtocol.SavedAfter).
    /// </summary>
    public bool TurnTimeReserve { get; init; }

    /// <summary>The ones the launcher offers, the usual one first.</summary>
    public static IReadOnlyList<GameVersion> Offered { get; } = [Experimental];

    /// <summary>The one this build speaks.</summary>
    public static GameVersion Compiled =>
#if VULBIS_PROTOCOL_DECEMBER
        Experimental;
#elif VULBIS_PROTOCOL_3_8_1_2
        November;
#else
        Stable;
#endif

    /// <summary>The client to download for it, the newest it supports.</summary>
    public string Client => Clients[0];

    /// <summary>The folder of its own that its server has inside the emulator's: «Experimental 3.8.2.5».</summary>
    public string Folder => char.ToUpperInvariant(Key[0]) + Key[1..] + " " + Client;

    /// <summary>The key of the launcher's preferences that says where its client is: each version has its own.</summary>
    public string ClientPreference => this == Stable ? "cliente" : "cliente-" + Client;

    public bool Supports(string? clientVersion) => clientVersion != null && Clients.Contains(clientVersion);

    /// <summary>The offered version with that key, or the usual one when it is none of them.</summary>
    public static GameVersion ByKey(string? key)
        => Offered.FirstOrDefault(v => v.Key.Equals(key?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? Stable;

    /// <summary>The offered version whose server speaks that protocol; null when none does.</summary>
    public static GameVersion? ByProtocol(string? protocol) => Offered.FirstOrDefault(v => v.Protocol == protocol);

    /// <summary>The offered version a client of that number belongs to; null when none does.</summary>
    public static GameVersion? ByClient(string? clientVersion) => Offered.FirstOrDefault(v => v.Supports(clientVersion));
}
