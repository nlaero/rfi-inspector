namespace RfiInspector.Logging;

/// <summary>
/// Debounces detection snapshots into SQLite so active interferers are logged continuously
/// over time for the history chart, without per-frame spam.
/// </summary>
public sealed class DetectionEventLogger
{
    private readonly IEventStore _store;
    private readonly TimeSpan _minInterval;
    private readonly object _gate = new();
    private DateTimeOffset _lastWriteUtc = DateTimeOffset.MinValue;
    private string? _lastSignature;

    public DetectionEventLogger(IEventStore store, TimeSpan? minInterval = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _minInterval = minInterval ?? TimeSpan.FromSeconds(5);
    }

    public TimeSpan MinInterval => _minInterval;

    /// <summary>
    /// Optionally persist a snapshot when there are active interferers / detections.
    /// Writes on interval (rolling history) or sooner when the signature changes.
    /// Returns the new event id, or null when skipped (idle or debounced).
    /// </summary>
    public long? Consider(
        DateTimeOffset utc,
        long radioHz,
        string mode,
        int interfererCount,
        IReadOnlyList<NewLogDetection> activeDetections,
        string? notes = null,
        string? clipPath = null)
    {
        ArgumentNullException.ThrowIfNull(activeDetections);

        bool hasActivity = interfererCount > 0 || activeDetections.Count > 0;
        if (!hasActivity)
        {
            lock (_gate)
            {
                _lastSignature = null;
            }

            return null;
        }

        string signature = BuildSignature(radioHz, mode, interfererCount, activeDetections);

        lock (_gate)
        {
            bool intervalOk = utc - _lastWriteUtc >= _minInterval;
            bool changed = !string.Equals(signature, _lastSignature, StringComparison.Ordinal);
            if (!intervalOk && !changed)
            {
                return null;
            }

            // Even on change, enforce a short floor so rapid track churn cannot flood the DB.
            if (!intervalOk && (utc - _lastWriteUtc) < TimeSpan.FromSeconds(1))
            {
                return null;
            }

            long id = _store.InsertEvent(new NewLogEvent
            {
                Utc = utc,
                RadioHz = radioHz,
                Mode = mode,
                InterfererCount = interfererCount,
                Notes = notes,
                ClipPath = clipPath,
                Detections = activeDetections,
            });

            _lastWriteUtc = utc;
            _lastSignature = signature;
            return id;
        }
    }

    public void ResetDebounce()
    {
        lock (_gate)
        {
            _lastWriteUtc = DateTimeOffset.MinValue;
            _lastSignature = null;
        }
    }

    private static string BuildSignature(
        long radioHz,
        string mode,
        int interfererCount,
        IReadOnlyList<NewLogDetection> detections)
    {
        // Bucket radio Hz to 100 Hz so tiny CAT jitter does not force a write.
        long radioBucket = radioHz / 100;
        var parts = new List<string>(detections.Count + 1)
        {
            $"{radioBucket}|{mode}|{interfererCount}",
        };

        foreach (var d in detections.OrderBy(x => x.TrackId))
        {
            int hzBucket = (int)Math.Round(d.AudioHz / 10.0) * 10;
            int snrBucket = (int)Math.Round(d.SnrDb);
            parts.Add($"{d.TrackId}:{hzBucket}:{snrBucket}:{d.Classification}");
        }

        return string.Join(';', parts);
    }
}
