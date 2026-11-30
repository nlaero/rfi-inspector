namespace RfiInspector.Analysis;

/// <summary>
/// Tunable STFT parameters. Defaults match the Milestone 2 plan (~2048-point FFT, ~50% hop, Hann).
/// </summary>
public sealed class StftConfig
{
    public const int DefaultFftSize = 2048;
    public const int DefaultHopSize = 1024;
    public const float DefaultMinDb = -100f;
    public const float DefaultMaxDb = 0f;

    /// <summary>Default SSB IF passband view upper bound (Hz).</summary>
    public const double DefaultViewMaxHz = 3000.0;

    public StftConfig(int fftSize = DefaultFftSize, int hopSize = DefaultHopSize, float minDb = DefaultMinDb, float maxDb = DefaultMaxDb)
    {
        if (fftSize < 16 || (fftSize & (fftSize - 1)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(fftSize), "FFT size must be a power of two >= 16.");
        }

        if (hopSize < 1 || hopSize > fftSize)
        {
            throw new ArgumentOutOfRangeException(nameof(hopSize), "Hop size must be in [1, fftSize].");
        }

        if (maxDb <= minDb)
        {
            throw new ArgumentOutOfRangeException(nameof(maxDb), "maxDb must be greater than minDb.");
        }

        FftSize = fftSize;
        HopSize = hopSize;
        MinDb = minDb;
        MaxDb = maxDb;
    }

    public int FftSize { get; }

    public int HopSize { get; }

    public float MinDb { get; }

    public float MaxDb { get; }

    /// <summary>Number of unique positive-frequency bins including DC (Nyquist exclusive for even N).</summary>
    public int MagnitudeBinCount => (FftSize / 2) + 1;
}
