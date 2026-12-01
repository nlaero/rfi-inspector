using RfiInspector.Cat;

namespace RfiInspector;

/// <summary>List-bound applied-change row for Undo / Revert UI.</summary>
public sealed class AppliedChangeListItem
{
    public AppliedChangeListItem(AppliedChangeEntry entry)
    {
        Entry = entry ?? throw new ArgumentNullException(nameof(entry));
    }

    public AppliedChangeEntry Entry { get; }

    public string TimeText => Entry.TimeText;

    public string FamilyText => Entry.ModeFamily;

    public string ControlText => Entry.ControlName;

    public string BeforeText => Entry.BeforeValue;

    public string AfterText => Entry.AfterValue;

    public string RecommendationText => Entry.RecommendationId;

    public string StatusText => Entry.Scaffolded && Entry.Status == AppliedChangeStatus.Applied
        ? "Applied (local)"
        : Entry.StatusText;

    public string SummaryText =>
        $"{TimeText} · {FamilyText} · {ControlText}: {BeforeText} → {AfterText} · {StatusText}";
}
