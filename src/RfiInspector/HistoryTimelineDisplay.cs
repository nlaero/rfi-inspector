using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RfiInspector.Logging;

namespace RfiInspector;

/// <summary>
/// Rolling interference chart: audio offset (Hz) vs time, with scrollback over stored history.
/// Continuously plotted markers; clickable for detail/clip.
/// </summary>
public sealed class HistoryTimelineDisplay
{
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
    /// Rebuilds the visible window from logged events (one marker per detection).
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
        var markers = new List<TimelineMarker>();

        foreach (var evt in events)
        {
            if (evt.Utc < _viewFromUtc || evt.Utc > _viewToUtc)
            {
                continue;
            }

            if (evt.Detections is null || evt.Detections.Count == 0)
            {
                continue;
            }

            double xNorm = (evt.Utc - _viewFromUtc).TotalSeconds / spanSec;
            int cx = (int)Math.Round(xNorm * (_width - 1));
            cx = Math.Clamp(cx, 0, _width - 1);

            foreach (var det in evt.Detections)
            {
                if (det.AudioHz < _viewMinHz || det.AudioHz > _viewMaxHz)
                {
                    continue;
                }

                double yNorm = 1.0 - ((det.AudioHz - _viewMinHz) / hzSpan);
                int cy = (int)Math.Round(yNorm * (_height - 1));
                cy = Math.Clamp(cy, 0, _height - 1);

                byte intensity = SnrToIntensity(det.SnrDb);
                int radius = det.SnrDb >= 20 ? 4 : det.SnrDb >= 12 ? 3 : 2;
                PlotMarker(pixels, stride, cx, cy, radius, intensity, ClassificationHue(det.Classification));

                markers.Add(new TimelineMarker(evt, det, cx, cy));
            }
        }

        _markers = markers;
        _bitmap.WritePixels(new Int32Rect(0, 0, _width, _height), pixels, stride, 0);
    }

    public TimelineMarker? HitTest(double x, double y, double maxDistancePx = 12)
    {
        if (_markers.Count == 0)
        {
            return null;
        }

        TimelineMarker? best = null;
        double bestDist = maxDistancePx;
        foreach (var m in _markers)
        {
            double dx = m.PixelX - x;
            double dy = m.PixelY - y;
            double d = Math.Sqrt(dx * dx + dy * dy);
            if (d <= bestDist)
            {
                bestDist = d;
                best = m;
            }
        }

        return best;
    }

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

    private static (byte r, byte g, byte b) ClassificationHue(string classification) =>
        classification switch
        {
            "SteadyCarrier" => (0xE0, 0xC3, 0x5A),
            "PowerLineBuzz" => (0xD9, 0x6B, 0x5C),
            "BroadbandNoise" => (0xC0, 0x7A, 0xD0),
            "ImpulseSpike" => (0xE8, 0x8A, 0x4A),
            "Ft8Ft4" => (0x6F, 0xBF, 0x73),
            "Cw" => (0x7A, 0xC4, 0xC0),
            "SsbVoice" => (0x8A, 0xB4, 0xE0),
            _ => (0x9A, 0xAB, 0xA1),
        };
}

/// <summary>One plotted detection on the history timeline.</summary>
public sealed class TimelineMarker
{
    public TimelineMarker(LogEvent evt, LogDetection detection, int pixelX, int pixelY)
    {
        Event = evt ?? throw new ArgumentNullException(nameof(evt));
        Detection = detection ?? throw new ArgumentNullException(nameof(detection));
        PixelX = pixelX;
        PixelY = pixelY;
    }

    public LogEvent Event { get; }

    public LogDetection Detection { get; }

    public int PixelX { get; }

    public int PixelY { get; }
}
