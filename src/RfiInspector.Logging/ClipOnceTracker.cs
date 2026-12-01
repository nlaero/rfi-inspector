namespace RfiInspector.Logging;

/// <summary>
/// Ensures WAV clips are written once per durable source (and again only
/// when offset/SNR change meaningfully) — not on every rolling history log tick
/// and not on ephemeral <c>track_id</c> churn.
/// </summary>
public sealed class ClipOnceTracker
{
    private readonly Dictionary<int, string> _lastClipSignature = new();

    /// <summary>
    /// Among <paramref name="matching"/> detections, returns those that still need a clip
    /// (never clipped, or offset/SNR/class changed enough to warrant a new one).
    /// Dedupes by <see cref="NewLogDetection.SourceKey"/> (falls back to track id).
    /// </summary>
    public IReadOnlyList<NewLogDetection> NeedingClip(IReadOnlyList<NewLogDetection> matching)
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
            if (!_lastClipSignature.TryGetValue(key, out string? prev)
                || !string.Equals(prev, sig, StringComparison.Ordinal))
            {
                need.Add(d);
            }
        }

        return need;
    }

    public void MarkClipped(NewLogDetection detection)
    {
        ArgumentNullException.ThrowIfNull(detection);
        _lastClipSignature[IdentityKey(detection)] = BuildSignature(detection);
    }

    /// <summary>Drop state for sources that are no longer active so a later reappearance reclips.</summary>
    public void PruneInactive(IEnumerable<int> activeSourceKeys)
    {
        ArgumentNullException.ThrowIfNull(activeSourceKeys);
        var keep = new HashSet<int>(activeSourceKeys);
        var stale = _lastClipSignature.Keys.Where(id => !keep.Contains(id)).ToList();
        foreach (int id in stale)
        {
            _lastClipSignature.Remove(id);
        }
    }

    public void Clear() => _lastClipSignature.Clear();

    private static int IdentityKey(NewLogDetection d) =>
        d.SourceKey > 0 ? d.SourceKey : d.TrackId;

    private static string BuildSignature(NewLogDetection d)
    {
        int hzBucket = (int)Math.Round(d.AudioHz / 10.0) * 10;
        int snrBucket = (int)Math.Round(d.SnrDb);
        return $"{hzBucket}:{snrBucket}:{d.Classification}";
    }
}
