namespace RfiInspector.Logging;

/// <summary>
/// One persisted interference event (header row in <c>events</c>).
/// </summary>
public sealed class LogEvent
{
    public long Id { get; init; }

    public DateTimeOffset Utc { get; init; }

    public long RadioHz { get; init; }

    public string Mode { get; init; } = "UNK";

    public int InterfererCount { get; init; }

    public string? Notes { get; init; }

    public IReadOnlyList<LogDetection> Detections { get; init; } = Array.Empty<LogDetection>();
}
