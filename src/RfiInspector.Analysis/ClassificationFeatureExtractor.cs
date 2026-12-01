namespace RfiInspector.Analysis;

/// <summary>
/// Builds <see cref="ClassificationFeatures"/> from a track plus the current spectrum / peak context.
/// </summary>
public sealed class ClassificationFeatureExtractor
{
    private readonly ClassificationConfig _config;
    private readonly DetectionConfig _detectionConfig;
    private float _quietFloorDb = float.NaN;

    public ClassificationFeatureExtractor(
        ClassificationConfig? classificationConfig = null,
        DetectionConfig? detectionConfig = null)
    {
        _config = classificationConfig ?? new ClassificationConfig();
        _detectionConfig = detectionConfig ?? new DetectionConfig();
    }

    public void Reset()
    {
        _quietFloorDb = float.NaN;
    }

    /// <summary>
    /// Extracts features for <paramref name="track"/> using the latest frame context.
    /// </summary>
    public ClassificationFeatures Extract(
        SignalTrack track,
        IReadOnlyList<DetectedPeak> peaks,
        SpectrumFrame frame,
        ReadOnlySpan<float> noiseFloorDb,
        float envelopeVariationDb = 0f,
        float cyclePeriodHintSeconds = 0f)
    {
        ArgumentNullException.ThrowIfNull(track);
        ArgumentNullException.ThrowIfNull(peaks);
        ArgumentNullException.ThrowIfNull(frame);

        float bandwidthHz = EstimateBandwidthHz(frame.MagnitudesDb, noiseFloorDb, frame.FrequencyResolutionHz, track.FrequencyHz);
        var nearby = FindNearbyPeakFrequencies(track.FrequencyHz, peaks, _config.FeatureNeighborhoodHz * 4);
        float spacing = EstimateDominantSpacingHz(nearby, _config.Ft8ToneSpacingHz, _config.Ft8ToneSpacingToleranceHz * 3f);
        int nearbyCount = CountOthers(nearby, track.FrequencyHz);

        bool harm50 = HasHarmonicFamily(track.FrequencyHz, peaks, fundamentalHz: 50.0, _config.HarmonicToleranceHz, _config.MinHarmonicCount);
        bool harm60 = HasHarmonicFamily(track.FrequencyHz, peaks, fundamentalHz: 60.0, _config.HarmonicToleranceHz, _config.MinHarmonicCount);

        float occupied = EstimateOccupiedFraction(frame.MagnitudesDb, noiseFloorDb, frame.FrequencyResolutionHz);
        float floorElevation = EstimateFloorElevationDb(noiseFloorDb, frame.FrequencyResolutionHz);

        return new ClassificationFeatures(
            track.FrequencyHz,
            track.SnrDb,
            track.Duration,
            track.Intermittency,
            bandwidthHz,
            envelopeVariationDb,
            spacing,
            nearbyCount,
            harm50,
            harm60,
            occupied,
            floorElevation,
            cyclePeriodHintSeconds);
    }

    private float EstimateBandwidthHz(
        ReadOnlySpan<float> magnitudesDb,
        ReadOnlySpan<float> noiseFloorDb,
        double resolutionHz,
        double centerHz)
    {
        if (magnitudesDb.Length == 0 || resolutionHz <= 0)
        {
            return 0f;
        }

        int centerBin = (int)Math.Round(centerHz / resolutionHz);
        if (centerBin < 0 || centerBin >= magnitudesDb.Length)
        {
            return 0f;
        }

        float peak = magnitudesDb[centerBin];
        float floor = centerBin < noiseFloorDb.Length ? noiseFloorDb[centerBin] : peak - 20f;
        float threshold = Math.Max(peak - 6f, floor + (_detectionConfig.SnrThresholdDb * 0.5f));

        // Walk outward while bins stay above threshold; left/right land on the first failing bins.
        int left = centerBin;
        while (left > 0 && magnitudesDb[left - 1] >= threshold)
        {
            left--;
        }

        int right = centerBin;
        while (right < magnitudesDb.Length - 1 && magnitudesDb[right + 1] >= threshold)
        {
            right++;
        }

        // Inclusive bin span that still meets the threshold (at least one FFT bin).
        double bw = Math.Max(resolutionHz, (right - left + 1) * resolutionHz);
        return (float)bw;
    }

    private static List<double> FindNearbyPeakFrequencies(
        double centerHz,
        IReadOnlyList<DetectedPeak> peaks,
        double windowHz)
    {
        var list = new List<double>();
        foreach (var peak in peaks)
        {
            if (Math.Abs(peak.FrequencyHz - centerHz) <= windowHz)
            {
                list.Add(peak.FrequencyHz);
            }
        }

        list.Sort();
        return list;
    }

