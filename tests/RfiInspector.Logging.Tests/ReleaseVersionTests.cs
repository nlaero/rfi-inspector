using RfiInspector.Logging;
using Xunit;

namespace RfiInspector.Logging.Tests;

public class ReleaseVersionTests
{
    [Theory]
    [InlineData("0.7.0", 0, 7, 0)]
    [InlineData("v0.7.0", 0, 7, 0)]
    [InlineData("V1.2.3", 1, 2, 3)]
    [InlineData("1.2.3+abc", 1, 2, 3)]
    [InlineData("1.2.3-beta.1", 1, 2, 3)]
    [InlineData("v1.0.0+gitsha", 1, 0, 0)]
    public void TryParse_AcceptsTagsAndInformationalVersions(string text, int major, int minor, int build)
    {
        Assert.True(ReleaseVersion.TryParse(text, out var version));
        Assert.Equal(major, version.Major);
        Assert.Equal(minor, version.Minor);
        Assert.Equal(build, version.Build);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-a-version")]
    public void TryParse_RejectsGarbage(string? text)
    {
        Assert.False(ReleaseVersion.TryParse(text, out _));
    }

    [Fact]
    public void TryParse_NewerReleaseComparesGreater()
    {
        Assert.True(ReleaseVersion.TryParse("v0.7.0", out var current));
        Assert.True(ReleaseVersion.TryParse("v0.8.0", out var latest));
        Assert.True(latest > current);
    }

    [Fact]
    public void NormalizeDisplay_StripsPrefixAndMetadata()
    {
        Assert.Equal("0.7.0", ReleaseVersion.NormalizeDisplay("v0.7.0+deadbeef"));
    }
}
