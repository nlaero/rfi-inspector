using RfiInspector.Logging;

namespace RfiInspector;

/// <summary>
/// Row model for the recent-events log viewer.
/// </summary>
public sealed class LogListItem
{
    public LogListItem(LogEvent evt)
    {
        Event = evt ?? throw new ArgumentNullException(nameof(evt));
    }

    public LogEvent Event { get; }

    public string TimeText => Event.Utc.ToLocalTime().ToString("HH:mm:ss");

    public string FrequencyText =>
        Event.RadioHz <= 0
            ? "— MHz"
            : $"{Event.RadioHz / 1_000_000d:0.000} MHz {Event.Mode}";

    public string SummaryText
    {
        get
        {
            int n = Event.Detections?.Count ?? 0;
            return $"Interferers {Event.InterfererCount} · {n} det.";
        }
    }

    public string DetailText
    {
        get
        {
            if (Event.Detections is null || Event.Detections.Count == 0)
            {
                return Event.Notes ?? string.Empty;
            }

            return string.Join(
                ", ",
                Event.Detections
                    .OrderByDescending(d => d.SnrDb)
                    .Take(3)
                    .Select(d => $"{d.AudioHz:0}Hz {d.Classification} {d.SnrDb:0.0}dB"));
        }
    }
}
