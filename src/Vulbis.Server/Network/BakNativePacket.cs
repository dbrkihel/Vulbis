using Google.Protobuf;
using Vulbis.Protocol.Game;
using Vulbis.Protocol.Game.Wire;
using Vulbis.Server.Managers;
using Wire = Vulbis.Protocol.Game.Wire.Messages;

namespace Vulbis.Server.Network;

/// <summary>
/// The native Unity BaK creates listings over its game socket, not HAAPI HTTP.
/// Its 3.6.10.10 'lrm' message is not yet a stable generated GameRequest, so
/// inspect the exact protobuf Any type and decode the known canonical fields.
/// Keep this handler account-bound and under the existing session packet turn.
/// A newer client asks for a confirmation first and is served by
/// <see cref="Handlers.KamaExchangeHandler"/>.
/// </summary>
internal static class BakNativePacket
{
    internal sealed record Listing(long Kamas, int Action, int Rate, long Ogrines);

    internal static Listing? Read(byte[] payload)
    {
        if (payload is null || payload.Length > 512) return null;
        GameWireEnvelope envelope;
        try { envelope = GameBindings.ReadEnvelope(payload); }
        catch (Exception ex) when (ex is InvalidProtocolBufferException or GameConversionException)
        { return null; }
        if (envelope.Kind != GameMessageKind.Request || envelope.Uid is null || envelope.Alias != "lrm")
            return null;
#if VULBIS_MODERN_PROTOCOL
        // 'lrm' was verified on 3.6.10.10 only; the modern profiles do not carry it.
        return null;
#else
        try
        {
            var wire = (Wire.lrm)GameBindings.DecodeRawPayload("lrm", envelope.Content.Value.Span);
            return new(wire.Gcuc, (int)wire.Gcud, wire.Gcue, wire.Gcuf);
        }
        catch (Exception ex) when (ex is InvalidProtocolBufferException or GameConversionException)
        { return null; }
#endif
    }

    /// <summary>False for unrelated packets; true for every recognized native BaK listing request.</summary>
    internal static async Task<bool> TryHandleAsync(GameSession session, byte[] payload)
    {
        var request = Read(payload);
        if (request is null) return false;

        // Nothing here answers the client: this one shows its order as done by itself (VulbisFix/NativeBakPortal).
        try
        {
            await BakExchangeService.ExecuteAsync(session, request, replay: true);
        }
        catch (ShopException ex)
        {
            Program.LogDebug($"[BaK] Native action {request.Action} refused ({ex.Code}).");
        }
        catch (OverflowException)
        {
            Program.LogDebug("[BaK] Native request refused (amount_overflow).");
        }
        return true;
    }
}
