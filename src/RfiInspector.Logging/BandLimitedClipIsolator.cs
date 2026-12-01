namespace RfiInspector.Logging;

/// <summary>
/// Isolates a short mono clip around one interferer's audio offset so the WAV is
/// that noise, not the full passband mix. Uses complex mix-down, a steep cascaded
/// low-pass at baseband, optional reverse pass, then mix-up (no Analysis FFT dependency).
/// </summary>
public static class BandLimitedClipIsolator
{
    /// <summary>
    /// Default total passband width around the interferer center (± half of this).
    /// Kept tight so neighboring tones / voice / FT8 in the same SSB audio are rejected.
    /// </summary>
    public const double DefaultBandwidthHz = 80.0;

    /// <summary>Cascaded one-pole stages (higher = steeper skirts).</summary>
    public const int DefaultFilterOrder = 4;

    /// <summary>
    /// Returns a new buffer tightly band-limited around <paramref name="centerHz"/>.
    /// When center or bandwidth is invalid, returns a copy of the input (pass-through).
    /// </summary>
    public static float[] Isolate(
        ReadOnlySpan<float> samples,
        int sampleRate,
        double centerHz,
        double bandwidthHz = DefaultBandwidthHz,
        int filterOrder = DefaultFilterOrder)
    {
        if (samples.IsEmpty)
        {
            return Array.Empty<float>();
        }

        if (sampleRate < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        if (filterOrder < 1)
        {
            filterOrder = 1;
        }
        else if (filterOrder > 8)
        {
            filterOrder = 8;
        }

        if (centerHz <= 0 || centerHz >= sampleRate * 0.5 || bandwidthHz <= 0)
        {
            return samples.ToArray();
        }

        // Baseband LPF cutoff ≈ half the requested width, clamped away from DC/Nyquist edges.
        double halfBw = Math.Min(bandwidthHz * 0.5, centerHz);
        halfBw = Math.Min(halfBw, (sampleRate * 0.5) - centerHz);
        if (halfBw < 4.0)
        {
            halfBw = 4.0;
        }

        // Compensate cascade so the multi-pole -3 dB stays near halfBw (identical poles).
        double cutoffHz = halfBw / Math.Sqrt(Math.Pow(2.0, 1.0 / filterOrder) - 1.0);
        double rc = 1.0 / (2.0 * Math.PI * cutoffHz);
        double dt = 1.0 / sampleRate;
        double alpha = dt / (rc + dt);
        alpha = Math.Clamp(alpha, 0.0, 1.0);

        double omega = 2.0 * Math.PI * centerHz / sampleRate;
        var basebandRe = new double[samples.Length];
        var basebandIm = new double[samples.Length];

        // Mix down to complex baseband.
        for (int n = 0; n < samples.Length; n++)
        {
            double phase = omega * n;
            double c = Math.Cos(phase);
            double s = Math.Sin(phase);
            double x = samples[n];
            basebandRe[n] = x * c;
            basebandIm[n] = -x * s;
        }

        // Forward cascade, then reverse cascade (zero-phase / steeper effective skirts).
        ApplyCascadeInPlace(basebandRe, basebandIm, alpha, filterOrder, reverse: false);
        ApplyCascadeInPlace(basebandRe, basebandIm, alpha, filterOrder, reverse: true);

        var output = new float[samples.Length];
        for (int n = 0; n < samples.Length; n++)
        {
            double phase = omega * n;
            double c = Math.Cos(phase);
            double s = Math.Sin(phase);
            // Mix back up so the clip still sounds at the interferer's offset.
            output[n] = (float)(basebandRe[n] * c - basebandIm[n] * s);
        }

        SoftNormalize(output);
        return output;
    }

    private static void ApplyCascadeInPlace(
        double[] re,
        double[] im,
        double alpha,
        int order,
        bool reverse)
    {
        int n = re.Length;
        int start = reverse ? n - 1 : 0;
        int end = reverse ? -1 : n;
        int step = reverse ? -1 : 1;

        var reState = new double[order];
        var imState = new double[order];

        for (int i = start; i != end; i += step)
        {
            double xr = re[i];
            double xi = im[i];
            for (int s = 0; s < order; s++)
            {
                reState[s] += alpha * (xr - reState[s]);
                imState[s] += alpha * (xi - imState[s]);
                xr = reState[s];
                xi = imState[s];
            }

            re[i] = xr;
            im[i] = xi;
        }
    }

    private static void SoftNormalize(float[] output)
    {
        float peak = 0f;
        for (int i = 0; i < output.Length; i++)
        {
            float a = Math.Abs(output[i]);
            if (a > peak)
            {
                peak = a;
            }
        }

        if (peak > 1e-6f && peak < 0.25f)
        {
            float gain = 0.25f / peak;
            for (int i = 0; i < output.Length; i++)
            {
                output[i] *= gain;
            }
        }
    }
}
