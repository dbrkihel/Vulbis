using System.Text.Json;
using System.Text.Json.Nodes;
using Vulbis.Launcher;

namespace Vulbis.Server;

/// <summary>The optional modules, turned on and off without writing the settings by hand.</summary>
internal static class ServerModules
{
    /// <summary>Every installed module: its id, its name and whether it is on.</summary>
    internal static List<(string Id, string Name, bool On)> All(ServerSettings settings, string? directory = null)
        => [.. Mods.ServerModLoader.ListInstalled(directory ?? Paths.ModsDirectory).OrderBy(mod => mod.Id, StringComparer.Ordinal)
            .Select(mod => (mod.Id, mod.Name ?? mod.Id, settings.ServerMods.Contains(mod.Id, StringComparer.OrdinalIgnoreCase)
                && Mods.ServerModConfiguration.IsActive(mod.Configuration,
                    Mods.ServerModConfiguration.Resolve(settings, mod.Id, mod.Configuration))))];

    internal static int Tell(TextWriter output)
    {
        foreach (var (id, _, on) in All(ServerSettings.Load())) output.WriteLine($"  {id,-20} {(on ? "on" : "off")}");
        output.WriteLine();
        output.WriteLine($"Settings: {Paths.ServerSettingsFile}");
        output.WriteLine($"Modules:  {Paths.ModConfigDirectory}");
        return 0;
    }

    internal static int Turn(string name, bool on, TextWriter output)
    {
        var settings = ServerSettings.Load();
        string? id = All(settings).Select(mod => mod.Id).FirstOrDefault(each => each.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (id == null)
        {
            output.WriteLine($"There is no module called {name}. See: vulbis modules");
            return 1;
        }
        Set(settings, id, on);
        settings.Save();
        output.WriteLine($"{id} is {(on ? "on" : "off")}. Restart the server to apply it: sudo systemctl restart vulbis");
        return 0;
    }

    /// <summary>
    /// Turned off, a module stays in the list: the market has to start once more to take its lots back. One never
    /// turned on is not added to it.
    /// </summary>
    internal static void Set(ServerSettings settings, string id, bool on)
    {
        bool listed = settings.ServerMods.Contains(id, StringComparer.OrdinalIgnoreCase);
        if (!listed && !on) return;
        if (!listed) settings.ServerMods = [.. settings.ServerMods, id];
        var own = settings.ModSettings.TryGetValue(id, out var written) && written.ValueKind == JsonValueKind.Object
            ? JsonNode.Parse(written.GetRawText())!.AsObject() : [];
        own["Enabled"] = on;
        settings.ModSettings[id] = JsonSerializer.SerializeToElement(own);
    }
}
