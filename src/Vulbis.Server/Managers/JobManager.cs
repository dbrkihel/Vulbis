using System;
using System.Collections.Generic;
using Microsoft.Data.Sqlite;

namespace Vulbis.Server.Managers
{
    public sealed class JobDefinition
    {
        public int Id { get; init; }
        public long NameId { get; init; }
        public int IconId { get; init; }
        public bool HasLegendaryCraft { get; init; }
    }

    /// <summary>Indexes the client's professions.</summary>
    public static class JobManager
    {
        private static IReadOnlyDictionary<int, JobDefinition> _byId =
            new Dictionary<int, JobDefinition>();

        public static int Count => _byId.Count;
        public static IEnumerable<JobDefinition> All => _byId.Values;
        public static bool TryGet(int id, out JobDefinition job) => _byId.TryGetValue(id, out job!);

        public static void Initialize()
        {
            LoadFromDatabase();
            Console.WriteLine($"[Jobs] {_byId.Count} jobs loaded.");
        }

        private static void LoadFromDatabase()
        {
            var jobs = new Dictionary<int, JobDefinition>();
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Id, NameId, IconId, HasLegendaryCraft FROM Jobs ORDER BY Id;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var job = new JobDefinition
                {
                    Id = reader.GetInt32(0),
                    NameId = reader.GetInt64(1),
                    IconId = reader.GetInt32(2),
                    HasLegendaryCraft = reader.GetInt32(3) != 0,
                };
                jobs.Add(job.Id, job);
            }
            _byId = jobs;
        }
    }
}
