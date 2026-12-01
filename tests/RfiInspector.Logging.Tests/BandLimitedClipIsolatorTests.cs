using RfiInspector.Logging;
using Xunit;

namespace RfiInspector.Logging.Tests;

public sealed class BandLimitedClipIsolatorTests
{
    [Fact]
    public void Isolate_PreservesToneNearCenter_AttenuatesFarTone()
    {
        const int sampleRate = 8000;
        const int n = sampleRate; // 1 second
        var samples = new float[n];
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)sampleRate;
            // Strong tone at 1000 Hz + strong interferer-like tone at 2500 Hz.
            samples[i] = (float)(0.5 * Math.Sin(2 * Math.PI * 1000 * t)
                                 + 0.5 * Math.Sin(2 * Math.PI * 2500 * t));
        }

        float[] isolated = BandLimitedClipIsolator.Isolate(samples, sampleRate, centerHz: 1000, bandwidthHz: 200);
        Assert.Equal(n, isolated.Length);

        double energyNear = BandEnergy(isolated, sampleRate, 1000, halfBw: 80);
        double energyFar = BandEnergy(isolated, sampleRate, 2500, halfBw: 80);
        Assert.True(energyNear > energyFar * 3.0, $"near={energyNear:0.###} far={energyFar:0.###}");
    }

    [Fact]
    public void Isolate_Empty_ReturnsEmpty()
    {
        Assert.Empty(BandLimitedClipIsolator.Isolate(ReadOnlySpan<float>.Empty, 48000, 800));
    }

    [Fact]
    public void Isolate_InvalidCenter_PassThrough()
    {
        float[] input = [0.1f, -0.2f, 0.3f];
        float[] output = BandLimitedClipIsolator.Isolate(input, 48000, centerHz: -10);
        Assert.Equal(input, output);
    }

    private static double BandEnergy(float[] samples, int sampleRate, double centerHz, double halfBw)
    {
        // Goertzel-ish magnitude proxy: correlate with cos/sin over the buffer.
        double re = 0;
        double im = 0;
        double omega = 2 * Math.PI * centerHz / sampleRate;
        for (int i = 0; i < samples.Length; i++)
        {
            re += samples[i] * Math.Cos(omega * i);
            im += samples[i] * Math.Sin(omega * i);
        }

        // halfBw unused — single-bin energy is enough for this ratio test.
        _ = halfBw;
        return re * re + im * im;
    }
}
