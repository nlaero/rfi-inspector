namespace RfiInspector.Audio;

/// <summary>
/// Instantaneous level metrics computed from a capture buffer.
/// Levels are linear (0..1) relative to full-scale.
/// </summary>
public readonly struct AudioLevelSample
{
    public AudioLevelSample(float rms, float peak, DateTimeOffset utc)
    {
        Rms = rms;
        Peak = peak;
        Utc = utc;
    }

    public float Rms { get; }

    public float Peak { get; }

    public DateTimeOffset Utc { get; }

    /// <summary>RMS in dBFS (0 dB = full scale). Silence approaches -Infinity; clamped for display.</summary>
    public float RmsDbFs => ToDbFs(Rms);

    /// <summary>Peak in dBFS.</summary>
    public float PeakDbFs => ToDbFs(Peak);

    private static float ToDbFs(float linear)
    {
        if (linear <= 1e-10f)
        {
            return -100f;
        }

        return 20f * MathF.Log10(linear);
    }
}
