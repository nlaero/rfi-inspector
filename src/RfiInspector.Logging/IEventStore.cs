namespace RfiInspector.Logging;

/// <summary>
/// Persistent store for interference events and detections.
/// </summary>
public interface IEventStore : IDisposable
{
    string DatabasePath { get; }

    long InsertEvent(NewLogEvent evt);

    /// <summary>Attaches a WAV clip path to an existing event (best-effort after insert).</summary>
    void UpdateEventClipPath(long eventId, string clipPath);

    /// <summary>
    /// Attaches a band-limited WAV path to the detection row matching
    /// <paramref name="eventId"/> + <paramref name="trackId"/>.
    /// </summary>
    void UpdateDetectionClipPath(long eventId, int trackId, string clipPath);

    IReadOnlyList<LogEvent> GetRecentEvents(int limit = 100);

    IReadOnlyList<LogEvent> GetEventsBetween(DateTimeOffset fromUtc, DateTimeOffset toUtcInclusive);

    int CountEvents();
}
