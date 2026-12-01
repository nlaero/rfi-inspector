namespace RfiInspector.Analysis;

/// <summary>
/// Associates frame-to-frame peaks by audio-Hz proximity and emits duration / intermittency / SNR.
/// </summary>
public sealed class PeakTracker
{
    private readonly DetectionConfig _config;
    private readonly List<TrackState> _tracks = new();
    private int _nextId = 1;
    private long _frameIndex;

    public PeakTracker(DetectionConfig? config = null)
    {
        _config = config ?? new DetectionConfig();
    }

    public void Reset()
    {
        _tracks.Clear();
        _nextId = 1;
        _frameIndex = 0;
    }

    /// <summary>
    /// Updates tracks from the peaks of the current frame and returns active + recent snapshots.
    /// </summary>
    public IReadOnlyList<SignalTrack> Update(IReadOnlyList<DetectedPeak> peaks, DateTimeOffset utc)
    {
        ArgumentNullException.ThrowIfNull(peaks);
        _frameIndex++;

        var unmatchedPeaks = new List<DetectedPeak>(peaks);
        var active = _tracks.Where(t => t.IsActive).OrderByDescending(t => t.SnrDb).ToList();

        foreach (var track in active)
        {
            int bestIndex = -1;
            double bestDistance = double.MaxValue;
            for (int i = 0; i < unmatchedPeaks.Count; i++)
            {
                double distance = Math.Abs(unmatchedPeaks[i].FrequencyHz - track.FrequencyHz);
                if (distance <= _config.PeakAssociationHz && distance < bestDistance)
                {
                    bestDistance = distance;
                    bestIndex = i;
                }
            }

            if (bestIndex >= 0)
            {
                var peak = unmatchedPeaks[bestIndex];
                unmatchedPeaks.RemoveAt(bestIndex);
                track.Hit(peak, utc, _frameIndex);
            }
            else
            {
                track.Miss(_frameIndex, _config.MaxMissFrames);
            }
        }

        foreach (var peak in unmatchedPeaks)
        {
            _tracks.Add(new TrackState(_nextId++, peak, utc, _frameIndex));
        }

        PruneOldTracks();
        return Snapshot();
    }

    private void PruneOldTracks()
    {
        long cutoff = _frameIndex - _config.RecentTrackKeepFrames;
        _tracks.RemoveAll(t => !t.IsActive && t.LastFrameIndex < cutoff);
    }

    private List<SignalTrack> Snapshot()
    {
        var list = new List<SignalTrack>(_tracks.Count);
        foreach (var t in _tracks.OrderBy(t => t.FrequencyHz))
        {
            list.Add(t.ToSnapshot());
        }

        return list;
    }

    private sealed class TrackState
    {
        private const float FrequencyEma = 0.35f;

        public TrackState(int id, DetectedPeak peak, DateTimeOffset utc, long frameIndex)
        {
            TrackId = id;
            FrequencyHz = peak.FrequencyHz;
            SnrDb = peak.SnrDb;
            MinSnrDb = peak.SnrDb;
            MaxSnrDb = peak.SnrDb;
            FirstSeenUtc = utc;
            LastSeenUtc = utc;
            HitCount = 1;
            LivedFrames = 1;
            ConsecutiveMisses = 0;
            IsActive = true;
            FirstFrameIndex = frameIndex;
            LastFrameIndex = frameIndex;
            LastHitFrameIndex = frameIndex;
        }

        public int TrackId { get; }

        public double FrequencyHz { get; private set; }

        public float SnrDb { get; private set; }

        public float MinSnrDb { get; private set; }

        public float MaxSnrDb { get; private set; }

        public DateTimeOffset FirstSeenUtc { get; }

        public DateTimeOffset LastSeenUtc { get; private set; }

        public int HitCount { get; private set; }

        public int LivedFrames { get; private set; }

        public int ConsecutiveMisses { get; private set; }

        public bool IsActive { get; private set; }

        public long FirstFrameIndex { get; }

        public long LastFrameIndex { get; private set; }

        public long LastHitFrameIndex { get; private set; }

        public void Hit(DetectedPeak peak, DateTimeOffset utc, long frameIndex)
        {
            FrequencyHz = (FrequencyEma * peak.FrequencyHz) + ((1f - FrequencyEma) * FrequencyHz);
            SnrDb = peak.SnrDb;
            if (peak.SnrDb < MinSnrDb)
            {
                MinSnrDb = peak.SnrDb;
            }

            if (peak.SnrDb > MaxSnrDb)
            {
                MaxSnrDb = peak.SnrDb;
            }

            LastSeenUtc = utc;
            HitCount++;
            ConsecutiveMisses = 0;
            IsActive = true;
            AdvanceLife(frameIndex);
            LastHitFrameIndex = frameIndex;
        }

        public void Miss(long frameIndex, int maxMissFrames)
        {
            AdvanceLife(frameIndex);
            ConsecutiveMisses++;
            if (ConsecutiveMisses >= maxMissFrames)
            {
                IsActive = false;
            }
        }

        public SignalTrack ToSnapshot()
        {
            float intermittency = LivedFrames <= 1
                ? 0f
                : 1f - (HitCount / (float)LivedFrames);
            if (intermittency < 0f)
            {
                intermittency = 0f;
            }

            var duration = LastSeenUtc - FirstSeenUtc;
            if (duration < TimeSpan.Zero)
            {
                duration = TimeSpan.Zero;
            }

            float envelopeVariationDb = MaxSnrDb - MinSnrDb;
            if (envelopeVariationDb < 0f)
            {
                envelopeVariationDb = 0f;
            }

            return new SignalTrack(
                TrackId,
                FrequencyHz,
                SnrDb,
                duration,
                intermittency,
                IsActive,
                FirstSeenUtc,
                LastSeenUtc,
                HitCount,
                LivedFrames,
                ClassificationResult.Unknown,
                envelopeVariationDb);
        }

        private void AdvanceLife(long frameIndex)
        {
            if (frameIndex > LastFrameIndex)
            {
                LivedFrames += (int)(frameIndex - LastFrameIndex);
                LastFrameIndex = frameIndex;
            }
        }
    }
}
