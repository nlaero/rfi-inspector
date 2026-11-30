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
    }

    public SignalTrack Track { get; }

    public double OffsetHz { get; }

    public float SnrDb { get; }

    public TimeSpan Duration { get; }

    public bool IsActive { get; }

    public string OffsetText => $"{OffsetHz:0} Hz";

    public string SnrText => $"{SnrDb:0.0} dB";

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
}
