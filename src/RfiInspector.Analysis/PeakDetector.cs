namespace RfiInspector.Analysis;

/// <summary>
/// Finds local magnitude maxima whose SNR above the noise floor meets a threshold.
/// </summary>
public static class PeakDetector
{
    /// <summary>
    /// Detects peaks in <paramref name="magnitudesDb"/> relative to <paramref name="noiseFloorDb"/>.
    /// </summary>
    public static List<DetectedPeak> Detect(
        ReadOnlySpan<float> magnitudesDb,
        ReadOnlySpan<float> noiseFloorDb,
        double frequencyResolutionHz,
        float snrThresholdDb,
        double minHz,
        double maxHz)
    {
        if (magnitudesDb.Length != noiseFloorDb.Length)
        {
            throw new ArgumentException("Magnitude and noise-floor lengths must match.");
        }

        if (magnitudesDb.Length < 3)
        {
            return new List<DetectedPeak>();
        }

        if (frequencyResolutionHz <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(frequencyResolutionHz));
        }

        var peaks = new List<DetectedPeak>();
        int last = magnitudesDb.Length - 1;

        for (int bin = 1; bin < last; bin++)
        {
            double hz = bin * frequencyResolutionHz;
            if (hz < minHz || hz > maxHz)
            {
                continue;
            }

            float mag = magnitudesDb[bin];
            if (mag < magnitudesDb[bin - 1] || mag < magnitudesDb[bin + 1])
            {
                continue;
            }

            // Prefer the center of a flat plateau: skip if the right neighbor is equal and higher-or-equal further.
            if (mag == magnitudesDb[bin + 1] && bin + 2 <= last && magnitudesDb[bin + 1] >= magnitudesDb[bin + 2])
            {
                continue;
            }

            float floor = noiseFloorDb[bin];
            float snr = mag - floor;
            if (snr < snrThresholdDb)
            {
                continue;
            }

            peaks.Add(new DetectedPeak(bin, hz, mag, floor, snr));
        }

        return peaks;
    }
}
