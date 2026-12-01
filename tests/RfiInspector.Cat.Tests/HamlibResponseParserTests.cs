using RfiInspector.Cat;
using Xunit;

namespace RfiInspector.Cat.Tests;

public sealed class HamlibResponseParserTests
{
    [Theory]
    [InlineData("14250000\n", 14250000L)]
    [InlineData("14250000\nRPRT 0\n", 14250000L)]
    [InlineData("14.250e6\n", 14250000L)]
    public void TryParseFrequency_AcceptsCommonReplies(string response, long expectedHz)
    {
        Assert.True(HamlibResponseParser.TryParseFrequency(response, out long hz));
        Assert.Equal(expectedHz, hz);
    }

    [Fact]
    public void TryParseFrequency_RejectsEmptyAndErrors()
    {
        Assert.False(HamlibResponseParser.TryParseFrequency("", out _));
        Assert.False(HamlibResponseParser.TryParseFrequency("RPRT -1\n", out _));
    }

    [Fact]
    public void TryParseMode_ReadsModeAndPassband()
    {
        Assert.True(HamlibResponseParser.TryParseMode("USB\n2400\nRPRT 0\n", out string mode, out int pb));
        Assert.Equal(RadioMode.Usb, mode);
        Assert.Equal(2400, pb);
    }

    [Theory]
    [InlineData("USB-D\n2400\n", "DIG")]
    [InlineData("PKTUSB\n", "DIG")]
    [InlineData("CW\n500\n", "CW")]
    public void TryParseMode_NormalizesVariants(string response, string expected)
    {
        Assert.True(HamlibResponseParser.TryParseMode(response, out string mode, out _));
        Assert.Equal(expected, mode);
    }

    [Theory]
    [InlineData("RPRT 0", true)]
    [InlineData("14250000\nRPRT 0", true)]
    [InlineData("RPRT -4", false)]
    [InlineData("ok", true)]
    public void IsSuccessReport_HonorsRprt(string response, bool expected)
    {
        Assert.Equal(expected, HamlibResponseParser.IsSuccessReport(response));
    }
}
