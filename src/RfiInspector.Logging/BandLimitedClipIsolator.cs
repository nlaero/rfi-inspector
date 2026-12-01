namespace RfiInspector.Logging;

/// <summary>
/// Isolates a short mono clip around one interferer's audio offset using a complex
/// mix-down / one-pole low-pass / mix-up bandpass (no Analysis FFT dependency).
/// </summary>
public static class BandLimitedClipIsolator
{
    /// <summary>Default passband width around the interferer center (± half of this).</summary>
    public const double DefaultBandwidthHz = 250.0;

    /// <summary>
    /// Returns a new buffer band-limited around <paramref name="centerHz"/>.
    /// When center or bandwidth is invalid, returns a copy of the input (pass-through).
    /// </summary>
    public static float[] Isolate(
        ReadOnlySpan<float> samples,
        int sampleRate,
        double centerHz,
        double bandwidthHz = DefaultBandwidthHz)
    {
        if (samples.IsEmpty)
        {
            return Array.Empty<float>();
        }

        if (sampleRate < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        if (centerHz <= 0 || centerHz >= sampleRate * 0.5 || bandwidthHz <= 0)
        {
            return samples.ToArray();
        }

        // One-pole LPF cutoff ≈ bandwidth/2 at baseband.
        double halfBw = Math.Min(bandwidthHz * 0.5, centerHz);
        halfBw = Math.Min(halfBw, (sampleRate * 0.5) - centerHz);
        if (halfBw < 5.0)
        {
            halfBw = 5.0;
        }

        double rc = 1.0 / (2.0 * Math.PI * halfBw);
        double dt = 1.0 / sampleRate;
        double alpha = dt / (rc + dt);
        if (alpha > 1.0)
        {
            alpha = 1.0;
        }
        else if (alpha < 0.0)
        {
            alpha = 0.0;
        }

        double omega = 2.0 * Math.PI * centerHz / sampleRate;
        double re = 0;
        double im = 0;
        var output = new float[samples.Length];

        for (int n = 0; n < samples.Length; n++)
        {
            double phase = omega * n;
            double c = Math.Cos(phase);
            double s = Math.Sin(phase);
            double x = samples[n];

            // Mix down to complex baseband.
            double mixedRe = x * c;
            double mixedIm = -x * s;

            re += alpha * (mixedRe - re);
            im += alpha * (mixedIm - im);

            // Mix back up to the original offset so the clip still sounds at that tone.
            output[n] = (float)(re * c - im * s);
        }

        // Soft normalize so quiet carriers remain audible without clipping loud ones hard.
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

        return output;
    }
}
