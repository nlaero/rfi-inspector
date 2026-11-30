using RfiInspector.Analysis;
using Xunit;

namespace RfiInspector.Analysis.Tests;

public class HannWindowTests
{
    [Fact]
    public void HannWindow_EndsNearZero_PeaksNearOneAtCenter()
    {
        var window = new HannWindow(2048);
        var w = window.Weights;

        Assert.Equal(0f, w[0], precision: 5);
        Assert.Equal(0f, w[^1], precision: 5);
        Assert.True(w[1024] > 0.999f);
    }

    [Fact]
    public void Apply_MultipliesSampleWise()
    {
        var window = new HannWindow(8);
        var samples = new float[8];
        Array.Fill(samples, 1f);
        var dest = new float[8];

        window.Apply(samples, dest);

        Assert.Equal(window.Weights.ToArray(), dest);
    }
}
