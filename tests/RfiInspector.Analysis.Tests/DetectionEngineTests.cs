using RfiInspector.Analysis;
using Xunit;

namespace RfiInspector.Analysis.Tests;

public class DetectionEngineTests
{
    [Fact]
    public void SyntheticToneSpectrum_ProducesStableTrackAndOneInterferer()
    {
        var config = new DetectionConfig(
            noiseFloorHistoryFrames: 8,
            snrThresholdDb: 12f,
            peakAssociationHz: 50,
            interfererClusterHz: 80);
        var engine = new DetectionEngine(config);

        const int fftSize = 512;
        const int sampleRate = 48000;
        const int binCount = (fftSize / 2) + 1;
        double resolution = sampleRate / (double)fftSize;
        int toneBin = (int)Math.Round(1000.0 / resolution);

        DetectionResult? last = null;
        for (int frame = 0; frame < 16; frame++)
        {
            var magnitudes = Enumerable.Repeat(-75f, binCount).ToArray();
            // Mild noise variation so the rolling floor has something to work with.
            for (int i = 0; i < binCount; i++)
            {
                magnitudes[i] += (i % 7) * 0.1f;
            }

            magnitudes[toneBin] = -40f;
            magnitudes[toneBin - 1] = -55f;
            magnitudes[toneBin + 1] = -55f;

            var spectrum = new SpectrumFrame(
                magnitudes,
                sampleRate,
                fftSize,
                DateTimeOffset.UtcNow.AddMilliseconds(frame * 21),
                minDb: -100f,
                maxDb: 0f);

            last = engine.Process(spectrum);
        }

        Assert.NotNull(last);
        Assert.NotEmpty(last!.Peaks);
        Assert.Contains(last.Peaks, p => Math.Abs(p.Bin - toneBin) <= 1);
        Assert.True(last.Tracks.Count(t => t.IsActive) >= 1);
        Assert.Equal(1, last.ActiveInterfererCount);
        Assert.True(last.Tracks.First(t => t.IsActive).HitCount >= 5);
    }

    [Fact]
    public void TwoWellSeparatedTones_CountAsTwoInterferers()
    {
        var config = new DetectionConfig(
            noiseFloorHistoryFrames: 6,
            snrThresholdDb: 10f,
            interfererClusterHz: 80,
            signatureSnrToleranceDb: 18f);
        var engine = new DetectionEngine(config);

        const int fftSize = 1024;
        const int sampleRate = 48000;
        const int binCount = (fftSize / 2) + 1;
        double resolution = sampleRate / (double)fftSize;
        int binA = (int)Math.Round(600.0 / resolution);
        int binB = (int)Math.Round(1800.0 / resolution);

        DetectionResult? last = null;
        for (int frame = 0; frame < 12; frame++)
        {
            var magnitudes = Enumerable.Repeat(-78f, binCount).ToArray();
            PlaceTone(magnitudes, binA, peakDb: -42f);
            PlaceTone(magnitudes, binB, peakDb: -44f);

            last = engine.Process(new SpectrumFrame(
                magnitudes,
                sampleRate,
                fftSize,
                DateTimeOffset.UtcNow.AddMilliseconds(frame * 21),
                -100f,
                0f));
        }

        Assert.NotNull(last);
        Assert.Equal(2, last!.Peaks.Count);
        Assert.Equal(2, last.ActiveInterfererCount);
    }

    [Fact]
    public void NearbySimilarTracks_ClusterAsOneInterferer()
    {
        var config = new DetectionConfig(interfererClusterHz: 80, signatureSnrToleranceDb: 18f);
        var tracks = new List<SignalTrack>
        {
            MakeTrack(1, 1000, 25f, active: true),
            MakeTrack(2, 1025, 24f, active: true),
            MakeTrack(3, 2000, 20f, active: true),
        };

        Assert.Equal(2, InterfererClusterer.Count(tracks, config));
    }

    private static void PlaceTone(float[] magnitudes, int bin, float peakDb)
    {
        magnitudes[bin] = peakDb;
        magnitudes[bin - 1] = peakDb - 15f;
        magnitudes[bin + 1] = peakDb - 15f;
    }

    private static SignalTrack MakeTrack(int id, double hz, float snr, bool active)
    {
        var utc = DateTimeOffset.UtcNow;
        return new SignalTrack(
            id,
            hz,
            snr,
            TimeSpan.FromSeconds(1),
            intermittency: 0f,
            isActive: active,
            firstSeenUtc: utc,
            lastSeenUtc: utc,
            hitCount: 10,
            livedFrames: 10);
    }
}
