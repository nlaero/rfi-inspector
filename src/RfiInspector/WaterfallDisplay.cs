using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RfiInspector.Analysis;

namespace RfiInspector;

/// <summary>
/// Scrolling waterfall: newest spectrum row at the top; color encodes dB strength.
/// Active interferers are overlaid as persistent vertical guides (not baked into heat history).
/// </summary>
public sealed class WaterfallDisplay
{
    private WriteableBitmap? _bitmap;
    private byte[]? _heat;
    private byte[]? _composite;
    private int _width;
    private int _height;
    private double _viewMinHz;
    private double _viewMaxHz = StftConfig.DefaultViewMaxHz;
    private IReadOnlyList<InterfererMarker> _markers = Array.Empty<InterfererMarker>();

    public ImageSource? Source => _bitmap;

    public void SetViewRange(double minHz, double maxHz)
    {
        if (maxHz <= minHz)
        {
            throw new ArgumentOutOfRangeException(nameof(maxHz));
        }

        _viewMinHz = Math.Max(0, minHz);
        _viewMaxHz = maxHz;
    }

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
        _heat = new byte[width * height * 4];
        _composite = new byte[width * height * 4];
        _bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
        Clear();
    }

    public void Clear()
    {
        if (_bitmap is null || _heat is null || _composite is null)
        {
            return;
        }

        for (int i = 0; i < _heat.Length; i += 4)
        {
            _heat[i] = 0x10;
            _heat[i + 1] = 0x14;
            _heat[i + 2] = 0x12;
            _heat[i + 3] = 0xFF;
        }

        _markers = Array.Empty<InterfererMarker>();
        CompositeAndFlush();
    }

    /// <summary>
    /// Updates live interferer guides without scrolling the heat map (e.g. after resize).
    /// </summary>
    public void SetActiveMarkers(IReadOnlyList<InterfererMarker>? markers)
    {
        _markers = markers ?? Array.Empty<InterfererMarker>();
        CompositeAndFlush();
    }

    public void Push(SpectrumFrame frame, IReadOnlyList<InterfererMarker>? markers = null)
    {
        if (_bitmap is null || _heat is null || _composite is null || _width < 1 || _height < 1)
        {
            return;
        }

        if (markers is not null)
        {
            _markers = markers;
        }

        int stride = _width * 4;

        // Scroll existing heat rows down by one.
        if (_height > 1)
        {
            Buffer.BlockCopy(_heat, 0, _heat, stride, stride * (_height - 1));
        }

        double viewMin = _viewMinHz;
        double viewMax = Math.Min(_viewMaxHz, frame.NyquistHz);
        float minDb = frame.MinDb;
        float maxDb = frame.MaxDb;
        float dbRange = Math.Max(1f, maxDb - minDb);

        for (int x = 0; x < _width; x++)
        {
            double hz = viewMin + (x / (double)(_width - 1)) * (viewMax - viewMin);
            int bin = frame.HzToBin(hz);
            float db = frame.MagnitudesDb[bin];
            float t = (db - minDb) / dbRange;
            if (t < 0f)
            {
                t = 0f;
            }

            if (t > 1f)
            {
                t = 1f;
            }

            MapHeat(t, out byte r, out byte g, out byte b);
            int i = x * 4;
            _heat[i] = b;
            _heat[i + 1] = g;
            _heat[i + 2] = r;
            _heat[i + 3] = 0xFF;
        }

        CompositeAndFlush();
    }

    private void CompositeAndFlush()
    {
        if (_bitmap is null || _heat is null || _composite is null)
        {
            return;
        }

        Buffer.BlockCopy(_heat, 0, _composite, 0, _heat.Length);
        DrawInterfererGuides(_composite);
        _bitmap.WritePixels(new Int32Rect(0, 0, _width, _height), _composite, _width * 4, 0);
    }

    /// <summary>
    /// Persistent dashed vertical guides + top-row ticks, composited each frame so they
    /// do not scroll into the heat history.
    /// </summary>
    private void DrawInterfererGuides(byte[] pixels)
    {
        if (_markers.Count == 0 || _width < 1 || _height < 1)
        {
            return;
        }

        int stride = _width * 4;
        double viewMin = _viewMinHz;
        double viewMax = _viewMaxHz;
        if (viewMax <= viewMin)
        {
            return;
        }

        double hzSpan = viewMax - viewMin;
        int topTick = Math.Clamp(_height / 16, 3, 8);

        foreach (var marker in _markers)
        {
            if (marker.AudioHz < viewMin || marker.AudioHz > viewMax)
            {
                continue;
            }

            double xNorm = (marker.AudioHz - viewMin) / hzSpan;
            int x = (int)Math.Round(xNorm * (_width - 1));
            x = Math.Clamp(x, 0, _width - 1);

            var (r, g, b) = TrackColorPalette.ColorForSource(marker.SourceKey);

            // Full-height dashed guide (every 4th row) — readable without washing out heat.
            for (int y = topTick; y < _height; y += 4)
            {
                BlendPixel(pixels, stride, x, y, r, g, b, alpha: 150);
            }

            // Solid tick on the newest (top) rows so the live offset is obvious.
            for (int y = 0; y < topTick; y++)
            {
                SetPixel(pixels, stride, x, y, r, g, b);
                if (x > 0)
                {
                    BlendPixel(pixels, stride, x - 1, y, r, g, b, alpha: 110);
                }

                if (x + 1 < _width)
                {
                    BlendPixel(pixels, stride, x + 1, y, r, g, b, alpha: 110);
                }
            }
        }
    }

    private static void SetPixel(byte[] pixels, int stride, int x, int y, byte r, byte g, byte b)
    {
        int i = y * stride + x * 4;
        pixels[i] = b;
        pixels[i + 1] = g;
        pixels[i + 2] = r;
        pixels[i + 3] = 0xFF;
    }

    private static void BlendPixel(byte[] pixels, int stride, int x, int y, byte r, byte g, byte b, byte alpha)
    {
        int i = y * stride + x * 4;
        int inv = 255 - alpha;
        pixels[i] = (byte)((pixels[i] * inv + b * alpha) / 255);
        pixels[i + 1] = (byte)((pixels[i + 1] * inv + g * alpha) / 255);
        pixels[i + 2] = (byte)((pixels[i + 2] * inv + r * alpha) / 255);
        pixels[i + 3] = 0xFF;
    }

    /// <summary>
    /// Dark-green → lime → yellow heat map (matches the app accent without purple/glow clichés).
    /// </summary>
    private static void MapHeat(float t, out byte r, out byte g, out byte b)
    {
        if (t < 0.33f)
        {
            float u = t / 0.33f;
            r = (byte)(0x12 + u * (0x2A - 0x12));
            g = (byte)(0x18 + u * (0x6A - 0x18));
            b = (byte)(0x14 + u * (0x30 - 0x14));
            return;
        }

        if (t < 0.66f)
        {
            float u = (t - 0.33f) / 0.33f;
            r = (byte)(0x2A + u * (0x6F - 0x2A));
            g = (byte)(0x6A + u * (0xBF - 0x6A));
            b = (byte)(0x30 + u * (0x73 - 0x30));
            return;
        }

        {
            float u = (t - 0.66f) / 0.34f;
            r = (byte)(0x6F + u * (0xE0 - 0x6F));
            g = (byte)(0xBF + u * (0xC3 - 0xBF));
            b = (byte)(0x73 + u * (0x5A - 0x73));
        }
    }
}
