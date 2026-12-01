namespace RfiInspector.Logging;

/// <summary>
/// Decides when to write interference clips and builds unique WAV paths.
/// </summary>
public static class ClipCaptureHelper
{
    /// <summary>
    /// Returns true when clips are enabled and at least one detection classification is configured.
    /// </summary>
    public static bool ShouldCapture(
        UserSettings settings,
        IReadOnlyList<NewLogDetection> detections)
    {
        return MatchingDetections(settings, detections).Count > 0;
    }

    /// <summary>
    /// Detections whose classification is in the clip-category allow-list (when clips are enabled).
    /// </summary>
    public static IReadOnlyList<NewLogDetection> MatchingDetections(
        UserSettings settings,
        IReadOnlyList<NewLogDetection> detections)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(detections);

        if (!settings.SaveAudioClips || detections.Count == 0)
        {
            return Array.Empty<NewLogDetection>();
        }

        var categories = settings.ClipCategories
            ?? UserSettings.CreateDefaultClipCategories();
        var set = new HashSet<string>(categories, StringComparer.OrdinalIgnoreCase);
        var matched = new List<NewLogDetection>();
        foreach (var d in detections)
        {
            if (!string.IsNullOrWhiteSpace(d.Classification) && set.Contains(d.Classification.Trim()))
            {
                matched.Add(d);
            }
        }

        return matched;
    }

    public static bool IntervalElapsed(DateTimeOffset nowUtc, DateTimeOffset lastClipUtc, UserSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        double seconds = settings.ClipMinIntervalSeconds < 1.0 ? 1.0 : settings.ClipMinIntervalSeconds;
        return nowUtc - lastClipUtc >= TimeSpan.FromSeconds(seconds);
    }

    public static string BuildClipFilePath(string directory, long eventId, DateTimeOffset utc) =>
        BuildClipFilePath(directory, eventId, sourceKey: null, utc);

    /// <summary>
    /// Builds a unique WAV path. When <paramref name="sourceKey"/> is set, the name encodes
    /// the durable source so multiple clips can share one event without track-id churn.
    /// </summary>
    public static string BuildClipFilePath(
        string directory,
        long eventId,
        int? sourceKey,
        DateTimeOffset utc)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new ArgumentException("Directory is required.", nameof(directory));
        }

        string stamp = utc.ToUniversalTime().ToString("yyyyMMdd-HHmmss");
        string name = sourceKey is int sk
            ? $"event-{eventId}-src-{sk}-{stamp}.wav"
            : $"event-{eventId}-{stamp}.wav";
        return Path.Combine(Path.GetFullPath(directory), name);
    }
}
