using RfiInspector.Logging;
using Xunit;

namespace RfiInspector.Logging.Tests;

public sealed class BandLimitedClipIsolatorTests
{
    [Fact]
    public void Isolate_PreservesToneNearCenter_StronglyAttenuatesFarTone()
    {
        const int sampleRate = 8000;
        const int n = sampleRate; // 1 second
        var samples = new float[n];
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)sampleRate;
            // Equal-level tones at 1000 Hz (wanted) and 2500 Hz (reject).
            samples[i] = (float)(0.5 * Math.Sin(2 * Math.PI * 1000 * t)
                                 + 0.5 * Math.Sin(2 * Math.PI * 2500 * t));
        }

        float[] isolated = BandLimitedClipIsolator.Isolate(samples, sampleRate, centerHz: 1000);
        Assert.Equal(n, isolated.Length);

        double energyNear = BandEnergy(isolated, sampleRate, 1000);
        double energyFar = BandEnergy(isolated, sampleRate, 2500);
        Assert.True(
            energyNear > energyFar * 40.0,
            $"Expected strong isolation; near={energyNear:0.###} far={energyFar:0.###}");
    }

    [Fact]
    public void Isolate_RejectsNeighboringTone_WithinSamePassbandAudio()
    {
        const int sampleRate = 48_000;
        const int n = sampleRate;
        var samples = new float[n];
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)sampleRate;
            // Wanted carrier at 800 Hz; neighbor at 1200 Hz (400 Hz away — must not dominate clip).
            samples[i] = (float)(0.4 * Math.Sin(2 * Math.PI * 800 * t)
                                 + 0.4 * Math.Sin(2 * Math.PI * 1200 * t));
        }

        float[] isolated = BandLimitedClipIsolator.Isolate(
            samples,
            sampleRate,
            centerHz: 800,
            bandwidthHz: BandLimitedClipIsolator.DefaultBandwidthHz);

        double energyWanted = BandEnergy(isolated, sampleRate, 800);
        double energyNeighbor = BandEnergy(isolated, sampleRate, 1200);
        Assert.True(
            energyWanted > energyNeighbor * 15.0,
            $"Neighbor leak; wanted={energyWanted:0.###} neighbor={energyNeighbor:0.###}");
    }

    [Fact]
    public void DefaultBandwidth_IsTight()
    {
        Assert.True(BandLimitedClipIsolator.DefaultBandwidthHz <= 100.0);
        Assert.True(BandLimitedClipIsolator.DefaultFilterOrder >= 4);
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

    private static double BandEnergy(float[] samples, int sampleRate, double centerHz)
    {
        double re = 0;
        double im = 0;
        double omega = 2 * Math.PI * centerHz / sampleRate;
        // Skip filter transient at the start/end of the bidirectional pass.
        int start = samples.Length / 10;
        int end = samples.Length - start;
        for (int i = start; i < end; i++)
        {
            re += samples[i] * Math.Cos(omega * i);
            im += samples[i] * Math.Sin(omega * i);
        }

        return re * re + im * im;
    }
}
