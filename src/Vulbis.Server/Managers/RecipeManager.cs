using System;
using System.Collections.Generic;
using Microsoft.Data.Sqlite;

namespace Vulbis.Server.Managers
{
    public readonly record struct RecipeIngredient(int ItemId, int Quantity);

    public sealed class RecipeDefinition
    {
        private readonly List<RecipeIngredient> _ingredients = new List<RecipeIngredient>();
        public int ResultId { get; init; }
        public long ResultNameId { get; init; }
        public int ResultTypeId { get; init; }
        public int ResultLevel { get; init; }
        public int JobId { get; init; }
        public int SkillId { get; init; }
        public IReadOnlyList<RecipeIngredient> Ingredients => _ingredients;
        internal List<RecipeIngredient> MutableIngredients => _ingredients;
    }

    /// <summary>Recipe catalogue with indexes used by craft and inventory handlers.</summary>
    public static class RecipeManager
    {
        private static IReadOnlyDictionary<int, RecipeDefinition> _byResult =
            new Dictionary<int, RecipeDefinition>();
        private static IReadOnlyDictionary<int, IReadOnlyList<RecipeDefinition>> _bySkill =
            new Dictionary<int, IReadOnlyList<RecipeDefinition>>();

        public static int Count => _byResult.Count;
        public static IEnumerable<RecipeDefinition> All => _byResult.Values;
        public static bool TryGetByResult(int resultId, out RecipeDefinition recipe)
            => _byResult.TryGetValue(resultId, out recipe!);
        public static IReadOnlyList<RecipeDefinition> ForSkill(int skillId)
            => _bySkill.TryGetValue(skillId, out var recipes) ? recipes : Array.Empty<RecipeDefinition>();

        /// <summary>For tests: a recipe declared by hand, next to whatever is loaded.</summary>
        internal static void Declare(RecipeDefinition recipe, params RecipeIngredient[] ingredients)
        {
            recipe.MutableIngredients.Clear();
            recipe.MutableIngredients.AddRange(ingredients);
            var byResult = new Dictionary<int, RecipeDefinition>(_byResult) { [recipe.ResultId] = recipe };
            var bySkill = new Dictionary<int, IReadOnlyList<RecipeDefinition>>(_bySkill);
            var list = new List<RecipeDefinition>(ForSkill(recipe.SkillId));
            list.RemoveAll(r => r.ResultId == recipe.ResultId);
            list.Add(recipe);
            bySkill[recipe.SkillId] = list;
            _byResult = byResult;
            _bySkill = bySkill;
        }

        // DPLN « Haché parlé ». The 3.6 items still carry the quest and map
        // conditions, but the discontinued event's five recipe rows are missing.
        private static void RestoreBalanceRecipes()
        {
            void Add(int item, int name, int job, int skill, params RecipeIngredient[] inputs)
            {
                if (TryGetByResult(item, out _)) return;
                Declare(new RecipeDefinition { ResultId = item, ResultNameId = name, ResultLevel = 1,
                    ResultTypeId = item == 21463 ? 68 : 15, JobId = job, SkillId = skill }, inputs);
            }
            Add(21465, 808321, 13, 15, new(461, 2), new(377, 5), new(519, 10));
            Add(21466, 808323, 65, 171, new(2282, 1), new(8682, 2), new(519, 10));
            Add(21467, 808932, 11, 20, new(21465, 1), new(21466, 1));
            Add(21463, 808548, 26, 23, new(1975, 30), new(1983, 10), new(11475, 20));
            Add(21468, 808463, 1, 375, new(21467, 1), new(21463, 1), new(2455, 1), new(14944, 1));
        }

        public static void Initialize()
        {
            LoadFromDatabase();
            RestoreBalanceRecipes();
            Console.WriteLine($"[Recipes] {_byResult.Count} recipes loaded.");
        }

        private static void LoadFromDatabase()
        {
            var recipes = new Dictionary<int, RecipeDefinition>();
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = @"SELECT ResultId,ResultNameId,ResultTypeId,ResultLevel,JobId,SkillId
                                        FROM Recipes ORDER BY ResultId;";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    var recipe = new RecipeDefinition
                    {
                        ResultId=reader.GetInt32(0), ResultNameId=reader.GetInt64(1),
                        ResultTypeId=reader.GetInt32(2), ResultLevel=reader.GetInt32(3),
                        JobId=reader.GetInt32(4), SkillId=reader.GetInt32(5),
                    };
                    recipes.Add(recipe.ResultId, recipe);
                }
            }
            using (var command = connection.CreateCommand())
            {
                command.CommandText = @"SELECT ResultId,IngredientId,Quantity FROM RecipeIngredients
                                        ORDER BY ResultId,Position;";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    if (recipes.TryGetValue(reader.GetInt32(0), out var recipe))
                        recipe.MutableIngredients.Add(new RecipeIngredient(reader.GetInt32(1), reader.GetInt32(2)));
                }
            }

            var building = new Dictionary<int, List<RecipeDefinition>>();
            foreach (var recipe in recipes.Values)
            {
                if (!building.TryGetValue(recipe.SkillId, out var list))
                    building[recipe.SkillId] = list = new List<RecipeDefinition>();
                list.Add(recipe);
            }
            var bySkill = new Dictionary<int, IReadOnlyList<RecipeDefinition>>();
            foreach (var pair in building) bySkill[pair.Key] = pair.Value;
            _byResult = recipes;
            _bySkill = bySkill;
        }
    }
}
