namespace RfiInspector.Cat;

/// <summary>
/// Selectable radio-frequency source for stamping logged events.
/// </summary>
public enum FrequencySourceKind
{
    /// <summary>Hamlib <c>rigctld</c> over TCP (any CAT-capable radio).</summary>
    Hamlib = 0,

    /// <summary>Ham Radio Deluxe Rig Control TCP IP Server (default port 7809).</summary>
    Hrd = 1,

    /// <summary>Operator-entered MHz + mode fallback.</summary>
    Manual = 2,
}
