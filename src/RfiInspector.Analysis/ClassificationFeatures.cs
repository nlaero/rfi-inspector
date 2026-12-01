namespace RfiInspector.Analysis;

/// <summary>
/// Hand-crafted (and testable) features describing one track in spectral / temporal context.
/// ML classifiers can consume the same shape later.
/// </summary>
public sealed class ClassificationFeatures
{
    public ClassificationFeatures(
        double frequencyHz,
        float snrDb,
        TimeSpan duration,
        float intermittency,
        float bandwidthHz,
        float envelopeVariationDb,
        float dominantToneSpacingHz,
        int nearbyPeakCount,
        bool has50HzHarmonicFamily,
        bool has60HzHarmonicFamily,
        float passbandOccupiedFraction,
        float passbandFloorElevationDb,
        float cyclePeriodHintSeconds = 0f)
    {
        if (bandwidthHz < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bandwidthHz));
        }

        if (intermittency is < 0f or > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(intermittency));
        }

        if (nearbyPeakCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(nearbyPeakCount));
        }

        if (passbandOccupiedFraction is < 0f or > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(passbandOccupiedFraction));
        }

        FrequencyHz = frequencyHz;
        SnrDb = snrDb;
        Duration = duration < TimeSpan.Zero ? TimeSpan.Zero : duration;
        Intermittency = intermittency;
        BandwidthHz = bandwidthHz;
        EnvelopeVariationDb = Math.Max(0f, envelopeVariationDb);
        DominantToneSpacingHz = Math.Max(0f, dominantToneSpacingHz);
        NearbyPeakCount = nearbyPeakCount;
        Has50HzHarmonicFamily = has50HzHarmonicFamily;
        Has60HzHarmonicFamily = has60HzHarmonicFamily;
        PassbandOccupiedFraction = passbandOccupiedFraction;
        PassbandFloorElevationDb = passbandFloorElevationDb;
        CyclePeriodHintSeconds = Math.Max(0f, cyclePeriodHintSeconds);
    }

    /// <summary>Audio-frequency offset of the track (Hz).</summary>
    public double FrequencyHz { get; }

    /// <summary>Latest peak SNR (dB above noise floor).</summary>
    public float SnrDb { get; }

    /// <summary>Observed track lifetime so far.</summary>
    public TimeSpan Duration { get; }

    /// <summary>Fraction of lived frames without a hit (0 = continuous).</summary>
    public float Intermittency { get; }

    /// <summary>Estimated occupied bandwidth around the peak (Hz).</summary>
    public float BandwidthHz { get; }

    /// <summary>Peak-to-peak SNR swing observed on the track (dB).</summary>
    public float EnvelopeVariationDb { get; }

    /// <summary>
    /// Dominant spacing (Hz) among nearby peaks when a regular grid is present; 0 if none.
    /// FT8/FT4 uses ~6.25 Hz tone spacing.
    /// </summary>
    public float DominantToneSpacingHz { get; }

    /// <summary>Number of other peaks near this track used for spacing / harmonic analysis.</summary>
    public int NearbyPeakCount { get; }

    /// <summary>True when active peaks form a 50 Hz harmonic series that includes this track.</summary>
    public bool Has50HzHarmonicFamily { get; }

    /// <summary>True when active peaks form a 60 Hz harmonic series that includes this track.</summary>
    public bool Has60HzHarmonicFamily { get; }

    /// <summary>Fraction of passband bins elevated above the noise floor by the SNR threshold.</summary>
    public float PassbandOccupiedFraction { get; }

    /// <summary>
    /// How much the current broadband floor sits above a quiet reference (dB). Positive = elevated.
    /// </summary>
    public float PassbandFloorElevationDb { get; }

    /// <summary>
    /// Estimated on/off cycle period in seconds when intermittency suggests a cadence (e.g. ~15 s FT8).
    /// Zero when unknown.
    /// </summary>
    public float CyclePeriodHintSeconds { get; }
}
