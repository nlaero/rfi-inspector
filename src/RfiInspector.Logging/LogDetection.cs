namespace RfiInspector.Logging;

/// <summary>
/// One tracked detection snapshot belonging to a <see cref="LogEvent"/>.
/// </summary>
public sealed class LogDetection
{
    public long Id { get; init; }

    public long EventId { get; init; }

    public double AudioHz { get; init; }

    public float SnrDb { get; init; }

    public string Classification { get; init; } = "Unknown";

    public int DurationMs { get; init; }

    public int TrackId { get; init; }

    /// <summary>Optional path to a band-limited WAV isolated for this interferer.</summary>
    public string? ClipPath { get; init; }
}
