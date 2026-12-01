using RfiInspector.Logging;
using Xunit;

namespace RfiInspector.Logging.Tests;

public sealed class ClipOnceTrackerTests
{
    [Fact]
    public void NeedingClip_FirstSighting_NeedsClip()
    {
        var tracker = new ClipOnceTracker();
        var d = new NewLogDetection
        {
            TrackId = 1,
            SourceKey = 800,
            AudioHz = 800,
            SnrDb = 15,
            Classification = "SteadyCarrier",
        };

        Assert.Single(tracker.NeedingClip([d]));
        tracker.MarkClipped(d);
        Assert.Empty(tracker.NeedingClip([d]));
    }

    [Fact]
    public void NeedingClip_TrackIdChurn_SameSource_DoesNotReclip()
    {
        var tracker = new ClipOnceTracker();
        var d1 = new NewLogDetection
        {
            TrackId = 1,
            SourceKey = 1470,
            AudioHz = 1470,
            SnrDb = 15,
            Classification = "PowerLineBuzz",
        };
        tracker.MarkClipped(d1);

        var d2 = new NewLogDetection
        {
            TrackId = 99,
            SourceKey = 1470,
            AudioHz = 1472,
            SnrDb = 15,
            Classification = "PowerLineBuzz",
        };
        Assert.Empty(tracker.NeedingClip([d2]));
    }

    [Fact]
    public void NeedingClip_SameSourceKey_SnrAndHzJitter_DoesNotReclip()
    {
        var tracker = new ClipOnceTracker();
        var t0 = DateTimeOffset.Parse("2026-11-30T18:00:00Z");
        var d1 = new NewLogDetection
        {
            TrackId = 1,
            SourceKey = 420,
            AudioHz = 418,
            SnrDb = 12.2f,
            Classification = "SteadyCarrier",
        };
        tracker.MarkClipped(d1, t0);

        // Simulate ~1 Hz event-logger ticks with RF SNR/offset flicker (the radio-pc flood).
        for (int i = 1; i <= 60; i++)
        {
            var tick = new NewLogDetection
            {
                TrackId = 1 + (i % 5),
                SourceKey = 420,
                AudioHz = 420 + ((i % 7) - 3),
                SnrDb = 10f + (i % 9) * 0.7f,
                Classification = "SteadyCarrier",
            };
            Assert.Empty(tracker.NeedingClip(
                [tick],
                t0.AddSeconds(i),
                TimeSpan.FromSeconds(15)));
        }
    }

    [Fact]
    public void NeedingClip_OnClassificationChange_NeedsNewClip()
    {
        var tracker = new ClipOnceTracker();
        var t0 = DateTimeOffset.Parse("2026-11-30T18:00:00Z");
        var d1 = new NewLogDetection
        {
            TrackId = 1,
            SourceKey = 800,
            AudioHz = 800,
            SnrDb = 15,
            Classification = "SteadyCarrier",
        };
        tracker.MarkClipped(d1, t0);

        var d2 = new NewLogDetection
        {
            TrackId = 1,
            SourceKey = 800,
            AudioHz = 802,
            SnrDb = 16,
            Classification = "PowerLineBuzz",
        };
        Assert.Single(tracker.NeedingClip([d2], t0.AddSeconds(20), TimeSpan.FromSeconds(15)));
    }

    [Fact]
    public void NeedingClip_ClassificationChange_HonorsMinInterval()
    {
        var tracker = new ClipOnceTracker();
        var t0 = DateTimeOffset.Parse("2026-11-30T18:00:00Z");
        var d1 = new NewLogDetection
        {
            TrackId = 1,
            SourceKey = 800,
            AudioHz = 800,
            SnrDb = 15,
            Classification = "SteadyCarrier",
        };
        tracker.MarkClipped(d1, t0);

        var d2 = new NewLogDetection
        {
            TrackId = 1,
            SourceKey = 800,
            AudioHz = 800,
            SnrDb = 15,
            Classification = "PowerLineBuzz",
        };
        Assert.Empty(tracker.NeedingClip([d2], t0.AddSeconds(5), TimeSpan.FromSeconds(15)));
        Assert.Single(tracker.NeedingClip([d2], t0.AddSeconds(15), TimeSpan.FromSeconds(15)));
    }

    [Fact]
    public void PruneInactive_BriefMiss_DoesNotAllowReclip()
    {
        var tracker = new ClipOnceTracker(pruneMissThreshold: 3);
        var d = new NewLogDetection
        {
            TrackId = 1,
            SourceKey = 800,
            AudioHz = 800,
            SnrDb = 15,
            Classification = "SteadyCarrier",
        };
        tracker.MarkClipped(d);
        tracker.PruneInactive(Array.Empty<int>());
        tracker.PruneInactive(Array.Empty<int>());
        Assert.Empty(tracker.NeedingClip([d]));

        // Source returns before threshold — state preserved.
        tracker.PruneInactive([800]);
        Assert.Empty(tracker.NeedingClip([d]));
    }

    [Fact]
    public void PruneInactive_AllowsReclipAfterSustainedGap()
    {
        var tracker = new ClipOnceTracker(pruneMissThreshold: 2);
        var d = new NewLogDetection
        {
            TrackId = 1,
            SourceKey = 800,
            AudioHz = 800,
            SnrDb = 15,
            Classification = "SteadyCarrier",
        };
        tracker.MarkClipped(d);
        tracker.PruneInactive(Array.Empty<int>());
        tracker.PruneInactive(Array.Empty<int>());
        Assert.Single(tracker.NeedingClip([d]));
    }
}
