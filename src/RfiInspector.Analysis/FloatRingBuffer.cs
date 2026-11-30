namespace RfiInspector.Analysis;

/// <summary>
/// Lock-based mono float ring buffer. Capture threads write; analysis drains frames.
/// Overflow drops oldest samples so the capture callback never blocks on analysis.
/// </summary>
public sealed class FloatRingBuffer
{
    private readonly float[] _buffer;
    private readonly object _gate = new();
    private int _write;
    private int _read;
    private int _count;

    public FloatRingBuffer(int capacity)
    {
        if (capacity < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be >= 2.");
        }

        _buffer = new float[capacity];
    }

    public int Capacity => _buffer.Length;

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

    /// <summary>
    /// Writes samples. If the buffer would overflow, oldest samples are discarded.
    /// Returns the number of samples dropped (0 if none).
    /// </summary>
    public int Write(ReadOnlySpan<float> samples)
    {
        if (samples.IsEmpty)
        {
            return 0;
        }

        lock (_gate)
        {
            int dropped = 0;
            int capacity = _buffer.Length;

            if (samples.Length >= capacity)
            {
                // Keep only the newest capacity samples.
                dropped = _count + (samples.Length - capacity);
                samples = samples[^capacity..];
                _read = 0;
                _write = 0;
                _count = 0;
            }
            else if (_count + samples.Length > capacity)
            {
                dropped = _count + samples.Length - capacity;
                AdvanceReadUnlocked(dropped);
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

            _count += samples.Length;
            return dropped;
        }
    }

    /// <summary>
    /// Copies <paramref name="count"/> samples into <paramref name="destination"/> without advancing the read pointer.
    /// </summary>
    public bool TryPeek(Span<float> destination)
    {
        lock (_gate)
        {
            if (destination.Length > _count)
            {
                return false;
            }

            int capacity = _buffer.Length;
            int read = _read;
            for (int i = 0; i < destination.Length; i++)
            {
                destination[i] = _buffer[read];
                read++;
                if (read >= capacity)
                {
                    read = 0;
                }
            }

            return true;
        }
    }

    /// <summary>Advances the read pointer by <paramref name="count"/> samples.</summary>
    public bool TryAdvance(int count)
    {
        if (count < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        lock (_gate)
        {
            if (count > _count)
            {
                return false;
            }

            AdvanceReadUnlocked(count);
            return true;
        }
    }

    /// <summary>
    /// Peeks <paramref name="frameLength"/> samples then advances by <paramref name="hop"/>.
    /// </summary>
    public bool TryReadFrame(Span<float> frame, int hop)
    {
        if (hop < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(hop));
        }

        lock (_gate)
        {
            if (frame.Length > _count)
            {
                return false;
            }

            int capacity = _buffer.Length;
            int read = _read;
            for (int i = 0; i < frame.Length; i++)
            {
                frame[i] = _buffer[read];
                read++;
                if (read >= capacity)
                {
                    read = 0;
                }
            }

            if (hop > _count)
            {
                return false;
            }

            AdvanceReadUnlocked(hop);
            return true;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _read = 0;
            _write = 0;
            _count = 0;
        }
    }

    private void AdvanceReadUnlocked(int count)
    {
        _read = (_read + count) % _buffer.Length;
        _count -= count;
    }
}
