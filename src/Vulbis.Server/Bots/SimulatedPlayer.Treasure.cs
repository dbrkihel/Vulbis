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
/// The day's treasure hunt: the quest from Dhain in the Malle aux trésors, a map out of the Anutrof
/// box beside him, the landmarks followed and flagged one by one, the digs, the fight against the
/// Treasure and the chest it leaves.
/// </summary>
internal sealed partial class SimulatedPlayer
{
    private const string TreasureGoal = "treasure";

    /// <summary>The hunting day of its last map, and whether that has been read yet.</summary>
    private (string Day, bool Known) _treasureDay;

    private IEnumerable<Intent> TreasureIntents(GameSession session)
    {
        if (PlayerbotOptions is not { EnableTreasureHunts: true, EnableQuests: true }
            || session.State.CharacterLevel < TreasureQuests.LowestLevel || _queuedSince != null) yield break;
        if (TreasureHunts.Get(_characterId, TreasureHunts.Classic) is { } hunt)
        {
            yield return Wants(PlayerbotActivity.Treasure, TreasureGoal, 0.56,
                $"is on a treasure hunt: stage {hunt.Checkpoint + 1} of {hunt.Stages}, landmark {Math.Min(hunt.Flags.Count + 1, hunt.Steps.Count)} of {hunt.Steps.Count}",
                stop => FollowTheMapAsync(session, hunt, stop));
            yield break;
        }
        var daily = TreasureQuests.OfQuest(TreasureQuests.Daily)!;
        if (HowMany(session, daily.Chest) > 0)
            yield return Wants(PlayerbotActivity.Treasure, TreasureGoal, 0.66, "opens the chest of its treasure hunt",
                stop => QuestUseAsync(session, new QuestPlan(daily.Quest, 0, QuestAction.Use, [], Item: daily.Chest), stop));
        else if (!HasHuntedToday())
            yield return Wants(PlayerbotActivity.Treasure, TreasureGoal, 0.44, "feels like the day's treasure hunt",
                stop => DrawAMapAsync(session, daily, stop));
    }

    /// <summary>Whether it has already drawn today's map. Read once: afterwards only it draws its own.</summary>
    private bool HasHuntedToday()
    {
        if (!_treasureDay.Known) _treasureDay = (TreasureQuests.HuntedOn(_characterId, TreasureQuests.Daily), true);
        return _treasureDay.Day == TreasureQuests.DayOf(DateTimeOffset.UtcNow);
    }

    /// <summary>To Dhain for the quest and, once it has it, to the box for a map.</summary>
    private async Task<bool> DrawAMapAsync(GameSession session, TreasureQuests.Kind kind, CancellationToken stop)
    {
        if (session.State.MapId != TreasureQuests.Room)
            return await GoToAsync(session, map => map == TreasureQuests.Room, stop, ManagedErrandSearchLimit);
        bool inHand;
        using (await session.EnterTurnAsync()) inHand = session.State.Quests?.Active(kind.Quest) == true;
        if (!inHand)
            return await PursueQuestAsync(session, new QuestPlan(kind.Quest, 0, QuestAction.Talk, [TreasureQuests.Room], Npc: TreasureQuests.Dhain), stop);

        int map;
        using (await session.EnterTurnAsync())
        using (SessionContext.Push(session))
            map = InteractiveRegistry.OnMap(TreasureQuests.Room).FirstOrDefault(i => i.Element.Id == TreasureQuests.Box) is { } box
                ? Handlers.TreasureHuntHandler.VisibleActions(box)?.FirstOrDefault(a => a.SkillNameId == kind.SkillName)?.SkillInstanceId ?? 0 : 0;
        if (map == 0) return false;
        await WalkNextToAsync(session, Interactives.ByElementId(TreasureQuests.Room, TreasureQuests.Box).Cell, stop);
        await UseInteractiveAsync(map, TreasureQuests.Box);
        await Task.Delay(_dice.Next(1500, 3000), stop);
        _treasureDay = default;
        bool drawn = TreasureHunts.Get(_characterId, TreasureHunts.Classic) != null;
        if (drawn) PlayerbotTally.Count("treasure hunts started");
        return drawn;
    }

    /// <summary>The next landmark flagged or, with all of the stage's flagged, the dig.</summary>
    private async Task<bool> FollowTheMapAsync(GameSession session, TreasureHunts.Hunt hunt, CancellationToken stop)
    {
        int next = hunt.Flags.FindIndex(f => f.State == TreasureHunts.FlagWrong);
        if (next < 0) next = hunt.Flags.Count;
        var world = TreasureHunts.World;
        long target = next < hunt.Steps.Count ? hunt.Steps[next].Target : hunt.Flags[^1].MapId;
        if (!world.SamePlace(session.State.MapId, target) && !await GoToAsync(session, map => world.SamePlace(map, target), stop, ManagedErrandSearchLimit))
            return session.State.IsInFight || await GiveTheHuntUpAsync();

        // A look around for the landmark before the click.
        await Task.Delay(_dice.Next(1000, 3500), stop);
        if (next < hunt.Steps.Count)
        {
            await SendAsync(new Game.TreasureHuntFlagRequest(Game.TreasureHuntType.Classic, next));
            await Task.Delay(600, stop);
            if (hunt.Flags.Count < hunt.Steps.Count || hunt.Flags.Any(f => f.State == TreasureHunts.FlagWrong)) return hunt.Flags.Count > next;
        }
        bool last = hunt.LastCheckpoint;
        if (last && !MayStartAutonomousFight()) return true;
        await SendAsync(new Game.TreasureHuntDigRequest(Game.TreasureHuntType.Classic));
        for (int waited = 0; waited < (last ? 50 : 10) && !session.State.IsInFight; waited++) await Task.Delay(100, stop);
        PlayerbotTally.Count(session.State.IsInFight ? "treasures dug up" : "treasure stages done");
        return true;
    }

    /// <summary>A landmark it finds no way to: the hunt is let go, as anybody stuck does.</summary>
    private async Task<bool> GiveTheHuntUpAsync()
    {
        await SendAsync(new Game.TreasureHuntGiveUpRequest(Game.TreasureHuntType.Classic));
        PlayerbotTally.Count("treasure hunts given up");
        return false;
    }
}
