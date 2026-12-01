namespace RfiInspector.Analysis;

/// <summary>
/// Pluggable signal classifier. Milestone 4 ships a rule-based implementation;
/// a later milestone can swap in an ML model behind the same interface.
/// </summary>
public interface ISignalClassifier
{
    /// <summary>
    /// Classifies one detection from synthetic or extracted features.
    /// </summary>
    ClassificationResult Classify(ClassificationFeatures features);
}
