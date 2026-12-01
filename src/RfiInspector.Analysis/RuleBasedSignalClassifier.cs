namespace RfiInspector.Analysis;

/// <summary>
/// Deterministic Milestone 4 classifier: FT8/CW/SSB heuristics plus carrier / buzz / broadband / impulse.
/// </summary>
public sealed class RuleBasedSignalClassifier : ISignalClassifier
{
    private readonly ClassificationConfig _config;

    public RuleBasedSignalClassifier(ClassificationConfig? config = null)
    {
        _config = config ?? new ClassificationConfig();
    }

    public ClassificationConfig Config => _config;

    public ClassificationResult Classify(ClassificationFeatures features)
    {
        ArgumentNullException.ThrowIfNull(features);

        // Most specific / disruptive patterns first.
        if (TryImpulse(features, out var impulse))
        {
            return impulse;
        }

        if (TryPowerLineBuzz(features, out var buzz))
        {
            return buzz;
        }

        if (TryBroadbandNoise(features, out var broadband))
        {
            return broadband;
        }

        if (TryFt8Ft4(features, out var ft8))
        {
            return ft8;
        }

        if (TryCw(features, out var cw))
        {
            return cw;
        }

        if (TrySteadyCarrier(features, out var carrier))
        {
            return carrier;
        }

        if (TrySsbVoice(features, out var ssb))
        {
            return ssb;
        }

        return ClassificationResult.Unknown;
    }

    private bool TryImpulse(ClassificationFeatures f, out ClassificationResult result)
    {
        result = default;
        double durationMs = f.Duration.TotalMilliseconds;
        if (durationMs > _config.ImpulseMaxDurationMs)
        {
            return false;
        }

        // Require a true transient: sparse hits, or a near-single-frame spike.
        // Do not treat brand-new continuous carriers (low intermittency, growing duration) as impulses.
        bool shortSpike = f.SnrDb >= 12f
            && (f.Intermittency >= 0.35f || durationMs <= 50);

        if (!shortSpike)
        {
            return false;
        }

        float confidence = Math.Clamp(0.55f + (f.SnrDb / 80f) + (f.Intermittency * 0.2f), 0f, 0.95f);
        result = new ClassificationResult(
            SignalCategory.ImpulseSpike,
            confidence,
            $"Short transient ({durationMs:0} ms, SNR {f.SnrDb:0.0} dB)");
        return true;
    }

    private bool TryPowerLineBuzz(ClassificationFeatures f, out ClassificationResult result)
    {
        result = default;
        if (!f.Has50HzHarmonicFamily && !f.Has60HzHarmonicFamily)
        {
            return false;
        }

        string line = f.Has60HzHarmonicFamily ? "60 Hz" : "50 Hz";
        float confidence = Math.Clamp(0.7f + (Math.Min(f.NearbyPeakCount, 6) * 0.04f), 0f, 0.96f);
        result = new ClassificationResult(
            SignalCategory.PowerLineBuzz,
            confidence,
            $"{line} harmonic family ({f.NearbyPeakCount} related peaks)");
        return true;
    }

    private bool TryBroadbandNoise(ClassificationFeatures f, out ClassificationResult result)
    {
        result = default;
        bool occupied = f.PassbandOccupiedFraction >= _config.BroadbandOccupiedFraction;
        bool elevated = f.PassbandFloorElevationDb >= _config.BroadbandFloorElevationDb;
        if (!occupied && !elevated)
        {
            return false;
        }

        // Prefer broadband only when the "peak" is not a clean narrow carrier.
        if (f.BandwidthHz > 0 && f.BandwidthHz <= _config.NarrowBandwidthHz && f.Intermittency <= _config.CarrierMaxIntermittency
            && f.PassbandOccupiedFraction < _config.BroadbandOccupiedFraction + 0.1f)
        {
            return false;
        }

        float confidence = Math.Clamp(
            0.5f
            + (f.PassbandOccupiedFraction * 0.35f)
            + (Math.Clamp(f.PassbandFloorElevationDb / 20f, 0f, 0.25f)),
            0f,
            0.95f);
        result = new ClassificationResult(
            SignalCategory.BroadbandNoise,
            confidence,
            $"Elevated passband (occupied {f.PassbandOccupiedFraction:0%} / floor +{f.PassbandFloorElevationDb:0.0} dB)");
        return true;
    }

