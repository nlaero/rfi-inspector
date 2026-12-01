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
    public void NeedingClip_OnMeaningfulChange_NeedsNewClip()
    {
        var tracker = new ClipOnceTracker();
        var d1 = new NewLogDetection
        {
            TrackId = 1,
            SourceKey = 800,
            AudioHz = 800,
            SnrDb = 15,
            Classification = "SteadyCarrier",
        };
        tracker.MarkClipped(d1);

        var d2 = new NewLogDetection
        {
            TrackId = 1,
            SourceKey = 800,
            AudioHz = 900,
            SnrDb = 15,
            Classification = "SteadyCarrier",
        };
        Assert.Single(tracker.NeedingClip([d2]));
    }

    [Fact]
    public void PruneInactive_AllowsReclipAfterGap()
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
        tracker.MarkClipped(d);
        tracker.PruneInactive(Array.Empty<int>());
        Assert.Single(tracker.NeedingClip([d]));
    }
}
