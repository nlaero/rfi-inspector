using RfiInspector.Analysis;
using Xunit;

namespace RfiInspector.Analysis.Tests;

public class PeakDetectorTests
{
    [Fact]
    public void ToneAboveFloor_YieldsSinglePeak()
    {
        const int bins = 65;
        const double resolutionHz = 23.4375; // 48000/2048
        var magnitudes = Enumerable.Repeat(-70f, bins).ToArray();
        var floor = Enumerable.Repeat(-70f, bins).ToArray();

        int toneBin = 20; // ~469 Hz
        magnitudes[toneBin] = -40f;
        magnitudes[toneBin - 1] = -55f;
        magnitudes[toneBin + 1] = -55f;

        var peaks = PeakDetector.Detect(magnitudes, floor, resolutionHz, snrThresholdDb: 12f, minHz: 50, maxHz: 3000);

        Assert.Single(peaks);
        Assert.Equal(toneBin, peaks[0].Bin);
        Assert.InRange(peaks[0].SnrDb, 29f, 31f);
    }

    [Fact]
    public void TwoPeaks_AreBothReported()
    {
        const int bins = 129;
        const double resolutionHz = 10.0;
        var magnitudes = Enumerable.Repeat(-75f, bins).ToArray();
        var floor = Enumerable.Repeat(-75f, bins).ToArray();

        int a = 30;
        int b = 80;
        magnitudes[a] = -45f;
        magnitudes[a - 1] = -60f;
        magnitudes[a + 1] = -60f;
        magnitudes[b] = -50f;
        magnitudes[b - 1] = -62f;
        magnitudes[b + 1] = -62f;

        var peaks = PeakDetector.Detect(magnitudes, floor, resolutionHz, snrThresholdDb: 10f, minHz: 50, maxHz: 3000);

        Assert.Equal(2, peaks.Count);
        Assert.Contains(peaks, p => p.Bin == a);
        Assert.Contains(peaks, p => p.Bin == b);
    }

    [Fact]
    public void BelowThreshold_YieldsNoPeaks()
    {
        const int bins = 33;
        var magnitudes = Enumerable.Repeat(-70f, bins).ToArray();
        var floor = Enumerable.Repeat(-70f, bins).ToArray();
        magnitudes[10] = -65f;
        magnitudes[9] = -68f;
        magnitudes[11] = -68f;

        var peaks = PeakDetector.Detect(magnitudes, floor, frequencyResolutionHz: 20, snrThresholdDb: 12f, minHz: 50, maxHz: 3000);
        Assert.Empty(peaks);
    }
}
