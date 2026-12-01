namespace RfiInspector.Logging;

/// <summary>
/// Decides when to write an interference clip and builds a unique WAV path.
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
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(detections);

        if (!settings.SaveAudioClips || detections.Count == 0)
        {
            return false;
        }

        var categories = settings.ClipCategories
            ?? UserSettings.CreateDefaultClipCategories();
        var set = new HashSet<string>(categories, StringComparer.OrdinalIgnoreCase);

        foreach (var d in detections)
        {
            if (!string.IsNullOrWhiteSpace(d.Classification) && set.Contains(d.Classification.Trim()))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IntervalElapsed(DateTimeOffset nowUtc, DateTimeOffset lastClipUtc, UserSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        double seconds = settings.ClipMinIntervalSeconds < 1.0 ? 1.0 : settings.ClipMinIntervalSeconds;
        return nowUtc - lastClipUtc >= TimeSpan.FromSeconds(seconds);
    }

    public static string BuildClipFilePath(string directory, long eventId, DateTimeOffset utc)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new ArgumentException("Directory is required.", nameof(directory));
        }

        string stamp = utc.ToUniversalTime().ToString("yyyyMMdd-HHmmss");
        string name = $"event-{eventId}-{stamp}.wav";
        return Path.Combine(Path.GetFullPath(directory), name);
    }
}
