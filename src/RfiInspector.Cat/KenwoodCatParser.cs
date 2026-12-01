using System.Globalization;
using System.Text.RegularExpressions;

namespace RfiInspector.Cat;

/// <summary>
/// Parses Kenwood-style CAT replies commonly echoed by HRD 3rd-party serial.
/// </summary>
public static partial class KenwoodCatParser
{
    /// <summary>
    /// Tries to extract frequency (Hz) and optionally mode from a serial chunk.
    /// Recognizes <c>FAxxxxxxxxxxx;</c>, <c>FBxxxxxxxxxxx;</c>, and <c>IF...</c> status.
    /// </summary>
    public static bool TryParse(string? chunk, out long frequencyHz, out string? mode)
    {
        frequencyHz = 0;
        mode = null;
        if (string.IsNullOrWhiteSpace(chunk))
        {
            return false;
        }

        // Prefer the most recent FA/FB in the buffer.
        var faMatches = FaFbRegex().Matches(chunk);
        if (faMatches.Count > 0)
        {
            var last = faMatches[^1];
            if (long.TryParse(last.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long hz)
                && hz > 0)
            {
                frequencyHz = hz;
                return true;
            }
        }

        var ifMatches = IfRegex().Matches(chunk);
        if (ifMatches.Count > 0)
        {
            var last = ifMatches[^1];
            string body = last.Groups[1].Value;
            // Kenwood IF: freq is first 11 digits.
            if (body.Length >= 11
                && long.TryParse(body.AsSpan(0, 11), NumberStyles.Integer, CultureInfo.InvariantCulture, out long hz)
                && hz > 0)
            {
                frequencyHz = hz;
                // Mode nibble is commonly at offset 29 (0-based) in classic TS-2000 IF (37 chars).
                if (body.Length > 29)
                {
                    mode = MapKenwoodMode(body[29]);
                }

                return true;
            }
        }

        // Bare 11-digit frequency some HRD builds emit.
        var bare = BareFreqRegex().Match(chunk);
        if (bare.Success
            && long.TryParse(bare.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long bareHz)
            && bareHz > 0)
        {
            frequencyHz = bareHz;
            return true;
        }

        return false;
    }

    public static string MapKenwoodMode(char code) => code switch
    {
        '1' => RadioMode.Lsb,
        '2' => RadioMode.Usb,
        '3' => RadioMode.Cw,
        '4' => RadioMode.Fm,
        '5' => RadioMode.Am,
        '6' or '7' or '9' => RadioMode.Dig,
        '8' => RadioMode.Fm,
        _ => RadioMode.Unknown,
    };

    [GeneratedRegex(@"F[AB](\d{11});", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FaFbRegex();

    [GeneratedRegex(@"IF(\d{11,});", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IfRegex();

    [GeneratedRegex(@"(?<!\d)(\d{11})(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex BareFreqRegex();
}
