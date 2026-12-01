using RfiInspector.Logging;
using Xunit;

namespace RfiInspector.Logging.Tests;

public sealed class SqliteEventStoreTests : IDisposable
{
    private readonly string _path;
    private readonly SqliteEventStore _store;

    public SqliteEventStoreTests()
    {
        _path = Path.Combine(Path.GetTempPath(), "rfi-inspector-tests", Guid.NewGuid().ToString("N"), "events.db");
        _store = new SqliteEventStore(_path);
    }

    public void Dispose()
    {
        _store.Dispose();
        try
        {
            if (File.Exists(_path))
            {
                File.Delete(_path);
            }

            string? dir = Path.GetDirectoryName(_path);
            if (dir is not null && Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch
        {
            // Temp cleanup best-effort.
        }
    }

    [Fact]
    public void InsertAndRead_RoundTripsEventWithDetections()
    {
        var utc = DateTimeOffset.Parse("2026-11-30T18:00:00Z");
        long id = _store.InsertEvent(new NewLogEvent
        {
            Utc = utc,
            RadioHz = 14_250_000,
            Mode = "USB",
            InterfererCount = 2,
            Notes = "unit-test",
            Detections =
            [
                new NewLogDetection
                {
                    AudioHz = 800,
                    SnrDb = 18.5f,
                    Classification = "SteadyCarrier",
                    DurationMs = 1500,
                    TrackId = 7,
                },
                new NewLogDetection
                {
                    AudioHz = 1200,
                    SnrDb = 12.0f,
                    Classification = "PowerLineBuzz",
                    DurationMs = 900,
                    TrackId = 8,
                },
            ],
        });

        Assert.True(id > 0);
        Assert.Equal(1, _store.CountEvents());

        var recent = _store.GetRecentEvents(10);
        Assert.Single(recent);
        var evt = recent[0];
        Assert.Equal(id, evt.Id);
        Assert.Equal(14_250_000, evt.RadioHz);
        Assert.Equal("USB", evt.Mode);
        Assert.Equal(2, evt.InterfererCount);
        Assert.Equal("unit-test", evt.Notes);
        Assert.Equal(2, evt.Detections.Count);
        Assert.Contains(evt.Detections, d => d.TrackId == 7 && d.Classification == "SteadyCarrier");
        Assert.Contains(evt.Detections, d => Math.Abs(d.AudioHz - 1200) < 0.01);
    }

    [Fact]
    public void GetEventsBetween_FiltersByUtc()
    {
        _store.InsertEvent(new NewLogEvent
        {
            Utc = DateTimeOffset.Parse("2026-11-30T10:00:00Z"),
            RadioHz = 7_000_000,
            Mode = "LSB",
            InterfererCount = 1,
        });
        _store.InsertEvent(new NewLogEvent
        {
            Utc = DateTimeOffset.Parse("2026-11-30T12:00:00Z"),
            RadioHz = 7_100_000,
            Mode = "LSB",
            InterfererCount = 1,
        });

        var mid = _store.GetEventsBetween(
            DateTimeOffset.Parse("2026-11-30T11:00:00Z"),
            DateTimeOffset.Parse("2026-11-30T13:00:00Z"));

        Assert.Single(mid);
        Assert.Equal(7_100_000, mid[0].RadioHz);
    }

    [Fact]
    public void Schema_CreatesUserLabelsStub()
    {
        // Opening a second connection against the same file should see user_labels.
        using var probe = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={_path}");
        probe.Open();
        using var cmd = probe.CreateCommand();
        cmd.CommandText =
            "SELECT name FROM sqlite_master WHERE type='table' AND name='user_labels';";
        Assert.Equal("user_labels", cmd.ExecuteScalar());
    }

    [Fact]
    public void UpsertSourceLabel_RoundTripsAndAttachesOnRead()
    {
        long id = _store.InsertEvent(new NewLogEvent
        {
            Utc = DateTimeOffset.Parse("2026-11-30T20:00:00Z"),
            RadioHz = 28_074_000,
            Mode = "USB",
            InterfererCount = 1,
            Detections =
            [
                new NewLogDetection
                {
                    AudioHz = 1470,
                    SnrDb = 16,
                    Classification = "PowerLineBuzz",
                    DurationMs = 2000,
                    TrackId = 5,
                    SourceKey = 1470,
                },
            ],
        });

        _store.UpsertSourceLabel(1470, "LED shop light", DateTimeOffset.UtcNow, detectionId: null);
        Assert.Equal("LED shop light", _store.GetSourceLabel(1470));

        var evt = _store.GetRecentEvents(1)[0];
        Assert.Equal(id, evt.Id);
        Assert.Equal(1470, evt.Detections[0].SourceKey);
        Assert.Equal("LED shop light", evt.Detections[0].UserLabel);

        _store.UpsertSourceLabel(1470, "PSU A", DateTimeOffset.UtcNow);
        Assert.Equal("PSU A", _store.GetAllSourceLabels()[1470]);
    }

    [Fact]
    public void InsertAndUpdate_ClipPathRoundTrips()
    {
        long id = _store.InsertEvent(new NewLogEvent
        {
            Utc = DateTimeOffset.Parse("2026-11-30T19:00:00Z"),
            RadioHz = 14_074_000,
            Mode = "USB",
            InterfererCount = 1,
            ClipPath = null,
            Detections =
            [
                new NewLogDetection
                {
                    AudioHz = 900,
                    SnrDb = 20,
                    Classification = "SteadyCarrier",
                    DurationMs = 2000,
                    TrackId = 1,
                },
            ],
        });

        string clip = Path.Combine(Path.GetTempPath(), "rfi-clip-test.wav");
        _store.UpdateEventClipPath(id, clip);

        var recent = _store.GetRecentEvents(5);
        Assert.Single(recent);
        Assert.Equal(clip, recent[0].ClipPath);
    }

    [Fact]
    public void UpdateDetectionClipPath_RoundTripsPerTrack()
    {
        long id = _store.InsertEvent(new NewLogEvent
        {
            Utc = DateTimeOffset.Parse("2026-11-30T19:30:00Z"),
            RadioHz = 14_074_000,
            Mode = "USB",
            InterfererCount = 2,
            Detections =
            [
                new NewLogDetection
                {
                    AudioHz = 800,
                    SnrDb = 18,
                    Classification = "SteadyCarrier",
                    DurationMs = 1000,
                    TrackId = 11,
                },
                new NewLogDetection
                {
                    AudioHz = 1600,
                    SnrDb = 14,
                    Classification = "PowerLineBuzz",
                    DurationMs = 800,
                    TrackId = 12,
                },
            ],
        });

        string clipA = Path.Combine(Path.GetTempPath(), "track-11.wav");
        string clipB = Path.Combine(Path.GetTempPath(), "track-12.wav");
        _store.UpdateDetectionClipPath(id, trackId: 11, clipA);
        _store.UpdateDetectionClipPath(id, trackId: 12, clipB);
        _store.UpdateEventClipPath(id, clipA);

        var evt = _store.GetRecentEvents(1)[0];
        Assert.Equal(clipA, evt.ClipPath);
        Assert.Equal(clipA, evt.Detections.Single(d => d.TrackId == 11).ClipPath);
        Assert.Equal(clipB, evt.Detections.Single(d => d.TrackId == 12).ClipPath);
    }

    [Fact]
    public void Schema_MigratesClipPathOntoLegacyEventsTable()
    {
        // Simulate a Milestone 5 DB (events without clip_path), then reopen with current store.
        string legacyDir = Path.Combine(Path.GetTempPath(), "rfi-inspector-tests", Guid.NewGuid().ToString("N"));
        string legacyPath = Path.Combine(legacyDir, "events.db");
        Directory.CreateDirectory(legacyDir);
        try
        {
            using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={legacyPath}"))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText =
                    """
                    CREATE TABLE events (
                        id INTEGER PRIMARY KEY AUTOINCREMENT,
                        utc TEXT NOT NULL,
                        radio_hz INTEGER NOT NULL,
                        mode TEXT NOT NULL,
                        interferer_count INTEGER NOT NULL,
                        notes TEXT
                    );
                    """;
                cmd.ExecuteNonQuery();
            }

            using var store = new SqliteEventStore(legacyPath);
            long id = store.InsertEvent(new NewLogEvent
            {
                Utc = DateTimeOffset.UtcNow,
                RadioHz = 7_000_000,
                Mode = "LSB",
                InterfererCount = 0,
                ClipPath = "/tmp/legacy-clip.wav",
            });
            Assert.True(id > 0);
            Assert.Equal("/tmp/legacy-clip.wav", store.GetRecentEvents(1)[0].ClipPath);
        }
        finally
        {
            try
            {
                if (Directory.Exists(legacyDir))
                {
                    Directory.Delete(legacyDir, recursive: true);
                }
            }
            catch
            {
                // Best-effort.
            }
        }
    }
}
