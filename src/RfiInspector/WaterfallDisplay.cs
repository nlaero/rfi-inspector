using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RfiInspector.Analysis;

namespace RfiInspector;

/// <summary>
/// Scrolling waterfall: newest spectrum row at the top; color encodes dB strength.
/// </summary>
public sealed class WaterfallDisplay
{
    private WriteableBitmap? _bitmap;
    private byte[]? _pixels;
    private int _width;
    private int _height;
    private double _viewMinHz;
    private double _viewMaxHz = StftConfig.DefaultViewMaxHz;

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
        _pixels = new byte[width * height * 4];
        _bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
        Clear();
    }

    public void Clear()
    {
        if (_bitmap is null || _pixels is null)
        {
            return;
        }

        for (int i = 0; i < _pixels.Length; i += 4)
        {
            _pixels[i] = 0x10;
            _pixels[i + 1] = 0x14;
            _pixels[i + 2] = 0x12;
            _pixels[i + 3] = 0xFF;
        }

        Flush();
    }

    public void Push(SpectrumFrame frame)
    {
        if (_bitmap is null || _pixels is null || _width < 1 || _height < 1)
        {
            return;
        }

        int stride = _width * 4;

        // Scroll existing rows down by one.
        if (_height > 1)
        {
            Buffer.BlockCopy(_pixels, 0, _pixels, stride, stride * (_height - 1));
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
            _pixels[i] = b;
            _pixels[i + 1] = g;
            _pixels[i + 2] = r;
            _pixels[i + 3] = 0xFF;
        }

        Flush();
    }

    private void Flush()
    {
        if (_bitmap is null || _pixels is null)
        {
            return;
        }

        _bitmap.WritePixels(new Int32Rect(0, 0, _width, _height), _pixels, _width * 4, 0);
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
