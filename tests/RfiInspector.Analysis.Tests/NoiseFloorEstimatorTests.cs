using RfiInspector.Analysis;
using Xunit;

namespace RfiInspector.Analysis.Tests;

public class NoiseFloorEstimatorTests
{
    [Fact]
    public void BroadbandPercentile_IgnoresSparseTone()
    {
        var config = new DetectionConfig(noiseFloorPercentile: 20f, noiseFloorHistoryFrames: 8);
        var estimator = new NoiseFloorEstimator(config);
        var floor = new float[64];

        for (int f = 0; f < 8; f++)
        {
            var spectrum = Enumerable.Repeat(-80f, 64).ToArray();
            spectrum[20] = -30f; // strong tone in one bin
            estimator.Update(spectrum, floor);
        }

        Assert.True(floor[20] < -60f, $"Floor followed the tone: {floor[20]}");
        Assert.True(floor[10] < -60f);
    }

    [Fact]
    public void PercentileRank_IsWithinBounds()
    {
        Assert.Equal(0, NoiseFloorEstimator.PercentileRank(1, 20f));
        Assert.InRange(NoiseFloorEstimator.PercentileRank(10, 20f), 0, 9);
        Assert.Equal(9, NoiseFloorEstimator.PercentileRank(10, 100f));
    }
}
