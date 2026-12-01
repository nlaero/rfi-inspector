namespace RfiInspector.Logging;

/// <summary>
/// Ensures WAV clips are written once per interferer identification (and again only
/// when offset/SNR change meaningfully) — not on every rolling history log tick.
/// </summary>
public sealed class ClipOnceTracker
{
    private readonly Dictionary<int, string> _lastClipSignature = new();

    /// <summary>
    /// Among <paramref name="matching"/> detections, returns those that still need a clip
    /// (never clipped, or offset/SNR/class changed enough to warrant a new one).
    /// </summary>
    public IReadOnlyList<NewLogDetection> NeedingClip(IReadOnlyList<NewLogDetection> matching)
    {
        ArgumentNullException.ThrowIfNull(matching);
        if (matching.Count == 0)
        {
            return Array.Empty<NewLogDetection>();
        }

        var need = new List<NewLogDetection>();
        foreach (var d in matching)
        {
            string sig = BuildSignature(d);
            if (!_lastClipSignature.TryGetValue(d.TrackId, out string? prev)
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
        _lastClipSignature[detection.TrackId] = BuildSignature(detection);
    }

    /// <summary>Drop state for tracks that are no longer active so a later reappearance reclips.</summary>
    public void PruneInactive(IEnumerable<int> activeTrackIds)
    {
        ArgumentNullException.ThrowIfNull(activeTrackIds);
        var keep = new HashSet<int>(activeTrackIds);
        var stale = _lastClipSignature.Keys.Where(id => !keep.Contains(id)).ToList();
        foreach (int id in stale)
        {
            _lastClipSignature.Remove(id);
        }
    }

    public void Clear() => _lastClipSignature.Clear();

    private static string BuildSignature(NewLogDetection d)
    {
        int hzBucket = (int)Math.Round(d.AudioHz / 10.0) * 10;
        int snrBucket = (int)Math.Round(d.SnrDb);
        return $"{hzBucket}:{snrBucket}:{d.Classification}";
    }
}
