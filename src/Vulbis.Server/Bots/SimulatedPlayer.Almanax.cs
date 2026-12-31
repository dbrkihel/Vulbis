using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Vulbis.Server.Handlers;
using Vulbis.Server.Managers;
using Vulbis.Server.Network;
using Vulbis.ServerMods;
using Vulbis.World.Quests;
using Game = Vulbis.Protocol.Game;

namespace Vulbis.Server.Bots;

/// <summary>
/// The Almanax, day after day: take the day's offering, find what the saint asks for, hand over
/// exactly that, pray at the altar, see the saint and come back for the reward.
/// </summary>
internal sealed partial class SimulatedPlayer
{
    private enum OfferingStage { Take, Bring, Pray, SeeTheSaint, GoBack }

    /// <summary>Whether today's offering is within its means: asked once in a while, not at every thought.</summary>
    private (int Quest, bool Within, DateTime Until) _offeringJudged;

    private IEnumerable<Intent> AlmanaxIntents(GameSession session)
    {
        if (PlayerbotOptions is not { EnableAlmanax: true, EnableQuests: true }) yield break;
        if (AlmanaxOfferingHandler.Current() is not { } offering || StageOf(offering) is not { } stage) yield break;
        string what = $"{Math.Max(1, offering.Bring.ItemCount)} x {NameOf(offering.Bring.ItemId)}";
        if (stage is OfferingStage.Take or OfferingStage.Bring && !WithinItsMeans(session, offering)) yield break;
        string goal = $"almanax:{offering.Quest}";
        Task<bool> Celebrate(CancellationToken stop) => CelebrateAsync(session, offering, stage, stop);
        yield return stage switch
        {
            OfferingStage.Take => Wants(PlayerbotActivity.Almanax, goal, 0.42, $"today's Almanax offering is {what}", Celebrate),
            OfferingStage.Bring => Wants(PlayerbotActivity.Almanax, goal, 0.50, $"gets {what} for today's offering", Celebrate),
            _ => Wants(PlayerbotActivity.Almanax, goal, 0.62, "has made the day's offering and finishes the rite", Celebrate),
        };
    }

    private static OfferingStage? StageOf(AlmanaxOfferingHandler.Offering offering)
    {
        if (Quests.Log?.Run(offering.Quest) is not { Finished: false } run)
            return Quests.MayTake(offering.Quest) ? OfferingStage.Take : null;
        bool Pending(QuestObjective? objective) => objective != null && !run.Done.Contains(objective.Id);
        return Pending(offering.Bring) ? OfferingStage.Bring : Pending(offering.Prayer) ? OfferingStage.Pray
            : Pending(offering.Saint) ? OfferingStage.SeeTheSaint : Pending(offering.Back) ? OfferingStage.GoBack : null;
    }

    private bool WithinItsMeans(GameSession session, AlmanaxOfferingHandler.Offering offering)
    {
        var now = DateTime.UtcNow;
        if (_offeringJudged.Quest == offering.Quest && _offeringJudged.Until > now) return _offeringJudged.Within;
        int missing = Math.Max(1, offering.Bring.ItemCount) - HowMany(session, offering.Bring.ItemId);
        bool within = missing <= 0 || SourceOf(session, offering.Bring.ItemId, missing) != null;
        _offeringJudged = (offering.Quest, within, now.AddMinutes(10));
        return within;
    }

