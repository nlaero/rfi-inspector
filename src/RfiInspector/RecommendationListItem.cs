using RfiInspector.Analysis;

namespace RfiInspector;

/// <summary>List-bound recommendation card for the Monitor Recommendations panel.</summary>
public sealed class RecommendationListItem
{
    public RecommendationListItem(MitigationRecommendation recommendation, bool allowSelect)
    {
        Recommendation = recommendation ?? throw new ArgumentNullException(nameof(recommendation));
        IsSelectable = allowSelect && recommendation.AutoApplicable
            && !string.IsNullOrWhiteSpace(recommendation.MachineControlName)
            && !string.IsNullOrWhiteSpace(recommendation.MachineValue);
        IsSelected = false;
    }

    public MitigationRecommendation Recommendation { get; }

    public string Id => Recommendation.Id;

    public string Title => Recommendation.Title;

    public string PriorityText => Recommendation.PriorityText;

    public string Rationale => Recommendation.Rationale;

    public string ControlText => $"{Recommendation.SuggestedControl}: {Recommendation.SuggestedValue}";

    public string? Caveat => Recommendation.Caveat;

    public bool HasCaveat => !string.IsNullOrWhiteSpace(Caveat);

    public bool AutoApplicable => Recommendation.AutoApplicable;

    public string ApplicabilityText =>
        IsSelectable
            ? "Can apply via Ham Radio Deluxe (opt-in)"
            : Recommendation.AutoApplicable
                ? "Manual — enable Allow apply in Settings"
                : "Manual only";

    public bool IsSelectable { get; }

    public bool IsSelected { get; set; }
}