    private static int CountOthers(IReadOnlyList<double> frequencies, double centerHz)
    {
        int count = 0;
        foreach (double hz in frequencies)
        {
            if (Math.Abs(hz - centerHz) > 0.5)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// Finds the most common nearest-neighbor spacing; prefers values near <paramref name="preferredSpacingHz"/>.
    /// </summary>
    public static float EstimateDominantSpacingHz(
        IReadOnlyList<double> sortedFrequenciesHz,
        float preferredSpacingHz,
        float maxSpacingHz)
    {
        if (sortedFrequenciesHz.Count < 2)
        {
            return 0f;
        }

        var deltas = new List<float>();
        for (int i = 1; i < sortedFrequenciesHz.Count; i++)
        {
            float delta = (float)(sortedFrequenciesHz[i] - sortedFrequenciesHz[i - 1]);
            if (delta > 0.5f && delta <= maxSpacingHz)
            {
                deltas.Add(delta);
            }
        }

        if (deltas.Count == 0)
        {
            return 0f;
        }

        // Score each delta by how many others are within 1.25 Hz and proximity to preferred FT8 spacing.
        float best = 0f;
        float bestScore = float.MinValue;
        foreach (float candidate in deltas)
        {
            int support = 0;
            foreach (float other in deltas)
            {
                if (Math.Abs(other - candidate) <= 1.25f)
                {
                    support++;
                }
            }

            float preferredBonus = Math.Abs(candidate - preferredSpacingHz) <= 2f ? 2f : 0f;
            float score = support + preferredBonus - (Math.Abs(candidate - preferredSpacingHz) * 0.05f);
            if (score > bestScore)
            {
                bestScore = score;
                best = candidate;
            }
        }

        return best;
    }

    public static bool HasHarmonicFamily(
        double trackHz,
        IReadOnlyList<DetectedPeak> peaks,
        double fundamentalHz,
        float toleranceHz,
        int minCount)
    {
        if (peaks.Count == 0 || fundamentalHz <= 0)
        {
            return false;
        }

        if (!IsNearHarmonic(trackHz, fundamentalHz, toleranceHz))
        {
            return false;
        }

        int hits = CountHarmonicHits(peaks, fundamentalHz, toleranceHz, maxOrder: 50);
        return hits >= minCount;
    }

    private static int CountHarmonicHits(
        IReadOnlyList<DetectedPeak> peaks,
        double fundamentalHz,
        float toleranceHz,
        int maxOrder)
    {
        int hits = 0;
        var used = new HashSet<int>();
        foreach (var peak in peaks)
        {
            for (int n = 1; n <= maxOrder; n++)
            {
                double target = n * fundamentalHz;
                if (Math.Abs(peak.FrequencyHz - target) <= toleranceHz && used.Add(n))
                {
                    hits++;
                    break;
                }
            }
        }

        return hits;
    }

    private static bool IsNearHarmonic(double hz, double fundamentalHz, float toleranceHz)
    {
        double n = Math.Round(hz / fundamentalHz);
        if (n < 1)
        {
            return false;
        }

        return Math.Abs(hz - (n * fundamentalHz)) <= toleranceHz;
    }

    private float EstimateOccupiedFraction(
        ReadOnlySpan<float> magnitudesDb,
        ReadOnlySpan<float> noiseFloorDb,
        double resolutionHz)
    {
        int total = 0;
        int occupied = 0;
        for (int bin = 0; bin < magnitudesDb.Length; bin++)
        {
            double hz = bin * resolutionHz;
            if (hz < _config.PassbandMinHz || hz > _config.PassbandMaxHz)
            {
                continue;
            }

            total++;
            float floor = bin < noiseFloorDb.Length ? noiseFloorDb[bin] : magnitudesDb[bin];
            if (magnitudesDb[bin] - floor >= _detectionConfig.SnrThresholdDb * 0.35f)
            {
                occupied++;
            }
        }

        return total == 0 ? 0f : occupied / (float)total;
    }

    private float EstimateFloorElevationDb(ReadOnlySpan<float> noiseFloorDb, double resolutionHz)
    {
        // Median of floor bins in the passband.
        var samples = new List<float>();
        for (int bin = 0; bin < noiseFloorDb.Length; bin++)
        {
            double hz = bin * resolutionHz;
            if (hz < _config.PassbandMinHz || hz > _config.PassbandMaxHz)
            {
                continue;
            }

            samples.Add(noiseFloorDb[bin]);
        }

        if (samples.Count == 0)
        {
            return 0f;
        }

        samples.Sort();
        float median = samples[samples.Count / 2];
        if (float.IsNaN(_quietFloorDb) || median < _quietFloorDb)
        {
            _quietFloorDb = median;
        }
        else
        {
            // Slowly follow quiet periods downward; resist rising floors so elevation stays meaningful.
            _quietFloorDb = (_quietFloorDb * 0.98f) + (Math.Min(median, _quietFloorDb + 0.5f) * 0.02f);
        }

        return Math.Max(0f, median - _quietFloorDb);
    }
}
