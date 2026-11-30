namespace RfiInspector.Audio;

/// <summary>
/// A short block of mono float samples from the capture callback (-1..1 full scale).
/// The buffer may be reused after the event returns — copy if you need to keep it.
/// </summary>
public readonly struct AudioSampleBlock
{
    public AudioSampleBlock(float[] samples, int count, int sampleRate, DateTimeOffset utc)
    {
        Samples = samples ?? throw new ArgumentNullException(nameof(samples));
        Count = count;
        SampleRate = sampleRate;
        Utc = utc;
    }

    /// <summary>Backing buffer; only the first <see cref="Count"/> samples are valid.</summary>
    public float[] Samples { get; }

    public int Count { get; }

    public int SampleRate { get; }

    public DateTimeOffset Utc { get; }

    public ReadOnlySpan<float> AsSpan() => Samples.AsSpan(0, Count);
}
