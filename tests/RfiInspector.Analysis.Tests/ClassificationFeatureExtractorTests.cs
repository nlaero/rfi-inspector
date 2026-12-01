using RfiInspector.Analysis;
using Xunit;

namespace RfiInspector.Analysis.Tests;

public class ClassificationFeatureExtractorTests
{
    [Fact]
    public void EstimateDominantSpacingHz_PrefersFt8Grid()
    {
        // Four FT8-like tones around 1200 Hz with ~6.25 Hz spacing.
        var tones = new List<double> { 1193.75, 1200.0, 1206.25, 1212.5 };
        float spacing = ClassificationFeatureExtractor.EstimateDominantSpacingHz(
            tones,
            preferredSpacingHz: 6.25f,
            maxSpacingHz: 20f);

        Assert.InRange(spacing, 5.5f, 7.0f);
    }

    [Fact]
    public void HasHarmonicFamily_Detects60HzSeries()
    {
        var peaks = new List<DetectedPeak>
        {
            new(10, 60, -40, -70, 30),
            new(20, 120, -42, -70, 28),
            new(30, 180, -44, -70, 26),
            new(40, 240, -45, -70, 25),
        };

        Assert.True(ClassificationFeatureExtractor.HasHarmonicFamily(
            trackHz: 180,
            peaks,
            fundamentalHz: 60,
            toleranceHz: 8f,
            minCount: 3));
    }

    [Fact]
    public void HasHarmonicFamily_RejectsUnrelatedPeaks()
    {
        var peaks = new List<DetectedPeak>
        {
            new(10, 700, -40, -70, 30),
            new(20, 1110, -42, -70, 28),
            new(30, 1800, -44, -70, 26),
        };

        Assert.False(ClassificationFeatureExtractor.HasHarmonicFamily(
            trackHz: 700,
            peaks,
            fundamentalHz: 60,
            toleranceHz: 8f,
            minCount: 3));
    }
}
