using RfiInspector.Analysis;
using Xunit;

namespace RfiInspector.Analysis.Tests;

public class RealFftTests
{
    [Fact]
    public void SyntheticTone_PeaksNearExpectedBin()
    {
        const int fftSize = 2048;
        const int sampleRate = 48000;
        const double toneHz = 1000.0;

        var config = new StftConfig(fftSize, hopSize: fftSize / 2);
        var analyzer = new SpectrumAnalyzer(config);
        analyzer.SetSampleRate(sampleRate);

        // Two FFT lengths of a pure tone so a full window is available after hop.
        var samples = new float[fftSize + config.HopSize];
        double phase = 0;
        double step = 2.0 * Math.PI * toneHz / sampleRate;
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = (float)Math.Sin(phase);
            phase += step;
        }

        analyzer.EnqueueSamples(samples);
        Assert.True(analyzer.TryProcess(out var frame));
        Assert.NotNull(frame);

        int peakBin = 0;
        float peakDb = float.NegativeInfinity;
        for (int i = 0; i < frame!.BinCount; i++)
        {
            if (frame.MagnitudesDb[i] > peakDb)
            {
                peakDb = frame.MagnitudesDb[i];
                peakBin = i;
            }
        }

        int expected = frame.HzToBin(toneHz);
        Assert.InRange(peakBin, expected - 1, expected + 1);
        Assert.True(peakDb > -20f, $"Peak dB too low: {peakDb}");
    }

    [Fact]
    public void Silence_StaysNearFloor()
    {
        const int fftSize = 512;
        var config = new StftConfig(fftSize, hopSize: 256, minDb: -100f, maxDb: 0f);
        var analyzer = new SpectrumAnalyzer(config);
        analyzer.SetSampleRate(48000);

        var silence = new float[fftSize + config.HopSize];
        analyzer.EnqueueSamples(silence);
        Assert.True(analyzer.TryProcess(out var frame));
        Assert.NotNull(frame);

        float max = frame!.MagnitudesDb.Max();
        Assert.True(max <= -90f, $"Silence max dB was {max}");
    }
}
