using System.Windows.Media;

namespace RfiInspector;

/// <summary>
/// Stable per-track colors shared by the history chart, spectrum, waterfall, and legend.
/// </summary>
public static class TrackColorPalette
{
    /// <summary>Distinct palette; color for a track is stable for that track id.</summary>
    private static readonly (byte r, byte g, byte b)[] Colors =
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

    public static int PaletteLength => Colors.Length;

    public static (byte r, byte g, byte b) ColorForTrack(int trackId)
    {
        int idx = trackId <= 0
            ? 0
            : (trackId - 1) % Colors.Length;
        return Colors[idx];
    }

    public static Color ToWpfColor((byte r, byte g, byte b) rgb) =>
        Color.FromRgb(rgb.r, rgb.g, rgb.b);
}

/// <summary>Live interferer to mark on spectrum / waterfall at an audio offset.</summary>
public readonly record struct InterfererMarker(int TrackId, double AudioHz);
