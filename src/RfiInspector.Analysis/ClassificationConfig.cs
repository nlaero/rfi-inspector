namespace RfiInspector.Analysis;

/// <summary>
/// Tunable thresholds for rule-based classification and feature extraction.
/// </summary>
public sealed class ClassificationConfig
{
    public const float DefaultNarrowBandwidthHz = 40f;
    public const float DefaultVeryNarrowBandwidthHz = 25f;
    public const float DefaultWideBandwidthHz = 180f;
    public const float DefaultImpulseMaxDurationMs = 250f;
    public const float DefaultCarrierMinDurationMs = 400f;
    public const float DefaultCarrierMaxIntermittency = 0.15f;
    public const float DefaultCwMaxIntermittency = 0.55f;
    public const float DefaultCwMinIntermittency = 0.08f;
    public const float DefaultFt8ToneSpacingHz = 6.25f;
    public const float DefaultFt8ToneSpacingToleranceHz = 1.5f;
    public const float DefaultFt8CycleSeconds = 15f;
    public const float DefaultFt8CycleToleranceSeconds = 4f;
    public const float DefaultFt8MinNearbyPeaks = 2f;
    public const float DefaultHarmonicToleranceHz = 8f;
    public const int DefaultMinHarmonicCount = 3;
    public const float DefaultBroadbandOccupiedFraction = 0.35f;
    public const float DefaultBroadbandFloorElevationDb = 8f;
    public const float DefaultSsbMinEnvelopeVariationDb = 6f;
    public const float DefaultSsbMinBandwidthHz = 120f;
    public const double DefaultFeatureNeighborhoodHz = 80.0;
    public const double DefaultPassbandMinHz = 100.0;
    public const double DefaultPassbandMaxHz = 3000.0;

    public ClassificationConfig(
        float narrowBandwidthHz = DefaultNarrowBandwidthHz,
        float veryNarrowBandwidthHz = DefaultVeryNarrowBandwidthHz,
        float wideBandwidthHz = DefaultWideBandwidthHz,
        float impulseMaxDurationMs = DefaultImpulseMaxDurationMs,
        float carrierMinDurationMs = DefaultCarrierMinDurationMs,
        float carrierMaxIntermittency = DefaultCarrierMaxIntermittency,
        float cwMaxIntermittency = DefaultCwMaxIntermittency,
        float cwMinIntermittency = DefaultCwMinIntermittency,
        float ft8ToneSpacingHz = DefaultFt8ToneSpacingHz,
        float ft8ToneSpacingToleranceHz = DefaultFt8ToneSpacingToleranceHz,
        float ft8CycleSeconds = DefaultFt8CycleSeconds,
        float ft8CycleToleranceSeconds = DefaultFt8CycleToleranceSeconds,
        int ft8MinNearbyPeaks = (int)DefaultFt8MinNearbyPeaks,
        float harmonicToleranceHz = DefaultHarmonicToleranceHz,
        int minHarmonicCount = DefaultMinHarmonicCount,
        float broadbandOccupiedFraction = DefaultBroadbandOccupiedFraction,
        float broadbandFloorElevationDb = DefaultBroadbandFloorElevationDb,
        float ssbMinEnvelopeVariationDb = DefaultSsbMinEnvelopeVariationDb,
        float ssbMinBandwidthHz = DefaultSsbMinBandwidthHz,
        double featureNeighborhoodHz = DefaultFeatureNeighborhoodHz,
        double passbandMinHz = DefaultPassbandMinHz,
        double passbandMaxHz = DefaultPassbandMaxHz)
    {
        if (narrowBandwidthHz <= 0 || veryNarrowBandwidthHz <= 0 || wideBandwidthHz <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(narrowBandwidthHz));
        }

        if (impulseMaxDurationMs <= 0 || carrierMinDurationMs <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(impulseMaxDurationMs));
        }

        if (carrierMaxIntermittency is < 0f or > 1f
            || cwMaxIntermittency is < 0f or > 1f
            || cwMinIntermittency is < 0f or > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(carrierMaxIntermittency));
        }

        if (ft8ToneSpacingHz <= 0 || ft8ToneSpacingToleranceHz <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(ft8ToneSpacingHz));
        }

        if (ft8MinNearbyPeaks < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(ft8MinNearbyPeaks));
        }

        if (harmonicToleranceHz <= 0 || minHarmonicCount < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(harmonicToleranceHz));
        }

        if (broadbandOccupiedFraction is < 0f or > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(broadbandOccupiedFraction));
        }

        if (featureNeighborhoodHz <= 0 || passbandMaxHz <= passbandMinHz)
        {
            throw new ArgumentOutOfRangeException(nameof(featureNeighborhoodHz));
        }

        NarrowBandwidthHz = narrowBandwidthHz;
        VeryNarrowBandwidthHz = veryNarrowBandwidthHz;
        WideBandwidthHz = wideBandwidthHz;
        ImpulseMaxDurationMs = impulseMaxDurationMs;
        CarrierMinDurationMs = carrierMinDurationMs;
        CarrierMaxIntermittency = carrierMaxIntermittency;
        CwMaxIntermittency = cwMaxIntermittency;
        CwMinIntermittency = cwMinIntermittency;
        Ft8ToneSpacingHz = ft8ToneSpacingHz;
        Ft8ToneSpacingToleranceHz = ft8ToneSpacingToleranceHz;
        Ft8CycleSeconds = ft8CycleSeconds;
        Ft8CycleToleranceSeconds = ft8CycleToleranceSeconds;
        Ft8MinNearbyPeaks = ft8MinNearbyPeaks;
        HarmonicToleranceHz = harmonicToleranceHz;
        MinHarmonicCount = minHarmonicCount;
        BroadbandOccupiedFraction = broadbandOccupiedFraction;
        BroadbandFloorElevationDb = broadbandFloorElevationDb;
        SsbMinEnvelopeVariationDb = ssbMinEnvelopeVariationDb;
        SsbMinBandwidthHz = ssbMinBandwidthHz;
        FeatureNeighborhoodHz = featureNeighborhoodHz;
        PassbandMinHz = passbandMinHz;
        PassbandMaxHz = passbandMaxHz;
    }

    public float NarrowBandwidthHz { get; }
    public float VeryNarrowBandwidthHz { get; }
    public float WideBandwidthHz { get; }
    public float ImpulseMaxDurationMs { get; }
    public float CarrierMinDurationMs { get; }
    public float CarrierMaxIntermittency { get; }
    public float CwMaxIntermittency { get; }
    public float CwMinIntermittency { get; }
    public float Ft8ToneSpacingHz { get; }
    public float Ft8ToneSpacingToleranceHz { get; }
    public float Ft8CycleSeconds { get; }
    public float Ft8CycleToleranceSeconds { get; }
    public int Ft8MinNearbyPeaks { get; }
    public float HarmonicToleranceHz { get; }
    public int MinHarmonicCount { get; }
    public float BroadbandOccupiedFraction { get; }
    public float BroadbandFloorElevationDb { get; }
    public float SsbMinEnvelopeVariationDb { get; }
    public float SsbMinBandwidthHz { get; }
    public double FeatureNeighborhoodHz { get; }
    public double PassbandMinHz { get; }
    public double PassbandMaxHz { get; }
}
