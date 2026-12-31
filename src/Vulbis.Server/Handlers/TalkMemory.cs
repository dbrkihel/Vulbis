using System;
using System.Collections.Generic;
using System.Linq;
using Vulbis.Server.Managers;
using Vulbis.Server.Network;
using Vulbis.World.Content;

namespace Vulbis.Server.Handlers
{
    /// <summary>
    /// Where a talk was left. A reply that can be said only once -- it did its objective, started its
    /// quest -- may lead to the line that hands over an item, a fight or a passage. Closing the window
    /// between the two, or losing the connection there, must not lose what was still to come: the line
    /// is kept with the character, and the NPC goes on from it the next time.
    /// </summary>
    /// <remarks>
    /// <see cref="DialogueResume"/> finds the way back to objectives and quests by saying the spent
    /// replies again. It cannot do so with a gift, which nothing marks as given: it would hand it over
    /// each time. The kept line goes as soon as its reply is said, so what it gives is given once.
    /// </remarks>
    internal static class TalkMemory
    {
        /// <summary>The talk going on: who it began with, and the replies said in it that did something.</summary>
        internal sealed class Talk
        {
            public int Npc;
            public long Map;
            public bool Resumed;
            /// <summary>The other line whose replies are on screen with those of the one shown.</summary>
            public long Beside;
            public readonly List<(DialogueChoice Choice, int Npc)> Did = new();
        }

        /// <summary>The line to go on from, and whose; or, when the story has moved on, only its replies.</summary>
        internal readonly record struct Kept(int Speaker, DialogueLine Line, bool GoesOn);

        /// <summary>A talk begins; what is left of the one this character closed half way with this NPC, if the greeting does not lead there.</summary>
        public static Kept? Begin(GameSession session, NpcDialogue tree, DialogueLine? greeting, int npcId, long mapId)
        {
            session.State.Talk = new Talk { Npc = npcId, Map = mapId };
            if (session.State.Quests == null || greeting == null || SessionRegistry.IsManagedSocket(session)
                || NpcSulks.Sulking(session.CharacterId, npcId)) return null;
            if (DatabaseManager.TalkLeftAt(session.CharacterId, npcId, mapId) is not { } left) return null;
            if (NpcDialogues.For(left.Speaker, mapId) is not { } spoken || spoken.Line(left.Line) is not { } line) return null;

            var ahead = DialogueResume.Ahead(tree, greeting, npcId).ToList();
            var covered = ahead
                .Concat(DialogueResume.SaidAgain(tree, greeting, npcId).SelectMany(again => DialogueResume.Beyond(tree, npcId, again)))
                .Select(one => (one.Npc, one.Choice.Reply)).ToHashSet();
            bool fights = covered.Any(one => NpcFights.For(one.Npc, mapId, one.Reply) != null);
            bool Missing((DialogueChoice Choice, int Npc) one)
                => !(fights && NpcFights.For(one.Npc, mapId, one.Choice.Reply) != null) && !covered.Contains((one.Npc, one.Choice.Reply)) && Does(session, one.Choice, one.Npc, mapId);
            // Nothing now: what it holds may wait for something else, so it is kept, and he greets as usual.
            if (!DialogueResume.Ahead(spoken, line, left.Speaker).Any(Missing)) return null;

            // He would greet as he would have then, with nothing to offer: the talk goes on where it was.
            // Greeting otherwise, or with a way back of his own, he has something new to say, and what was left is offered beside it.
            session.State.Talk.Npc = left.Npc;
            bool goesOn = left.Speaker != npcId || (greeting.Message == left.Greeting && !ahead.Any(one => Does(session, one.Choice, one.Npc, mapId)));
            if (goesOn) session.State.Talk.Resumed = true;
            else line = line.WithChoices([.. line.Choices.Where(choice => Offered(session, choice, npcId)
                && (Missing((choice, npcId)) || DialogueResume.Beyond(spoken, npcId, choice).Any(Missing)))]);
            return new Kept(left.Speaker, line, goesOn);
        }

        /// <summary>The replies shown beside a line's own: the greeting's that do something for a quest, or the kept line's.</summary>
        public static IEnumerable<long> Besides(GameSession session, NpcDialogue tree, DialogueLine greeting, DialogueLine shown, Kept? kept, int npcId)
        {
            if (kept is not { } left) return [];
            var other = left.GoesOn ? greeting : left.Line;
            if (other.Message == shown.Message) return [];
            session.State.Talk!.Beside = other.Message;
            return other.Choices.Where(choice => Offered(session, choice, npcId)
                    && shown.Choices.All(own => own.Reply != choice.Reply)
                    && (!left.GoesOn || DialogueResume.LeadsToQuests(tree, choice, npcId)))
                .Select(choice => choice.Reply).Distinct();
        }

        /// <summary>Puts the talk on the line a reply of <see cref="Besides"/> belongs to.</summary>
        private static void GoToItsLine(SessionState state, long reply)
        {
            if (state.Talk is not { Beside: not 0 } talk || !state.LastNpcReplies.Contains(reply)
                || NpcDialogues.For(state.OpenDialogueNpcId, state.OpenDialogueMapId) is not { } tree
                || tree.Line(state.OpenDialogueMessage)?.Choices.Any(choice => choice.Reply == reply) == true
                || tree.Line(talk.Beside)?.Choices.Any(choice => choice.Reply == reply) != true) return;
            state.OpenDialogueMessage = talk.Beside;
            // From the kept line to another talk of his, or the other way round.
            talk.Resumed = !talk.Resumed;
            talk.Beside = 0;
        }

