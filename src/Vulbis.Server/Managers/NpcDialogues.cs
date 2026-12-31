using Vulbis.Launcher;
using System;
using Vulbis.World.Content;

namespace Vulbis.Server.Managers
{
    /// <summary>
    /// The conversations written by hand, which is the only thing about an NPC the client has never brought.
    /// </summary>
    /// <remarks>
    /// The client hands out all the sentences an NPC can say and all the replies that can
    /// be given to it, and nowhere does it say which goes with which —measured over the 6,467—. That
    /// pairing has always been Ankama's server's, so here it can only come from
    /// <c>content/npcs/dialogues.json</c>, written by a person with the editor.
    ///
    /// With nothing written nothing changes: the same as before is still done, which is to drop all the
    /// template's replies under the first sentence. It is what Snori Nairb does with his
    /// thirty-nine.
    /// </remarks>
    public static class NpcDialogues
    {
        /// <summary>
        /// Volatile because it is swapped wholesale in <see cref="Load"/> while other threads
        /// are reading it: the assignment itself is atomic, but without this a reader could see
        /// the new reference before the store behind it is finished being built.
        /// </summary>
        private static volatile ContentStore<NpcDialogueKey, NpcDialogue> _dialogues
            = new ContentStore<NpcDialogueKey, NpcDialogue>();

        /// <summary>Who has a reply that does each objective, and on which map (0: wherever they stand).</summary>
        private static volatile ILookup<int, (int Npc, long Map, DialogueChoice Choice)> _tellers
            = Array.Empty<(int Npc, long Map, DialogueChoice Choice)>().ToLookup(_ => 0);

        /// <summary>Who has each reply to choose, and on which map (0: wherever they stand).</summary>
        private static volatile ILookup<long, (int Npc, long Map)> _speakers = Array.Empty<(int Npc, long Map)>().ToLookup(_ => 0L);

        /// <summary>Who has a reply that begins each quest, and on which map (0: wherever they stand).</summary>
        private static volatile ILookup<int, (int Npc, long Map, DialogueChoice Choice)> _starters
            = Array.Empty<(int Npc, long Map, DialogueChoice Choice)>().ToLookup(_ => 0);

        /// <summary>Who hands over each item, and on which map (0: wherever they stand).</summary>
        private static volatile ILookup<int, (int Npc, long Map, DialogueChoice Choice)> _givers
            = Array.Empty<(int Npc, long Map, DialogueChoice Choice)>().ToLookup(_ => 0);

        private static volatile bool _loaded;
        private static readonly object _lock = new object();

        /// <summary>
        /// Reads the authored dialogues, once per run. Kept as a separate call so the server pays
        /// for it at boot, with its log line, and not on the first NPC somebody talks to.
        /// </summary>
        public static void Load() => Ensure();

        /// <summary>The authored dialogues read again with the server running (the harness's «reload»).</summary>
        public static void Reload()
        {
            lock (_lock)
            {
                Read();
                _loaded = true;
            }
        }

        private static void Ensure()
        {
            if (_loaded) return;
            lock (_lock)
            {
                if (_loaded) return;
                try
                {
                    Read();
                }
                finally
                {
                    _loaded = true;   // in a finally so a missing file counts as tried
                }
            }
        }

        private static void Read()
        {
            try
            {
                _dialogues = NpcDialogueContent.Load(
                    Paths.ContentFile(NpcDialogueContent.AuthoredFile), Console.WriteLine);
                _tellers = _dialogues.Rows
                    .SelectMany(row => row.Value.Value.Lines.SelectMany(line => line.Choices)
                        .SelectMany(choice => choice.Objectives().Select(objective => (Objective: objective, Row: row.Key, Choice: choice))))
                    .ToLookup(t => t.Objective, t => (t.Row.NpcId, t.Row.MapId, t.Choice));
                _speakers = _dialogues.Rows
                    .SelectMany(row => row.Value.Value.Lines.SelectMany(line => line.Choices)
                        .Select(choice => (Reply: (long)choice.Reply, row.Key.NpcId, row.Key.MapId)).Distinct())
                    .ToLookup(s => s.Reply, s => (s.NpcId, s.MapId));
                _starters = _dialogues.Rows
                    .SelectMany(row => row.Value.Value.Lines.SelectMany(line => line.Choices)
                        .SelectMany(choice => choice.QuestsItStarts().Select(quest => (Quest: quest, Row: row.Key, Choice: choice))))
                    .ToLookup(t => t.Quest, t => (t.Row.NpcId, t.Row.MapId, t.Choice));
                _givers = _dialogues.Rows
                    .SelectMany(row => row.Value.Value.Lines.SelectMany(line => line.Choices)
                        .SelectMany(choice => choice.AlsoGives.Append(choice.Gives).Append(choice.BuysItem).Where(item => item != 0)
                            .Distinct().Select(item => (Item: item, Row: row.Key, Choice: choice))))
                    .ToLookup(t => t.Item, t => (t.Row.NpcId, t.Row.MapId, t.Choice));

                Console.WriteLine(_dialogues.Count == 0
                    ? "[NPCs] There is no written dialog at all: each NPC offers all its replies at once."
                    : $"[NPCs] {_dialogues.Count} dialog(s) written by hand.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[NPCs] The dialogs could not be read: {ex.Message}");
            }
        }

        /// <summary>
        /// This NPC's conversation here: the one written for this map, the one written for all, or
        /// none.
        /// </summary>
        public static NpcDialogue? For(int npcId, long mapId)
        {
            Ensure();
            return NpcDialogueContent.For(_dialogues, npcId, mapId);
        }

        /// <summary>Those whose conversation does the objective: the NPC, the map it is written for (0: any) and the reply.</summary>
        internal static IEnumerable<(int Npc, long Map, DialogueChoice Choice)> TellersOf(int objectiveId)
        {
            Ensure();
            return _tellers[objectiveId];
        }

        /// <summary>Those whose conversation has the reply: the NPC and the map it is written for (0: any).</summary>
        internal static IEnumerable<(int Npc, long Map)> SpeakersOf(long reply)
        {
            Ensure();
            return _speakers[reply];
        }

        /// <summary>Those whose conversation begins the quest: the NPC, the map it is written for (0: any) and the reply; those of one map first.</summary>
        internal static IEnumerable<(int Npc, long Map, DialogueChoice Choice)> StartersOf(int quest)
        {
            Ensure();
            return _starters[quest].OrderBy(s => s.Map == 0);
        }

        /// <summary>Those whose conversation hands over the item: the NPC, the map it is written for (0: any) and the reply.</summary>
        internal static IEnumerable<(int Npc, long Map, DialogueChoice Choice)> GiversOf(int item)
        {
            Ensure();
            return _givers[item];
        }

        /// <summary>
        /// Whether one of this NPC's conversations, on any map, has a reply that does the
        /// objective: Otomai's apprentice closes «¡Cuidado con la bestia!» in Jykel's cave, and
        /// talking to him by the pit must not do it on a hello.
        /// </summary>
        public static bool AnyHasReplyFor(int npcId, int objectiveId)
        {
            Ensure();
            foreach (var row in _dialogues.Rows)
            {
                if (row.Key.NpcId == npcId && row.Value.Value.HasReplyFor(objectiveId)) return true;
            }
            return false;
        }
    }
}
