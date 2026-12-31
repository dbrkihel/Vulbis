using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;

namespace Vulbis.Protocol.Game.Wire;

public sealed record GameWireEnvelope(GameMessageKind Kind, int? Uid, Any Content)
{
    public string Alias => Content.TypeUrl[(Content.TypeUrl.LastIndexOf('/') + 1)..];
}

public sealed class GameCodec : IGameCodec
{
    /// <summary>Game wire profile selected at build time.</summary>
#if VULBIS_PROTOCOL_3_8_4_9
    public const string VulbisVersion = "3.8.4.9";
#elif VULBIS_PROTOCOL_DECEMBER
    public const string VulbisVersion = "3.8.2.5";
#elif VULBIS_PROTOCOL_3_8_1_2
    public const string VulbisVersion = "3.8.1.2";
#else
    public const string VulbisVersion = "3.6.10.10";
#endif
    public GameFrame Decode(ReadOnlySpan<byte> payload) => GameBindings.Decode(payload);
    public byte[] Encode(GameFrame message) => GameBindings.Encode(message);
    public IMessage DecodeWire(ReadOnlySpan<byte> payload) => GameBindings.DecodeWire(payload);
    public GameWireEnvelope ReadEnvelope(ReadOnlySpan<byte> payload) => GameBindings.ReadEnvelope(payload);
    public IMessage DecodeRawPayload(string alias, ReadOnlySpan<byte> payload) => GameBindings.DecodeRawPayload(alias, payload);
}
