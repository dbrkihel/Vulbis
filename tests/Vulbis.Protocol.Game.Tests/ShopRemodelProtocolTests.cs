using Google.Protobuf;
using Vulbis.Protocol.Game.Wire;
using Xunit;

namespace Vulbis.Protocol.Game.Tests;

public sealed class ShopRemodelProtocolTests
{
    private static readonly GameCodec Codec = new();

    [Fact]
    public void Selection_remodel_requires_a_character_payload()
        => Assert.Throws<GameConversionException>(() => Codec.Decode(CodecTests.Frame(2, "kvj", Var(2, 91))));

    private static byte[] Var(int field, long value) => Write(writer => { writer.WriteTag(field, WireFormat.WireType.Varint); writer.WriteInt64(value); });
    private static byte[] Text(int field, string value) => Msg(field, System.Text.Encoding.UTF8.GetBytes(value));
    private static byte[] Msg(int field, byte[] value) => Write(writer => { writer.WriteTag(field, WireFormat.WireType.LengthDelimited); writer.WriteBytes(ByteString.CopyFrom(value)); });
    private static byte[] Write(Action<CodedOutputStream> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new CodedOutputStream(stream, leaveOpen: true)) write(writer);
        return stream.ToArray();
    }
}
