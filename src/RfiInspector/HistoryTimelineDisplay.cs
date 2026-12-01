using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RfiInspector.Logging;

namespace RfiInspector;

/// <summary>
/// Rolling interference chart: SNR (dB) vs time.
/// One continuous colored polyline per durable source, with a legend key.
/// </summary>
public sealed class HistoryTimelineDisplay
{
    /// <summary>Default SNR axis floor (dB).</summary>
    public const double DefaultMinSnrDb = 0.0;

    /// <summary>Default SNR axis ceiling (dB).</summary>
    public const double DefaultMaxSnrDb = 40.0;

    private WriteableBitmap? _bitmap;
    private int _width;
    private int _height;
    private double _viewMinSnrDb = DefaultMinSnrDb;
    private double _viewMaxSnrDb = DefaultMaxSnrDb;
    private DateTimeOffset _historyFromUtc = DateTimeOffset.UtcNow.AddHours(-1);
    private DateTimeOffset _historyToUtc = DateTimeOffset.UtcNow;
    private DateTimeOffset _viewFromUtc = DateTimeOffset.UtcNow.AddMinutes(-15);
    private DateTimeOffset _viewToUtc = DateTimeOffset.UtcNow;
    private TimeSpan _visibleSpan = TimeSpan.FromMinutes(15);
    private double _scrollNorm = 1.0; // 1 = live edge
    private IReadOnlyList<TimelineMarker> _markers = Array.Empty<TimelineMarker>();
    private IReadOnlyList<TimelineLegendItem> _legend = Array.Empty<TimelineLegendItem>();
    private IReadOnlyList<TimelineSegment> _segments = Array.Empty<TimelineSegment>();

    public ImageSource? Source => _bitmap;

    public DateTimeOffset ViewFromUtc => _viewFromUtc;

    public DateTimeOffset ViewToUtc => _viewToUtc;

    public DateTimeOffset HistoryFromUtc => _historyFromUtc;

    public DateTimeOffset HistoryToUtc => _historyToUtc;

    public double ViewMinSnrDb => _viewMinSnrDb;

    public double ViewMaxSnrDb => _viewMaxSnrDb;

    /// <summary>0 = oldest history, 1 = live (newest) edge.</summary>
    public double ScrollNorm => _scrollNorm;

    public bool IsFollowingLive => _scrollNorm >= 0.999;

    public IReadOnlyList<TimelineMarker> Markers => _markers;

    /// <summary>Color → interferer key for the visible window (stable per track id).</summary>
    public IReadOnlyList<TimelineLegendItem> Legend => _legend;

    /// <summary>Sets the visible SNR (dB) range. Stronger SNR plots higher.</summary>
    public void SetSnrViewRange(double minSnrDb, double maxSnrDb)
    {
        if (maxSnrDb <= minSnrDb)
        {
            throw new ArgumentOutOfRangeException(nameof(maxSnrDb));
        }

        _viewMinSnrDb = minSnrDb;
        _viewMaxSnrDb = maxSnrDb;
    }

    /// <summary>
    /// Sets the full history span available for scrollback and the visible window length.
    /// </summary>
    public void SetHistorySpan(DateTimeOffset historyFromUtc, DateTimeOffset historyToUtc, TimeSpan visibleSpan)
    {
        if (historyToUtc < historyFromUtc)
        {
            (historyFromUtc, historyToUtc) = (historyToUtc, historyFromUtc);
        }

        if (historyToUtc == historyFromUtc)
        {
            historyToUtc = historyFromUtc.AddMinutes(1);
        }

        if (visibleSpan < TimeSpan.FromSeconds(30))
        {
            visibleSpan = TimeSpan.FromSeconds(30);
        }

        _historyFromUtc = historyFromUtc;
        _historyToUtc = historyToUtc;
        _visibleSpan = visibleSpan;
        ApplyScrollToView();
    }

    /// <summary>Pans the visible window. 0 = oldest, 1 = live edge.</summary>
    public void SetScrollNorm(double scrollNorm)
    {
        _scrollNorm = Math.Clamp(scrollNorm, 0.0, 1.0);
        ApplyScrollToView();
    }

