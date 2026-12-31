using Google.Protobuf;
using Vulbis.Protocol.Game.Wire;
using Xunit;

namespace Vulbis.Protocol.Game.Tests;

/// <summary>Independent August wire fixtures for the reviewed partial-entry additions.</summary>
public sealed class EntryCoverageTests
{
    private readonly GameCodec _codec = new();

    [Theory]
    [InlineData(5)]
    [InlineData(8)]
    public void Undeclared_subentity_values_are_not_silently_renumbered(int number)
    {
        byte[] body = CharacterListWithLook(Body(Var(3, 1), Msg(7, Body(Msg(1, Var(3, 2)), Var(4, number)))));
        Assert.Throws<GameConversionException>(() => Decode("kvi", body));
    }

    private GameFrame Decode(string alias, byte[] body) => _codec.Decode(CodecTests.Frame(1, alias, body));

    private void AssertEncoded(string alias, byte[] expected, GameEvent message)
    {
        var envelope = _codec.ReadEnvelope(_codec.Encode(new(message)));
        Assert.Equal(alias, envelope.Alias);
        Assert.Equal(GameMessageKind.Event, envelope.Kind);
        Assert.Null(envelope.Uid);
        Assert.Equal(_codec.DecodeRawPayload(alias, expected), _codec.DecodeRawPayload(alias, envelope.Content.Value.Span));
    }

    private static byte[] CharacterListWithLook(byte[] look) => Msg(1, Body(
        Msg(1, Body(Text(2, "Example"), Var(3, 10), Msg(4, Body(Msg(2, []), Msg(6, look), Var(7, 1))))), Var(2, 42)));

    private static byte[] Body(params byte[][] fields) => fields.SelectMany(f => f).ToArray();

    private static byte[] Var(int tag, long value) => Write(o => { o.WriteTag(tag, WireFormat.WireType.Varint); o.WriteInt64(value); });

    private static byte[] Msg(int tag, byte[] value) => Write(o => { o.WriteTag(tag, WireFormat.WireType.LengthDelimited); o.WriteBytes(ByteString.CopyFrom(value)); });

    private static byte[] Text(int tag, string value) => Write(o => { o.WriteTag(tag, WireFormat.WireType.LengthDelimited); o.WriteString(value); });

    private static byte[] Packed(int tag, int[] values) => Msg(tag, Write(o => { foreach (int value in values) o.WriteInt32(value); }));

    private static byte[] Write(Action<CodedOutputStream> write)
    {
        using var stream = new MemoryStream();
        using (var output = new CodedOutputStream(stream, true)) { write(output); output.Flush(); }
        return stream.ToArray();
    }
}
