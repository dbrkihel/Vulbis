#if VULBIS_PROTOCOL_DECEMBER
using System.Text.Json;
using System.Text.RegularExpressions;
using Google.Protobuf;
using Vulbis.Protocol.Game.Wire;
using Xunit;

namespace Vulbis.Protocol.Game.Tests;

/// <summary>The messages written in the letters of 3.6.10.10, told to a 3.8.2.5 client and heard from it.</summary>
public sealed class RawMessagesTests
{
    private readonly GameCodec _codec = new();

    [Fact]
    public void This_build_has_the_dictionary() => Assert.True(RawMessages.Available);

    [Theory]
    [InlineData(1, 1)]    // a trade between two players keeps its number
    [InlineData(14, 13)]  // what comes after the kind 3.8 dropped moves down
    [InlineData(22, 21)]
    public void An_enum_with_other_numbers_is_told_by_its_new_one(int before, int after)
    {
        byte[] frame = RawMessages.Event("kfz", [0x08, 0x0A, 0x10, 0x14, 0x20, (byte)before])!;
        var asked = Assert.IsType<ExchangePlayerRequestedEvent>(_codec.Decode(frame).Content);
        Assert.Equal((10L, 20L, after), (asked.SourceId, asked.TargetId, WireNumber(frame)));

        int WireNumber(byte[] bytes) => Varints(_codec.ReadEnvelope(bytes).Content.Value.ToByteArray())[4];
    }

    [Fact]
    public void A_request_is_heard_as_3_6_10_10_would_have_sent_it()
    {
        byte[] heard = RawMessages.Request(_codec.Encode(new GameFrame(new ExchangePlayerRequest(77), 9)))!;
        // Message.request(2): the content in 1, the id in 2; keu has the target in f2.
        Assert.Equal("121D0A190A13" + Convert.ToHexString("type.ankama.com/keu"u8) + "1202104D" + "1009", Convert.ToHexString(heard));
    }

    [Fact]
    public void An_answer_carries_the_id_of_its_request()
    {
        byte[] frame = RawMessages.Answer("jie", [], 41)!;
        Assert.Equal(41, _codec.ReadEnvelope(frame).Uid);
    }

    private static Dictionary<int, int> Varints(byte[] payload)
    {
        var input = new CodedInputStream(payload);
        var values = new Dictionary<int, int>();
        while (input.ReadTag() is var tag and not 0) values[WireFormat.GetTagFieldNumber(tag)] = input.ReadInt32();
        return values;
    }

    private static Dictionary<string, Dictionary<string, int>> Numbers(string proto)
    {
        var all = new Dictionary<string, Dictionary<string, int>>();
        Dictionary<string, int>? current = null;
        foreach (string line in File.ReadLines(proto))
        {
            if (Regex.Match(line, @"^\s*message (\w+)") is { Success: true } message) all[message.Groups[1].Value] = current = new();
            else if (Regex.Match(line, @"^\s*enum ") is { Success: true }) current = null;
            else if (current != null && Regex.Match(line, @"\b(\w+)\s*=\s*(\d+)\s*;") is { Success: true } field)
                current[field.Groups[1].Value] = int.Parse(field.Groups[2].Value);
        }
        return all;
    }

    private static string Wire([System.Runtime.CompilerServices.CallerFilePath] string here = "")
    {
        for (var at = new DirectoryInfo(AppContext.BaseDirectory); at != null; at = at.Parent)
            if (Directory.Exists(Path.Combine(at.FullName, "Vulbis.Protocol.Game.Wire", "Mappings"))) return Path.Combine(at.FullName, "Vulbis.Protocol.Game.Wire");
        return Path.Combine(Path.GetDirectoryName(here)!, "..", "Vulbis.Protocol.Game.Wire");
    }
}
#endif
