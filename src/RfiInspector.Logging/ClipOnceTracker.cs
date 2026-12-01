namespace RfiInspector.Logging;

/// <summary>
/// Ensures WAV clips are written once per durable <c>source_key</c> — not on every
/// rolling history log tick, SNR/Hz jitter, classification (phenotype) thrash, or
/// ephemeral <c>track_id</c> churn. Reclips only after the source has been inactive
/// long enough to prune (or after an explicit <see cref="Clear"/>).
/// </summary>
public sealed class ClipOnceTracker
{
    /// <summary>
    /// Consecutive <see cref="PruneInactive"/> calls a source may be absent before
    /// clip state is dropped (~15s at a 33ms UI tick, matching the default clip
    /// min-interval). Brief detection dropouts must not wipe state and force a reclip.
    /// </summary>
    public const int DefaultPruneMissThreshold = 450;

    private readonly Dictionary<int, ClipState> _states = new();
    private readonly int _pruneMissThreshold;

    public ClipOnceTracker(int pruneMissThreshold = DefaultPruneMissThreshold)
    {
        _pruneMissThreshold = Math.Max(1, pruneMissThreshold);
    }

    /// <summary>
    /// Among <paramref name="matching"/> detections, returns those that still need a clip
    /// (never clipped for this durable key). Dedupes by
    /// <see cref="NewLogDetection.SourceKey"/> (falls back to track id).
    /// Classification / SNR / fine-Hz changes alone never re-trigger a WAV.
    /// <paramref name="utc"/> and <paramref name="minInterval"/> remain for call-site
    /// compatibility; first sighting and post-prune reappearance are not delayed.
    /// </summary>
    public IReadOnlyList<NewLogDetection> NeedingClip(
        IReadOnlyList<NewLogDetection> matching,
        DateTimeOffset? utc = null,
        TimeSpan? minInterval = null)
    {
        ArgumentNullException.ThrowIfNull(matching);
        if (matching.Count == 0)
        {
            return Array.Empty<NewLogDetection>();
        }

        // API compatibility with MainWindow / existing call sites.
        _ = utc;
        _ = minInterval;

        var need = new List<NewLogDetection>();
        var seenKeys = new HashSet<int>();
        foreach (var d in matching.OrderByDescending(x => x.SnrDb))
        {
            int key = IdentityKey(d);
            if (!seenKeys.Add(key))
            {
                continue;
            }

            if (_states.ContainsKey(key))
            {
                continue;
            }

            need.Add(d);
        }

        return need;
    }

    public void MarkClipped(NewLogDetection detection, DateTimeOffset? utc = null)
    {
        ArgumentNullException.ThrowIfNull(detection);
        _ = utc;
        _states[IdentityKey(detection)] = new ClipState();
    }

    /// <summary>
    /// Drop state for sources that have been continuously inactive long enough that a
    /// later reappearance should reclip. Brief misses are ignored (hysteresis).
    /// </summary>
    public void PruneInactive(IEnumerable<int> activeSourceKeys)
    {
        ArgumentNullException.ThrowIfNull(activeSourceKeys);
        var keep = new HashSet<int>(activeSourceKeys);
        foreach (int id in keep)
        {
            if (_states.TryGetValue(id, out ClipState? state))
            {
                state.ConsecutiveMisses = 0;
            }
        }

        var stale = _states.Keys.Where(id => !keep.Contains(id)).ToList();
        foreach (int id in stale)
        {
            var state = _states[id];
            state.ConsecutiveMisses++;
            if (state.ConsecutiveMisses >= _pruneMissThreshold)
            {
                _states.Remove(id);
            }
        }
    }

    public void Clear() => _states.Clear();

    private static int IdentityKey(NewLogDetection d) =>
        d.SourceKey > 0 ? d.SourceKey : d.TrackId;

    private sealed class ClipState
    {
        public int ConsecutiveMisses { get; set; }
    }
}
