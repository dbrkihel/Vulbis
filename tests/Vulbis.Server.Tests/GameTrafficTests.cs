using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Vulbis.Protocol.Framing;
using Vulbis.Protocol.Game;
using Vulbis.Protocol.Game.Wire;
using Vulbis.Protocol.Game.Wire.Messages;
using Vulbis.Server.Diagnostics;

using Xunit;

namespace Vulbis.Server.Tests;

[CollectionDefinition("Game traffic console", DisableParallelization = true)]
public sealed class GameTrafficConsoleCollection;

[Collection("Game traffic console")]
public sealed class GameTrafficTests
{
    [Fact]
    public void Mapped_live_output_keeps_uid_fields_enums_and_nested_cases()
    {
        var codec = new GameCodec();
        var request = codec.Encode(new(new ChatChannelMessageRequest("hello\nworld", ChatChannel.Guild), -4));
        Assert.True(GameTrafficFormatter.TryFormat(request, out var name, out var fields));
        Assert.Equal("ChatChannelMessageRequest", name);
        Assert.Contains("uid=-4", fields);
        Assert.Contains("\"Channel\":\"Guild\"", fields);
        Assert.Contains("hello\\nworld", fields);
        Assert.DoesNotContain('\n', fields);

        var item = new ObjectItem(1, [new ObjectEffect(123, new ObjectEffectCaseValueInt(42))], 2, 3, []);
        var inventory = codec.Encode(new(new InventoryContentEvent(10, [new ObjectItemInventory(0, false, item)])));
        Assert.True(GameTrafficFormatter.TryFormat(inventory, out _, out fields));
        Assert.Contains("\"$type\":\"ValueInt\"", fields);
        Assert.Contains("\"Value\":42", fields);
        var selection = codec.Encode(new(new CharacterSelectionEventCaseError(new CharacterSelectionError())));
        Assert.True(GameTrafficFormatter.TryFormat(selection, out name, out fields));
        Assert.Equal("CharacterSelectionEvent", name);
        Assert.Contains("\"$type\":\"Error\"", fields);
    }

    [Fact]
    public void Typed_relogin_logging_masks_the_dashed_token()
    {
        const string token = "00000000-0000-4000-8000-00000000000a";
        var codec = new GameCodec();
        byte[] frame = codec.Encode(new(new ReloginTokenEvent(token, true)));
        Assert.True(GameTrafficFormatter.TryFormat(frame, out var name, out var fields));
        Assert.Equal("ReloginTokenEvent", name);
        Assert.DoesNotContain(token, fields);
        Assert.Contains(new string('x', 36), fields);
        Assert.Contains("\"ValidToken\":true", fields);
        Assert.Equal(new ReloginTokenEvent(token, true), codec.Decode(frame).Content);
    }

#if !VULBIS_MODERN_PROTOCOL
    [Theory]
    [InlineData("unknown.payload", false)]
    [InlineData("kqz", true)]
    public async Task Mapping_failure_falls_back_to_raw_fields_without_affecting_read(string alias, bool malformed)
    {
        byte[] body = malformed ? [0x08, 0x7b, 0x12, 0xff] : [0x08, 0x7b];
        var wire = new hea { Fllm = new hdy { Fllh = -1, Fllg = new Any
            { TypeUrl = "type.ankama.com/" + alias, Value = ByteString.CopyFrom(body) } } };
        byte[] frame = wire.ToByteArray();
        Assert.False(GameTrafficFormatter.TryFormat(frame, out var name, out _));
        Assert.Equal(malformed ? "IdentificationRequest" : "", name);
        var (returned, log) = await ReadWithLog(frame);
        Assert.Equal(frame, returned);
        Assert.Contains("1: 123", log);
        Assert.Contains(alias, log);
    }
#endif

    [Fact]
    public void Live_fields_are_bounded_and_malformed_envelopes_are_nonthrowing()
    {
        byte[] frame = new GameCodec().Encode(new(new ChatChannelMessageRequest(new string('z', 10000), ChatChannel.General), 1));
        Assert.True(GameTrafficFormatter.TryFormat(frame, out _, out var fields));
        Assert.Equal(GameTrafficFormatter.MaxLiveFields + 1, fields.Length);
        Assert.EndsWith("…", fields);
        Assert.False(GameTrafficFormatter.TryFormat([0xff], out _, out _));
    }

    private static async Task<(byte[] Frame, string Log)> ReadWithLog(byte[] frame)
    {
        using var stream = new MemoryStream();
        using (var output = new CodedOutputStream(stream, true)) { output.WriteBytes(ByteString.CopyFrom(frame)); output.Flush(); }
        stream.Position = 0;
        var previous = Console.Out;
        using var log = new StringWriter();
        Console.SetOut(log);
        try { return (await NetworkMessage.ReadFrameAsync(stream), log.ToString()); }
        finally { Console.SetOut(previous); }
    }
}
