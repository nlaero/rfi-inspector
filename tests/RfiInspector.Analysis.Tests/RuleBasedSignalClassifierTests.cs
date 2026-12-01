using RfiInspector.Analysis;
using Xunit;

namespace RfiInspector.Analysis.Tests;

public class RuleBasedSignalClassifierTests
{
    private readonly RuleBasedSignalClassifier _classifier = new();

    [Fact]
    public void SteadyCarrier_Features_ClassifiesAsSteadyCarrier()
    {
        var features = new ClassificationFeatures(
            frequencyHz: 1000,
            snrDb: 28f,
            duration: TimeSpan.FromSeconds(2.5),
            intermittency: 0.02f,
            bandwidthHz: 18f,
            envelopeVariationDb: 1.5f,
            dominantToneSpacingHz: 0f,
            nearbyPeakCount: 0,
            has50HzHarmonicFamily: false,
            has60HzHarmonicFamily: false,
            passbandOccupiedFraction: 0.02f,
            passbandFloorElevationDb: 0.5f);

        var result = _classifier.Classify(features);

        Assert.Equal(SignalCategory.SteadyCarrier, result.Category);
        Assert.True(result.Confidence >= 0.6f);
    }

    [Fact]
    public void PowerLineBuzz_60HzHarmonicFamily_ClassifiesAsBuzz()
    {
        var features = new ClassificationFeatures(
            frequencyHz: 180,
            snrDb: 22f,
            duration: TimeSpan.FromSeconds(3),
            intermittency: 0.05f,
            bandwidthHz: 30f,
            envelopeVariationDb: 2f,
            dominantToneSpacingHz: 60f,
            nearbyPeakCount: 4,
            has50HzHarmonicFamily: false,
            has60HzHarmonicFamily: true,
            passbandOccupiedFraction: 0.08f,
            passbandFloorElevationDb: 1f);

        var result = _classifier.Classify(features);

        Assert.Equal(SignalCategory.PowerLineBuzz, result.Category);
        Assert.Contains("60 Hz", result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void ImpulseSpike_ShortHighSnrTransient_ClassifiesAsImpulse()
    {
        var features = new ClassificationFeatures(
            frequencyHz: 1500,
            snrDb: 35f,
            duration: TimeSpan.FromMilliseconds(20),
            intermittency: 0.85f,
            bandwidthHz: 80f,
            envelopeVariationDb: 12f,
            dominantToneSpacingHz: 0f,
            nearbyPeakCount: 0,
            has50HzHarmonicFamily: false,
            has60HzHarmonicFamily: false,
            passbandOccupiedFraction: 0.01f,
            passbandFloorElevationDb: 0f);

        var result = _classifier.Classify(features);

        Assert.Equal(SignalCategory.ImpulseSpike, result.Category);
    }

    [Fact]
    public void Ft8Like_MultiTone625HzSpacing_ClassifiesAsFt8Ft4()
    {
        var features = new ClassificationFeatures(
            frequencyHz: 1200,
            snrDb: 18f,
            duration: TimeSpan.FromSeconds(12.5),
            intermittency: 0.1f,
            bandwidthHz: 20f,
            envelopeVariationDb: 3f,
            dominantToneSpacingHz: 6.25f,
            nearbyPeakCount: 3,
            has50HzHarmonicFamily: false,
            has60HzHarmonicFamily: false,
            passbandOccupiedFraction: 0.04f,
            passbandFloorElevationDb: 0.5f,
            cyclePeriodHintSeconds: 15f);

        var result = _classifier.Classify(features);

        Assert.Equal(SignalCategory.Ft8Ft4, result.Category);
        Assert.True(result.Confidence >= 0.6f);
    }

    [Fact]
    public void Cw_NarrowKeyedTone_ClassifiesAsCw()
    {
        var features = new ClassificationFeatures(
            frequencyHz: 700,
            snrDb: 20f,
            duration: TimeSpan.FromSeconds(1.2),
            intermittency: 0.3f,
            bandwidthHz: 15f,
            envelopeVariationDb: 4f,
            dominantToneSpacingHz: 0f,
            nearbyPeakCount: 0,
            has50HzHarmonicFamily: false,
            has60HzHarmonicFamily: false,
            passbandOccupiedFraction: 0.02f,
            passbandFloorElevationDb: 0f);

        var result = _classifier.Classify(features);

        Assert.Equal(SignalCategory.Cw, result.Category);
    }

    [Fact]
    public void BroadbandNoise_ElevatedOccupiedPassband_ClassifiesAsBroadband()
    {
        var features = new ClassificationFeatures(
            frequencyHz: 1400,
            snrDb: 14f,
            duration: TimeSpan.FromSeconds(1),
            intermittency: 0.2f,
            bandwidthHz: 400f,
            envelopeVariationDb: 5f,
            dominantToneSpacingHz: 0f,
            nearbyPeakCount: 0,
            has50HzHarmonicFamily: false,
            has60HzHarmonicFamily: false,
            passbandOccupiedFraction: 0.55f,
            passbandFloorElevationDb: 12f);

        var result = _classifier.Classify(features);

        Assert.Equal(SignalCategory.BroadbandNoise, result.Category);
    }

    [Fact]
    public void Ambiguous_Features_FallBackToUnknown()
    {
        var features = new ClassificationFeatures(
            frequencyHz: 900,
            snrDb: 13f,
            duration: TimeSpan.FromMilliseconds(300),
            intermittency: 0.2f,
            bandwidthHz: 70f,
            envelopeVariationDb: 3f,
            dominantToneSpacingHz: 0f,
            nearbyPeakCount: 0,
            has50HzHarmonicFamily: false,
            has60HzHarmonicFamily: false,
            passbandOccupiedFraction: 0.05f,
            passbandFloorElevationDb: 1f);

        var result = _classifier.Classify(features);

        Assert.Equal(SignalCategory.Unknown, result.Category);
    }
}
