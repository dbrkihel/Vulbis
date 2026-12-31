using System.Text.Json;

namespace Vulbis.Launcher;

/// <param name="Path">A file or a folder of the game.</param>
/// <param name="Sha256">A file's own; a folder's is that of the sorted list of what it holds.</param>
public sealed record ClientPart(string Path, int Files, long Bytes, string Sha256);

/// <summary>The one version of the game Vulbis is made for, as client.json describes it.</summary>
public sealed record GameClient(string Version, IReadOnlyList<ClientPart> Parts)
{
    public static GameClient Supported { get; } = Read();

    private static GameClient Read()
    {
        using var file = typeof(GameClient).Assembly.GetManifestResourceStream("client.json")!;
        return JsonSerializer.Deserialize<GameClient>(file, JsonSerializerOptions.Web)!;
    }
}
