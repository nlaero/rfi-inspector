namespace RfiInspector.Cat;

/// <summary>
/// Opt-in Ham Radio Deluxe control snapshot / apply surface for mitigation.
/// Implementations must never silently write to the radio.
/// </summary>
public interface IHrdMitigationClient
{
    /// <summary>
    /// True only when verified TCP set commands are enabled. Scaffolding clients leave this false.
    /// </summary>
    bool WritesToRadioEnabled { get; }

    /// <summary>Human-readable status for the UI (e.g. scaffolding vs live).</summary>
    string StatusMessage { get; }

    /// <summary>
    /// Reads current values for the named controls (best-effort). Missing controls are omitted.
    /// </summary>
    Task<IReadOnlyDictionary<string, string>> SnapshotAsync(
        IEnumerable<string> controlNames,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Attempts to set one control. Scaffolding clients update a local shadow only and
    /// never send Ham Radio Deluxe TCP set commands.
    /// </summary>
    Task<MitigationWriteResult> TrySetAsync(
        string controlName,
        string value,
        CancellationToken cancellationToken = default);
}

/// <summary>Outcome of a single mitigation write attempt.</summary>
public sealed class MitigationWriteResult
{
    private MitigationWriteResult(
        bool success,
        bool scaffolded,
        string controlName,
        string? beforeValue,
        string afterValue,
        string message)
    {
        Success = success;
        Scaffolded = scaffolded;
        ControlName = controlName;
        BeforeValue = beforeValue;
        AfterValue = afterValue;
        Message = message;
    }

    public bool Success { get; }

    /// <summary>True when the change was recorded locally without a radio TCP write.</summary>
    public bool Scaffolded { get; }

    public string ControlName { get; }

    public string? BeforeValue { get; }

    public string AfterValue { get; }

    public string Message { get; }

    public static MitigationWriteResult Ok(
        string controlName,
        string? before,
        string after,
        bool scaffolded,
        string message) =>
        new(true, scaffolded, controlName, before, after, message);

    public static MitigationWriteResult Fail(string controlName, string? before, string after, string message) =>
        new(false, scaffolded: false, controlName, before, after, message);
}
