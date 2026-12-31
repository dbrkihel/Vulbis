using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Vulbis.Server.Managers;
using Vulbis.Server.Network;
using Vulbis.ServerMods;
using Game = Vulbis.Protocol.Game;

namespace Vulbis.Server.Bots;

/// <summary>
/// What is too much for one: a bot that wants a dungeon, or has found a monster worth a group, calls
/// people of its guild and its level, says so on the recruitment channel for anybody who would come
/// along, waits for them at the meeting place, and leads them. A group that is too weak loses.
/// </summary>
internal sealed partial class SimulatedPlayer
{
    /// <summary>Somewhere it leads a group. Only the leader's own loop changes it.</summary>
    internal abstract record Outing(DateTime Since)
    {
        /// <summary>The map where the group meets.</summary>
        internal abstract long Meeting { get; }
        internal abstract string NameIn(string language);
        internal string Name => NameIn(ClientTexts.ServerLanguage);
        internal abstract int Level { get; }
        internal int Defeats { get; init; }

        /// <summary>Whether it is still time to join.</summary>
        internal abstract bool Gathering { get; }
    }

    /// <summary>A dungeon it leads a group through, room by room to the boss.</summary>
    internal sealed record Expedition(DungeonManager.Dungeon Dungeon, DateTime Since) : Outing(Since)
    {
        internal override long Meeting => Dungeon.EntranceMapId;
        internal override string NameIn(string language) => ClientTexts.Translate(Dungeon.Name, language);
        internal override int Level => Dungeon.OptimalLevel;
        internal override bool Gathering => Room == 0;

        /// <summary>The room it was last seen in, since when, and since when it is outside again; the default before it goes in.</summary>
        internal long Room { get; init; }
        internal DateTime RoomSince { get; init; }
        internal DateTime OutSince { get; init; }

        /// <summary>The furthest it got, counting from one.</summary>
        internal int Furthest { get; init; }

        /// <summary>
        /// Whether the group that is out again has beaten the dungeon, or null while the end of the
        /// last room's fight is still to be heard: one is outside a moment before it is told.
        /// </summary>
        internal bool? Beaten((long Map, bool Won, DateTime At) lastFight, DateTime now)
            => lastFight.Map == Room && lastFight.At >= RoomSince ? lastFight.Won && Room == Dungeon.LastRoom
                : now - OutSince > NewsTakes ? false : null;
    }

    private const int CompanySize = 4, SmallestCompany = 3, DefeatsEndured = 2;
    private static readonly TimeSpan GatheringTakes = TimeSpan.FromMinutes(8), OutingTakes = TimeSpan.FromMinutes(60),
        BetweenOutings = TimeSpan.FromMinutes(40), OutOfReachFor = TimeSpan.FromHours(2), RecruitingTakes = TimeSpan.FromMinutes(3),
        LaggardsTake = TimeSpan.FromMinutes(2), LongingTakes = TimeSpan.FromMinutes(90);
    private const int AnswersTakeSeconds = 12;
    private static readonly TimeSpan NewsTakes = TimeSpan.FromSeconds(10);

    private Outing? _outing;
    private DateTime _nextOuting = DateTime.UtcNow.AddMinutes(Random.Shared.Next(3, 20));

    /// <summary>When its last outing ended: the longer ago, the more it feels like another.</summary>
    private DateTime _lastOuting = DateTime.UtcNow - LongingTakes * Random.Shared.NextDouble();

    private DateTime _nextRecruiting;
    private (DungeonManager.Dungeon? Dungeon, int Level, DateTime Until) _dungeonInMind;

    /// <summary>Dungeons whose door it found no way to, and until when it does not think of them.</summary>
    private readonly Dictionary<int, DateTime> _dungeonsOutOfReach = new();

    internal bool LeadsAnOuting => Volatile.Read(ref _outing) != null;

    /// <summary>The map where the group it leads meets; zero when it leads none.</summary>
    private long OutingMeeting => Volatile.Read(ref _outing)?.Meeting ?? 0;

