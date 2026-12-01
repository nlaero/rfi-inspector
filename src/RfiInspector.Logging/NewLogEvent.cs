namespace RfiInspector.Logging;

/// <summary>
/// Input payload for inserting an event + its detections.
/// </summary>
public sealed class NewLogEvent
{
    public DateTimeOffset Utc { get; init; } = DateTimeOffset.UtcNow;

    public long RadioHz { get; init; }

    public string Mode { get; init; } = "UNK";

    public int InterfererCount { get; init; }

    public string? Notes { get; init; }

    /// <summary>Optional path to a WAV clip captured with this event.</summary>
    public string? ClipPath { get; init; }

    public IReadOnlyList<NewLogDetection> Detections { get; init; } = Array.Empty<NewLogDetection>();
}

/// <summary>
/// Detection row to insert with a new event.
/// </summary>
public sealed class NewLogDetection
{
    public double AudioHz { get; init; }

    public float SnrDb { get; init; }

    public string Classification { get; init; } = "Unknown";

    public int DurationMs { get; init; }

    public int TrackId { get; init; }

    /// <summary>
    /// Durable source identity (audio-offset bin). Preferred over <see cref="TrackId"/> for
    /// colors, labels, and clip-once anti-flood.
    /// </summary>
    public int SourceKey { get; init; }

    /// <summary>Optional display-only harmonic family id.</summary>
    public int? FamilyId { get; init; }

    /// <summary>Optional path to a band-limited WAV isolated for this interferer.</summary>
    public string? ClipPath { get; init; }
}