    private async Task<bool> CelebrateAsync(GameSession session, AlmanaxOfferingHandler.Offering offering, OfferingStage stage, CancellationToken stop)
    {
        int item = offering.Bring.ItemId, count = Math.Max(1, offering.Bring.ItemCount);
        switch (stage)
        {
            case OfferingStage.Take:
                return await AskOntoralAsync(session, stop, AlmanaxOfferingHandler.ReadyToCelebrate,
                    AlmanaxOfferingHandler.SaintLinesOf(Almanax.Today()?.Saint ?? 0)?.Guess ?? 0, AlmanaxOfferingHandler.WillingToOffer);

            case OfferingStage.Bring:
                if (HowMany(session, item) < count) return await ProcureAsync(session, item, count, stop);
                // «Neither more nor less»: what is over has to go before he takes any.
                return await PartWithAsync(session, item, HowMany(session, item) - count, stop)
                    && await AskOntoralAsync(session, stop, AlmanaxOfferingHandler.HandTheOffering, AlmanaxOfferingHandler.GoAndPray);

            case OfferingStage.Pray:
                long room = AlmanaxTemple.RoomOf(Almanax.Clock());
                if (!await GoToAsync(session, map => map == room, stop, ManagedErrandSearchLimit)) return false;
                int altar = AlmanaxOfferingHandler.AltarOn(room);
                int prayer;
                using (await session.EnterTurnAsync())
                using (SessionContext.Push(session)) prayer = OfferedOn(session, room, altar);
                if (prayer == 0) return false;
                await WalkNextToAsync(session, Interactives.ByElementId(room, altar).Cell, stop);
                await UseInteractiveAsync(prayer, altar);
                await Task.Delay(_dice.Next(1500, 3000), stop);
                return true;

            case OfferingStage.SeeTheSaint:
                long where = AlmanaxTemple.RoomOf(Almanax.Clock());
                return await GoToAsync(session, map => map == where, stop, ManagedErrandSearchLimit)
                    && await ConverseAsync(session, offering.Saint!.NpcId, _ => 0, stop);

            default:
                bool rewarded = await AskOntoralAsync(session, stop, AlmanaxOfferingHandler.SpokeWithTheSpirit);
                if (rewarded) PlayerbotTally.Count("almanax offerings");
                return rewarded;
        }
    }

    /// <summary>Goes to the Almanax's guardian and says these things to him, in the order he offers them.</summary>
    private async Task<bool> AskOntoralAsync(GameSession session, CancellationToken stop, params long[] says)
    {
        var maps = QuestMapsForNpc(Almanax.Giver, 0);
        if (maps.Length == 0 || !await GoToAsync(session, maps.Contains, stop, ManagedErrandSearchLimit)) return false;
        bool said = false;
        await ConverseAsync(session, Almanax.Giver, offered =>
        {
            long reply = says.FirstOrDefault(line => line != 0 && offered.Contains(line));
            said |= reply != 0;
            return reply;
        }, stop);
        return said;
    }

    /// <summary>Talks to an NPC of its map, answering what <paramref name="answer"/> picks of what is offered until it picks nothing.</summary>
    private async Task<bool> ConverseAsync(GameSession session, int npcId, Func<IReadOnlyList<long>, long> answer, CancellationToken stop)
    {
        long map = session.State.MapId;
        Npcs.Spawn? npc;
        using (await session.EnterTurnAsync())
        using (SessionContext.Push(session))
            npc = Npcs.OnMap(map).FirstOrDefault(candidate => candidate.NpcId == npcId);
        if (npc == null) return false;
        await WalkUpToAsync(session, npc.Cell, stop);
        if (session.State.MapId != map || session.State.IsInFight) return false;
        await SendAsync(new Game.NpcGenericActionRequest(Npcs.Talk, map, checked((int)npc.ContextualId)));
        for (int turn = 0; turn < 8 && session.State.MapId == map; turn++)
        {
            await Task.Delay(_dice.Next(700, 1800), stop);
            if (session.State.OpenDialogueNpcId != npcId) break;
            long reply = answer(session.State.LastNpcReplies.ToArray());
            if (reply == 0) break;
            await SendAsync(new Game.NpcDialogReplyRequest(checked((int)reply)));
        }
        await Task.Delay(300, stop);
        if (session.State.OpenDialogueNpcId == npcId) await SendAsync(new Game.DialogLeaveRequest());
        return true;
    }

    /// <summary>Gets rid of so many of an item, as one does with what is in the way.</summary>
    private async Task<bool> PartWithAsync(GameSession session, int item, int quantity, CancellationToken stop)
    {
        int had = HowMany(session, item), left = quantity;
        foreach (var stack in Bag(session).Where(i => i.Template == item).ToArray())
        {
            if (left <= 0) break;
            int goes = Math.Min(left, stack.Quantity);
            await SendAsync(new Game.ObjectDeleteRequest(new(checked((int)stack.Uid), goes)));
            await Task.Delay(400, stop);
            left -= goes;
        }
        return HowMany(session, item) == had - Math.Max(0, quantity);
    }
}