    /// <summary>How much an outing matters that a quest in hand waits for: more than taking one quest more, less than finishing what it is at.</summary>
    private const double AskedByAQuest = 0.85;

    /// <summary>Who is kept free for the dungeon searches of people goes about its life, but calls no group of its own.</summary>
    private bool MayGoOut => PlayerbotOptions?.EnableExpeditions == true && DateTime.UtcNow >= _nextOuting && _queuedSince == null
        && !PlayerbotDungeonReserve.IsStandby(_characterId);

    private void ForgetOutingNobodyJoined(DateTime now)
    {
        if (_outing is { } plan && now - plan.Since > TimeSpan.FromMinutes(1)) _outing = null;
    }

    private IEnumerable<Intent> ExpeditionIntents(GameSession session)
    {
        if (!MayGoOut || DungeonInMind(session) is not { } dungeon) yield break;
        bool forQuest = dungeon.Id == _dungeonWanted;
        double longing = Math.Clamp((DateTime.UtcNow - _lastOuting) / LongingTakes, 0, 1);
        yield return Wants(PlayerbotActivity.Dungeon, $"dungeon:{dungeon.Id}", forQuest ? AskedByAQuest : 0.36 + 0.18 * longing,
            forQuest ? $"a quest of its waits inside {dungeon.ShownName}: looks for a group" : $"feels ready for {dungeon.ShownName} with a group",
            stop => CallExpeditionAsync(session, dungeon, stop));
    }

    /// <summary>The dungeon it would do next: the one a quest waits in, or one of those that suit its level.</summary>
    private DungeonManager.Dungeon? DungeonInMind(GameSession session)
    {
        int level = session.State.CharacterLevel;
        var now = DateTime.UtcNow;
        bool InReach(DungeonManager.Dungeon d) => !_dungeonsOutOfReach.TryGetValue(d.Id, out var until) || until <= now;
        if (_dungeonWanted != 0 && DungeonManager.Get(_dungeonWanted) is { } wanted && Suits(wanted, level) && InReach(wanted)) return wanted;
        if (_dungeonInMind.Level == level && _dungeonInMind.Until > now) return _dungeonInMind.Dungeon;
        var fitting = DungeonManager.All.Values.Where(d => Suits(d, level) && d.OptimalLevel >= level - 25 && InReach(d)).ToArray();
        var chosen = fitting.Length == 0 ? null : fitting[_dice.Next(fitting.Length)];
        _dungeonInMind = (chosen, level, now.AddMinutes(30));
        return chosen;

        // A door it can walk to, a key it can use, and monsters four of its level can beat.
        static bool Suits(DungeonManager.Dungeon d, int level)
            => d.Rooms.Count > 1 && d.EntranceMapId != 0 && !DungeonManager.IsRoom(d.EntranceMapId) && d.Required.Count > 0
                && d.OptimalLevel > 0 && Math.Max(d.MinLevel, d.OptimalLevel - 5) <= level && !Expeditions.IsExpedition(d.Id);
    }

    /// <summary>Makes sure of the way and gets its key, then calls the others together.</summary>
    private async Task<bool> CallExpeditionAsync(GameSession session, DungeonManager.Dungeon dungeon, CancellationToken stop)
    {
        if (RouteTo(session, map => map == dungeon.EntranceMapId, ManagedErrandSearchLimit) == null)
        {
            _dungeonsOutOfReach[dungeon.Id] = DateTime.UtcNow + OutOfReachFor;
            _dungeonInMind = default;
            return false;
        }
        if (!HasDungeonAdmission(dungeon) && !await GetKeyAsync(session, dungeon, stop)) return false;
        return await CallCompanyAsync(session, new Expedition(dungeon, DateTime.UtcNow),
            CompanyFor(session, dungeon.MinLevel, b => b.HasDungeonAdmission(dungeon), b => b.CouldGetKey(dungeon)), stop);
    }

