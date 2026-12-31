using Google.Protobuf;
using Vulbis.Protocol.Game.Wire;
using Xunit;

namespace Vulbis.Protocol.Game.Tests;

public sealed class CodecTests
{
    private readonly GameCodec _codec = new();

    // Independent byte construction from the reviewed 3.6.10.10 envelope and payload
    // tags, not from generated wire classes or the codec under test.
    internal static byte[] Frame(int kindTag, string alias, byte[] payload, int uid = 0)
    {
        byte[] any = Write(o => { o.WriteTag(1, WireFormat.WireType.LengthDelimited); o.WriteString("type.ankama.com/" + alias);
            o.WriteTag(2, WireFormat.WireType.LengthDelimited); o.WriteBytes(ByteString.CopyFrom(payload)); });
        byte[] wrapper = Write(o => { o.WriteTag(1, WireFormat.WireType.LengthDelimited); o.WriteBytes(ByteString.CopyFrom(any));
            if (kindTag != 1) { o.WriteTag(2, WireFormat.WireType.Varint); o.WriteInt32(uid); } });
        return Write(o => { o.WriteTag(kindTag, WireFormat.WireType.LengthDelimited); o.WriteBytes(ByteString.CopyFrom(wrapper)); });
    }

    private static byte[] Write(Action<CodedOutputStream> write)
    {
        using var stream = new MemoryStream();
        using (var output = new CodedOutputStream(stream, true)) { write(output); output.Flush(); }
        return stream.ToArray();
    }

#if !VULBIS_MODERN_PROTOCOL
    [Fact]
    public void A_zaap_choice_carries_its_source_teleporter_at_tag_one()
    {
        // hjc from a zaapi window: source Prism 2 (tag 1), destination Subway 1 (tag 2), the map (tag 3).
        var request = new TeleportRequest(191105026, TeleporterType.Subway, TeleporterType.Prism);
        var envelope = _codec.ReadEnvelope(_codec.Encode(new(request, 4)));
        Assert.Equal("hjc", envelope.Alias);
        Assert.Equal(Convert.FromHexString("08021001188290905B"), envelope.Content.Value.ToByteArray());
        Assert.Equal(request, Assert.IsType<TeleportRequest>(_codec.Decode(_codec.Encode(new(request, 4))).Content));
    }
#endif
}
