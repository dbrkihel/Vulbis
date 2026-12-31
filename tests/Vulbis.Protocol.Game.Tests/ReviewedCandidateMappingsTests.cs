#if !VULBIS_MODERN_PROTOCOL || VULBIS_PROTOCOL_DECEMBER
using Google.Protobuf;
using Vulbis.Protocol.Game.Wire;
using Xunit;

namespace Vulbis.Protocol.Game.Tests;

public sealed class ReviewedCandidateMappingsTests
{
    private readonly GameCodec codec = new();
#if VULBIS_PROTOCOL_DECEMBER
#endif
#if VULBIS_PROTOCOL_DECEMBER
    private const int EventTag = 3;
    private const string Equipment = "iuw", Modified = "iwt", Contact = "krx", Bulletin = "jkl", HouseUpdate = "jky", Contribution = "jmr";
    // Independent bytes: lld(position=63,item(uid=17,quantity=2,gid=91),favorite=true).
    private const string InventoryItem = "083F120620112802305B1801";
    private const string ContactPayload = "0A0C0A04303034321204546573741001";
    private const string NoticePayload = "0A130A0548656C6C6F1A06546573746572207B2811";
    private const string HousePayload = "0A061007182A2A00";
    private const string ContributionPayload = "08E8071804";
    private const string ContributionWithRawResult = "08E80710071804";
#else
    private const int EventTag = 1;
    private const string Equipment = "iuf", Modified = "iuy", Contact = "kpi", Bulletin = "jjf", HouseUpdate = "jjp", Contribution = "jle";
    // Independent bytes: lec(position=63,favorite=true,item(gid=91,quantity=2,uid=17)).
    private const string InventoryItem = "083F10012A06085B18022011";
    private const string ContactPayload = "0801120C0A0454657374120430303432";
    private const string NoticePayload = "0A130A0548656C6C6F107B1A065465737465722011";
    private const string HousePayload = "0A06102A20073A00";
    private const string ContributionPayload = "08E8071004";
    private const string ContributionWithRawResult = "08E80710041807";
#endif

    [Fact]
    public void Guild_house_update_does_not_invent_a_required_house_or_case()
        => Assert.Throws<GameConversionException>(() => codec.Decode(Frame(HouseUpdate, [])));

    private static ObjectItemInventory SampleItem() => new(63, true, new ObjectItem(91, [], 2, 17, []));
    private static void AssertItem(ObjectItemInventory item)
    {
        Assert.Equal(63, item.Position);
        Assert.True(item.Favorite);
        Assert.Equal(91, item.Item.Gid);
        Assert.Equal(17, item.Item.Uid);
        Assert.Equal(2, item.Item.Quantity);
        Assert.Empty(item.Item.Effects);
    }

    private static byte[] Frame(string alias, byte[] payload)
    {
        static byte[] Write(Action<CodedOutputStream> write)
        {
            using var stream = new MemoryStream();
            using (var output = new CodedOutputStream(stream, true)) { write(output); output.Flush(); }
            return stream.ToArray();
        }
        byte[] any = Write(o =>
        {
            o.WriteTag(1, WireFormat.WireType.LengthDelimited); o.WriteString("type.ankama.com/" + alias);
            if (payload.Length > 0) { o.WriteTag(2, WireFormat.WireType.LengthDelimited); o.WriteBytes(ByteString.CopyFrom(payload)); }
        });
        byte[] envelope = Write(o => { o.WriteTag(1, WireFormat.WireType.LengthDelimited); o.WriteBytes(ByteString.CopyFrom(any)); });
        return Write(o => { o.WriteTag(EventTag, WireFormat.WireType.LengthDelimited); o.WriteBytes(ByteString.CopyFrom(envelope)); });
    }
}
#endif
