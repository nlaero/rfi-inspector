namespace RfiInspector.Analysis;

/// <summary>
/// Output of <see cref="ISignalClassifier"/> for one track / feature set.
/// </summary>
public readonly struct ClassificationResult : IEquatable<ClassificationResult>
{
    public ClassificationResult(SignalCategory category, float confidence, string? reason = null)
    {
        if (confidence is < 0f or > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(confidence), "Confidence must be in [0, 1].");
        }

        Category = category;
        Confidence = confidence;
        Reason = reason;
    }

    public static ClassificationResult Unknown { get; } = new(SignalCategory.Unknown, 0f, "No matching rule");

    public SignalCategory Category { get; }

    /// <summary>Rule (or model) confidence in [0, 1].</summary>
    public float Confidence { get; }

    /// <summary>Short human-readable rationale (UI / debug).</summary>
    public string? Reason { get; }

    public bool Equals(ClassificationResult other) =>
        Category == other.Category
        && Confidence.Equals(other.Confidence)
        && string.Equals(Reason, other.Reason, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is ClassificationResult other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Category, Confidence, Reason);

    public override string ToString() =>
        Reason is null ? $"{Category} ({Confidence:0.00})" : $"{Category} ({Confidence:0.00}): {Reason}";

    public static bool operator ==(ClassificationResult left, ClassificationResult right) => left.Equals(right);

    public static bool operator !=(ClassificationResult left, ClassificationResult right) => !left.Equals(right);
}