    private bool TryFt8Ft4(ClassificationFeatures f, out ClassificationResult result)
    {
        result = default;
        float spacingError = Math.Abs(f.DominantToneSpacingHz - _config.Ft8ToneSpacingHz);
        bool spacingOk = f.DominantToneSpacingHz > 0
            && spacingError <= _config.Ft8ToneSpacingToleranceHz
            && f.NearbyPeakCount >= _config.Ft8MinNearbyPeaks;
        if (!spacingOk)
        {
            return false;
        }

        bool narrow = f.BandwidthHz <= 0 || f.BandwidthHz <= _config.NarrowBandwidthHz * 1.5f;
        if (!narrow)
        {
            return false;
        }

        bool cycleHint = f.CyclePeriodHintSeconds > 0
            && Math.Abs(f.CyclePeriodHintSeconds - _config.Ft8CycleSeconds) <= _config.Ft8CycleToleranceSeconds;

        // Duration in the FT8 TX window (~12.6 s) also counts as a weak cycle hint.
        bool durationHint = f.Duration.TotalSeconds is >= 8 and <= 20;

        float confidence = 0.62f + ((1f - (spacingError / _config.Ft8ToneSpacingToleranceHz)) * 0.2f);
        if (cycleHint || durationHint)
        {
            confidence += 0.1f;
        }

        confidence = Math.Clamp(confidence, 0f, 0.97f);
        result = new ClassificationResult(
            SignalCategory.Ft8Ft4,
            confidence,
            $"Multi-tone ~{f.DominantToneSpacingHz:0.00} Hz spacing ({f.NearbyPeakCount} neighbors)");
        return true;
    }

    private bool TryCw(ClassificationFeatures f, out ClassificationResult result)
    {
        result = default;
        bool veryNarrow = f.BandwidthHz > 0 && f.BandwidthHz <= _config.VeryNarrowBandwidthHz;
        bool keyed = f.Intermittency >= _config.CwMinIntermittency
            && f.Intermittency <= _config.CwMaxIntermittency;
        bool notBuzz = !f.Has50HzHarmonicFamily && !f.Has60HzHarmonicFamily;
        bool notFt8 = f.DominantToneSpacingHz <= 0
            || Math.Abs(f.DominantToneSpacingHz - _config.Ft8ToneSpacingHz) > _config.Ft8ToneSpacingToleranceHz;

        if (!veryNarrow || !keyed || !notBuzz || !notFt8)
        {
            return false;
        }

        if (f.Duration.TotalMilliseconds < _config.CarrierMinDurationMs)
        {
            return false;
        }

        float confidence = Math.Clamp(0.6f + ((1f - f.Intermittency) * 0.15f), 0f, 0.9f);
        result = new ClassificationResult(
            SignalCategory.Cw,
            confidence,
            $"Narrow keyed tone (BW {f.BandwidthHz:0} Hz, intermittency {f.Intermittency:0.00})");
        return true;
    }

    private bool TrySteadyCarrier(ClassificationFeatures f, out ClassificationResult result)
    {
        result = default;
        bool narrow = f.BandwidthHz <= 0 || f.BandwidthHz <= _config.NarrowBandwidthHz;
        bool continuous = f.Intermittency <= _config.CarrierMaxIntermittency;
        bool longEnough = f.Duration.TotalMilliseconds >= _config.CarrierMinDurationMs;
        bool stableEnvelope = f.EnvelopeVariationDb <= 8f;
        bool notMultiTone = f.NearbyPeakCount < _config.Ft8MinNearbyPeaks
            || f.DominantToneSpacingHz <= 0
            || Math.Abs(f.DominantToneSpacingHz - _config.Ft8ToneSpacingHz) > _config.Ft8ToneSpacingToleranceHz;

        if (!narrow || !continuous || !longEnough || !stableEnvelope || !notMultiTone)
        {
            return false;
        }

        if (f.Has50HzHarmonicFamily || f.Has60HzHarmonicFamily)
        {
            return false;
        }

        float confidence = Math.Clamp(
            0.65f + ((1f - f.Intermittency) * 0.2f) - (f.EnvelopeVariationDb / 40f),
            0f,
            0.95f);
        result = new ClassificationResult(
            SignalCategory.SteadyCarrier,
            confidence,
            $"Continuous narrow peak (BW {f.BandwidthHz:0} Hz)");
        return true;
    }

    private bool TrySsbVoice(ClassificationFeatures f, out ClassificationResult result)
    {
        result = default;
        bool wide = f.BandwidthHz >= _config.SsbMinBandwidthHz || f.BandwidthHz >= _config.WideBandwidthHz;
        bool livelyEnvelope = f.EnvelopeVariationDb >= _config.SsbMinEnvelopeVariationDb
            || f.Intermittency >= 0.2f;
        bool notPureToneGrid = f.DominantToneSpacingHz <= 0
            || Math.Abs(f.DominantToneSpacingHz - _config.Ft8ToneSpacingHz) > _config.Ft8ToneSpacingToleranceHz;

        if (!wide || !livelyEnvelope || !notPureToneGrid)
        {
            return false;
        }

        if (f.Has50HzHarmonicFamily || f.Has60HzHarmonicFamily)
        {
            return false;
        }

        float confidence = Math.Clamp(
            0.55f + (Math.Min(f.BandwidthHz, 800f) / 1600f) + (Math.Min(f.EnvelopeVariationDb, 20f) / 40f),
            0f,
            0.9f);
        result = new ClassificationResult(
            SignalCategory.SsbVoice,
            confidence,
            $"Formant-like energy (BW {f.BandwidthHz:0} Hz, envelope Δ{f.EnvelopeVariationDb:0.0} dB)");
        return true;
    }
}
