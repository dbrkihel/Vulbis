using System;
using System.Collections.Generic;
using Microsoft.Data.Sqlite;

namespace Vulbis.Server.Managers
{
    public sealed class SkillDefinition
    {
        private readonly List<int> _craftableItems = new List<int>();
        private readonly List<int> _modifiableItemTypes = new List<int>();

        public int Id { get; init; }
        public long NameId { get; init; }
        public int ParentJobId { get; init; }
        public int ElementActionId { get; init; }
        public int LevelMin { get; init; }
        public int GatheredResourceItem { get; init; }
        public int Cursor { get; init; }
        public int Range { get; init; }
        public string UseAnimation { get; init; } = "";
        public bool UseRangeInClient { get; init; }
        public bool ClientDisplay { get; init; }
        public bool AvailableInHouse { get; init; }
        public bool AllowMarking { get; init; }
        public bool IsForgemagus { get; init; }
        public IReadOnlyList<int> ModifiableItemTypeIds => _modifiableItemTypes;

        internal List<int> MutableCraftableItems => _craftableItems;
        internal List<int> MutableModifiableItemTypes => _modifiableItemTypes;
        public bool IsGathering => GatheredResourceItem > 0;
    }

    /// <summary>Indexes the skills; it never interprets ElementActionId as an element type.</summary>
    public static class SkillManager
    {
        private static IReadOnlyDictionary<int, SkillDefinition> _byId =
            new Dictionary<int, SkillDefinition>();
        private static IReadOnlyDictionary<int, IReadOnlyList<SkillDefinition>> _byJob =
            new Dictionary<int, IReadOnlyList<SkillDefinition>>();

        public static int Count => _byId.Count;
        public static IEnumerable<SkillDefinition> All => _byId.Values;
        public static bool TryGet(int id, out SkillDefinition skill) => _byId.TryGetValue(id, out skill!);
        public static IReadOnlyList<SkillDefinition> ForJob(int jobId)
            => _byJob.TryGetValue(jobId, out var skills) ? skills : Array.Empty<SkillDefinition>();

        public static void Initialize()
        {
            LoadFromDatabase();
            Console.WriteLine($"[Skills] {_byId.Count} skills loaded.");
        }

        private static void LoadFromDatabase()
        {
            var skills = new Dictionary<int, SkillDefinition>();
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = @"SELECT Id,NameId,ParentJobId,ElementActionId,LevelMin,
                    GatheredResourceItem,Cursor,Range,UseAnimation,UseRangeInClient,ClientDisplay,
                    AvailableInHouse,AllowMarking,IsForgemagus FROM Skills ORDER BY Id;";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    var s = new SkillDefinition
                    {
                        Id=reader.GetInt32(0), NameId=reader.GetInt64(1), ParentJobId=reader.GetInt32(2),
                        ElementActionId=reader.GetInt32(3), LevelMin=reader.GetInt32(4),
                        GatheredResourceItem=reader.GetInt32(5), Cursor=reader.GetInt32(6), Range=reader.GetInt32(7),
                        UseAnimation=reader.GetString(8), UseRangeInClient=reader.GetInt32(9)!=0,
                        ClientDisplay=reader.GetInt32(10)!=0, AvailableInHouse=reader.GetInt32(11)!=0,
                        AllowMarking=reader.GetInt32(12)!=0, IsForgemagus=reader.GetInt32(13)!=0,
                    };
                    skills.Add(s.Id, s);
                }
            }
            LoadChildren(connection, skills, "SkillCraftableItems", true);
            LoadChildren(connection, skills, "SkillModifiableItemTypes", false);

            var byJob = new Dictionary<int, IReadOnlyList<SkillDefinition>>();
            var building = new Dictionary<int, List<SkillDefinition>>();
            foreach (var s in skills.Values)
            {
                if (!building.TryGetValue(s.ParentJobId, out var list)) building[s.ParentJobId] = list = new();
                list.Add(s);
            }
            foreach (var pair in building) byJob[pair.Key] = pair.Value;
            _byId = skills;
            _byJob = byJob;
        }

        private static void LoadChildren(SqliteConnection connection, Dictionary<int, SkillDefinition> skills,
                                         string table, bool craftable)
        {
            using var command = connection.CreateCommand();
            command.CommandText = $"SELECT SkillId, {(craftable ? "ItemId" : "ItemTypeId")} FROM {table} ORDER BY SkillId, Position;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                if (!skills.TryGetValue(reader.GetInt32(0), out var skill)) continue;
                if (craftable) skill.MutableCraftableItems.Add(reader.GetInt32(1));
                else skill.MutableModifiableItemTypes.Add(reader.GetInt32(1));
            }
        }
    }
}
