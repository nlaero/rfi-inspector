namespace RfiInspector.Logging;

/// <summary>
/// Rolling mono float PCM buffer sized for a few seconds of clip capture.
/// Capture threads write; the UI/log path snapshots for WAV export.
/// </summary>
public sealed class AudioClipBuffer
{
    private readonly object _gate = new();
    private float[] _buffer;
    private int _write;
    private int _count;
    private int _sampleRate;
    private double _capacitySeconds;

    public AudioClipBuffer(double capacitySeconds = 3.0, int initialSampleRate = 48_000)
    {
        if (capacitySeconds < 0.5 || capacitySeconds > 30.0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacitySeconds));
        }

        if (initialSampleRate < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(initialSampleRate));
        }

        _capacitySeconds = capacitySeconds;
        _sampleRate = initialSampleRate;
        _buffer = new float[ComputeCapacity(initialSampleRate, capacitySeconds)];
    }

    public int SampleRate
    {
        get
        {
            lock (_gate)
            {
                return _sampleRate;
            }
        }
    }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _count;
            }
        }
    }

    public double CapacitySeconds
    {
        get
        {
            lock (_gate)
            {
                return _capacitySeconds;
            }
        }
    }

    /// <summary>Ensures capacity matches the capture sample rate and desired duration.</summary>
    public void Configure(int sampleRate, double capacitySeconds)
    {
        if (sampleRate < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        if (capacitySeconds < 0.5 || capacitySeconds > 30.0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacitySeconds));
        }

        lock (_gate)
        {
            bool resize = sampleRate != _sampleRate
                || Math.Abs(capacitySeconds - _capacitySeconds) > 0.01
                || _buffer.Length != ComputeCapacity(sampleRate, capacitySeconds);
            _sampleRate = sampleRate;
            _capacitySeconds = capacitySeconds;
            if (resize)
            {
                _buffer = new float[ComputeCapacity(sampleRate, capacitySeconds)];
                _write = 0;
                _count = 0;
            }
        }
    }

    public void Write(ReadOnlySpan<float> samples)
    {
        if (samples.IsEmpty)
        {
            return;
        }

        lock (_gate)
        {
            int capacity = _buffer.Length;
            if (samples.Length >= capacity)
            {
                samples = samples[^capacity..];
                samples.CopyTo(_buffer);
                _write = 0;
                _count = capacity;
                return;
            }

            for (int i = 0; i < samples.Length; i++)
            {
                _buffer[_write] = samples[i];
                _write++;
                if (_write >= capacity)
                {
                    _write = 0;
                }
            }

            _count = Math.Min(capacity, _count + samples.Length);
        }
    }

    /// <summary>
    /// Copies the most recent samples (up to the buffer) into a new array.
    /// Returns empty when nothing is buffered yet.
    /// </summary>
    public float[] Snapshot()
    {
        lock (_gate)
        {
            if (_count == 0)
            {
                return Array.Empty<float>();
            }

            var copy = new float[_count];
            int capacity = _buffer.Length;
            int start = (_write - _count + capacity) % capacity;
            for (int i = 0; i < _count; i++)
            {
                copy[i] = _buffer[(start + i) % capacity];
            }

            return copy;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _write = 0;
            _count = 0;
        }
    }

    private static int ComputeCapacity(int sampleRate, double seconds) =>
        Math.Max(2, (int)Math.Ceiling(sampleRate * seconds));
}
