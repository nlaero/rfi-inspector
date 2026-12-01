namespace RfiInspector.Cat;

/// <summary>Operator-facing labels for <see cref="FrequencySourceKind"/>.</summary>
public static class FrequencySourceKindExtensions
{
    /// <summary>
    /// Full product / feature name for dropdowns and status text.
    /// Internal enum names (e.g. <c>Hrd</c>) stay for settings compatibility.
    /// </summary>
    public static string DisplayName(this FrequencySourceKind kind) => kind switch
    {
        FrequencySourceKind.Hamlib => "Hamlib",
        FrequencySourceKind.Hrd => "Ham Radio Deluxe",
        FrequencySourceKind.Manual => "Manual",
        _ => kind.ToString(),
    };
}

/// <summary>ComboBox item that shows <see cref="DisplayName"/> while retaining the enum value.</summary>
public sealed class FrequencySourceChoice
{
    public FrequencySourceChoice(FrequencySourceKind kind) => Kind = kind;

    public FrequencySourceKind Kind { get; }

    public override string ToString() => Kind.DisplayName();
}
