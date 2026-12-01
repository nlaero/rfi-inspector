namespace RfiInspector.Analysis;

/// <summary>
/// Full mitigation output: three separately ranked family lists plus a summary for the active family.
/// </summary>
public sealed class MitigationAdvice
{
    public MitigationAdvice(
        ModeFamilyResolution resolution,
        ModeFamily displayFamily,
        string summary,
        IReadOnlyList<MitigationRecommendation> digital,
        IReadOnlyList<MitigationRecommendation> voice,
        IReadOnlyList<MitigationRecommendation> cw)
    {
        Resolution = resolution ?? throw new ArgumentNullException(nameof(resolution));
        DisplayFamily = displayFamily;
        Summary = summary ?? throw new ArgumentNullException(nameof(summary));
        Digital = digital ?? throw new ArgumentNullException(nameof(digital));
        Voice = voice ?? throw new ArgumentNullException(nameof(voice));
        Cw = cw ?? throw new ArgumentNullException(nameof(cw));
    }

    public ModeFamilyResolution Resolution { get; }

    /// <summary>Family shown as primary (CAT resolution or operator override).</summary>
    public ModeFamily DisplayFamily { get; }

    public string Summary { get; }

    public IReadOnlyList<MitigationRecommendation> Digital { get; }

    public IReadOnlyList<MitigationRecommendation> Voice { get; }

    public IReadOnlyList<MitigationRecommendation> Cw { get; }

    public IReadOnlyList<MitigationRecommendation> ForFamily(ModeFamily family) =>
        family switch
        {
            ModeFamily.Digital => Digital,
            ModeFamily.Voice => Voice,
            ModeFamily.Cw => Cw,
            _ => Digital,
        };

    public string HeaderLine(long dialHz)
    {
        string family = ModeFamilyResolver.DisplayName(DisplayFamily);
        string mhz = dialHz > 0 ? $"{dialHz / 1_000_000d:0.000000} MHz" : "—";
        string mode = Resolution.CatMode;
        return $"Optimized for {family} · mode {mode} ({mhz}) via Ham Radio Deluxe";
    }
}
