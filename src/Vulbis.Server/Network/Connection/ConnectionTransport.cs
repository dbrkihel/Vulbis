using Google.Protobuf;
using Vulbis.Protocol.Connection;

namespace Vulbis.Server.Network.Connection;

internal static class ConnectionTransport
{
    internal static async Task RunAsync(Stream stream, byte[] firstPayload, ConnectionService service,
        IConnectionCodec codec, Func<bool> isRunning, Action<string> log)
    {
        byte[] payload = firstPayload;
        while (isRunning())
        {
            ConnectionMessage message;
            try
            {
                message = codec.Decode(payload);
            }
            catch (Exception ex) when (ex is InvalidProtocolBufferException or ConnectionConversionException)
            {
                log($"[Connection Server] Invalid connection message: {ex.Message}");
                return;
            }

            // Service/storage failures deliberately escape the decoding catch.
            switch (service.Handle(message))
            {
                case ConnectionAction.Close:
                    return;
                case ConnectionAction.Reply reply:
                    await Vulbis.Protocol.Framing.NetworkMessage.WriteFrameAsync(stream, codec.Encode(reply.Response));
                    if (reply.CloseAfterReply) return;
                    break;
            }

            payload = await Vulbis.Protocol.Framing.NetworkMessage.ReadFrameAsync(stream);
            if (payload == null) return;
            GameServerProxy.LogTraffic("C->S", payload, payload.Length, stream);
        }
    }
}
