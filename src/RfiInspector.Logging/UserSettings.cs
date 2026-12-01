namespace RfiInspector.Logging;

/// <summary>
/// Persisted user preferences (JSON under LocalAppData). Milestone 6.
/// </summary>
public sealed class UserSettings
{
    /// <summary>WASAPI capture device id last selected in the UI.</summary>
    public string? SelectedDeviceId { get; set; }

    /// <summary>Detection SNR threshold in dB.</summary>
    public float SnrThresholdDb { get; set; } = 12f;

    // --- Window layout basics ---

    public double WindowWidth { get; set; } = 1180;

    public double WindowHeight { get; set; } = 900;

    public double? WindowLeft { get; set; }

    public double? WindowTop { get; set; }

    /// <summary>WPF <c>WindowState</c> name: Normal or Maximized (Minimized is restored as Normal).</summary>
    public string WindowState { get; set; } = "Normal";

    // --- Frequency source / CAT ---

    /// <summary>Hamlib | Hrd | Manual (enum names; UI shows full product labels).</summary>
    public string FrequencySource { get; set; } = "Manual";

    public string HamlibHost { get; set; } = "127.0.0.1";

    public int HamlibPort { get; set; } = 4532;

    /// <summary>Ham Radio Deluxe Rig Control TCP host.</summary>
    public string HrdHost { get; set; } = "127.0.0.1";

    /// <summary>Ham Radio Deluxe Rig Control TCP port (default 7809).</summary>
    public int HrdPort { get; set; } = 7809;

    public double ManualFrequencyMhz { get; set; } = 14.250;

    public string ManualMode { get; set; } = "USB";

    // --- Optional audio clips ---

    /// <summary>
    /// When true, save a short band-limited WAV per matching interferer when logged.
    /// Defaults on for new installs so operators get isolated clips without hunting for the checkbox.
    /// </summary>
    public bool SaveAudioClips { get; set; } = true;

    /// <summary>Seconds of recent audio to keep/write (clamped 1–10).</summary>
    public double ClipDurationSeconds { get; set; } = 3.0;

    /// <summary>
    /// Directory for WAV files. Null/empty → default under LocalAppData/RfiInspector/clips.
    /// </summary>
    public string? ClipDirectory { get; set; }

    /// <summary>
    /// Classification names that trigger a clip (SignalCategory enum names).
    /// Defaults to interference-oriented classes (not FT8/CW/SSB).
    /// </summary>
    public List<string> ClipCategories { get; set; } = CreateDefaultClipCategories();

    /// <summary>Minimum seconds between successive clip writes (disk throttle).</summary>
    public double ClipMinIntervalSeconds { get; set; } = 15.0;

    public static List<string> CreateDefaultClipCategories() =>
    [
        "SteadyCarrier",
        "PowerLineBuzz",
        "BroadbandNoise",
        "ImpulseSpike",
        "Unknown",
    ];

    // --- Mitigation apply (opt-in; default off) ---

    /// <summary>
    /// When true, Monitor may offer Apply for recommendations via Ham Radio Deluxe
    /// (still requires an explicit confirm). Default off — never silent writes.
    /// </summary>
    public bool AllowMitigationApplyViaHrd { get; set; }

    /// <summary>When true with Allow on, Filter-category recommendations may be selected for apply.</summary>
    public bool AllowApplyFilter { get; set; }

    /// <summary>When true with Allow on, Notch recommendations may be selected for apply.</summary>
    public bool AllowApplyNotch { get; set; }

    /// <summary>When true with Allow on, NR/NB recommendations may be selected for apply.</summary>
    public bool AllowApplyNrNb { get; set; }

    /// <summary>When true with Allow on, AGC recommendations may be selected for apply.</summary>
    public bool AllowApplyAgc { get; set; }

    /// <summary>
    /// When true, remember the last Digital/Voice/CW tab override across sessions.
    /// Default off — always follow CAT (+ dial heuristic).
    /// </summary>
    public bool RememberMitigationFamilyOverride { get; set; }

    /// <summary>Last operator family override when <see cref="RememberMitigationFamilyOverride"/> is on (Digital|Voice|Cw).</summary>
    public string? LastMitigationFamilyOverride { get; set; }
}
