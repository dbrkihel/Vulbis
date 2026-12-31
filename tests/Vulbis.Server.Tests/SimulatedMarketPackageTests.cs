using System.Text.Json;
using Vulbis.Server.Mods;
using Xunit;

namespace Vulbis.Server.Tests;

public sealed class SimulatedMarketPackageTests
{
    private const string Id = "simulated-market";
    private static string Fixture(string file) => Path.Combine(AppContext.BaseDirectory, "SimulatedMarketFixture", file);

    private static JsonElement Resolve(string? section)
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(Fixture("manifest.json")));
        var settings = new ServerSettings();
        if (section != null) settings.ModSettings[Id] = JsonDocument.Parse(section).RootElement.Clone();
        return ServerModConfiguration.Resolve(settings, Id, ServerModConfiguration.Read(manifest.RootElement));
    }

    private static bool On(JsonElement settings, string part) => settings.GetProperty(part).GetProperty("enabled").GetBoolean();

    [Fact]
    public void It_is_off_until_the_owner_turns_it_on()
    {
        Assert.False(Resolve(null).GetProperty("enabled").GetBoolean());
        var on = Resolve("""{"Enabled": true}""");
        Assert.True(on.GetProperty("enabled").GetBoolean());
        Assert.True(On(on, "market"));
        Assert.True(On(on, "exchange"));
    }

    [Fact]
    public void The_marketplaces_and_the_exchange_are_turned_off_one_by_one()
    {
        var only = Resolve("""{"Enabled": true, "Market": {"Enabled": false}, "Exchange": {"ReferenceRate": 900}}""");
        Assert.False(On(only, "market"));
        Assert.True(On(only, "exchange"));
        Assert.Equal(900, only.GetProperty("exchange").GetProperty("referenceRate").GetInt32());
        Assert.False(On(Resolve("""{"Enabled": true, "Exchange": {"Enabled": false}}"""), "exchange"));
    }

    [Fact]
    public void The_package_loads_through_the_real_host()
    {
        var directory = Directory.CreateTempSubdirectory("market-package-");
        try
        {
            string package = Directory.CreateDirectory(Path.Combine(directory.FullName, Id)).FullName;
            foreach (string file in new[] { "manifest.json", "SimulatedMarket.Server.dll" }) File.Copy(Fixture(file), Path.Combine(package, file));
            var messages = new List<string>();
            using var loader = ServerModLoader.LoadConfigured(directory.FullName,
                new ServerSettings { ServerMods = [Id], FailOnServerModError = true }, messages.Add);
            Assert.True(loader.IsRunning(Id));
            Assert.Empty(loader.StartupIssues);
            Assert.Contains(messages, message => message.Contains("marketplaces=off, exchange=off", StringComparison.Ordinal));
        }
        finally { directory.Delete(true); }
    }
}
