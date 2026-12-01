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

    /// <summary>
    /// Durable source identity from audio-offset clustering. 0 means legacy/unknown.
    /// </summary>
    public int SourceKey { get; init; }

    /// <summary>Optional display-only harmonic family id.</summary>
    public int? FamilyId { get; init; }

    /// <summary>Optional operator label for this source (from <c>user_labels</c>).</summary>
    public string? UserLabel { get; init; }

    /// <summary>Optional path to a band-limited WAV isolated for this interferer.</summary>
    public string? ClipPath { get; init; }

    /// <summary>Effective identity for chart/color: <see cref="SourceKey"/> when set, else <see cref="TrackId"/>.</summary>
    public int IdentityKey => SourceKey > 0 ? SourceKey : TrackId;
}
