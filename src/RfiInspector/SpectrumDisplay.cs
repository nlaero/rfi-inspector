using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RfiInspector.Analysis;

namespace RfiInspector;

/// <summary>
/// Live spectrum (frequency vs dB) rendered into a WriteableBitmap.
/// Active interferers are marked with light vertical guides in track colors.
/// </summary>
public sealed class SpectrumDisplay
{
    private WriteableBitmap? _bitmap;
    private int _width;
    private int _height;
    private double _viewMinHz;
    private double _viewMaxHz = StftConfig.DefaultViewMaxHz;

    public ImageSource? Source => _bitmap;

    public double ViewMinHz => _viewMinHz;

    public double ViewMaxHz => _viewMaxHz;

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
        _bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
        Clear();
    }

    public void Clear()
    {
        if (_bitmap is null)
        {
            return;
        }

        int stride = _width * 4;
        var pixels = new byte[stride * _height];
        // Dark panel background
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 0x1B;     // B
            pixels[i + 1] = 0x20; // G
            pixels[i + 2] = 0x15; // R
            pixels[i + 3] = 0xFF;
        }

        _bitmap.WritePixels(new Int32Rect(0, 0, _width, _height), pixels, stride, 0);
    }

    public void Render(SpectrumFrame frame, IReadOnlyList<InterfererMarker>? markers = null)
    {
        if (_bitmap is null || _width < 1 || _height < 1)
        {
            return;
        }

        int stride = _width * 4;
        var pixels = new byte[stride * _height];

        // Background
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 0x1B;
            pixels[i + 1] = 0x20;
            pixels[i + 2] = 0x15;
            pixels[i + 3] = 0xFF;
        }

        double viewMin = _viewMinHz;
        double viewMax = Math.Min(_viewMaxHz, frame.NyquistHz);
        if (viewMax <= viewMin)
        {
            _bitmap.WritePixels(new Int32Rect(0, 0, _width, _height), pixels, stride, 0);
            return;
        }

        float minDb = frame.MinDb;
        float maxDb = frame.MaxDb;
        float dbRange = Math.Max(1f, maxDb - minDb);

        int prevX = 0;
        int prevY = _height - 1;
        bool hasPrev = false;

        int startBin = frame.HzToBin(viewMin);
        int endBin = frame.HzToBin(viewMax);
        if (endBin <= startBin)
        {
            endBin = Math.Min(frame.BinCount - 1, startBin + 1);
        }

        for (int bin = startBin; bin <= endBin; bin++)
        {
            double hz = frame.BinToHz(bin);
            double xNorm = (hz - viewMin) / (viewMax - viewMin);
            int x = (int)Math.Round(xNorm * (_width - 1));
            if (x < 0)
            {
                x = 0;
            }

            if (x >= _width)
            {
                x = _width - 1;
            }

            float db = frame.MagnitudesDb[bin];
            float yNorm = (db - minDb) / dbRange;
            if (yNorm < 0f)
            {
                yNorm = 0f;
            }

            if (yNorm > 1f)
            {
                yNorm = 1f;
            }

            int y = (_height - 1) - (int)Math.Round(yNorm * (_height - 1));

            if (hasPrev)
            {
                DrawLine(pixels, stride, prevX, prevY, x, y, r: 0x6F, g: 0xBF, b: 0x73);
            }

            prevX = x;
            prevY = y;
            hasPrev = true;
        }

        // Baseline at bottom
        for (int x = 0; x < _width; x++)
        {
            SetPixel(pixels, stride, x, _height - 1, 0x3A, 0x4A, 0x42);
        }

        DrawInterfererMarkers(pixels, stride, markers, viewMin, viewMax);

        _bitmap.WritePixels(new Int32Rect(0, 0, _width, _height), pixels, stride, 0);
    }

    /// <summary>
    /// Light dashed vertical guides + solid end ticks so markers stay readable without covering the plot.
    /// </summary>
    private void DrawInterfererMarkers(
        byte[] pixels,
        int stride,
        IReadOnlyList<InterfererMarker>? markers,
        double viewMin,
        double viewMax)
    {
        if (markers is null || markers.Count == 0 || viewMax <= viewMin)
        {
            return;
        }

        double hzSpan = viewMax - viewMin;
        int tickLen = Math.Clamp(_height / 12, 6, 14);

        foreach (var marker in markers)
        {
            if (marker.AudioHz < viewMin || marker.AudioHz > viewMax)
            {
                continue;
            }

            double xNorm = (marker.AudioHz - viewMin) / hzSpan;
            int x = (int)Math.Round(xNorm * (_width - 1));
            x = Math.Clamp(x, 0, _width - 1);

            var (r, g, b) = TrackColorPalette.ColorForSource(marker.SourceKey);

            // Dashed guide (every 3rd pixel) keeps the spectrum curve visible underneath.
            for (int y = tickLen; y < _height - tickLen; y += 3)
            {
                BlendPixel(pixels, stride, x, y, r, g, b, alpha: 160);
            }

            // Solid ticks at top and bottom for at-a-glance offset identification.
            for (int y = 0; y < tickLen; y++)
            {
                SetPixel(pixels, stride, x, y, r, g, b);
                if (x > 0)
                {
                    BlendPixel(pixels, stride, x - 1, y, r, g, b, alpha: 120);
                }

                if (x + 1 < _width)
                {
                    BlendPixel(pixels, stride, x + 1, y, r, g, b, alpha: 120);
                }
            }

            for (int y = _height - tickLen; y < _height; y++)
            {
                SetPixel(pixels, stride, x, y, r, g, b);
                if (x > 0)
                {
                    BlendPixel(pixels, stride, x - 1, y, r, g, b, alpha: 120);
                }

                if (x + 1 < _width)
                {
                    BlendPixel(pixels, stride, x + 1, y, r, g, b, alpha: 120);
                }
            }
        }
    }

    private static void DrawLine(byte[] pixels, int stride, int x0, int y0, int x1, int y1, byte r, byte g, byte b)
    {
        int dx = Math.Abs(x1 - x0);
        int dy = Math.Abs(y1 - y0);
        int sx = x0 < x1 ? 1 : -1;
        int sy = y0 < y1 ? 1 : -1;
        int err = dx - dy;
        int x = x0;
        int y = y0;
        int width = stride / 4;
        int height = pixels.Length / stride;

        while (true)
        {
            if ((uint)x < (uint)width && (uint)y < (uint)height)
            {
                SetPixel(pixels, stride, x, y, r, g, b);
            }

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
}
