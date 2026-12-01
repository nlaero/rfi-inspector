using RfiInspector.Cat;
using Xunit;

namespace RfiInspector.Cat.Tests;

public sealed class KenwoodCatParserTests
{
    [Fact]
    public void TryParse_FaReply()
    {
        Assert.True(KenwoodCatParser.TryParse("FA00014250000;", out long hz, out string? mode));
        Assert.Equal(14_250_000L, hz);
        Assert.Null(mode);
    }

    [Fact]
    public void TryParse_PrefersLastFaInBuffer()
    {
        const string chunk = "FA00014000000;FA00014250000;";
        Assert.True(KenwoodCatParser.TryParse(chunk, out long hz, out _));
        Assert.Equal(14_250_000L, hz);
    }

    [Fact]
    public void TryParse_IfStatusIncludesMode()
    {
        // Minimal IF body: 11-digit freq + padding to mode nibble at index 29 = '2' (USB).
        string body = "00014250000" + new string('0', 18) + "2" + "0000000";
        string chunk = "IF" + body + ";";
        Assert.True(KenwoodCatParser.TryParse(chunk, out long hz, out string? mode));
        Assert.Equal(14_250_000L, hz);
        Assert.Equal(RadioMode.Usb, mode);
    }

    [Theory]
    [InlineData('1', "LSB")]
    [InlineData('2', "USB")]
    [InlineData('3', "CW")]
    [InlineData('5', "AM")]
    public void MapKenwoodMode_KnownCodes(char code, string expected)
    {
        Assert.Equal(expected, KenwoodCatParser.MapKenwoodMode(code));
    }
}
