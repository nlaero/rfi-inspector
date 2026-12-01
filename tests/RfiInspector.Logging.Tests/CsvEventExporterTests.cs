using RfiInspector.Logging;
using Xunit;

namespace RfiInspector.Logging.Tests;

public sealed class CsvEventExporterTests
{
    [Fact]
    public void Export_FlattensDetections()
    {
        var events = new[]
        {
            new LogEvent
            {
                Id = 1,
                Utc = DateTimeOffset.Parse("2026-11-30T18:00:00Z"),
                RadioHz = 14_250_000,
                Mode = "USB",
                InterfererCount = 1,
                Notes = "hello,world",
                ClipPath = @"C:\clips\event-1.wav",
                Detections =
                [
                    new LogDetection
                    {
                        Id = 10,
                        EventId = 1,
                        AudioHz = 800.5,
                        SnrDb = 12.25f,
                        Classification = "SteadyCarrier",
                        DurationMs = 1000,
                        TrackId = 3,
                        ClipPath = @"C:\clips\event-1-track-3.wav",
                    },
                ],
            },
        };

        string csv = CsvEventExporter.Export(events);
        Assert.Contains(CsvEventExporter.Header, csv, StringComparison.Ordinal);
        Assert.Contains("14250000", csv, StringComparison.Ordinal);
        Assert.Contains("\"hello,world\"", csv, StringComparison.Ordinal);
        Assert.Contains("SteadyCarrier", csv, StringComparison.Ordinal);
        Assert.Contains("800.5", csv, StringComparison.Ordinal);
        Assert.Contains("clip_path", csv, StringComparison.Ordinal);
        Assert.Contains("detection_clip_path", csv, StringComparison.Ordinal);
        Assert.Contains("event-1.wav", csv, StringComparison.Ordinal);
        Assert.Contains("event-1-track-3.wav", csv, StringComparison.Ordinal);
    }

    [Fact]
    public void Export_EventWithoutDetections_StillEmitsRow()
    {
        var events = new[]
        {
            new LogEvent
            {
                Id = 2,
                Utc = DateTimeOffset.Parse("2026-11-30T18:00:00Z"),
                RadioHz = 0,
                Mode = "UNK",
                InterfererCount = 0,
                Detections = Array.Empty<LogDetection>(),
            },
        };

        string csv = CsvEventExporter.Export(events);
        string[] lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("2,", lines[1], StringComparison.Ordinal);
    }
}
