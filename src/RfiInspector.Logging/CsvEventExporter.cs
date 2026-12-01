using System.Globalization;
using System.Text;

namespace RfiInspector.Logging;

/// <summary>
/// Exports events + nested detections to a flat CSV (one row per detection; event-only rows when empty).
/// </summary>
public static class CsvEventExporter
{
    public const string Header =
        "event_id,event_utc,radio_hz,mode,interferer_count,notes,clip_path,detection_id,audio_hz,snr_db,classification,duration_ms,track_id,source_key,family_id,user_label,detection_clip_path";

    public static string Export(IEnumerable<LogEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        var sb = new StringBuilder();
        sb.AppendLine(Header);

        foreach (var evt in events)
        {
            if (evt.Detections is null || evt.Detections.Count == 0)
            {
                AppendRow(sb, evt, detection: null);
                continue;
            }

            foreach (var det in evt.Detections)
            {
                AppendRow(sb, evt, det);
            }
        }

        return sb.ToString();
    }

    public static void ExportToFile(IEnumerable<LogEvent> events, string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(path, Export(events), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    private static void AppendRow(StringBuilder sb, LogEvent evt, LogDetection? detection)
    {
        sb.Append(evt.Id.ToString(CultureInfo.InvariantCulture));
        sb.Append(',');
        sb.Append(Escape(evt.Utc.ToUniversalTime().ToString("O")));
        sb.Append(',');
        sb.Append(evt.RadioHz.ToString(CultureInfo.InvariantCulture));
        sb.Append(',');
        sb.Append(Escape(evt.Mode));
        sb.Append(',');
        sb.Append(evt.InterfererCount.ToString(CultureInfo.InvariantCulture));
        sb.Append(',');
        sb.Append(Escape(evt.Notes));
        sb.Append(',');
        sb.Append(Escape(evt.ClipPath));
        sb.Append(',');

        if (detection is null)
        {
            sb.Append(",,,,,,,,,");
        }
        else
        {
            sb.Append(detection.Id.ToString(CultureInfo.InvariantCulture));
            sb.Append(',');
            sb.Append(detection.AudioHz.ToString("0.###", CultureInfo.InvariantCulture));
            sb.Append(',');
            sb.Append(detection.SnrDb.ToString("0.##", CultureInfo.InvariantCulture));
            sb.Append(',');
            sb.Append(Escape(detection.Classification));
            sb.Append(',');
            sb.Append(detection.DurationMs.ToString(CultureInfo.InvariantCulture));
            sb.Append(',');
            sb.Append(detection.TrackId.ToString(CultureInfo.InvariantCulture));
            sb.Append(',');
            sb.Append(detection.SourceKey.ToString(CultureInfo.InvariantCulture));
            sb.Append(',');
            sb.Append(detection.FamilyId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty);
            sb.Append(',');
            sb.Append(Escape(detection.UserLabel));
            sb.Append(',');
            sb.Append(Escape(detection.ClipPath));
        }

        sb.AppendLine();
    }

    private static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        bool needsQuotes = value.Contains(',')
            || value.Contains('"')
            || value.Contains('\n')
            || value.Contains('\r');
        if (!needsQuotes)
        {
            return value;
        }

        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }
}
