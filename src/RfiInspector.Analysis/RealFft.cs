namespace RfiInspector.Analysis;

/// <summary>
/// In-place radix-2 Cooley–Tukey FFT for real-valued frames packed as interleaved complex (re, im).
/// After forward transform, bins 0..N/2 hold the unique spectrum for a real input of length N.
/// </summary>
public sealed class RealFft
{
    private readonly int _n;
    private readonly int[] _bitReversal;
    private readonly float[] _twiddleRe;
    private readonly float[] _twiddleIm;

    public RealFft(int size)
    {
        if (size < 2 || (size & (size - 1)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(size), "FFT size must be a power of two >= 2.");
        }

        _n = size;
        _bitReversal = BuildBitReversal(size);
        (_twiddleRe, _twiddleIm) = BuildTwiddles(size);
    }

    public int Size => _n;

    /// <summary>
    /// Forward FFT. <paramref name="buffer"/> length is 2N interleaved complex samples.
    /// Real input should be placed in even indices with odd indices zeroed before calling.
    /// </summary>
    public void Forward(Span<float> buffer)
    {
        if (buffer.Length != _n * 2)
        {
            throw new ArgumentException($"Buffer length must be { _n * 2 } (interleaved complex).", nameof(buffer));
        }

        // Bit-reversal permutation on complex pairs.
        for (int i = 0; i < _n; i++)
        {
            int j = _bitReversal[i];
            if (j > i)
            {
                int ia = i * 2;
                int ja = j * 2;
                (buffer[ia], buffer[ja]) = (buffer[ja], buffer[ia]);
                (buffer[ia + 1], buffer[ja + 1]) = (buffer[ja + 1], buffer[ia + 1]);
            }
        }

        for (int len = 2; len <= _n; len <<= 1)
        {
            int half = len >> 1;
            int tableStep = _n / len;
            for (int i = 0; i < _n; i += len)
            {
                int k = 0;
                for (int j = 0; j < half; j++)
                {
                    int even = (i + j) * 2;
                    int odd = (i + j + half) * 2;

                    float wr = _twiddleRe[k];
                    float wi = _twiddleIm[k];
                    float or = buffer[odd];
                    float oi = buffer[odd + 1];
                    float tr = wr * or - wi * oi;
                    float ti = wr * oi + wi * or;

                    float er = buffer[even];
                    float ei = buffer[even + 1];
                    buffer[odd] = er - tr;
                    buffer[odd + 1] = ei - ti;
                    buffer[even] = er + tr;
                    buffer[even + 1] = ei + ti;

                    k += tableStep;
                }
            }
        }
    }

    /// <summary>
    /// Computes magnitude in dBFS for bins 0..N/2 into <paramref name="magnitudeDb"/>.
    /// Full-scale sine (peak ±1) windows to roughly 0 dB at the peak bin after Hann coherent gain correction.
    /// </summary>
    public void MagnitudeDb(ReadOnlySpan<float> complexBuffer, Span<float> magnitudeDb, float minDb, float coherentGain)
    {
        int bins = (_n / 2) + 1;
        if (complexBuffer.Length != _n * 2)
        {
            throw new ArgumentException($"Complex buffer length must be {_n * 2}.", nameof(complexBuffer));
        }

        if (magnitudeDb.Length < bins)
        {
            throw new ArgumentException($"Magnitude buffer must hold at least {bins} bins.", nameof(magnitudeDb));
        }

        float scale = coherentGain > 1e-12f ? 1f / coherentGain : 1f;
        // Peak of a unit-amplitude real sinusoid maps near 0 dBFS after scale.
        float norm = 2f * scale / _n;

        for (int k = 0; k < bins; k++)
        {
            float re = complexBuffer[k * 2];
            float im = complexBuffer[k * 2 + 1];
            float mag = MathF.Sqrt(re * re + im * im);

            // DC and Nyquist don't have a mirrored twin — don't double them.
            float linear = (k == 0 || k == _n / 2) ? mag * scale / _n : mag * norm;
            float db = linear <= 1e-10f ? minDb : 20f * MathF.Log10(linear);
            if (db < minDb)
            {
                db = minDb;
            }

            magnitudeDb[k] = db;
        }
    }

    private static int[] BuildBitReversal(int n)
    {
        var map = new int[n];
        int bits = 0;
        for (int t = n; t > 1; t >>= 1)
        {
            bits++;
        }

        for (int i = 0; i < n; i++)
        {
            int reversed = 0;
            int x = i;
            for (int b = 0; b < bits; b++)
            {
                reversed = (reversed << 1) | (x & 1);
                x >>= 1;
            }

            map[i] = reversed;
        }

        return map;
    }

    private static (float[] re, float[] im) BuildTwiddles(int n)
    {
        var re = new float[n / 2];
        var im = new float[n / 2];
        for (int k = 0; k < re.Length; k++)
        {
            double angle = -2.0 * Math.PI * k / n;
            re[k] = (float)Math.Cos(angle);
            im[k] = (float)Math.Sin(angle);
        }

        return (re, im);
    }
}