    /// <summary>Calls these together for an outing it leads. False, leaving it for later, when too few would come.</summary>
    private async Task<bool> CallCompanyAsync(GameSession session, Outing outing, IReadOnlyList<SimulatedPlayer> company, CancellationToken stop)
    {
        if (company.Count + 1 < SmallestCompany)
        {
            _nextOuting = DateTime.UtcNow.AddMinutes(10);
            return false;
        }
        Volatile.Write(ref _outing, outing);
        foreach (var companion in company)
        {
            await InviteAsync(companion.Session!.State.CharacterName);
            await Task.Delay(_dice.Next(600, 1500), stop);
        }
        SimulatedPlayers.Journal($"{session.State.CharacterName} (level {session.State.CharacterLevel}) calls {company.Count} for {outing.Name}: " +
                                 string.Join(", ", company.Select(c => $"{c.Session?.State.CharacterName} ({c.PartyLevel})")) + ".");
        PlayerbotTally.Count("expeditions called");
        // They take a moment to answer; with nobody willing, it leaves the idea for another time.
        for (int waited = 0; waited < AnswersTakeSeconds && !HasPartyCommitment; waited++) await Task.Delay(1000, stop);
        if (HasPartyCommitment) return true;
        Volatile.Write(ref _outing, null);
        _nextOuting = DateTime.UtcNow.AddMinutes(10);
        return false;
    }

    private Task InviteAsync(string name)
        => SendAsync(new Game.PartyInvitationRequest(new(new Game.PlayerSearchCaseSearchByCharacterName(new(name))), Game.PartyType.Classical));

    /// <summary>One step towards its own way in.</summary>
    private async Task<bool> GetKeyAsync(GameSession session, DungeonManager.Dungeon dungeon, CancellationToken stop)
    {
        var key = dungeon.Required.OrderBy(r => r.Count).First();
        return await ProcureAsync(session, key.Item, Math.Max(1, key.Count), stop);
    }

    /// <summary>
    /// Who to call: free, of about its level and <paramref name="admitted"/> there -- or who
    /// <paramref name="could"/> be --, its own guild before the others, and the classes that make a group.
    /// </summary>
    private IReadOnlyList<SimulatedPlayer> CompanyFor(GameSession session, int lowest, Func<SimulatedPlayer, bool> admitted, Func<SimulatedPlayer, bool> could)
    {
        int level = session.State.CharacterLevel;
        long guild = GuildStore.GuildOf(_characterId)?.Id ?? 0;
        var free = SimulatedPlayers.ManagedBotsSnapshot()
            .Where(b => b != this && b.CanReserveForDungeon && !PlayerbotDungeonReserve.IsStandby(b.CharacterId)
                && b.PartyLevel >= Math.Max(lowest, level - 15) && PlayerbotPartyRules.CanAcceptInvitation(b.PartyLevel, level))
            .Select(b => (Bot: b, Admitted: admitted(b), Mate: guild != 0 && GuildStore.GuildOf(b.CharacterId)?.Id == guild))
            .Where(b => b.Admitted || could(b.Bot))
            .OrderByDescending(b => b.Mate).ThenByDescending(b => b.Admitted).ThenBy(b => Math.Abs(b.Bot.PartyLevel - level))
            .Take(24).Select(b => b.Bot);
        return PlayerbotPartyComposition.Select(free, new[] { PartyBreed }, CompanySize - 1, b => b.PartyBreed);
    }

    /// <summary>Whether a key of the dungeon is for sale within its means.</summary>
    private bool CouldGetKey(DungeonManager.Dungeon dungeon)
        => Session is { } session && dungeon.Required.Any(key => HouseFor(key.Item) is > 0 and var house
            && CheapestOffer(house, key.Item, 1, Spendable(session) / Math.Max(1, key.Count)) != null);

    // ─── Leading ─────────────────────────────────────────────────────────

