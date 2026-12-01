namespace RfiInspector.Analysis;

/// <summary>
/// Maps Ham Radio Deluxe / CAT mode strings (+ dial heuristic for USB/LSB) onto a
/// <see cref="ModeFamily"/> for mitigation ranking.
/// </summary>
public static class ModeFamilyResolver
{
    /// <summary>Tolerance when matching known digital dial channels (Hz).</summary>
    public const long DigitalDialToleranceHz = 500;

    /// <summary>
    /// Common FT8 / FT4 / JS8 dial frequencies (Hz). Used only for USB/LSB ambiguity.
    /// </summary>
    public static IReadOnlyList<long> CommonDigitalDialHz { get; } =
    [
        // FT8
        1_840_000, 3_573_000, 7_074_000, 10_136_000, 14_074_000,
        18_100_000, 21_074_000, 24_915_000, 28_074_000, 50_313_000,
        // FT4
        3_575_000, 7_047_500, 10_140_000, 14_080_000, 18_104_000,
        21_140_000, 24_919_000, 28_180_000, 50_318_000,
        // JS8
        7_078_000, 14_078_000, 21_078_000, 28_078_000,
    ];

    /// <summary>
    /// Resolves the active recommendation family. When the mode is unknown,
    /// <see cref="ModeFamilyResolution.Family"/> is null and the UI should show all tabs.
    /// </summary>
    public static ModeFamilyResolution Resolve(string? catMode, long dialHz)
    {
        string raw = (catMode ?? string.Empty).Trim();
        string token = raw.ToUpperInvariant();

        if (string.IsNullOrEmpty(token)
            || token is "UNK" or "UNKNOWN" or "MANUAL" or "?" or "-")
        {
            return new ModeFamilyResolution(
                family: null,
                catMode: string.IsNullOrEmpty(raw) ? "UNK" : raw,
                reason: "Mode unknown — pick Digital, Voice, or CW",
                usedDialHeuristic: false);
        }

        if (IsCw(token))
        {
            return new ModeFamilyResolution(ModeFamily.Cw, raw, "CAT mode is CW", false);
        }

        if (IsDigital(token))
        {
            return new ModeFamilyResolution(ModeFamily.Digital, raw, "CAT mode is digital/data", false);
        }

        if (IsVoiceOrAmbiguous(token))
        {
            // Plain USB/LSB may be phone or digi-on-USB — dial heuristic decides.
            if (token is "USB" or "LSB")
            {
                if (IsKnownDigitalDial(dialHz, out long matched))
                {
                    return new ModeFamilyResolution(
                        ModeFamily.Digital,
                        raw,
                        $"USB/LSB on digital dial {matched / 1_000_000d:0.000} MHz",
                        usedDialHeuristic: true);
                }

                return new ModeFamilyResolution(
                    ModeFamily.Voice,
                    raw,
                    "USB/LSB phone (dial not a known digital channel)",
                    usedDialHeuristic: true);
            }

            // AM/FM/SAM/NFM → Voice
            return new ModeFamilyResolution(ModeFamily.Voice, raw, "CAT mode is phone (AM/FM/SSB)", false);
        }

        return new ModeFamilyResolution(
            family: null,
            catMode: raw,
            reason: $"Unrecognized mode '{raw}' — pick Digital, Voice, or CW",
            usedDialHeuristic: false);
    }

    public static bool IsKnownDigitalDial(long dialHz, out long matchedHz)
    {
        matchedHz = 0;
        if (dialHz <= 0)
        {
            return false;
        }

        long best = 0;
        long bestDelta = long.MaxValue;
        foreach (long channel in CommonDigitalDialHz)
        {
            long delta = Math.Abs(dialHz - channel);
            if (delta <= DigitalDialToleranceHz && delta < bestDelta)
            {
                bestDelta = delta;
                best = channel;
            }
        }

        if (best > 0)
        {
            matchedHz = best;
            return true;
        }

        return false;
    }

    public static string DisplayName(ModeFamily family) =>
        family switch
        {
            ModeFamily.Digital => "Digital",
            ModeFamily.Voice => "Voice",
            ModeFamily.Cw => "CW",
            _ => family.ToString(),
        };

    private static bool IsCw(string token) =>
        token is "CW" or "CWR" or "CW-R" or "CW-L" or "CW-U" or "CWU" or "CWL"
        || token.StartsWith("CW", StringComparison.Ordinal);

    private static bool IsDigital(string token) =>
        token is "DIG" or "DIGU" or "DIGL" or "DATA" or "DATA-U" or "DATA-L"
            or "PKT" or "PKTUSB" or "PKTLSB" or "RTTY" or "RTTY-R" or "PSK"
            or "USB-D" or "LSB-D" or "USB-DATA" or "LSB-DATA"
        || token.Contains("DIG", StringComparison.Ordinal)
        || token.Contains("DATA", StringComparison.Ordinal)
        || token.Contains("PKT", StringComparison.Ordinal)
        || token.Contains("RTTY", StringComparison.Ordinal)
        || token.Contains("PSK", StringComparison.Ordinal);

    private static bool IsVoiceOrAmbiguous(string token) =>
        token is "USB" or "LSB" or "AM" or "SAM" or "FM" or "NFM" or "WFM"
        || token.Contains("USB", StringComparison.Ordinal)
        || token.Contains("LSB", StringComparison.Ordinal)
        || token.Contains("AM", StringComparison.Ordinal)
        || token.Contains("FM", StringComparison.Ordinal);
}

/// <summary>Result of <see cref="ModeFamilyResolver.Resolve"/>.</summary>
public sealed class ModeFamilyResolution
{
    public ModeFamilyResolution(
        ModeFamily? family,
        string catMode,
        string reason,
        bool usedDialHeuristic)
    {
        Family = family;
        CatMode = catMode;
        Reason = reason;
        UsedDialHeuristic = usedDialHeuristic;
    }

    /// <summary>Null when the operator should pick a family manually.</summary>
    public ModeFamily? Family { get; }

    public string CatMode { get; }

    public string Reason { get; }

    public bool UsedDialHeuristic { get; }

    public bool IsUnknown => Family is null;
}
