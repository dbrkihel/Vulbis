#if VULBIS_PROTOCOL_DECEMBER
using Vulbis.Protocol.Game;
using Vulbis.Protocol.Game.Wire;
using Vulbis.Server.Network;
using Xunit;

namespace Vulbis.Server.Tests;

public sealed class RequestDiagnosticsTests
{
    [Fact]
    public async Task Invalid_frame_and_broken_diagnostic_sink_do_not_invoke_raw_routes_or_close_session()
    {
        var session = new GameSession(new GameCodec(), _ => Task.CompletedTask);
        var result = await GameNodeProxy.DispatchPacketAsync(session, [0xff], new(session, new GameEntryBackend()),
            () => throw new Exception("Raw routing"), _ => throw new IOException("Diagnostic disk unavailable"));
        Assert.Equal(GameEntryResult.Unhandled, result);
    }

    [Fact]
    public void Typed_request_metadata_does_not_log_its_user_content()
    {
        var session = new GameSession(new GameCodec(), _ => Task.CompletedTask);
        var frame = new GameFrame(new ChatChannelMessageRequest("private content", ChatChannel.General), -4);
        var record = RequestDiagnostics.Describe(session, new GameCodec().Encode(frame), frame, "missing_handler");
        Assert.Equal(nameof(ChatChannelMessageRequest), record.Request);
        Assert.Equal("missing_handler", record.Reason);
        Assert.DoesNotContain("private content", record.ToString());
    }
}
#endif