    /// <summary>One step of the leader's: wait for the others, go to the meeting place, and do what they came for.</summary>
    private async Task LeadOutingAsync(GameSession session, Parties.Party party, IReadOnlyCollection<long> members, CancellationToken stop)
    {
        var plan = _outing!;
        var now = DateTime.UtcNow;
        bool goneOn = plan switch
        {
            Expedition expedition => await GoOnInsideAsync(session, party, expedition, members, stop),
            Quarry quarry => await SettleQuarryAsync(session, party, quarry, stop),
            _ => false,
        };
        if (goneOn) return;
        if (now - plan.Since > OutingTakes || plan.Defeats >= DefeatsEndured || members.Count < SmallestCompany && now - plan.Since > GatheringTakes)
        {
            await EndOutingAsync(session, party, plan.Defeats >= DefeatsEndured ? "gave up after losing" : "ran out of time", stop);
            return;
        }
        if (!party.AutoFollowEnabled) await SendAsync(new Game.PartyFollowLeaderEnableRequest(true));
        await RecruitAsync(session, plan, members.Count);
        if (session.State.MapId != plan.Meeting)
        {
            PartyActivity = $"Leading the group to {plan.Name}";
            if (!await GoToAsync(session, m => m == plan.Meeting, stop, ManagedErrandSearchLimit) && !session.State.IsInFight)
                await EndOutingAsync(session, party, "found no way there", stop);
            return;
        }
        // At the meeting place until everybody who said yes is there, or long enough has gone by.
        PartyActivity = $"Waiting for the group: {plan.Name}";
        bool waited = now - plan.Since > GatheringTakes;
        if (!waited && (!Together(session, members) || Recruiting.HasReaders() && now - plan.Since < RecruitingTakes)) return;
        if (plan is Expedition { Dungeon: var dungeon }) await EnterPartyDungeonAsync(session, dungeon, stop);
        else if (plan is Quarry found) await StrikeAsync(session, party, found, stop);
    }

    /// <summary>Whether all of the group are with it and none is fighting.</summary>
    private bool Together(GameSession session, IEnumerable<long> members)
        => members.Where(id => id != _characterId).Select(SessionRegistry.FindByCharacter).OfType<GameSession>()
            .All(o => o.State.MapId == session.State.MapId && !o.State.IsInFight);

    /// <summary>The part of an expedition past the door, and what comes of it. False while it has not gone in.</summary>
    private async Task<bool> GoOnInsideAsync(GameSession session, Parties.Party party, Expedition plan, IReadOnlyCollection<long> members, CancellationToken stop)
    {
        var dungeon = plan.Dungeon;
        var now = DateTime.UtcNow;
        long map = session.State.MapId;
        if (!dungeon.Rooms.Contains(map))
        {
            if (plan.Room == 0) return false;
            // Out again: past the boss, or thrown out by a defeat, after which it tries once more.
            if (plan.OutSince == default) _outing = plan = plan with { OutSince = now };
            if (plan.Beaten(_lastFight, now) is not { } beaten) return true;
            if (beaten) await EndOutingAsync(session, party, "done", stop);
            else _outing = plan with { Room = 0, RoomSince = default, OutSince = default, Defeats = plan.Defeats + 1 };
            return true;
        }
        int room = dungeon.Rooms.IndexOf(map) + 1;
        if (plan.Room != map) _outing = plan = plan with { Room = map, RoomSince = now, OutSince = default, Furthest = Math.Max(plan.Furthest, room) };
        PartyActivity = $"Room {room} of {dungeon.Rooms.Count} of {dungeon.ShownName}";
        // Somebody who does not come in is waited for a while, not for ever.
        if (!Together(session, members) && now - plan.RoomSince < LaggardsTake || await CatchBreathAsync(session, stop)) return true;
        MobSpawnManager.MobGroup? guard;
        using (await session.EnterTurnAsync())
        using (SessionContext.Push(session))
            guard = MobSpawnManager.GetMobsForMap(map).FirstOrDefault(g => g.Members.Count > 0 && MobSpawnManager.SeenBy(session, g, map));
        if (guard != null) await AttackAsync(session, guard, stop);
        else if (now - plan.RoomSince > OutingTakes / 4) await EndOutingAsync(session, party, "got stuck in an empty room", stop);
        return true;
    }

