namespace RfiInspector.Analysis;

/// <summary>
/// Helpers for durable audio-offset source keys (stable across ephemeral <c>track_id</c> churn).
/// </summary>
public static class SourceIdentity
{
    /// <summary>Default bin width (Hz) for persistent offset clustering (~15 Hz lines).</summary>
    public const double DefaultBinHz = 15.0;

    /// <summary>Match tolerance when attaching a peak to an existing source centroid.</summary>
    public const double DefaultMatchToleranceHz = 15.0;

    /// <summary>
    /// Leave tolerance (hysteresis) — once attached, stay until farther than this from centroid.
    /// </summary>
    public const double DefaultLeaveToleranceHz = 22.5;

    /// <summary>
    /// Quantizes <paramref name="audioHz"/> to the nearest durable source bin center (Hz).
    /// </summary>
    public static int BinKey(double audioHz, double binHz = DefaultBinHz)
    {
        if (binHz <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(binHz));
        }

        if (double.IsNaN(audioHz) || double.IsInfinity(audioHz))
        {
            return 0;
        }

        double clamped = Math.Max(0, audioHz);
        return (int)Math.Round(clamped / binHz) * (int)Math.Round(binHz);
    }

    /// <summary>Operator-facing default name when no user label is set.</summary>
    public static string DefaultDisplayName(int sourceKey) =>
        sourceKey <= 0 ? "Source ?" : $"Source @ {sourceKey} Hz";
}
