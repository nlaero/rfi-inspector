namespace RfiInspector.Analysis;

/// <summary>
/// One STFT magnitude frame ready for UI (dB scale).
/// </summary>
public sealed class SpectrumFrame
{
    public SpectrumFrame(
        float[] magnitudesDb,
        int sampleRate,
        int fftSize,
        DateTimeOffset utc,
        float minDb,
        float maxDb)
    {
        MagnitudesDb = magnitudesDb ?? throw new ArgumentNullException(nameof(magnitudesDb));
        SampleRate = sampleRate;
        FftSize = fftSize;
        Utc = utc;
        MinDb = minDb;
        MaxDb = maxDb;
    }

    /// <summary>Magnitude spectrum in dBFS for bins 0..FftSize/2.</summary>
    public float[] MagnitudesDb { get; }

    public int SampleRate { get; }

    public int FftSize { get; }

    public DateTimeOffset Utc { get; }

    public float MinDb { get; }

    public float MaxDb { get; }

    public int BinCount => MagnitudesDb.Length;

    public double FrequencyResolutionHz => SampleRate / (double)FftSize;

    public double NyquistHz => SampleRate / 2.0;

    public double BinToHz(int bin) => bin * FrequencyResolutionHz;

    /// <summary>
    /// Returns the bin index closest to <paramref name="hz"/>, clamped to valid range.
    /// </summary>
    public int HzToBin(double hz)
    {
        if (hz <= 0)
        {
            return 0;
        }

        int bin = (int)Math.Round(hz / FrequencyResolutionHz);
        if (bin >= BinCount)
        {
            bin = BinCount - 1;
        }

        return bin;
    }
}
