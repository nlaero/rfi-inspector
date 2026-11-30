using RfiInspector.Analysis;
using Xunit;

namespace RfiInspector.Analysis.Tests;

public class PeakTrackerTests
{
    [Fact]
    public void Continuity_AssociatesNearbyPeaksIntoOneTrack()
    {
        var config = new DetectionConfig(peakAssociationHz: 40, maxMissFrames: 5);
        var tracker = new PeakTracker(config);
        var t0 = DateTimeOffset.Parse("2026-11-30T12:00:00Z");

        var frame1 = tracker.Update(
            new[] { new DetectedPeak(40, 1000, -40f, -70f, 30f) },
            t0);
        Assert.Single(frame1);
        int id = frame1[0].TrackId;

        var frame2 = tracker.Update(
            new[] { new DetectedPeak(41, 1010, -41f, -70f, 29f) },
            t0.AddMilliseconds(21));
        var active = Assert.Single(frame2, t => t.IsActive);
        Assert.Equal(id, active.TrackId);
        Assert.Equal(2, active.HitCount);
    }

    [Fact]
    public void DistantPeaks_CreateSeparateTracks()
    {
        var tracker = new PeakTracker(new DetectionConfig(peakAssociationHz: 40));
        var utc = DateTimeOffset.UtcNow;

        var tracks = tracker.Update(
            new[]
            {
                new DetectedPeak(20, 500, -40f, -70f, 30f),
                new DetectedPeak(60, 1500, -42f, -70f, 28f),
            },
            utc);

        Assert.Equal(2, tracks.Count(t => t.IsActive));
    }

    [Fact]
    public void Misses_DeactivateTrack()
    {
        var config = new DetectionConfig(maxMissFrames: 3, recentTrackKeepFrames: 50);
        var tracker = new PeakTracker(config);
        var utc = DateTimeOffset.UtcNow;

        tracker.Update(new[] { new DetectedPeak(40, 1000, -40f, -70f, 30f) }, utc);
        for (int i = 0; i < 3; i++)
        {
            tracker.Update(Array.Empty<DetectedPeak>(), utc.AddMilliseconds(20 * (i + 1)));
        }

        var tracks = tracker.Update(Array.Empty<DetectedPeak>(), utc.AddMilliseconds(100));
        Assert.DoesNotContain(tracks, t => t.IsActive);
        Assert.Contains(tracks, t => !t.IsActive && t.HitCount == 1);
    }
}
