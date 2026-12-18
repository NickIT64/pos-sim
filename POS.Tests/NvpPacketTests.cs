using POS.Shared;

namespace POS.Tests;

public class NvpPacketTests
{
    [Fact]
    public void Round_trips_values_with_separators_in_them()
    {
        var values = new Dictionary<string, string>
        {
            ["sg.MTI"] = "0200",
            ["sg.ITEM1NAME"] = "Cola | 500ml = cold",
            ["am.AMOUNT"] = "2.19",
            ["so.EMPTY"] = ""
        };

        var parsed = NvpPacket.Parse(NvpPacket.Serialize(values));

        Assert.Equal(values.Count, parsed.Count);
        foreach (var pair in values)
        {
            Assert.Equal(pair.Value, parsed[pair.Key]);
        }
    }

    [Fact]
    public void Keys_are_case_insensitive()
    {
        var parsed = NvpPacket.Parse("sg.MTI=0210");
        Assert.Equal("0210", parsed["SG.mti"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("garbage|=novalue|alsogarbage")]
    public void Junk_in_gives_an_empty_or_partial_packet_not_a_crash(string packet)
    {
        var parsed = NvpPacket.Parse(packet);
        Assert.Empty(parsed);
    }
}
