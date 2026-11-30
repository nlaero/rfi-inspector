namespace RfiInspector.Analysis;

/// <summary>
/// Rolling noise-floor estimate. Uses a broadband percentile across bins each frame
/// (plan default: 20th), then a short temporal median so persistent tones do not raise the floor.
/// </summary>
public sealed class NoiseFloorEstimator
{
    private readonly DetectionConfig _config;
    private readonly Queue<float> _broadbandHistory = new();
    private float[]? _floorDb;
    private int _binCount;
    private float _currentBroadband = -100f;

    public NoiseFloorEstimator(DetectionConfig? config = null)
    {
        _config = config ?? new DetectionConfig();
    }

    public int HistoryCount => _broadbandHistory.Count;

    public int BinCount => _binCount;

    public float CurrentBroadbandDb => _currentBroadband;

    public void Reset()
    {
        _broadbandHistory.Clear();
        _floorDb = null;
        _binCount = 0;
        _currentBroadband = -100f;
    }

    /// <summary>
    /// Updates the floor from a magnitude spectrum and copies the result into <paramref name="destination"/>.
    /// </summary>
    public void Update(ReadOnlySpan<float> magnitudesDb, Span<float> destination)
    {
        if (magnitudesDb.Length == 0)
        {
            throw new ArgumentException("Magnitude spectrum must not be empty.", nameof(magnitudesDb));
        }

        if (destination.Length < magnitudesDb.Length)
        {
            throw new ArgumentException("Destination too short for magnitude spectrum.", nameof(destination));
        }

        EnsureCapacity(magnitudesDb.Length);

        float frameBroadband = PercentileOf(magnitudesDb, _config.NoiseFloorPercentile);
        _broadbandHistory.Enqueue(frameBroadband);
        while (_broadbandHistory.Count > _config.NoiseFloorHistoryFrames)
        {
            _broadbandHistory.Dequeue();
        }

        _currentBroadband = MedianOfHistory();
        for (int bin = 0; bin < magnitudesDb.Length; bin++)
        {
            _floorDb![bin] = _currentBroadband;
            destination[bin] = _currentBroadband;
        }
    }

    /// <summary>
    /// Returns a copy of the latest floor estimate, or null before the first update.
    /// </summary>
    public float[]? GetFloorCopy()
    {
        if (_floorDb is null)
        {
            return null;
        }

        var copy = new float[_floorDb.Length];
        Array.Copy(_floorDb, copy, _floorDb.Length);
        return copy;
    }

    private void EnsureCapacity(int binCount)
    {
        if (_binCount == binCount && _floorDb is not null)
        {
            return;
        }

        _broadbandHistory.Clear();
        _binCount = binCount;
        _floorDb = new float[binCount];
        _currentBroadband = -100f;
    }

    private float MedianOfHistory()
    {
        int count = _broadbandHistory.Count;
        if (count == 0)
        {
            return -100f;
        }

        var values = _broadbandHistory.ToArray();
        Array.Sort(values);
        int mid = count / 2;
        if ((count & 1) == 1)
        {
            return values[mid];
        }

        return 0.5f * (values[mid - 1] + values[mid]);
    }

    public static int PercentileRank(int count, float percentile)
    {
        if (count <= 1)
        {
            return 0;
        }

        double index = (percentile / 100.0) * (count - 1);
        int rank = (int)Math.Round(index);
        if (rank < 0)
        {
            return 0;
        }

        if (rank >= count)
        {
            return count - 1;
        }

        return rank;
    }

    public static float PercentileOf(ReadOnlySpan<float> values, float percentile)
    {
        if (values.Length == 0)
        {
            return -100f;
        }

        var copy = values.ToArray();
        Array.Sort(copy);
        return copy[PercentileRank(copy.Length, percentile)];
    }

    public static float BroadbandMedian(ReadOnlySpan<float> magnitudesDb) => PercentileOf(magnitudesDb, 50f);
}
