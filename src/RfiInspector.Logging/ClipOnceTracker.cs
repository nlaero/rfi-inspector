namespace RfiInspector.Logging;

/// <summary>
/// Ensures WAV clips are written once per durable source — not on every rolling
/// history log tick, SNR/Hz jitter, or ephemeral <c>track_id</c> churn.
/// Reclips only when classification changes (rate-limited by min interval),
/// or after the source has been inactive long enough to prune.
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
    /// (never clipped, or classification changed enough to warrant a new one).
    /// Dedupes by <see cref="NewLogDetection.SourceKey"/> (falls back to track id).
    /// When <paramref name="utc"/> and <paramref name="minInterval"/> are provided, reclips
    /// are rate-limited per source (first clip is never delayed).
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

        var need = new List<NewLogDetection>();
        var seenKeys = new HashSet<int>();
        foreach (var d in matching.OrderByDescending(x => x.SnrDb))
        {
            int key = IdentityKey(d);
            if (!seenKeys.Add(key))
            {
                continue;
            }

            string sig = BuildSignature(d);
            if (_states.TryGetValue(key, out ClipState? prev)
                && string.Equals(prev.Signature, sig, StringComparison.Ordinal))
            {
                continue;
            }

            // First clip for this source: always allow. Reclips (signature change or
            // post-prune reappearance) honor the configured minimum interval.
            if (prev is not null
                && utc is DateTimeOffset now
                && minInterval is TimeSpan floor
                && floor > TimeSpan.Zero
                && now - prev.LastClipUtc < floor)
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
        int key = IdentityKey(detection);
        _states[key] = new ClipState(BuildSignature(detection), utc ?? DateTimeOffset.UtcNow);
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

    /// <summary>
    /// Classification only. Durable <c>source_key</c> already encodes offset identity;
    /// including SNR or fine Hz buckets re-triggers a WAV on every RF flicker.
    /// </summary>
    private static string BuildSignature(NewLogDetection d) =>
        d.Classification ?? string.Empty;

    private sealed class ClipState
    {
        public ClipState(string signature, DateTimeOffset lastClipUtc)
        {
            Signature = signature;
            LastClipUtc = lastClipUtc;
        }

        public string Signature { get; }

        public DateTimeOffset LastClipUtc { get; }

        public int ConsecutiveMisses { get; set; }
    }
}
