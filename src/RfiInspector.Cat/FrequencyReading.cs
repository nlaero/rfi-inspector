namespace RfiInspector.Cat;

/// <summary>
/// Snapshot of the active frequency source (stamped onto logged events).
/// </summary>
public sealed class FrequencyReading
{
    public FrequencyReading(
        FrequencySourceKind source,
        long frequencyHz,
        string mode,
        bool isConnected,
        DateTimeOffset utc,
        string? statusMessage = null)
    {
        Source = source;
        FrequencyHz = Math.Max(0, frequencyHz);
        Mode = string.IsNullOrWhiteSpace(mode) ? RadioMode.Unknown : mode.Trim();
        IsConnected = isConnected;
        Utc = utc;
        StatusMessage = statusMessage;
    }

    public FrequencySourceKind Source { get; }

    /// <summary>Radio dial frequency in Hz (0 when unknown).</summary>
    public long FrequencyHz { get; }

    public string Mode { get; }

    /// <summary>True when the source reports a live link (Manual is always "connected").</summary>
    public bool IsConnected { get; }

    public DateTimeOffset Utc { get; }

    public string? StatusMessage { get; }

    public double FrequencyMhz => FrequencyHz / 1_000_000d;

    public string FrequencyDisplay
    {
        get
        {
            if (FrequencyHz <= 0)
            {
                return "—";
            }

            return $"{FrequencyMhz:0.000000} MHz";
        }
    }

    public static FrequencyReading Disconnected(
        FrequencySourceKind source,
        string message,
        DateTimeOffset? utc = null) =>
        new(source, 0, RadioMode.Unknown, isConnected: false, utc ?? DateTimeOffset.UtcNow, message);
}
