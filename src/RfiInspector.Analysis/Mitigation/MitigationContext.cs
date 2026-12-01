namespace RfiInspector.Analysis;

/// <summary>Inputs for <see cref="MitigationAdvisor"/>.</summary>
public sealed class MitigationContext
{
    public MitigationContext(
        IReadOnlyList<MitigationTrackInfo> tracks,
        long dialHz,
        string catMode,
        ModeFamily? resolvedFamily,
        ModeFamily displayFamily,
        int activeInterfererCount,
        float viewMaxHz = 3000f,
        float snrThresholdDb = 12f,
        float? rmsDbFs = null,
        float? peakDbFs = null)
    {
        Tracks = tracks ?? throw new ArgumentNullException(nameof(tracks));
        DialHz = Math.Max(0, dialHz);
        CatMode = string.IsNullOrWhiteSpace(catMode) ? "UNK" : catMode.Trim();
        ResolvedFamily = resolvedFamily;
        DisplayFamily = displayFamily;
        ActiveInterfererCount = Math.Max(0, activeInterfererCount);
        ViewMaxHz = viewMaxHz > 0 ? viewMaxHz : 3000f;
        SnrThresholdDb = snrThresholdDb;
        RmsDbFs = rmsDbFs;
        PeakDbFs = peakDbFs;
    }

    public IReadOnlyList<MitigationTrackInfo> Tracks { get; }

    public long DialHz { get; }

    public string CatMode { get; }

    public ModeFamily? ResolvedFamily { get; }

    public ModeFamily DisplayFamily { get; }

    public int ActiveInterfererCount { get; }

    public float ViewMaxHz { get; }

    public float SnrThresholdDb { get; }

    public float? RmsDbFs { get; }

    public float? PeakDbFs { get; }
}

/// <summary>Lightweight track snapshot for mitigation (live or SQLite-derived).</summary>
public sealed class MitigationTrackInfo
{
    public MitigationTrackInfo(
        int trackId,
        double audioHz,
        float snrDb,
        SignalCategory category,
        double durationMs,
        float intermittency = 0f,
        bool isActive = true)
    {
        TrackId = trackId;
        AudioHz = audioHz;
        SnrDb = snrDb;
        Category = category;
        DurationMs = Math.Max(0, durationMs);
        Intermittency = Math.Clamp(intermittency, 0f, 1f);
        IsActive = isActive;
    }

    public int TrackId { get; }

    public double AudioHz { get; }

    public float SnrDb { get; }

    public SignalCategory Category { get; }

    public double DurationMs { get; }

    public float Intermittency { get; }

    public bool IsActive { get; }

    /// <summary>Legitimate traffic — excluded from interferer mitigation bias.</summary>
    public bool IsLegitimateTraffic =>
        Category is SignalCategory.Ft8Ft4 or SignalCategory.Cw or SignalCategory.SsbVoice;

    public static MitigationTrackInfo FromSignalTrack(SignalTrack track) =>
        new(
            track.TrackId,
            track.FrequencyHz,
            track.SnrDb,
            track.Classification.Category,
            track.Duration.TotalMilliseconds,
            track.Intermittency,
            track.IsActive);

    public static SignalCategory ParseCategory(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return SignalCategory.Unknown;
        }

        return Enum.TryParse(name.Trim(), ignoreCase: true, out SignalCategory cat)
            ? cat
            : SignalCategory.Unknown;
    }
}
