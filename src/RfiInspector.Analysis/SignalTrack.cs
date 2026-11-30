namespace RfiInspector.Analysis;

/// <summary>
/// A peak tracked across successive STFT frames (UI / logging snapshot).
/// </summary>
public sealed class SignalTrack
{
    public SignalTrack(
        int trackId,
        double frequencyHz,
        float snrDb,
        TimeSpan duration,
        float intermittency,
        bool isActive,
        DateTimeOffset firstSeenUtc,
        DateTimeOffset lastSeenUtc,
        int hitCount,
        int livedFrames)
    {
        TrackId = trackId;
        FrequencyHz = frequencyHz;
        SnrDb = snrDb;
        Duration = duration;
        Intermittency = intermittency;
        IsActive = isActive;
        FirstSeenUtc = firstSeenUtc;
        LastSeenUtc = lastSeenUtc;
        HitCount = hitCount;
        LivedFrames = livedFrames;
    }

    public int TrackId { get; }

    /// <summary>Smoothed audio-frequency offset (Hz) of the tracked peak.</summary>
    public double FrequencyHz { get; }

    /// <summary>Peak SNR (dB above noise floor) from the most recent hit.</summary>
    public float SnrDb { get; }

    public TimeSpan Duration { get; }

    /// <summary>
    /// Fraction of lived frames without a hit (0 = continuous, approaching 1 = sparse).
    /// </summary>
    public float Intermittency { get; }

    public bool IsActive { get; }

    public DateTimeOffset FirstSeenUtc { get; }

    public DateTimeOffset LastSeenUtc { get; }

    public int HitCount { get; }

    public int LivedFrames { get; }
}
