namespace RfiInspector.Analysis;

/// <summary>
/// Tunable detection / tracking parameters for Milestone 3.
/// </summary>
public sealed class DetectionConfig
{
    public const float DefaultNoiseFloorPercentile = 20f;
    public const int DefaultNoiseFloorHistoryFrames = 32;
    public const float DefaultSnrThresholdDb = 12f;
    public const double DefaultPeakAssociationHz = 40.0;
    public const int DefaultMaxMissFrames = 8;
    public const double DefaultInterfererClusterHz = 80.0;
    public const float DefaultSignatureSnrToleranceDb = 18f;
    public const double DefaultMinDetectHz = 50.0;
    public const double DefaultMaxDetectHz = 3000.0;
    public const int DefaultRecentTrackKeepFrames = 90;

    public DetectionConfig(
        float noiseFloorPercentile = DefaultNoiseFloorPercentile,
        int noiseFloorHistoryFrames = DefaultNoiseFloorHistoryFrames,
        float snrThresholdDb = DefaultSnrThresholdDb,
        double peakAssociationHz = DefaultPeakAssociationHz,
        int maxMissFrames = DefaultMaxMissFrames,
        double interfererClusterHz = DefaultInterfererClusterHz,
        float signatureSnrToleranceDb = DefaultSignatureSnrToleranceDb,
        double minDetectHz = DefaultMinDetectHz,
        double maxDetectHz = DefaultMaxDetectHz,
        int recentTrackKeepFrames = DefaultRecentTrackKeepFrames)
    {
        if (noiseFloorPercentile is < 0f or > 100f)
        {
            throw new ArgumentOutOfRangeException(nameof(noiseFloorPercentile));
        }

        if (noiseFloorHistoryFrames < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(noiseFloorHistoryFrames));
        }

        if (peakAssociationHz <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(peakAssociationHz));
        }

        if (maxMissFrames < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxMissFrames));
        }

        if (interfererClusterHz <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(interfererClusterHz));
        }

        if (maxDetectHz <= minDetectHz)
        {
            throw new ArgumentOutOfRangeException(nameof(maxDetectHz));
        }

        if (recentTrackKeepFrames < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(recentTrackKeepFrames));
        }

        NoiseFloorPercentile = noiseFloorPercentile;
        NoiseFloorHistoryFrames = noiseFloorHistoryFrames;
        SnrThresholdDb = snrThresholdDb;
        PeakAssociationHz = peakAssociationHz;
        MaxMissFrames = maxMissFrames;
        InterfererClusterHz = interfererClusterHz;
        SignatureSnrToleranceDb = signatureSnrToleranceDb;
        MinDetectHz = minDetectHz;
        MaxDetectHz = maxDetectHz;
        RecentTrackKeepFrames = recentTrackKeepFrames;
    }

    /// <summary>Percentile (0–100) taken across bins each frame for the broadband noise floor.</summary>
    public float NoiseFloorPercentile { get; }

    /// <summary>Number of recent broadband floor samples retained for temporal median smoothing.</summary>
    public int NoiseFloorHistoryFrames { get; }

    /// <summary>Minimum peak SNR (dB above floor) to report a detection. Mutable for UI control.</summary>
    public float SnrThresholdDb { get; set; }

    /// <summary>Max audio-Hz distance to associate a peak with an existing track.</summary>
    public double PeakAssociationHz { get; }

    /// <summary>Consecutive missed frames before a track is marked inactive.</summary>
    public int MaxMissFrames { get; }

    /// <summary>Hz window used when clustering active tracks into interferers.</summary>
    public double InterfererClusterHz { get; }

    /// <summary>Max |SNR| difference (dB) for two tracks to share a spectral signature cluster.</summary>
    public float SignatureSnrToleranceDb { get; }

    /// <summary>Ignore peaks below this audio frequency (Hz).</summary>
    public double MinDetectHz { get; }

    /// <summary>Ignore peaks above this audio frequency (Hz).</summary>
    public double MaxDetectHz { get; }

    /// <summary>How long (in frames) to retain ended tracks in the “recent” list.</summary>
    public int RecentTrackKeepFrames { get; }
}
