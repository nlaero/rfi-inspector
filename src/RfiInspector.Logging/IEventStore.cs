namespace RfiInspector.Logging;

/// <summary>
/// Persistent store for interference events and detections.
/// </summary>
public interface IEventStore : IDisposable
{
    string DatabasePath { get; }

    long InsertEvent(NewLogEvent evt);

    IReadOnlyList<LogEvent> GetRecentEvents(int limit = 100);

    IReadOnlyList<LogEvent> GetEventsBetween(DateTimeOffset fromUtc, DateTimeOffset toUtcInclusive);

    int CountEvents();
}
