namespace RfiInspector.Analysis;

/// <summary>
/// Rule-based (and future ML) signal categories for tracked detections.
/// </summary>
public enum SignalCategory
{
    /// <summary>Fallback when no rule matches confidently.</summary>
    Unknown = 0,

    /// <summary>FT8/FT4-like: multi-tone ~6.25 Hz spacing, ~15 s cadence hints, narrow BW.</summary>
    Ft8Ft4,

    /// <summary>Narrow keyed continuous-wave tone.</summary>
    Cw,

    /// <summary>SSB voice-like: formant energy, rapid envelope, no steady pure tones.</summary>
    SsbVoice,

    /// <summary>Continuous narrow carrier peak.</summary>
    SteadyCarrier,

    /// <summary>Power-line buzz: 50/60 Hz harmonic family.</summary>
    PowerLineBuzz,

    /// <summary>Elevated noise floor across the passband.</summary>
    BroadbandNoise,

    /// <summary>Short high-amplitude transient / spike.</summary>
    ImpulseSpike,
}
