using System;
using System.Collections.Concurrent;
using System.Globalization;
using Vulbis.Server.Managers;
using Microsoft.Data.Sqlite;

namespace Vulbis.Server.Bots;

/// <summary>Names out of the world's data, for the reasons the bots give of what they do.</summary>
internal static class PlayerbotTexts
{
    private static readonly ConcurrentDictionary<int, string> Items = new(), Quests = new();
    private static readonly ConcurrentDictionary<(int Monster, string Language), string> Monsters = new();

    internal static string ItemName(int item) => Items.GetOrAdd(item,
        id => Named(NameKey("SELECT NameId FROM ItemTemplates WHERE Id = $id;", id), $"item {id}"));

    internal static string MonsterName(int monster, string language = ClientTexts.ServerLanguage) => Monsters.GetOrAdd((monster, language),
        m => Named(NameKey("SELECT NameId FROM MonsterTemplates WHERE Id = $id;", m.Monster), $"monster {m.Monster}", m.Language));

    internal static string QuestName(int quest) => Quests.GetOrAdd(quest,
        id => Named(Managers.Quests.Book?.Of(id)?.NameId ?? 0, $"quest {id}"));

    private static string Named(long key, string otherwise, string language = ClientTexts.ServerLanguage) => ClientTexts.Of(key, language) is { Length: > 0 } name ? name : otherwise;

    private static long NameKey(string query, int id)
    {
        try
        {
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = query;
            command.Parameters.AddWithValue("$id", id);
            return command.ExecuteScalar() is { } key and not DBNull ? Convert.ToInt64(key, CultureInfo.InvariantCulture) : 0;
        }
        catch (SqliteException) { return 0; /* A name is never worth an error: the number says it too. */ }
    }
}
