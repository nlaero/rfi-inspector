using System.Globalization;

namespace RfiInspector.Cat;

/// <summary>
/// Parses Hamlib <c>rigctld</c> netrigctl text responses for frequency and mode.
/// </summary>
public static class HamlibResponseParser
{
    /// <summary>
    /// Parses a <c>f</c> / <c>\get_freq</c> response body (Hz integer, optional RPRT trailer).
    /// </summary>
    public static bool TryParseFrequency(string? response, out long frequencyHz)
    {
        frequencyHz = 0;
        if (string.IsNullOrWhiteSpace(response))
        {
            return false;
        }

        foreach (var rawLine in SplitLines(response))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith("RPRT", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (long.TryParse(line, NumberStyles.Integer, CultureInfo.InvariantCulture, out long hz)
                && hz > 0)
            {
                frequencyHz = hz;
                return true;
            }

            // Some builds return floating Hz.
            if (double.TryParse(line, NumberStyles.Float, CultureInfo.InvariantCulture, out double dHz)
                && dHz > 0)
            {
                frequencyHz = (long)Math.Round(dHz, MidpointRounding.AwayFromZero);
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Parses a <c>m</c> / <c>\get_mode</c> response (mode line, optional passband, optional RPRT).
    /// </summary>
    public static bool TryParseMode(string? response, out string mode, out int passbandHz)
    {
        mode = RadioMode.Unknown;
        passbandHz = 0;
        if (string.IsNullOrWhiteSpace(response))
        {
            return false;
        }

        string? modeLine = null;
        foreach (var rawLine in SplitLines(response))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith("RPRT", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (modeLine is null)
            {
                modeLine = line;
                continue;
            }

            if (int.TryParse(line, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pb))
            {
                passbandHz = pb;
            }
        }

        if (modeLine is null)
        {
            return false;
        }

        mode = RadioMode.Normalize(modeLine);
        return true;
    }

    /// <summary>
    /// Returns false when Hamlib reports a negative RPRT code.
    /// </summary>
    public static bool IsSuccessReport(string? response)
    {
        if (string.IsNullOrWhiteSpace(response))
        {
            return true;
        }

        foreach (var rawLine in SplitLines(response))
        {
            string line = rawLine.Trim();
            if (!line.StartsWith("RPRT", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string codePart = line.Length > 4 ? line[4..].Trim() : "0";
            if (int.TryParse(codePart, NumberStyles.Integer, CultureInfo.InvariantCulture, out int code))
            {
                return code >= 0;
            }
        }

        return true;
    }

    private static IEnumerable<string> SplitLines(string response) =>
        response.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n', StringSplitOptions.None);
}
