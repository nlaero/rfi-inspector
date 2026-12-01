using RfiInspector.Logging;
using Xunit;

namespace RfiInspector.Logging.Tests;

public sealed class DetectionEventLoggerTests
{
    [Fact]
    public void Consider_SkipsWhenIdle()
    {
        var store = new MemoryStore();
        var logger = new DetectionEventLogger(store, TimeSpan.FromSeconds(5));

        Assert.Null(logger.Consider(
            DateTimeOffset.UtcNow,
            radioHz: 14_250_000,
            mode: "USB",
            interfererCount: 0,
            activeDetections: Array.Empty<NewLogDetection>()));
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void Consider_DebouncesUnchangedSnapshots_UntilInterval()
    {
        var store = new MemoryStore();
        var logger = new DetectionEventLogger(store, TimeSpan.FromSeconds(5));
        var t0 = DateTimeOffset.Parse("2026-11-30T18:00:00Z");
        var dets = new[]
        {
            new NewLogDetection
            {
                AudioHz = 800,
                SnrDb = 15,
                Classification = "SteadyCarrier",
                DurationMs = 500,
                TrackId = 1,
            },
        };

        Assert.NotNull(logger.Consider(t0, 14_250_000, "USB", 1, dets));
        Assert.Null(logger.Consider(t0.AddSeconds(1), 14_250_000, "USB", 1, dets));
        Assert.Equal(1, store.Count);

        // After min interval, same signature writes again (rolling history).
        Assert.NotNull(logger.Consider(t0.AddSeconds(6), 14_250_000, "USB", 1, dets));
        Assert.Equal(2, store.Count);
    }

    [Fact]
    public void Consider_WritesSoonerWhenSignatureChanges()
    {
        var store = new MemoryStore();
        var logger = new DetectionEventLogger(store, TimeSpan.FromSeconds(5));
        var t0 = DateTimeOffset.Parse("2026-11-30T18:00:00Z");

        Assert.NotNull(logger.Consider(
            t0,
            14_250_000,
            "USB",
            1,
            [new NewLogDetection { AudioHz = 800, SnrDb = 15, Classification = "SteadyCarrier", DurationMs = 100, TrackId = 1 }]));

        Assert.NotNull(logger.Consider(
            t0.AddSeconds(2),
            14_250_000,
            "USB",
            2,
            [
                new NewLogDetection { AudioHz = 800, SnrDb = 15, Classification = "SteadyCarrier", DurationMs = 100, TrackId = 1 },
                new NewLogDetection { AudioHz = 1200, SnrDb = 10, Classification = "PowerLineBuzz", DurationMs = 100, TrackId = 2 },
            ]));

        Assert.Equal(2, store.Count);
    }

    private sealed class MemoryStore : IEventStore
    {
        private long _next = 1;

        public string DatabasePath => ":memory:";

        public int Count { get; private set; }

        public long InsertEvent(NewLogEvent evt)
        {
            Count++;
            return _next++;
        }

        public void UpdateEventClipPath(long eventId, string clipPath)
        {
        }

        public void UpdateDetectionClipPath(long eventId, int trackId, string clipPath)
        {
        }

        public void UpsertSourceLabel(int sourceKey, string label, DateTimeOffset utc, long? detectionId = null)
        {
        }

        public string? GetSourceLabel(int sourceKey) => null;

        public IReadOnlyDictionary<int, string> GetAllSourceLabels() =>
            new Dictionary<int, string>();

        public IReadOnlyList<LogEvent> GetRecentEvents(int limit = 100) => Array.Empty<LogEvent>();

        public IReadOnlyList<LogEvent> GetEventsBetween(DateTimeOffset fromUtc, DateTimeOffset toUtcInclusive) =>
            Array.Empty<LogEvent>();

        public int CountEvents() => Count;

        public void Dispose()
        {
        }
    }
}