        internal readonly record struct Said(DialogueChoice? Choice, int Npc, long Map, bool Does, long Fight);

        /// <summary>Before a reply is served: which one it is, and whether it does something.</summary>
        public static Said Before(GameSession session, long reply)
        {
            var state = session.State;
            if (state.Talk == null || state.Quests == null || state.OpenDialogueNpcId == 0 || SessionRegistry.IsManagedSocket(session)) return default;
            GoToItsLine(state, reply);
            DialogueResume.GoToItsLine(state, reply);
            int npc = state.OpenDialogueNpcId;
            long map = state.OpenDialogueMapId;
            if (!state.LastNpcReplies.Contains(reply)) return default;
            var choice = NpcDialogues.For(npc, map)?.Line(state.OpenDialogueMessage)?.Choice(reply, one => Offered(session, one, npc));
            if (choice == null) return default;
            bool offered = Offered(session, choice, npc), paid = choice.BuysPrice <= state.Kamas;
            if (!offered || Does(session, choice, npc, map)) state.Talk.Did.Add((choice, npc));
            return new Said(choice, npc, map, offered && paid && Does(session, choice, npc, map), state.FightId);
        }

        /// <summary>After it: keeps the line the talk is on, or forgets the one it has been said from.</summary>
        public static void After(GameSession session, Said said)
        {
            var state = session.State;
            if (said.Choice == null || state.Talk is not { } talk) return;
            if (state.OpenDialogueNpcId != 0)
            {
                Keep(session, talk, said.Does);
                return;
            }
            if (!said.Does) return;
            if (state.FightId != 0 && state.FightId != said.Fight && NpcFights.For(said.Npc, said.Map, said.Choice.Reply) != null)
                // The line stays until the fight is won: whoever loses it can ask for it again.
                state.TalkFight = (state.FightId, talk.Npc, talk.Map);
            else if (talk.Resumed || talk.Did.Count > 1) DatabaseManager.ForgetTalk(session.CharacterId, talk.Npc, talk.Map);
        }

        /// <summary>A line an NPC says by himself after a step: it is said once, so it is kept from the start.</summary>
        public static void SpokenUnasked(GameSession session)
        {
            var state = session.State;
            if (state.Quests == null || SessionRegistry.IsManagedSocket(session)) return;
            state.Talk = new Talk { Npc = state.OpenDialogueNpcId, Map = state.OpenDialogueMapId, Resumed = true };
            Keep(session, state.Talk, false);
        }

        public static void FightEnded(SessionState state, long fightId, bool won)
        {
            if (state.TalkFight is not { } talk || talk.Fight != fightId) return;
            state.TalkFight = null;
            if (won) DatabaseManager.ForgetTalk(state.CharacterId, talk.Npc, talk.Map);
        }

        private static void Keep(GameSession session, Talk talk, bool didSomething)
        {
            var state = session.State;
            // Nothing spent yet: the whole talk can be had again from the start.
            if (!talk.Resumed && !talk.Did.Any(one => !Offered(session, one.Choice, one.Npc))) return;
            int npc = state.OpenDialogueNpcId;
            if (NpcDialogues.For(npc, state.OpenDialogueMapId)?.Line(state.OpenDialogueMessage) is { } line
                && StillHolds(session, line, npc, state.OpenDialogueMapId))
                DatabaseManager.KeepTalk(session.CharacterId, talk.Npc, talk.Map, npc, line.Message,
                    NpcDialogues.For(talk.Npc, talk.Map) is { } own ? NpcHandler.OpeningFor(own)?.Message ?? 0 : 0);
            // A turn that leads nowhere («not now») leaves what was kept; one that did its part does not.
            else if (didSomething) DatabaseManager.ForgetTalk(session.CharacterId, talk.Npc, talk.Map);
        }

        /// <summary>Whether something is still to come from a line, for this character.</summary>
        private static bool StillHolds(GameSession session, DialogueLine line, int npcId, long mapId)
            => NpcDialogues.For(npcId, mapId) is { } tree
               && DialogueResume.Ahead(tree, line, npcId).Any(one => Does(session, one.Choice, one.Npc, mapId));

        private static bool Offered(GameSession session, DialogueChoice choice, int npcId) => NpcHandler.ChoiceBlocker(session, choice, npcId) == null;

        /// <summary>Whether a reply does something besides talking.</summary>
        private static bool Does(GameSession session, DialogueChoice choice, int npcId, long mapId)
            => choice.Gives != 0 || choice.AlsoGives.Count > 0 || choice.GiftStacks.Count > 0 || choice.GivesOneOf.Count > 0
               || choice.GivesKamas > 0 || choice.GivesAlteration != 0 || choice.GivesMutation != 0 || choice.TeachesSpell != 0
               || choice.TeachesEmote != 0 || choice.TeachesEmotes.Count > 0 || choice.Title != 0 || choice.Swears != 0
               || choice.ExtensionFields.ContainsKey("givesTitle")
               || choice.TeleportsTo != 0 || choice.TeleportPassage != 0 || choice.Door.Length > 0
               || (choice.Marks != 0 && !session.State.ElementsUsed.Contains(choice.Marks))
               || NpcFights.For(npcId, mapId, choice.Reply) != null
               || DialogueResume.DoesForQuests(choice, session.State.Quests!);
    }
}