    public void FollowLive() => SetScrollNorm(1.0);

    public void EnsureSize(int width, int height)
    {
        width = Math.Max(8, width);
        height = Math.Max(8, height);
        if (_bitmap is not null && _width == width && _height == height)
        {
            return;
        }

        _width = width;
        _height = height;
        _bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
        Clear();
    }

    public void Clear()
    {
        _markers = Array.Empty<TimelineMarker>();
        _legend = Array.Empty<TimelineLegendItem>();
        _segments = Array.Empty<TimelineSegment>();
        if (_bitmap is null)
        {
            return;
        }

        int stride = _width * 4;
        var pixels = new byte[stride * _height];
        FillBackground(pixels);
        DrawGrid(pixels, stride);
        _bitmap.WritePixels(new Int32Rect(0, 0, _width, _height), pixels, stride, 0);
    }

    /// <summary>
    /// Rebuilds the visible window: one continuous colored SNR line per track id.
    /// </summary>
    public void Render(IReadOnlyList<LogEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (_bitmap is null || _width < 1 || _height < 1)
        {
            return;
        }

        ApplyScrollToView();

        int stride = _width * 4;
        var pixels = new byte[stride * _height];
        FillBackground(pixels);
        DrawGrid(pixels, stride);

        double spanSec = Math.Max(1.0, (_viewToUtc - _viewFromUtc).TotalSeconds);
        double snrSpan = Math.Max(1.0, _viewMaxSnrDb - _viewMinSnrDb);

        // Collect samples in/near the view, grouped by track.
        var bySource = new Dictionary<int, List<TimelineSample>>();
        foreach (var evt in events)
        {
            if (evt.Detections is null || evt.Detections.Count == 0)
            {
                continue;
            }

            // Keep a small margin so lines entering/leaving the window stay continuous.
            if (evt.Utc < _viewFromUtc.AddSeconds(-spanSec * 0.05)
                || evt.Utc > _viewToUtc.AddSeconds(spanSec * 0.05))
            {
                continue;
            }

            foreach (var det in evt.Detections)
            {
                int key = det.IdentityKey;
                if (!bySource.TryGetValue(key, out var list))
                {
                    list = new List<TimelineSample>();
                    bySource[key] = list;
                }

                list.Add(new TimelineSample(evt, det));
            }
        }

        var markers = new List<TimelineMarker>();
        var segments = new List<TimelineSegment>();
        var legend = new List<TimelineLegendItem>();

        foreach (var (sourceKey, samples) in bySource.OrderBy(kv => kv.Key))
        {
            samples.Sort((a, b) => a.Event.Utc.CompareTo(b.Event.Utc));
            var color = ColorForSource(sourceKey);
            var points = new List<(int x, int y, TimelineSample sample)>(samples.Count);

            foreach (var sample in samples)
            {
                double xNorm = (sample.Event.Utc - _viewFromUtc).TotalSeconds / spanSec;
                int cx = (int)Math.Round(xNorm * (_width - 1));

                double snr = sample.Detection.SnrDb;
                // Stronger SNR → higher on the chart (smaller pixel Y).
                double yNorm = 1.0 - ((snr - _viewMinSnrDb) / snrSpan);
                int cy = (int)Math.Round(yNorm * (_height - 1));

                points.Add((cx, cy, sample));
            }

            // Draw polyline (Bresenham, thickness 2) between consecutive samples.
            for (int i = 1; i < points.Count; i++)
            {
                var (x0, y0, _) = points[i - 1];
                var (x1, y1, _) = points[i];
                // Skip absurd jumps (gaps / clock skew).
                if (Math.Abs(x1 - x0) > _width * 2 || Math.Abs(y1 - y0) > _height * 2)
                {
                    continue;
                }

                DrawThickLine(pixels, stride, x0, y0, x1, y1, color, thickness: 2);
                segments.Add(new TimelineSegment(sourceKey, x0, y0, x1, y1, points[i].sample));
            }

            // Vertex markers for hit-testing and single-point sources.
            foreach (var (cx, cy, sample) in points)
            {
                if (cx < -4 || cx > _width + 4 || cy < -4 || cy > _height + 4)
                {
                    continue;
                }

                int plotX = Math.Clamp(cx, 0, _width - 1);
                int plotY = Math.Clamp(cy, 0, _height - 1);
                if (sample.Detection.SnrDb < _viewMinSnrDb || sample.Detection.SnrDb > _viewMaxSnrDb)
                {
                    continue;
                }

                if (sample.Event.Utc < _viewFromUtc || sample.Event.Utc > _viewToUtc)
                {
                    continue;
                }

                byte intensity = SnrToIntensity(sample.Detection.SnrDb);
                int radius = points.Count == 1
                    ? (sample.Detection.SnrDb >= 20 ? 4 : 3)
                    : 2;
                PlotMarker(pixels, stride, plotX, plotY, radius, intensity, color);
                markers.Add(new TimelineMarker(sample.Event, sample.Detection, plotX, plotY, color));
            }

            var latest = samples[^1];
            legend.Add(new TimelineLegendItem(
                sourceKey,
                FormatLegendLabel(latest.Detection),
                color));
        }

        // Legend ordered by latest SNR (stronger first) so loud interferers sit at the top.
        legend.Sort((a, b) =>
        {
            var sa = bySource[a.SourceKey][^1].Detection.SnrDb;
            var sb = bySource[b.SourceKey][^1].Detection.SnrDb;
            return sb.CompareTo(sa);
        });

        _markers = markers;
        _segments = segments;
        _legend = legend;
        _bitmap.WritePixels(new Int32Rect(0, 0, _width, _height), pixels, stride, 0);
    }