    private async Task EndOutingAsync(GameSession session, Parties.Party party, string how, CancellationToken stop)
    {
        var plan = Interlocked.Exchange(ref _outing, null);
        if (plan == null) return;
        bool done = how == "done";
        var now = DateTime.UtcNow;
        _lastOuting = now;
        _nextOuting = now + BetweenOutings * (0.7 + _dice.NextDouble());
        string got = "";
        if (plan is Expedition expedition)
        {
            if (done && expedition.Dungeon.Id == _dungeonWanted) _dungeonWanted = 0;
            got = $", room {expedition.Furthest} of {expedition.Dungeon.Rooms.Count}, {expedition.Defeats} defeat(s)";
            PlayerbotTally.Count(done ? "dungeons finished" : plan.Defeats > 0 ? "dungeons lost" : "dungeons given up");
        }
        else PlayerbotTally.Count(done ? "quarries beaten" : "quarries given up");
        SimulatedPlayers.Journal($"{session.State.CharacterName}'s group at {plan.Name}: {how} after {(now - plan.Since).TotalMinutes:0} minute(s){got}.");
        await Task.Delay(_dice.Next(2000, 6000), stop);
        await SendAsync(new Game.PartyLeaveRequest(party.Id));
    }

    // ─── Recruiting ──────────────────────────────────────────────────────

    /// <summary>What it speaks, always the same: the population mixes Portuguese and English.</summary>
    private string MyLanguage => PlayerbotCharacter.LanguageOf(_number);

    /// <summary>A line on the recruitment channel while there is room, for the people who read it.</summary>
    private async Task RecruitAsync(GameSession session, Outing plan, int members)
    {
        var now = DateTime.UtcNow;
        if (PlayerbotOptions?.EnableChat != true || !plan.Gathering || members >= Parties.MaxMembers || now < _nextRecruiting) return;
        if (!Recruiting.HasReaders() || !Recruiting.MaySpeak(now)) return;
        _nextRecruiting = now + Handlers.ChatChannels.RestrictedDelay + TimeSpan.FromSeconds(_dice.Next(5, 40));
        var call = new Recruiting.Call(plan.NameIn(MyLanguage), plan.Level, plan.Meeting, plan is Quarry, members, Parties.MaxMembers);
        await SendAsync(new Game.ChatChannelMessageRequest(Recruiting.Line(call, MyLanguage, _dice.Next()), Game.ChatChannel.Recruitment));
        PlayerbotTally.Count("recruiting lines");
    }

    /// <summary>Somebody writes to it: while it gathers a group, whoever does wants to come.</summary>
    private async Task AnswerVolunteerAsync(GameSession who)
    {
        try
        {
            await Task.Delay(_dice.Next(1500, 4000));
            if (_closed || Volatile.Read(ref _outing) is not { } plan) return;
            var party = Parties.Of(_characterId);
            var answer = !plan.Gathering ? Recruiting.Answer.Started
                : Parties.IsInParty(who.CharacterId) ? Recruiting.Answer.HasGroup
                : party != null && Parties.MembersOf(party).Count >= Parties.MaxMembers ? Recruiting.Answer.Full : Recruiting.Answer.Invited;
            if (answer == Recruiting.Answer.Invited) await InviteAsync(who.State.CharacterName);
            _lastWhisper = Recruiting.Reply(answer, who.State.CharacterName, MyLanguage);
            await SendAsync(new Game.ChatPrivateMessageRequest(_lastWhisper, null,
                new Game.ChatPrivateMessageRequestCaseName(who.State.CharacterName)));
        }
        catch (Exception ex) { SimulatedPlayers.Journal($"{_name}'s answer to a volunteer: {ex.Message}"); }
        finally { Interlocked.Exchange(ref _chatAnswerPending, 0); }
    }
}
