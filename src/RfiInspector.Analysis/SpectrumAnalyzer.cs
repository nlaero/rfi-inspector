namespace RfiInspector.Analysis;

/// <summary>
/// Streaming STFT analyzer. Feed mono samples from the capture callback (non-blocking write);
/// call <see cref="TryProcess"/> from a worker/UI timer to emit magnitude frames.
/// </summary>
public sealed class SpectrumAnalyzer
{
    private readonly StftConfig _config;
    private readonly FloatRingBuffer _ring;
    private readonly HannWindow _window;
    private readonly RealFft _fft;
    private readonly float[] _frame;
    private readonly float[] _windowed;
    private readonly float[] _complex;
    private readonly float[] _magnitudeDb;
    private readonly float _coherentGain;
    private int _sampleRate;

    public SpectrumAnalyzer(StftConfig? config = null, int ringCapacityFrames = 16)
    {
        _config = config ?? new StftConfig();
        if (ringCapacityFrames < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(ringCapacityFrames));
        }

        int capacity = _config.FftSize * ringCapacityFrames;
        _ring = new FloatRingBuffer(capacity);
        _window = new HannWindow(_config.FftSize);
        _fft = new RealFft(_config.FftSize);
        _frame = new float[_config.FftSize];
        _windowed = new float[_config.FftSize];
        _complex = new float[_config.FftSize * 2];
        _magnitudeDb = new float[_config.MagnitudeBinCount];

        // Mean of Hann weights ≈ 0.5 (coherent gain).
        float sum = 0f;
        var weights = _window.Weights;
        for (int i = 0; i < weights.Length; i++)
        {
            sum += weights[i];
        }

        _coherentGain = sum / weights.Length;
    }

    public StftConfig Config => _config;

    public int SampleRate => _sampleRate;

    public int BufferedSampleCount => _ring.Count;

    /// <summary>
    /// Sets or updates the capture sample rate. Clears the ring when the rate changes.
    /// </summary>
    public void SetSampleRate(int sampleRate)
    {
        if (sampleRate < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        if (_sampleRate != sampleRate)
        {
            _sampleRate = sampleRate;
            _ring.Clear();
        }
    }

    /// <summary>
    /// Enqueues mono samples. Safe to call from the WASAPI capture thread; never blocks on FFT.
    /// </summary>
    public int EnqueueSamples(ReadOnlySpan<float> monoSamples)
    {
        if (_sampleRate < 1)
        {
            return 0;
        }

        return _ring.Write(monoSamples);
    }

    public void Reset()
    {
        _ring.Clear();
    }

    /// <summary>
    /// Processes one hop if enough samples are buffered. Returns false when more audio is needed.
    /// </summary>
    public bool TryProcess(out SpectrumFrame? frame)
    {
        frame = null;
        if (_sampleRate < 1)
        {
            return false;
        }

        if (!_ring.TryReadFrame(_frame, _config.HopSize))
        {
            return false;
        }

        _window.Apply(_frame, _windowed);

        // Pack real samples into interleaved complex buffer.
        Array.Clear(_complex);
        for (int i = 0; i < _windowed.Length; i++)
        {
            _complex[i * 2] = _windowed[i];
        }

        _fft.Forward(_complex);
        _fft.MagnitudeDb(_complex, _magnitudeDb, _config.MinDb, _coherentGain);

        var copy = new float[_magnitudeDb.Length];
        Array.Copy(_magnitudeDb, copy, _magnitudeDb.Length);
        frame = new SpectrumFrame(copy, _sampleRate, _config.FftSize, DateTimeOffset.UtcNow, _config.MinDb, _config.MaxDb);
        return true;
    }

    /// <summary>
    /// Drains as many ready frames as possible (capped) into <paramref name="destination"/>.
    /// </summary>
    public int ProcessAvailable(ICollection<SpectrumFrame> destination, int maxFrames = 8)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (maxFrames < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxFrames));
        }

        int produced = 0;
        while (produced < maxFrames && TryProcess(out var frame) && frame is not null)
        {
            destination.Add(frame);
            produced++;
        }

        return produced;
    }
}
