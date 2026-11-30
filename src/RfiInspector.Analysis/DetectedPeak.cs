namespace RfiInspector.Analysis;

/// <summary>
/// A local magnitude maximum above the noise floor by at least the SNR threshold.
/// </summary>
public readonly struct DetectedPeak
{
    public DetectedPeak(int bin, double frequencyHz, float magnitudeDb, float noiseFloorDb, float snrDb)
    {
        Bin = bin;
        FrequencyHz = frequencyHz;
        MagnitudeDb = magnitudeDb;
        NoiseFloorDb = noiseFloorDb;
        SnrDb = snrDb;
    }

    public int Bin { get; }

    public double FrequencyHz { get; }

    public float MagnitudeDb { get; }

    public float NoiseFloorDb { get; }

    public float SnrDb { get; }
}
