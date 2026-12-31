using System.Text.Json;
using Vulbis.Protocol.Game.Wire;
using Xunit;

namespace Vulbis.Server.Tests;

/// <summary>client.json is what the launcher and the importer go by: the server has to speak that same version.</summary>
public sealed class SupportedClientTests
{
    [Fact]
    public void The_server_speaks_the_version_the_project_is_made_for()
    {
        using var file = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "client.json")));
        Assert.Equal(file.RootElement.GetProperty("version").GetString(), GameCodec.VulbisVersion);
    }
}
