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
    public void NeedingClip_SameSourceKey_OscillatingClassification_DoesNotReclip()
    {
        var tracker = new ClipOnceTracker();
        var t0 = DateTimeOffset.Parse("2026-11-30T18:00:00Z");
        string[] phenotypes = ["Impulse", "PowerLineBuzz", "Broadband", "Impulse", "PowerLineBuzz"];
        var d1 = new NewLogDetection
        {
            TrackId = 1,
            SourceKey = 800,
            AudioHz = 800,
            SnrDb = 15,
            Classification = phenotypes[0],
        };
        Assert.Single(tracker.NeedingClip([d1], t0, TimeSpan.FromSeconds(15)));
        tracker.MarkClipped(d1, t0);

        // radio-pc v0.8.8 failure mode: phenotype flips every min-interval rewrote WAVs.
        for (int i = 1; i <= 40; i++)
        {
            var tick = new NewLogDetection
            {
                TrackId = 1 + (i % 3),
                SourceKey = 800,
                AudioHz = 800 + ((i % 5) - 2),
                SnrDb = 14f + (i % 4),
                Classification = phenotypes[i % phenotypes.Length],
            };
            Assert.Empty(tracker.NeedingClip(
                [tick],
                t0.AddSeconds(i * 15),
                TimeSpan.FromSeconds(15)));
        }
    }

    [Fact]
    public void NeedingClip_ClassificationChange_DoesNotReclip()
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
        Assert.Empty(tracker.NeedingClip([d2], t0.AddSeconds(20), TimeSpan.FromSeconds(15)));
        Assert.Empty(tracker.NeedingClip([d2], t0.AddSeconds(60), TimeSpan.FromSeconds(15)));
    }

    [Fact]
    public void NeedingClip_DistinctSourceKeys_EachNeedsFirstClip()
    {
        var tracker = new ClipOnceTracker();
        var a = new NewLogDetection
        {
            TrackId = 1,
            SourceKey = 800,
            AudioHz = 800,
            SnrDb = 15,
            Classification = "Impulse",
        };
        var b = new NewLogDetection
        {
            TrackId = 2,
            SourceKey = 1200,
            AudioHz = 1200,
            SnrDb = 12,
            Classification = "PowerLineBuzz",
        };

        Assert.Equal(2, tracker.NeedingClip([a, b]).Count);
        tracker.MarkClipped(a);
        Assert.Single(tracker.NeedingClip([a, b]));
        tracker.MarkClipped(b);
        Assert.Empty(tracker.NeedingClip([a, b]));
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

    [Fact]
    public void Clear_AllowsReclip()
    {
        var tracker = new ClipOnceTracker();
        var d = new NewLogDetection
        {
            TrackId = 1,
            SourceKey = 800,
            AudioHz = 800,
            SnrDb = 15,
            Classification = "Broadband",
        };
        tracker.MarkClipped(d);
        Assert.Empty(tracker.NeedingClip([d]));
        tracker.Clear();
        Assert.Single(tracker.NeedingClip([d]));
    }
}