    /// <summary>
    /// Hit-test a click against line segments (preferred) or vertex markers.
    /// </summary>
    public TimelineMarker? HitTest(double x, double y, double maxDistancePx = 12)
    {
        TimelineMarker? bestMarker = null;
        double bestDist = maxDistancePx;

        foreach (var seg in _segments)
        {
            double d = DistanceToSegment(x, y, seg.X0, seg.Y0, seg.X1, seg.Y1);
            if (d <= bestDist)
            {
                bestDist = d;
                // Prefer the sample closer in X to the click.
                double midX = (seg.X0 + seg.X1) / 2.0;
                var color = ColorForSource(seg.SourceKey);
                bestMarker = new TimelineMarker(
                    seg.Sample.Event,
                    seg.Sample.Detection,
                    (int)Math.Round(midX),
                    (int)Math.Round((seg.Y0 + seg.Y1) / 2.0),
                    color);
            }
        }

        foreach (var m in _markers)
        {
            double dx = m.PixelX - x;
            double dy = m.PixelY - y;
            double d = Math.Sqrt(dx * dx + dy * dy);
            if (d <= bestDist)
            {
                bestDist = d;
                bestMarker = m;
            }
        }

        return bestMarker;
    }

    /// <summary>Latest marker for a durable source key in the current render, if any.</summary>
    public TimelineMarker? FindLatestMarker(int sourceKey)
    {
        TimelineMarker? best = null;
        foreach (var m in _markers)
        {
            if (m.SourceKey != sourceKey)
            {
                continue;
            }

            if (best is null || m.Event.Utc >= best.Event.Utc)
            {
                best = m;
            }
        }

        return best;
    }

    public static (byte r, byte g, byte b) ColorForSource(int sourceKey) =>
        TrackColorPalette.ColorForSource(sourceKey);

    /// <summary>Legacy alias for <see cref="ColorForSource"/>.</summary>
    public static (byte r, byte g, byte b) ColorForTrack(int trackId) => ColorForSource(trackId);

    public static Color ToWpfColor((byte r, byte g, byte b) rgb) =>
        TrackColorPalette.ToWpfColor(rgb);

    /// <summary>
    /// Legend label prefers operator name, then offset/class/source key; plotted Y is SNR.
    /// </summary>
    public static string FormatLegendLabel(LogDetection detection)
    {
        ArgumentNullException.ThrowIfNull(detection);
        string cls = FormatClassification(detection.Classification);
        int key = detection.IdentityKey;
        if (!string.IsNullOrWhiteSpace(detection.UserLabel))
        {
            return $"{detection.UserLabel} · {detection.AudioHz:0} Hz · {cls}";
        }

        return $"{detection.AudioHz:0} Hz · {cls} · src {key}";
    }

