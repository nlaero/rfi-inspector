using RfiInspector.Analysis;
using Xunit;

namespace RfiInspector.Analysis.Tests;

public class DetectionClassificationTests
{
    [Fact]
    public void SyntheticSteadyTone_TrackClassifiesAsSteadyCarrier()
    {
        var engine = new DetectionEngine(
            new DetectionConfig(noiseFloorHistoryFrames: 8, snrThresholdDb: 12f));

        const int fftSize = 2048;
        const int sampleRate = 48000;
        const int binCount = (fftSize / 2) + 1;
        double resolution = sampleRate / (double)fftSize;
        int toneBin = (int)Math.Round(1000.0 / resolution);

        DetectionResult? last = null;
        var start = DateTimeOffset.UtcNow;
        // ~1 s of frames at ~21 ms hop equivalent timing.
        for (int frame = 0; frame < 50; frame++)
        {
            var magnitudes = Enumerable.Repeat(-78f, binCount).ToArray();
            for (int i = 0; i < binCount; i++)
            {
                magnitudes[i] += (i % 5) * 0.05f;
            }

            magnitudes[toneBin] = -40f;
            magnitudes[toneBin - 1] = -55f;
            magnitudes[toneBin + 1] = -55f;

            last = engine.Process(new SpectrumFrame(
                magnitudes,
                sampleRate,
                fftSize,
                start.AddMilliseconds(frame * 21),
                -100f,
                0f));
        }

        Assert.NotNull(last);
        var active = last!.Tracks.Where(t => t.IsActive).ToList();
        Assert.NotEmpty(active);
        Assert.Contains(active, t => t.Classification.Category == SignalCategory.SteadyCarrier);
    }
}
