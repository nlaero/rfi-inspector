namespace RfiInspector.Audio;

/// <summary>
/// Chooses a WASAPI capture endpoint for station monitoring.
/// Prefers radio USB codec / Virtual Audio Cable devices over built-in laptop mics
/// and headset-class USB adapters when auto-selecting (no saved device id).
/// </summary>
/// <remarks>
/// On Nathan’s radio-pc the correct path is <c>Microphone (USB Audio Device)</c>
/// (USB Audio CODEC / C-Media-class). Wrong auto defaults: Realtek Microphone Array
/// and AB13X headset dongles. Ham Radio Deluxe TCP does not expose a soundcard name.
/// </remarks>
public static class CaptureDevicePreference
{
    /// <summary>
    /// Substrings that strongly suggest radio interface, USB codec, or VAC capture endpoints.
    /// Matched case-insensitively against the Windows friendly name.
    /// </summary>
    /// <remarks>
    /// Prefer specific tokens (<c>USB Audio Device</c>, <c>USB Audio CODEC</c>) over a bare
    /// <c>USB Audio</c> match so headset chips like AB13X are not treated as the radio path.
    /// </remarks>
    private static readonly string[] RadioLikeTokens =
    [
        "USB Audio CODEC",
        "USB Audio Device",
        "USB PnP Sound",
        "CABLE Output",
        "VB-Audio",
        "VB-Cable",
        "Virtual Cable",
        "VoiceMeeter Output",
        "VoiceMeeter Aux Output",
        "VAC ",
        "DIGITAL AUDIO INTERFACE",
        "RigBlaster",
        "SignaLink",
        "Tigertronics",
    ];

    /// <summary>
    /// Built-in / laptop microphones — never auto-prefer when a radio-like device exists.
    /// </summary>
    private static readonly string[] BuiltInMicTokens =
    [
        "Realtek",
        "Microphone Array",
        "Array Microphone",
        "Internal Microphone",
        "Built-in Microphone",
        "Built-In Mic",
        "Conexant",
        "HD Audio Microphone",
        "Microphone (2- High Definition Audio",
        "Laptop Microphone",
    ];

    /// <summary>
    /// Headset / dongle-class USB audio — deprioritize for auto-pick (e.g. AB13X).
    /// </summary>
    private static readonly string[] HeadsetLikeTokens =
    [
        "AB13X",
        "Headset Microphone",
        "Headset Earphone",
    ];

    /// <summary>
    /// Picks the capture device to select in the UI.
    /// </summary>
    /// <param name="devices">Active WASAPI capture endpoints (any order).</param>
    /// <param name="preferredDeviceId">Last persisted / currently selected device id, if any.</param>
    /// <param name="preferStationAudio">
    /// When true (frequency source is Ham Radio Deluxe), score radio/VAC devices instead of
    /// blindly using the Windows default when no saved id is present. Saved id always wins.
    /// </param>
    public static CaptureDeviceInfo? Select(
        IReadOnlyList<CaptureDeviceInfo> devices,
        string? preferredDeviceId,
        bool preferStationAudio = false)
    {
        if (devices is null || devices.Count == 0)
        {
            return null;
        }

        // Operator choice wins — never override a persisted device that is still present.
        if (!string.IsNullOrWhiteSpace(preferredDeviceId))
        {
            CaptureDeviceInfo? preferred = devices.FirstOrDefault(d =>
                string.Equals(d.Id, preferredDeviceId, StringComparison.Ordinal));
            if (preferred is not null)
            {
                return preferred;
            }
        }

        CaptureDeviceInfo? bestRadio = devices
            .Where(d => LooksLikeRadioOrVac(d.FriendlyName))
            .OrderByDescending(d => Score(d))
            .ThenBy(d => d.FriendlyName, StringComparer.CurrentCultureIgnoreCase)
            .FirstOrDefault();

        // Soft auto-prefer whenever no saved id: never silently land on Realtek Array /
        // AB13X when a USB codec / CABLE exists (especially important with Ham Radio Deluxe).
        if (bestRadio is not null)
        {
            return bestRadio;
        }

        // No radio-like device: skip headset-class for auto-pick when a non-headset exists.
        if (preferStationAudio)
        {
            CaptureDeviceInfo? nonHeadset = devices
                .Where(d => !LooksLikeHeadset(d.FriendlyName) && !LooksLikeBuiltInMic(d.FriendlyName))
                .OrderByDescending(d => d.IsDefault)
                .ThenBy(d => d.FriendlyName, StringComparer.CurrentCultureIgnoreCase)
                .FirstOrDefault();
            if (nonHeadset is not null)
            {
                return nonHeadset;
            }
        }

        return devices.FirstOrDefault(d => d.IsDefault) ?? devices[0];
    }

    /// <summary>Orders devices for the combo: radio/VAC first, then others; built-in/headset last.</summary>
    public static IReadOnlyList<CaptureDeviceInfo> OrderForDisplay(IEnumerable<CaptureDeviceInfo> devices)
    {
        return devices
            .OrderByDescending(Score)
            .ThenByDescending(d => d.IsDefault)
            .ThenBy(d => d.FriendlyName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static bool LooksLikeRadioOrVac(string? friendlyName)
    {
        if (string.IsNullOrWhiteSpace(friendlyName))
        {
            return false;
        }

        // Headset chips often contain "USB Audio" in the name — never treat as radio path.
        if (LooksLikeHeadset(friendlyName))
        {
            return false;
        }

        foreach (string token in RadioLikeTokens)
        {
            if (friendlyName.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static bool LooksLikeBuiltInMic(string? friendlyName)
    {
        if (string.IsNullOrWhiteSpace(friendlyName))
        {
            return false;
        }

        if (LooksLikeRadioOrVac(friendlyName) || LooksLikeHeadset(friendlyName))
        {
            return false;
        }

        foreach (string token in BuiltInMicTokens)
        {
            if (friendlyName.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static bool LooksLikeHeadset(string? friendlyName)
    {
        if (string.IsNullOrWhiteSpace(friendlyName))
        {
            return false;
        }

        foreach (string token in HeadsetLikeTokens)
        {
            if (friendlyName.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Higher is better for station monitoring. Radio/VAC scores above default built-in mics
    /// and headset dongles.
    /// </summary>
    public static int Score(CaptureDeviceInfo device)
    {
        ArgumentNullException.ThrowIfNull(device);

        int score = 0;
        string name = device.FriendlyName;

        if (LooksLikeRadioOrVac(name))
        {
            score += 100;
            // Slight preference for the names verified on radio-pc / common VAC paths.
            if (name.Contains("USB Audio Device", StringComparison.OrdinalIgnoreCase)
                || name.Contains("USB Audio CODEC", StringComparison.OrdinalIgnoreCase)
                || name.Contains("CABLE Output", StringComparison.OrdinalIgnoreCase))
            {
                score += 10;
            }
        }
        else if (LooksLikeHeadset(name))
        {
            score -= 40;
        }
        else if (LooksLikeBuiltInMic(name))
        {
            score -= 50;
        }

        if (device.IsDefault)
        {
            // Default helps when nothing looks radio-like; it must not beat a radio/VAC match.
            score += 5;
        }

        return score;
    }
}
