using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RfiInspector.Logging;

namespace RfiInspector;

/// <summary>
/// Rolling interference chart: audio offset (Hz) vs time.
/// One continuous colored polyline per interferer track, with a legend key.
/// </summary>
public sealed class HistoryTimelineDisplay
{
    /// <summary>Distinct palette; color for a track is stable for that track id.</summary>
    private static readonly (byte r, byte g, byte b)[] TrackPalette =
    {
        (0xE0, 0xC3, 0x5A), // gold
        (0x6F, 0xBF, 0x73), // green
        (0xE8, 0x8A, 0x4A), // orange
        (0x7A, 0xC4, 0xC0), // teal
        (0xD9, 0x6B, 0x5C), // coral
        (0x8A, 0xB4, 0xE0), // steel blue
        (0xC9, 0x9A, 0x6B), // tan
        (0xB8, 0xD4, 0x6A), // lime
        (0xE0, 0x7A, 0x9A), // rose
        (0x9A, 0xAB, 0xA1), // sage
        (0xD4, 0xB8, 0x8A), // sand
        (0x6A, 0xC8, 0xA0), // mint
    };

    private WriteableBitmap? _bitmap;
    private int _width;
    private int _height;
    private double _viewMinHz;
    private double _viewMaxHz = 3000;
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

    public double ViewMinHz => _viewMinHz;

    public double ViewMaxHz => _viewMaxHz;

    /// <summary>0 = oldest history, 1 = live (newest) edge.</summary>
    public double ScrollNorm => _scrollNorm;

    public bool IsFollowingLive => _scrollNorm >= 0.999;

    public IReadOnlyList<TimelineMarker> Markers => _markers;

    /// <summary>Color → interferer key for the visible window (stable per track id).</summary>
    public IReadOnlyList<TimelineLegendItem> Legend => _legend;

    public void SetViewRange(double minHz, double maxHz)
    {
        if (maxHz <= minHz)
        {
            throw new ArgumentOutOfRangeException(nameof(maxHz));
        }

        _viewMinHz = Math.Max(0, minHz);
        _viewMaxHz = maxHz;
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
    /// Rebuilds the visible window: one continuous colored line per track id.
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
        double hzSpan = Math.Max(1.0, _viewMaxHz - _viewMinHz);

        // Collect samples in/near the view, grouped by track.
        var byTrack = new Dictionary<int, List<TimelineSample>>();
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
                if (!byTrack.TryGetValue(det.TrackId, out var list))
                {
                    list = new List<TimelineSample>();
                    byTrack[det.TrackId] = list;
                }

                list.Add(new TimelineSample(evt, det));
            }
        }

        var markers = new List<TimelineMarker>();
        var segments = new List<TimelineSegment>();
        var legend = new List<TimelineLegendItem>();

        foreach (var (trackId, samples) in byTrack.OrderBy(kv => kv.Key))
        {
            samples.Sort((a, b) => a.Event.Utc.CompareTo(b.Event.Utc));
            var color = ColorForTrack(trackId);
            var points = new List<(int x, int y, TimelineSample sample)>(samples.Count);

            foreach (var sample in samples)
            {
                double xNorm = (sample.Event.Utc - _viewFromUtc).TotalSeconds / spanSec;
                int cx = (int)Math.Round(xNorm * (_width - 1));

                double hz = sample.Detection.AudioHz;
                double yNorm = 1.0 - ((hz - _viewMinHz) / hzSpan);
                int cy = (int)Math.Round(yNorm * (_height - 1));

                points.Add((cx, cy, sample));
            }

            // Draw polyline (Bresenham, thickness 2) between consecutive samples.
            for (int i = 1; i < points.Count; i++)
            {
                var (x0, y0, _) = points[i - 1];
                var (x1, y1, _) = points[i];
                // Skip absurd jumps (likely different incarnations sharing an id across sessions).
                if (Math.Abs(x1 - x0) > _width * 2 || Math.Abs(y1 - y0) > _height * 2)
                {
                    continue;
                }

                DrawThickLine(pixels, stride, x0, y0, x1, y1, color, thickness: 2);
                segments.Add(new TimelineSegment(trackId, x0, y0, x1, y1, points[i].sample));
            }

            // Vertex markers for hit-testing and single-point tracks.
            foreach (var (cx, cy, sample) in points)
            {
                if (cx < -4 || cx > _width + 4 || cy < -4 || cy > _height + 4)
                {
                    continue;
                }

                int plotX = Math.Clamp(cx, 0, _width - 1);
                int plotY = Math.Clamp(cy, 0, _height - 1);
                if (sample.Detection.AudioHz < _viewMinHz || sample.Detection.AudioHz > _viewMaxHz)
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
                trackId,
                FormatLegendLabel(latest.Detection),
                color));
        }

        // Legend ordered by latest offset (Hz) so nearby interferers sit near each other.
        legend.Sort((a, b) =>
        {
            var sa = byTrack[a.TrackId][^1].Detection.AudioHz;
            var sb = byTrack[b.TrackId][^1].Detection.AudioHz;
            return sa.CompareTo(sb);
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
                var color = ColorForTrack(seg.TrackId);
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

    /// <summary>Latest marker for a track id in the current render, if any.</summary>
    public TimelineMarker? FindLatestMarker(int trackId)
    {
        TimelineMarker? best = null;
        foreach (var m in _markers)
        {
            if (m.Detection.TrackId != trackId)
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

    public static (byte r, byte g, byte b) ColorForTrack(int trackId)
    {
        int idx = trackId <= 0
            ? 0
            : (trackId - 1) % TrackPalette.Length;
        return TrackPalette[idx];
    }

    public static Color ToWpfColor((byte r, byte g, byte b) rgb) =>
        Color.FromRgb(rgb.r, rgb.g, rgb.b);

    public static string FormatLegendLabel(LogDetection detection)
    {
        ArgumentNullException.ThrowIfNull(detection);
        string cls = FormatClassification(detection.Classification);
        return $"{detection.AudioHz:0} Hz · {cls} · id {detection.TrackId}";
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
        for (int khz = 0; khz <= 3; khz++)
        {
            double hz = khz * 1000.0;
            if (hz < _viewMinHz || hz > _viewMaxHz)
            {
                continue;
            }

            double yNorm = 1.0 - ((hz - _viewMinHz) / Math.Max(1.0, _viewMaxHz - _viewMinHz));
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
        int TrackId,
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
        Color = color ?? HistoryTimelineDisplay.ColorForTrack(detection.TrackId);
    }

    public LogEvent Event { get; }

    public LogDetection Detection { get; }

    public int PixelX { get; }

    public int PixelY { get; }

    public (byte r, byte g, byte b) Color { get; }

    public int TrackId => Detection.TrackId;
}

/// <summary>Legend row: color swatch → interferer label.</summary>
public sealed class TimelineLegendItem
{
    public TimelineLegendItem(int trackId, string label, (byte r, byte g, byte b) color)
    {
        TrackId = trackId;
        Label = label ?? throw new ArgumentNullException(nameof(label));
        Color = color;
        SwatchBrush = new SolidColorBrush(HistoryTimelineDisplay.ToWpfColor(color));
        SwatchBrush.Freeze();
    }

    public int TrackId { get; }

    public string Label { get; }

    public (byte r, byte g, byte b) Color { get; }

    public Brush SwatchBrush { get; }
}
