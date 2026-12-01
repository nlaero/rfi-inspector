namespace RfiInspector.Analysis;

/// <summary>
/// Maps ephemeral peak tracks onto durable <see cref="SignalTrack.SourceKey"/> values via
/// rolling audio-offset centroids with hysteresis (~15 Hz bins).
/// </summary>
public sealed class SourceTracker
{
    private readonly DetectionConfig _config;
    private readonly Dictionary<int, SourceState> _sources = new();
    private readonly Dictionary<int, int> _trackToSource = new();

    public SourceTracker(DetectionConfig? config = null)
    {
        _config = config ?? new DetectionConfig();
    }

    public void Reset()
    {
        _sources.Clear();
        _trackToSource.Clear();
    }

    /// <summary>
    /// Assigns <see cref="SignalTrack.SourceKey"/> (and optional family fields) to each track.
    /// Does not collapse distinct offsets — each bin remains its own source.
    /// </summary>
    public IReadOnlyList<SignalTrack> Assign(IReadOnlyList<SignalTrack> tracks)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        if (tracks.Count == 0)
        {
            PruneStaleSources(Array.Empty<int>());
            return tracks;
        }

        var assigned = new List<SignalTrack>(tracks.Count);
        var activeSourceKeys = new HashSet<int>();

        foreach (var track in tracks)
        {
            int sourceKey = ResolveSourceKey(track);
            if (track.IsActive)
            {
                activeSourceKeys.Add(sourceKey);
            }

            assigned.Add(track.WithSourceIdentity(sourceKey));
        }

        // Display-only harmonic family hints (do not merge sources).
        var familyMap = HarmonicFamilyGrouper.AssignFamilies(
            assigned.Where(t => t.IsActive).Select(t => t.SourceKey).Distinct().ToList());

        for (int i = 0; i < assigned.Count; i++)
        {
            var t = assigned[i];
            if (familyMap.TryGetValue(t.SourceKey, out var family))
            {
                assigned[i] = t.WithSourceIdentity(
                    t.SourceKey,
                    family.FamilyId,
                    family.Hint);
            }
        }

        PruneStaleSources(activeSourceKeys);
        PruneStaleTrackLinks(tracks);
        return assigned;
    }

    private int ResolveSourceKey(SignalTrack track)
    {
        // Sticky attachment: prefer the source this track already used while still nearby.
        if (_trackToSource.TryGetValue(track.TrackId, out int priorKey)
            && _sources.TryGetValue(priorKey, out var prior)
            && Math.Abs(track.FrequencyHz - prior.CentroidHz) <= _config.SourceLeaveToleranceHz)
        {
            prior.Observe(track.FrequencyHz, track.IsActive);
            _trackToSource[track.TrackId] = priorKey;
            return priorKey;
        }

        // Nearest active/recent source within match tolerance.
        SourceState? best = null;
        double bestDistance = double.MaxValue;
        foreach (var source in _sources.Values)
        {
            double distance = Math.Abs(track.FrequencyHz - source.CentroidHz);
            if (distance <= _config.SourceMatchToleranceHz && distance < bestDistance)
            {
                bestDistance = distance;
                best = source;
            }
        }

        if (best is not null)
        {
            best.Observe(track.FrequencyHz, track.IsActive);
            _trackToSource[track.TrackId] = best.SourceKey;
            return best.SourceKey;
        }

        // New durable source keyed by quantized offset bin (stable across sessions).
        int key = SourceIdentity.BinKey(track.FrequencyHz, _config.SourceBinHz);
        if (_sources.TryGetValue(key, out var existing))
        {
            existing.Observe(track.FrequencyHz, track.IsActive);
            _trackToSource[track.TrackId] = key;
            return key;
        }

        // Rare collision: two peaks in same bin at once — keep first; bump by one bin for second.
        while (_sources.ContainsKey(key)
               && Math.Abs(_sources[key].CentroidHz - track.FrequencyHz) > _config.SourceMatchToleranceHz)
        {
            key += (int)Math.Round(_config.SourceBinHz);
        }

        var created = new SourceState(key, track.FrequencyHz);
        _sources[key] = created;
        _trackToSource[track.TrackId] = key;
        return key;
    }

    private void PruneStaleSources(IEnumerable<int> activeKeys)
    {
        var keep = new HashSet<int>(activeKeys);
        var stale = _sources.Keys.Where(k => !keep.Contains(k)).ToList();
        // Keep inactive sources briefly so short dropouts reattach to the same key.
        foreach (int key in stale)
        {
            var state = _sources[key];
            state.Miss();
            if (state.ConsecutiveMisses > 120)
            {
                _sources.Remove(key);
            }
        }
    }

    private void PruneStaleTrackLinks(IReadOnlyList<SignalTrack> tracks)
    {
        var live = new HashSet<int>(tracks.Select(t => t.TrackId));
        var stale = _trackToSource.Keys.Where(id => !live.Contains(id)).ToList();
        foreach (int id in stale)
        {
            _trackToSource.Remove(id);
        }
    }

    private sealed class SourceState
    {
        private const float CentroidEma = 0.25f;

        public SourceState(int sourceKey, double hz)
        {
            SourceKey = sourceKey;
            CentroidHz = hz;
            ConsecutiveMisses = 0;
        }

        public int SourceKey { get; }

        public double CentroidHz { get; private set; }

        public int ConsecutiveMisses { get; private set; }

        public void Observe(double hz, bool isActive)
        {
            CentroidHz = (CentroidEma * hz) + ((1f - CentroidEma) * CentroidHz);
            if (isActive)
            {
                ConsecutiveMisses = 0;
            }
        }

        public void Miss() => ConsecutiveMisses++;
    }
}
