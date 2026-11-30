namespace RfiInspector.Analysis;

/// <summary>
/// Detection output for one STFT frame.
/// </summary>
public sealed class DetectionResult
{
    public DetectionResult(
        IReadOnlyList<DetectedPeak> peaks,
        IReadOnlyList<SignalTrack> tracks,
        int activeInterfererCount,
        float[] noiseFloorDb,
        DateTimeOffset utc)
    {
        Peaks = peaks ?? throw new ArgumentNullException(nameof(peaks));
        Tracks = tracks ?? throw new ArgumentNullException(nameof(tracks));
        ActiveInterfererCount = activeInterfererCount;
        NoiseFloorDb = noiseFloorDb ?? throw new ArgumentNullException(nameof(noiseFloorDb));
        Utc = utc;
    }

    public IReadOnlyList<DetectedPeak> Peaks { get; }

    /// <summary>Active tracks plus recently ended ones (for the detections list).</summary>
    public IReadOnlyList<SignalTrack> Tracks { get; }

    public int ActiveInterfererCount { get; }

    /// <summary>Per-bin rolling noise floor in dB (same length as the magnitude spectrum).</summary>
    public float[] NoiseFloorDb { get; }

    public DateTimeOffset Utc { get; }
}
