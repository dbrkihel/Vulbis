using System.Text.Json;
using Vulbis.Server.Mods;
using Xunit;

namespace Vulbis.Server.Tests;

public sealed class PlayerbotConfigurationTests
{
    private static ServerModConfiguration Schema()
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "PlayerbotsFixture", "manifest.json")));
        return Assert.IsType<ServerModConfiguration>(ServerModConfiguration.Read(manifest.RootElement));
    }

    [Fact]
    public void Shipped_population_and_budget_fields_are_editable_in_the_server_settings_window()
    {
        var schema = Schema();
        var numeric = schema.Fields.Where(field => field.Default.ValueKind == JsonValueKind.Number).ToArray();
        Assert.NotEmpty(numeric);
        Assert.All(numeric, field => Assert.True(field.IsEditable, field.Key));
        Assert.All(numeric, field => Assert.Equal("integer", field.Kind));
        var population = Assert.Single(numeric, field => field.Key == "Population");
        Assert.Equal(1m, population.Minimum);
        Assert.Equal(10_000m, population.Maximum);
    }

    [Fact]
    public void The_real_package_schema_preserves_owner_configuration_and_defaults_to_optional_700()
    {
        var schema = Schema();
        var defaults = ServerModConfiguration.Resolve(new ServerSettings(), "playerbots", schema);
        Assert.False(defaults.GetProperty("Enabled").GetBoolean());
        Assert.False(defaults.GetProperty("EnableEconomy").GetBoolean());
        Assert.False(new Vulbis.ServerMods.PlayerbotPopulationOptions().EnableEconomy);
        Assert.Equal(700, defaults.GetProperty("Population").GetInt32());
        var owner = ServerSettings.Read("""{"ServerMods":["playerbots"],"playerbots":{"Enabled":true,"Population":5000}}""");
        var effective = ServerModConfiguration.Resolve(owner, "playerbots", schema);
        Assert.True(effective.GetProperty("Enabled").GetBoolean());
        Assert.Equal(5_000, effective.GetProperty("Population").GetInt32());
        Assert.Equal(24, effective.GetProperty("DecisionsPerSecond").GetInt32());
    }

    [Fact]
    public void Level_tiers_split_the_population_and_survive_the_configuration()
    {
        var owner = ServerSettings.Read("""{"ServerMods":["playerbots"],"playerbots":{"Population":250,"LevelTiers":[{"Share":3,"Minimum":1,"Maximum":1},{"Share":1,"Minimum":60,"Maximum":130},{"Share":1,"Minimum":170,"Maximum":200,"Kamas":1500000}]}}""");
        var options = ServerModConfiguration.Resolve(owner, "playerbots", Schema())
            .Deserialize<Vulbis.ServerMods.PlayerbotPopulationOptions>()!;
        Assert.Null(options.LevelTiersError());
        var levels = Enumerable.Range(1, options.Population).Select(options.InitialLevelOf).ToArray();
        Assert.Equal(150, levels.Count(l => l == 1));
        Assert.Equal(50, levels.Count(l => l is >= 60 and <= 130));
        Assert.Equal(50, levels.Count(l => l is >= 170 and <= 200));
        // Savings go with the level and with how thrifty each one is; nobody new has any.
        var rich = Enumerable.Range(1, options.Population).Where(n => options.InitialLevelOf(n) >= 170).Select(options.InitialKamasOf).ToArray();
        Assert.All(Enumerable.Range(1, options.Population).Where(n => options.InitialLevelOf(n) < 170), n => Assert.Equal(0, options.InitialKamasOf(n)));
        Assert.All(rich, kamas => Assert.InRange(kamas, 200_000, 3_000_000));
        Assert.True(rich.Distinct().Count() > 30);
        Assert.True(levels.Where(l => l is >= 60 and <= 130).Distinct().Count() > 30);
        Assert.NotNull((options with { LevelTiers = [new(1, 50, 40)] }).LevelTiersError());
    }

    [Fact]
    public void Actual_package_loads_through_the_real_host_without_starting_a_disabled_population()
    {
        var directory = Directory.CreateTempSubdirectory("playerbot-package-");
        try
        {
            string package = Directory.CreateDirectory(Path.Combine(directory.FullName, "playerbots")).FullName;
            foreach (string file in new[] { "manifest.json", "Playerbots.Server.dll" })
                File.Copy(Path.Combine(AppContext.BaseDirectory, "PlayerbotsFixture", file), Path.Combine(package, file));
            var messages = new List<string>();
            using var loader = ServerModLoader.LoadConfigured(directory.FullName,
                new ServerSettings { ServerMods = ["playerbots"], FailOnServerModError = true }, messages.Add);
            Assert.True(loader.IsRunning("playerbots"));
            Assert.Empty(loader.StartupIssues);
            Assert.Empty(loader.ClientAssets);
            loader.StartGameplay();
            Assert.DoesNotContain(messages, message => message.Contains("Playerbots enabled:", StringComparison.Ordinal));
        }
        finally { directory.Delete(true); }
    }
}