    public static string FormatClassification(string classification) =>
        classification switch
        {
            "SteadyCarrier" => "Steady Carrier",
            "PowerLineBuzz" => "Power-line / Buzz",
            "BroadbandNoise" => "Broadband Noise",
            "ImpulseSpike" => "Impulse / Spike",
            "Ft8Ft4" => "FT8/FT4",
            "Cw" => "CW",
            "SsbVoice" => "SSB Voice",
            _ => string.IsNullOrWhiteSpace(classification) ? "Unknown" : classification,
        };

    private void ApplyScrollToView()
    {
        TimeSpan full = _historyToUtc - _historyFromUtc;
        TimeSpan visible = _visibleSpan;
        if (visible > full)
        {
            visible = full;
        }

        double travelSec = Math.Max(0.0, (full - visible).TotalSeconds);
        double offsetSec = travelSec * _scrollNorm;
        _viewFromUtc = _historyFromUtc.AddSeconds(offsetSec);
        _viewToUtc = _viewFromUtc + visible;
        if (_viewToUtc > _historyToUtc)
        {
            _viewToUtc = _historyToUtc;
            _viewFromUtc = _viewToUtc - visible;
            if (_viewFromUtc < _historyFromUtc)
            {
                _viewFromUtc = _historyFromUtc;
            }
        }
    }

    private void FillBackground(byte[] pixels)
    {
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 0x1B;
            pixels[i + 1] = 0x20;
            pixels[i + 2] = 0x15;
            pixels[i + 3] = 0xFF;
        }
    }

    private void DrawGrid(byte[] pixels, int stride)
    {
        // Horizontal SNR grid every 10 dB within the view range.
        double snrSpan = Math.Max(1.0, _viewMaxSnrDb - _viewMinSnrDb);
        double start = Math.Ceiling(_viewMinSnrDb / 10.0) * 10.0;
        for (double snr = start; snr <= _viewMaxSnrDb + 0.001; snr += 10.0)
        {
            double yNorm = 1.0 - ((snr - _viewMinSnrDb) / snrSpan);
            int y = (int)Math.Round(yNorm * (_height - 1));
            y = Math.Clamp(y, 0, _height - 1);
            for (int x = 0; x < _width; x++)
            {
                int i = y * stride + x * 4;
                pixels[i] = 0x2A;
                pixels[i + 1] = 0x3A;
                pixels[i + 2] = 0x32;
            }
        }

        for (int t = 1; t < 4; t++)
        {
            int x = (int)Math.Round(t / 4.0 * (_width - 1));
            for (int y = 0; y < _height; y++)
            {
                int i = y * stride + x * 4;
                pixels[i] = 0x28;
                pixels[i + 1] = 0x36;
                pixels[i + 2] = 0x30;
            }
        }
    }

    private void DrawThickLine(
        byte[] pixels,
        int stride,
        int x0,
        int y0,
        int x1,
        int y1,
        (byte r, byte g, byte b) color,
        int thickness)
    {
        // Clip trivial fully-offscreen segments.
        if ((x0 < -thickness && x1 < -thickness)
            || (x0 >= _width + thickness && x1 >= _width + thickness)
            || (y0 < -thickness && y1 < -thickness)
            || (y0 >= _height + thickness && y1 >= _height + thickness))
        {
            return;
        }

        int dx = Math.Abs(x1 - x0);
        int dy = Math.Abs(y1 - y0);
        int sx = x0 < x1 ? 1 : -1;
        int sy = y0 < y1 ? 1 : -1;
        int err = dx - dy;
        int x = x0;
        int y = y0;
        int radius = Math.Max(1, thickness);

        while (true)
        {
            PlotMarker(pixels, stride, x, y, radius, 255, color);
            if (x == x1 && y == y1)
            {
                break;
            }

            int e2 = 2 * err;
            if (e2 > -dy)
            {
                err -= dy;
                x += sx;
            }

            if (e2 < dx)
            {
                err += dx;
                y += sy;
            }
        }
    }

    private void PlotMarker(
        byte[] pixels,
        int stride,
        int cx,
        int cy,
        int radius,
        byte intensity,
        (byte r, byte g, byte b) hue)
    {
        for (int dy = -radius; dy <= radius; dy++)
        {
            for (int dx = -radius; dx <= radius; dx++)
            {
                if (dx * dx + dy * dy > radius * radius)
                {
                    continue;
                }

                int x = cx + dx;
                int y = cy + dy;
                if ((uint)x >= (uint)_width || (uint)y >= (uint)_height)
                {
                    continue;
                }

                int i = y * stride + x * 4;
                byte b = (byte)Math.Min(255, (hue.b * intensity) / 255);
                byte g = (byte)Math.Min(255, (hue.g * intensity) / 255);
                byte r = (byte)Math.Min(255, (hue.r * intensity) / 255);
                pixels[i] = b;
                pixels[i + 1] = g;
                pixels[i + 2] = r;
                pixels[i + 3] = 0xFF;
            }
        }
    }

    private static byte SnrToIntensity(float snrDb)
    {
        double t = (snrDb - 6.0) / 24.0;
        t = Math.Clamp(t, 0.0, 1.0);
        return (byte)(120 + (int)Math.Round(t * 135));
    }

    private static double DistanceToSegment(double px, double py, double x0, double y0, double x1, double y1)
    {
        double dx = x1 - x0;
        double dy = y1 - y0;
        if (dx == 0 && dy == 0)
        {
            dx = px - x0;
            dy = py - y0;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        double t = ((px - x0) * dx + (py - y0) * dy) / (dx * dx + dy * dy);
        t = Math.Clamp(t, 0.0, 1.0);
        double qx = x0 + t * dx;
        double qy = y0 + t * dy;
        double ex = px - qx;
        double ey = py - qy;
        return Math.Sqrt(ex * ex + ey * ey);
    }

    private readonly record struct TimelineSample(LogEvent Event, LogDetection Detection);

    private readonly record struct TimelineSegment(
        int SourceKey,
        int X0,
        int Y0,
        int X1,
        int Y1,
        TimelineSample Sample);
}

