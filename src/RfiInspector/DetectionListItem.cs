using RfiInspector.Analysis;

namespace RfiInspector;

/// <summary>
/// Row model for the detections ListView (one tracked interferer / durable source).
/// </summary>
public sealed class DetectionListItem
{
    public DetectionListItem(
        SignalTrack track,
        long radioHz = 0,
        string mode = "UNK",
        string? clipPath = null,
        string? userLabel = null)
    {
        Track = track ?? throw new ArgumentNullException(nameof(track));
        OffsetHz = track.FrequencyHz;
        SnrDb = track.SnrDb;
        Duration = track.Duration;
        IsActive = track.IsActive;
        Classification = track.Classification;
        FirstSeenUtc = track.FirstSeenUtc;
        LastSeenUtc = track.LastSeenUtc;
        RadioHz = radioHz;
        Mode = string.IsNullOrWhiteSpace(mode) ? "UNK" : mode;
        ClipPath = clipPath;
        UserLabel = string.IsNullOrWhiteSpace(userLabel) ? null : userLabel.Trim();
        FamilyHint = track.FamilyHint;
    }

    public SignalTrack Track { get; }

    public double OffsetHz { get; }

    public float SnrDb { get; }

    public TimeSpan Duration { get; }

    public bool IsActive { get; }

    public ClassificationResult Classification { get; }

    public DateTimeOffset FirstSeenUtc { get; }

    public DateTimeOffset LastSeenUtc { get; }

    public long RadioHz { get; }

    public string Mode { get; }

    public string? ClipPath { get; }

    public string? UserLabel { get; }

    public string? FamilyHint { get; }

    public int TrackId => Track.TrackId;

    public int SourceKey => Track.SourceKey > 0
        ? Track.SourceKey
        : SourceIdentity.BinKey(Track.FrequencyHz);

    public int IdentityKey => SourceKey;

    public string OffsetText => $"{OffsetHz:0} Hz";

    public string SnrText => $"{SnrDb:0.0} dB";

    public string ClassificationText => FormatCategory(Classification.Category);

    public string SourceTitleText =>
        string.IsNullOrWhiteSpace(UserLabel)
            ? SourceIdentity.DefaultDisplayName(SourceKey)
            : UserLabel!;

    public string SourceSubtitleText
    {
        get
        {
            string baseLine = string.IsNullOrWhiteSpace(UserLabel)
                ? ClassificationText
                : $"{OffsetText} · {ClassificationText}";
            if (!string.IsNullOrWhiteSpace(FamilyHint))
            {
                return $"{baseLine} · {FamilyHint}";
            }

            return baseLine;
        }
    }

    public string DurationText
    {
        get
        {
            if (Duration.TotalSeconds < 60)
            {
                return $"{Duration.TotalSeconds:0.0} s";
            }

            return $"{Duration.TotalMinutes:0.0} min";
        }
    }

    public string StatusText => IsActive ? "Active" : "Recent";

    public string FirstSeenText => FirstSeenUtc.ToLocalTime().ToString("HH:mm:ss");

    public string LastSeenText => LastSeenUtc.ToLocalTime().ToString("HH:mm:ss");

    public string RadioText =>
        RadioHz <= 0
            ? "— · —"
            : $"{RadioHz / 1_000_000d:0.000} MHz {Mode}";

    public string SeenRangeText => $"First {FirstSeenText} · Last {LastSeenText}";

    public string ClipStatusText => string.IsNullOrWhiteSpace(ClipPath) ? string.Empty : " · clip";

    public string DetailSummary =>
        $"{SourceTitleText} · {OffsetText} · {ClassificationText} · {SnrText} · {DurationText}{ClipStatusText}";

    public static string FormatCategory(SignalCategory category) => category switch
    {
        SignalCategory.Ft8Ft4 => "FT8/FT4",
        SignalCategory.Cw => "CW",
        SignalCategory.SsbVoice => "SSB Voice",
        SignalCategory.SteadyCarrier => "Steady Carrier",
        SignalCategory.PowerLineBuzz => "Power-line / Buzz",
        SignalCategory.BroadbandNoise => "Broadband Noise",
        SignalCategory.ImpulseSpike => "Impulse / Spike",
        _ => "Other / Unknown",
    };
}
