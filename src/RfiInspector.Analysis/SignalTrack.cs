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
        int livedFrames,
        ClassificationResult classification = default,
        float envelopeVariationDb = 0f,
        int sourceKey = 0,
        int? familyId = null,
        string? familyHint = null)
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
        Classification = classification;
        EnvelopeVariationDb = Math.Max(0f, envelopeVariationDb);
        SourceKey = sourceKey;
        FamilyId = familyId;
        FamilyHint = familyHint;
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

    /// <summary>Rule-based (or future ML) classification for this track.</summary>
    public ClassificationResult Classification { get; }

    /// <summary>Peak-to-peak SNR swing observed while tracking (dB).</summary>
    public float EnvelopeVariationDb { get; }

    /// <summary>
    /// Durable source identity from audio-offset clustering (stable across <see cref="TrackId"/> churn).
    /// Typically the ~15 Hz bin center in Hz.
    /// </summary>
    public int SourceKey { get; }

    /// <summary>Optional display-only harmonic family id (null when ungrouped).</summary>
    public int? FamilyId { get; }

    /// <summary>Optional display-only harmonic family hint text.</summary>
    public string? FamilyHint { get; }

    /// <summary>Returns a copy of this track with an updated classification.</summary>
    public SignalTrack WithClassification(ClassificationResult classification) =>
        new(
            TrackId,
            FrequencyHz,
            SnrDb,
            Duration,
            Intermittency,
            IsActive,
            FirstSeenUtc,
            LastSeenUtc,
            HitCount,
            LivedFrames,
            classification,
            EnvelopeVariationDb,
            SourceKey,
            FamilyId,
            FamilyHint);

    /// <summary>Returns a copy with durable source identity / optional family hint.</summary>
    public SignalTrack WithSourceIdentity(
        int sourceKey,
        int? familyId = null,
        string? familyHint = null) =>
        new(
            TrackId,
            FrequencyHz,
            SnrDb,
            Duration,
            Intermittency,
            IsActive,
            FirstSeenUtc,
            LastSeenUtc,
            HitCount,
            LivedFrames,
            Classification,
            EnvelopeVariationDb,
            sourceKey,
            familyId,
            familyHint);
}
