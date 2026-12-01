using RfiInspector.Logging;
using Xunit;

namespace RfiInspector.Logging.Tests;

public sealed class ClipCaptureHelperTests
{
    [Fact]
    public void ShouldCapture_RequiresEnabledAndMatchingCategory()
    {
        var settings = new UserSettings
        {
            SaveAudioClips = true,
            ClipCategories = ["SteadyCarrier", "Unknown"],
        };

        Assert.False(ClipCaptureHelper.ShouldCapture(settings, Array.Empty<NewLogDetection>()));
        Assert.False(ClipCaptureHelper.ShouldCapture(
            settings,
            [new NewLogDetection { Classification = "Ft8Ft4", TrackId = 1 }]));
        Assert.True(ClipCaptureHelper.ShouldCapture(
            settings,
            [new NewLogDetection { Classification = "SteadyCarrier", TrackId = 2 }]));
    }

    [Fact]
    public void ShouldCapture_Disabled_ReturnsFalse()
    {
        var settings = new UserSettings
        {
            SaveAudioClips = false,
            ClipCategories = ["SteadyCarrier"],
        };

        Assert.False(ClipCaptureHelper.ShouldCapture(
            settings,
            [new NewLogDetection { Classification = "SteadyCarrier", TrackId = 1 }]));
    }

    [Fact]
    public void IntervalElapsed_RespectsMinInterval()
    {
        var settings = new UserSettings { ClipMinIntervalSeconds = 15 };
        var t0 = DateTimeOffset.Parse("2026-11-30T18:00:00Z");
        Assert.False(ClipCaptureHelper.IntervalElapsed(t0.AddSeconds(5), t0, settings));
        Assert.True(ClipCaptureHelper.IntervalElapsed(t0.AddSeconds(15), t0, settings));
    }

    [Fact]
    public void BuildClipFilePath_IncludesEventId()
    {
        string path = ClipCaptureHelper.BuildClipFilePath(
            "/tmp/clips",
            eventId: 42,
            DateTimeOffset.Parse("2026-11-30T18:00:00Z"));
        Assert.Contains("event-42-", path, StringComparison.Ordinal);
        Assert.EndsWith(".wav", path, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildClipFilePath_WithSourceKey_EncodesSource()
    {
        string path = ClipCaptureHelper.BuildClipFilePath(
            "/tmp/clips",
            eventId: 7,
            sourceKey: 1470,
            DateTimeOffset.Parse("2026-11-30T18:00:00Z"));
        Assert.Contains("event-7-src-1470-", path, StringComparison.Ordinal);
    }

    [Fact]
    public void MatchingDetections_ReturnsOnlyAllowListed()
    {
        var settings = new UserSettings
        {
            SaveAudioClips = true,
            ClipCategories = ["SteadyCarrier"],
        };

        var matched = ClipCaptureHelper.MatchingDetections(
            settings,
            [
                new NewLogDetection { Classification = "Ft8Ft4", TrackId = 1 },
                new NewLogDetection { Classification = "SteadyCarrier", TrackId = 2, AudioHz = 900 },
            ]);

        Assert.Single(matched);
        Assert.Equal(2, matched[0].TrackId);
    }
}
