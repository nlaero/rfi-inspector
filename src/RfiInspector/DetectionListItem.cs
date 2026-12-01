using RfiInspector.Analysis;

namespace RfiInspector;

/// <summary>
/// Row model for the detections ListView.
/// </summary>
public sealed class DetectionListItem
{
    public DetectionListItem(SignalTrack track)
    {
        Track = track ?? throw new ArgumentNullException(nameof(track));
        OffsetHz = track.FrequencyHz;
        SnrDb = track.SnrDb;
        Duration = track.Duration;
        IsActive = track.IsActive;
        Classification = track.Classification;
    }

    public SignalTrack Track { get; }

    public double OffsetHz { get; }

    public float SnrDb { get; }

    public TimeSpan Duration { get; }

    public bool IsActive { get; }

    public ClassificationResult Classification { get; }

    public string OffsetText => $"{OffsetHz:0} Hz";

    public string SnrText => $"{SnrDb:0.0} dB";

    public string ClassificationText => FormatCategory(Classification.Category);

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
