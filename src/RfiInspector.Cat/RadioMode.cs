namespace RfiInspector.Cat;

/// <summary>
/// Common amateur operating modes for CAT / manual entry.
/// </summary>
public static class RadioMode
{
    public const string Usb = "USB";
    public const string Lsb = "LSB";
    public const string Cw = "CW";
    public const string Cwr = "CWR";
    public const string Am = "AM";
    public const string Fm = "FM";
    public const string Dig = "DIG";
    public const string Pkt = "PKT";
    public const string Unknown = "UNK";

    /// <summary>Modes shown in the Manual dropdown (and accepted as normalizations).</summary>
    public static IReadOnlyList<string> CommonModes { get; } =
    [
        Usb,
        Lsb,
        Cw,
        Cwr,
        Am,
        Fm,
        Dig,
        Pkt,
        Unknown,
    ];

    /// <summary>
    /// Maps Hamlib / Kenwood mode tokens onto the common set when possible.
    /// </summary>
    public static string Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return Unknown;
        }

        string token = raw.Trim().ToUpperInvariant();

        // Hamlib sometimes returns "USB-D", "PKTUSB", etc.
        if (token.Contains("USB", StringComparison.Ordinal))
        {
            return token.Contains('D', StringComparison.Ordinal) || token.Contains("PKT", StringComparison.Ordinal)
                ? Dig
                : Usb;
        }

        if (token.Contains("LSB", StringComparison.Ordinal))
        {
            return token.Contains('D', StringComparison.Ordinal) || token.Contains("PKT", StringComparison.Ordinal)
                ? Dig
                : Lsb;
        }

        return token switch
        {
            "CW" or "CW-U" or "CWU" => Cw,
            "CW-R" or "CWR" or "CW-L" or "CWL" => Cwr,
            "AM" => Am,
            "FM" or "WFM" or "NFM" => Fm,
            "DIG" or "DATA" or "RTTY" or "PKT" => Dig,
            "USB" => Usb,
            "LSB" => Lsb,
            _ => token.Length <= 12 ? token : token[..12],
        };
    }
}
