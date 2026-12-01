namespace RfiInspector.Analysis;

/// <summary>
/// One ranked mitigation suggestion for a single <see cref="ModeFamily"/>.
/// </summary>
public sealed class MitigationRecommendation
{
    public MitigationRecommendation(
        string id,
        ModeFamily modeFamily,
        string title,
        string rationale,
        string suggestedControl,
        string suggestedValue,
        MitigationPriority priority,
        bool autoApplicable,
        string? caveat = null,
        string? machineControlName = null,
        string? machineValue = null)
    {
        Id = string.IsNullOrWhiteSpace(id)
            ? throw new ArgumentException("Id is required.", nameof(id))
            : id.Trim();
        ModeFamily = modeFamily;
        Title = title ?? throw new ArgumentNullException(nameof(title));
        Rationale = rationale ?? throw new ArgumentNullException(nameof(rationale));
        SuggestedControl = suggestedControl ?? throw new ArgumentNullException(nameof(suggestedControl));
        SuggestedValue = suggestedValue ?? throw new ArgumentNullException(nameof(suggestedValue));
        Priority = priority;
        AutoApplicable = autoApplicable;
        Caveat = caveat;
        MachineControlName = machineControlName;
        MachineValue = machineValue;
    }

    public string Id { get; }

    public ModeFamily ModeFamily { get; }

    public string Title { get; }

    public string Rationale { get; }

    public string SuggestedControl { get; }

    public string SuggestedValue { get; }

    public MitigationPriority Priority { get; }

    /// <summary>
    /// True when a machine control name/value is known and may be applied via an opt-in
    /// Ham Radio Deluxe write path (still requires Settings allow + confirm).
    /// </summary>
    public bool AutoApplicable { get; }

    public string? Caveat { get; }

    /// <summary>Ham Radio Deluxe dropdown / control name when writable.</summary>
    public string? MachineControlName { get; }

    /// <summary>Target value for <see cref="MachineControlName"/> when writable.</summary>
    public string? MachineValue { get; }

    public string PriorityText => Priority.ToString();

    public string FamilyText => ModeFamilyResolver.DisplayName(ModeFamily);
}