/// <summary>One plotted detection vertex on the history timeline.</summary>
public sealed class TimelineMarker
{
    public TimelineMarker(
        LogEvent evt,
        LogDetection detection,
        int pixelX,
        int pixelY,
        (byte r, byte g, byte b)? color = null)
    {
        Event = evt ?? throw new ArgumentNullException(nameof(evt));
        Detection = detection ?? throw new ArgumentNullException(nameof(detection));
        PixelX = pixelX;
        PixelY = pixelY;
        Color = color ?? HistoryTimelineDisplay.ColorForSource(detection.IdentityKey);
    }

    public LogEvent Event { get; }

    public LogDetection Detection { get; }

    public int PixelX { get; }

    public int PixelY { get; }

    public (byte r, byte g, byte b) Color { get; }

    public int SourceKey => Detection.IdentityKey;

    /// <summary>Legacy alias — prefer <see cref="SourceKey"/>.</summary>
    public int TrackId => SourceKey;
}

/// <summary>Legend row: color swatch → interferer / source label.</summary>
public sealed class TimelineLegendItem
{
    public TimelineLegendItem(int sourceKey, string label, (byte r, byte g, byte b) color)
    {
        SourceKey = sourceKey;
        Label = label ?? throw new ArgumentNullException(nameof(label));
        Color = color;
        SwatchBrush = new SolidColorBrush(HistoryTimelineDisplay.ToWpfColor(color));
        SwatchBrush.Freeze();
    }

    public int SourceKey { get; }

    /// <summary>Legacy alias — prefer <see cref="SourceKey"/>.</summary>
    public int TrackId => SourceKey;

    public string Label { get; }

    public (byte r, byte g, byte b) Color { get; }

    public Brush SwatchBrush { get; }
}
