namespace RfiInspector.Analysis;

/// <summary>
/// Orchestrates noise-floor estimation, peak detection, tracking, and interferer counting per STFT frame.
/// </summary>
public sealed class DetectionEngine
{
    private readonly DetectionConfig _config;
    private readonly NoiseFloorEstimator _noiseFloor;
    private readonly PeakTracker _tracker;
    private float[]? _floorScratch;

    public DetectionEngine(DetectionConfig? config = null)
    {
        _config = config ?? new DetectionConfig();
        _noiseFloor = new NoiseFloorEstimator(_config);
        _tracker = new PeakTracker(_config);
    }

    public DetectionConfig Config => _config;

    public void Reset()
    {
        _noiseFloor.Reset();
        _tracker.Reset();
        _floorScratch = null;
    }

    /// <summary>
    /// Runs detection on one spectrum frame.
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
        int interferers = InterfererClusterer.Count(tracks, _config);

        var floorCopy = new float[_floorScratch!.Length];
        Array.Copy(_floorScratch, floorCopy, _floorScratch.Length);

        return new DetectionResult(peaks, tracks, interferers, floorCopy, frame.Utc);
    }

    private void EnsureFloorBuffer(int binCount)
    {
        if (_floorScratch is null || _floorScratch.Length != binCount)
        {
            _floorScratch = new float[binCount];
        }
    }
}
