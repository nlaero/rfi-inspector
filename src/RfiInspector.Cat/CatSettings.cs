namespace RfiInspector.Cat;

/// <summary>
/// User-configurable CAT / frequency-source settings (persisted via UserSettings in Milestone 6).
/// </summary>
public sealed class CatSettings
{
    public FrequencySourceKind ActiveSource { get; set; } = FrequencySourceKind.Manual;

    public string HamlibHost { get; set; } = "127.0.0.1";

    public int HamlibPort { get; set; } = 4532;

    /// <summary>Ham Radio Deluxe Rig Control TCP host (IP Server).</summary>
    public string HrdHost { get; set; } = "127.0.0.1";

    /// <summary>Ham Radio Deluxe Rig Control TCP port (default 7809).</summary>
    public int HrdPort { get; set; } = HrdTcpProtocol.DefaultPort;

    /// <summary>Manual dial frequency in MHz.</summary>
    public double ManualFrequencyMhz { get; set; } = 14.250;

    public string ManualMode { get; set; } = RadioMode.Usb;

    public TimeSpan PollInterval { get; set; } = TimeSpan.FromMilliseconds(500);

    public long ManualFrequencyHz =>
        (long)Math.Round(ManualFrequencyMhz * 1_000_000d, MidpointRounding.AwayFromZero);
}
