using RfiInspector.Analysis;
using Xunit;

namespace RfiInspector.Analysis.Tests;

public sealed class ModeFamilyResolverTests
{
    [Theory]
    [InlineData("CW", ModeFamily.Cw)]
    [InlineData("CWR", ModeFamily.Cw)]
    [InlineData("CW-R", ModeFamily.Cw)]
    [InlineData("DIGU", ModeFamily.Digital)]
    [InlineData("DATA", ModeFamily.Digital)]
    [InlineData("PKT", ModeFamily.Digital)]
    [InlineData("RTTY", ModeFamily.Digital)]
    [InlineData("AM", ModeFamily.Voice)]
    [InlineData("FM", ModeFamily.Voice)]
    public void Resolve_MapsExplicitModes(string mode, ModeFamily expected)
    {
        var result = ModeFamilyResolver.Resolve(mode, dialHz: 14_250_000);
        Assert.Equal(expected, result.Family);
        Assert.False(result.IsUnknown);
    }

    [Fact]
    public void Resolve_UsbAt28074_IsDigital()
    {
        var result = ModeFamilyResolver.Resolve("USB", 28_074_000);
        Assert.Equal(ModeFamily.Digital, result.Family);
        Assert.True(result.UsedDialHeuristic);
    }

    [Fact]
    public void Resolve_UsbAtPhoneDial_IsVoice()
    {
        var result = ModeFamilyResolver.Resolve("USB", 14_250_000);
        Assert.Equal(ModeFamily.Voice, result.Family);
        Assert.True(result.UsedDialHeuristic);
    }

    [Fact]
    public void Resolve_LsbNearFt8_IsDigital()
    {
        // Within ±500 Hz of 7.074 MHz FT8.
        var result = ModeFamilyResolver.Resolve("LSB", 7_074_200);
        Assert.Equal(ModeFamily.Digital, result.Family);
    }

    [Fact]
    public void Resolve_Unknown_IsAmbiguous()
    {
        var result = ModeFamilyResolver.Resolve("UNK", 0);
        Assert.Null(result.Family);
        Assert.True(result.IsUnknown);
        Assert.Contains("unknown", result.Reason, StringComparison.OrdinalIgnoreCase);
    }
}
