namespace RfiInspector.Analysis;

/// <summary>
/// Orchestrates noise-floor estimation, peak detection, tracking, interferer counting, and classification per STFT frame.
/// </summary>
public sealed class DetectionEngine
{
    private readonly DetectionConfig _config;
    private readonly ClassificationConfig _classificationConfig;
    private readonly NoiseFloorEstimator _noiseFloor;
    private readonly PeakTracker _tracker;
    private readonly SourceTracker _sources;
    private readonly ClassificationFeatureExtractor _features;
    private readonly ISignalClassifier _classifier;
    private float[]? _floorScratch;

    public DetectionEngine(
        DetectionConfig? config = null,
        ISignalClassifier? classifier = null,
        ClassificationConfig? classificationConfig = null)
    {
        _config = config ?? new DetectionConfig();
        _classificationConfig = classificationConfig ?? new ClassificationConfig();
        _noiseFloor = new NoiseFloorEstimator(_config);
        _tracker = new PeakTracker(_config);
        _sources = new SourceTracker(_config);
        _features = new ClassificationFeatureExtractor(_classificationConfig, _config);
        _classifier = classifier ?? new RuleBasedSignalClassifier(_classificationConfig);
    }

    public DetectionConfig Config => _config;

    public ClassificationConfig ClassificationConfig => _classificationConfig;

    public ISignalClassifier Classifier => _classifier;

    public void Reset()
    {
        _noiseFloor.Reset();
        _tracker.Reset();
        _sources.Reset();
        _features.Reset();
        _floorScratch = null;
    }

    /// <summary>
    /// Runs detection, classification, and durable source-key assignment on one spectrum frame.
    /// </summary>
    public DetectionResult Process(SpectrumFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);

        EnsureFloorBuffer(frame.BinCount);
        _noiseFloor.Update(frame.MagnitudesDb, _floorScratch!);

        var peaks = PeakDetector.Detect(
            frame.MagnitudesDb,
            _floorScratch!,
            frame.FrequencyResolutionHz,
            _config.SnrThresholdDb,
            _config.MinDetectHz,
            _config.MaxDetectHz);

        var tracks = _tracker.Update(peaks, frame.Utc);
        var classified = ClassifyTracks(tracks, peaks, frame, _floorScratch!);
        var sourced = _sources.Assign(classified);
        int interferers = InterfererClusterer.Count(sourced, _config);

        var floorCopy = new float[_floorScratch!.Length];
        Array.Copy(_floorScratch, floorCopy, _floorScratch.Length);

        return new DetectionResult(peaks, sourced, interferers, floorCopy, frame.Utc);
    }

    private List<SignalTrack> ClassifyTracks(
        IReadOnlyList<SignalTrack> tracks,
        IReadOnlyList<DetectedPeak> peaks,
        SpectrumFrame frame,
        ReadOnlySpan<float> noiseFloorDb)
    {
        var result = new List<SignalTrack>(tracks.Count);
        foreach (var track in tracks)
        {
            float cycleHint = EstimateCyclePeriodHintSeconds(track);
            var features = _features.Extract(
                track,
                peaks,
                frame,
                noiseFloorDb,
                track.EnvelopeVariationDb,
                cycleHint);
            var classification = _classifier.Classify(features);
            result.Add(track.WithClassification(classification));
        }

        return result;
    }

    /// <summary>
    /// Weak FT8-style cadence hint from track duration / intermittency when a full timeline is unavailable.
    /// </summary>
    private static float EstimateCyclePeriodHintSeconds(SignalTrack track)
    {
        // Active FT8 TX windows are ~12.6 s; if we only see that window, advertise ~15 s cadence.
        double seconds = track.Duration.TotalSeconds;
        if (seconds is >= 10 and <= 16 && track.Intermittency <= 0.25f)
        {
            return 15f;
        }

        // Sparse tracks that live near a 15 s multiple.
        if (track.Intermittency >= 0.35f && seconds is >= 12 and <= 20)
        {
            return 15f;
        }

        return 0f;
    }

    private void EnsureFloorBuffer(int binCount)
    {
        if (_floorScratch is null || _floorScratch.Length != binCount)
        {
            _floorScratch = new float[binCount];
        }
    }
}
