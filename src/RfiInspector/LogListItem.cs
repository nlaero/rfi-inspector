using System.IO;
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
            string clip = string.IsNullOrWhiteSpace(Event.ClipPath) ? string.Empty : " · clip";
            return $"Interferers {Event.InterfererCount} · {n} det.{clip}";
        }
    }

    public string DetailText
    {
        get
        {
            string dets;
            if (Event.Detections is null || Event.Detections.Count == 0)
            {
                dets = Event.Notes ?? string.Empty;
            }
            else
            {
                dets = string.Join(
                    ", ",
                    Event.Detections
                        .OrderByDescending(d => d.SnrDb)
                        .Take(3)
                        .Select(d => $"{d.AudioHz:0}Hz {d.Classification} {d.SnrDb:0.0}dB"));
            }

            if (string.IsNullOrWhiteSpace(Event.ClipPath))
            {
                return dets;
            }

            string file = Path.GetFileName(Event.ClipPath);
            return string.IsNullOrEmpty(dets) ? $"WAV: {file}" : $"{dets} · WAV: {file}";
        }
    }
}
