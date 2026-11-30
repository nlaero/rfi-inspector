namespace RfiInspector.Analysis;

/// <summary>
/// Precomputed Hann (Hanning) window: w[n] = 0.5 * (1 - cos(2πn/(N-1))).
/// </summary>
public sealed class HannWindow
{
    private readonly float[] _weights;

    public HannWindow(int length)
    {
        if (length < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(length), "Window length must be >= 2.");
        }

        _weights = new float[length];
        double denom = length - 1;
        for (int n = 0; n < length; n++)
        {
            _weights[n] = (float)(0.5 * (1.0 - Math.Cos(2.0 * Math.PI * n / denom)));
        }
    }

    public int Length => _weights.Length;

    public ReadOnlySpan<float> Weights => _weights;

    /// <summary>
    /// Applies the window to <paramref name="samples"/> into <paramref name="destination"/> (same length).
    /// </summary>
    public void Apply(ReadOnlySpan<float> samples, Span<float> destination)
    {
        if (samples.Length != _weights.Length)
        {
            throw new ArgumentException("Sample length must match window length.", nameof(samples));
        }

        if (destination.Length != _weights.Length)
        {
            throw new ArgumentException("Destination length must match window length.", nameof(destination));
        }

        for (int i = 0; i < _weights.Length; i++)
        {
            destination[i] = samples[i] * _weights[i];
        }
    }
}
