using System.Text.Json;
using Vulbis.Server.Diagnostics;
using Xunit;

namespace Vulbis.Server.Tests;

/// <summary>How a line of the log is shown live, and which mode shows it.</summary>
public sealed class ConsoleViewTests
{
    [Theory]
    [InlineData("[NPCs] 6715 in the world.", "MUNDO", 6, "NPCs: 6715 in the world.")]
    [InlineData("[+] Starting services...", "SERVIDOR", 6, "Starting services...")]
    [InlineData("[!] Public binding does not encrypt traffic.", "AVISO", 4, "Public binding does not encrypt traffic.")]
    [InlineData("[Koliseo] The queue tick failed: boom", "ERRO", 3, "Koliseo: The queue tick failed: boom")]
    [InlineData("[2027-01-01 07:05:10.123] [Fight] Group #-7 disappears.", "LUTA", 6, "Fight: Group #-7 disappears.")]
    [InlineData("[Server mods] simulated-market (simulated-market): Living market: 9 lots on sale.", "MERCADO", 6, "Living market: 9 lots on sale.")]
    [InlineData("[Server mods] playerbots (Playerbots) initialized (version 0.1.0).", "BOTS", 6, "initialized (version 0.1.0).")]
    [InlineData("[Server mods] simulated-market (simulated-market): FM simulator craft only gid=8: no FM line", "MERCADO", 7, null)]
    [InlineData(" 1579 [server>client] kuf (ErrorEvent) { 1: error }      3 B", "PACOTE", 7, null)]
    [InlineData("[Game Node] Character selection.", "REDE", 6, "Game Node: Character selection.")]
    public void A_line_goes_under_its_tag(string written, string tag, int level, string? text)
    {
        var line = Assert.Single(ConsoleView.Read(written));
        Assert.Equal(tag, ConsoleView.Tag(line.Level, line.Kind, portuguese: true));
        Assert.Equal(level, (int)line.Level);
        if (text != null) Assert.Equal(text, line.Text);
    }

    [Fact]
    public void The_lines_of_one_message_stay_together_and_rulers_go()
    {
        var error = ConsoleView.Read("[!] Fatal error while starting Vulbis:\n System.Exception: boom\n   at Somewhere()\n=====");
        Assert.Equal(3, error.Count);
        Assert.All(error, line => Assert.Equal(LogLevel.Error, line.Level));

        var batch = ConsoleView.Read("[Server mods] simulated-market (simulated-market): FM simulator listed id=1.\nFM simulator listed id=2.");
        Assert.Equal(2, batch.Count);
        Assert.All(batch, line => Assert.Equal((LogLevel.Detail, LogKind.Market), (line.Level, line.Kind)));
    }

    [Fact]
    public void Messages_start_in_one_column_and_the_journal_gets_the_level()
    {
        var now = new DateTime(2027, 1, 1, 7, 5, 9);
        foreach (bool portuguese in new[] { false, true })
            foreach (var kind in Enum.GetValues<LogKind>())
                Assert.Equal(21, ConsoleView.Format(new(LogLevel.Info, kind, "@"), now, portuguese, journal: false, colour: false).IndexOf('@'));
        Assert.Equal("<5>07:05:09 [JOGADOR]   Ana entrou.",
            ConsoleView.Format(new(LogLevel.Notice, LogKind.Player, "Ana entrou."), now, portuguese: true, journal: true, colour: false));
    }

    [Fact]
    public void A_module_is_turned_on_and_off_keeping_its_options()
    {
        var settings = new ServerSettings { ServerMods = ["simulated-market"] };
        settings.ModSettings["simulated-market"] = JsonSerializer.SerializeToElement(new { Enabled = true, Market = new { Enabled = true } });
        ServerModules.Set(settings, "simulated-market", false);
        ServerModules.Set(settings, "playerbots", true);

        Assert.Equal(["simulated-market", "playerbots"], settings.ServerMods);
        Assert.False(settings.ModSettings["simulated-market"].GetProperty("Enabled").GetBoolean());
        Assert.True(settings.ModSettings["simulated-market"].GetProperty("Market").GetProperty("Enabled").GetBoolean());
        Assert.True(settings.ModSettings["playerbots"].GetProperty("Enabled").GetBoolean());
    }
}
