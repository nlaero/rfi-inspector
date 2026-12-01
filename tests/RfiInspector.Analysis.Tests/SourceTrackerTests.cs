using RfiInspector.Analysis;
using Xunit;

namespace RfiInspector.Analysis.Tests;

public sealed class SourceTrackerTests
{
    [Fact]
    public void BinKey_RoundsToFifteenHz()
    {
        Assert.Equal(1470, SourceIdentity.BinKey(1472));
        Assert.Equal(1470, SourceIdentity.BinKey(1463));
        Assert.Equal(1485, SourceIdentity.BinKey(1480));
    }

    [Fact]
    public void Assign_ReattachesAcrossTrackIdChurn()
    {
        var tracker = new SourceTracker();
        var first = MakeTrack(trackId: 1, hz: 1470, active: true);
        var assigned1 = tracker.Assign([first]);
        Assert.Equal(1470, assigned1[0].SourceKey);

        // Same offset, new ephemeral track id (dropout / re-association).
        var second = MakeTrack(trackId: 99, hz: 1473, active: true);
        var assigned2 = tracker.Assign([second]);
        Assert.Equal(1470, assigned2[0].SourceKey);
    }

    [Fact]
    public void Assign_KeepsDistinctOffsetsSeparate()
    {
        var tracker = new SourceTracker();
        var tracks = new[]
        {
            MakeTrack(1, 525, true),
            MakeTrack(2, 1470, true),
            MakeTrack(3, 2535, true),
        };

        var assigned = tracker.Assign(tracks);
        var keys = assigned.Select(t => t.SourceKey).Distinct().OrderBy(k => k).ToList();
        Assert.Equal(3, keys.Count);
        Assert.Contains(525, keys);
        Assert.Contains(1470, keys);
        Assert.Contains(2535, keys);
    }

    [Fact]
    public void Assign_AttachesFamilyHintWithoutCollapsingSources()
    {
        var tracker = new SourceTracker();
        // Dense 60 Hz comb with shared residual 0.
        var tracks = Enumerable.Range(1, 8)
            .Select(i => MakeTrack(i, hz: 60.0 * i, active: true))
            .ToList();

        var assigned = tracker.Assign(tracks);
        Assert.Equal(8, assigned.Select(t => t.SourceKey).Distinct().Count());
        Assert.True(assigned.Count(t => t.FamilyId is not null) >= 3);
        Assert.Contains(assigned, t => !string.IsNullOrWhiteSpace(t.FamilyHint));
    }

    private static SignalTrack MakeTrack(int trackId, double hz, bool active) =>
        new(
            trackId,
            hz,
            snrDb: 18f,
            duration: TimeSpan.FromSeconds(2),
            intermittency: 0.1f,
            isActive: active,
            firstSeenUtc: DateTimeOffset.UtcNow.AddSeconds(-2),
            lastSeenUtc: DateTimeOffset.UtcNow,
            hitCount: 10,
            livedFrames: 12,
            classification: new ClassificationResult(SignalCategory.PowerLineBuzz, 0.8f, "test"));
}
