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
            AudioHz = 800,
            SnrDb = 15,
            Classification = "SteadyCarrier",
        };

        Assert.Single(tracker.NeedingClip([d]));
        tracker.MarkClipped(d);
        Assert.Empty(tracker.NeedingClip([d]));
    }

    [Fact]
    public void NeedingClip_OnMeaningfulChange_NeedsNewClip()
    {
        var tracker = new ClipOnceTracker();
        var d1 = new NewLogDetection
        {
            TrackId = 1,
            AudioHz = 800,
            SnrDb = 15,
            Classification = "SteadyCarrier",
        };
        tracker.MarkClipped(d1);

        var d2 = new NewLogDetection
        {
            TrackId = 1,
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
            AudioHz = 800,
            SnrDb = 15,
            Classification = "SteadyCarrier",
        };
        tracker.MarkClipped(d);
        tracker.PruneInactive(Array.Empty<int>());
        Assert.Single(tracker.NeedingClip([d]));
    }
}
