namespace RfiInspector.Analysis;

/// <summary>
/// Builds three separately ranked mitigation recommendation lists (Digital / Voice / CW)
/// from live or SQLite-derived interferer data.
/// </summary>
public sealed class MitigationAdvisor
{
    /// <summary>Machine control names used when a radio exposes them via Ham Radio Deluxe.</summary>
    public static class Controls
    {
        public const string Agc = "AGC";
        public const string NoiseReduction = "NR";
        public const string NoiseBlanker = "NB";
        public const string FilterWidth = "Filter";
        public const string Notch = "Notch";
    }

    public MitigationAdvice Build(MitigationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var interferers = context.Tracks
            .Where(t => !t.IsLegitimateTraffic)
            .ToList();

        var stats = Analyze(interferers, context);
        var resolution = ModeFamilyResolver.Resolve(context.CatMode, context.DialHz);

        var digital = BuildDigital(context, stats);
        var voice = BuildVoice(context, stats);
        var cw = BuildCw(context, stats);

        string summary = BuildSummary(context, stats, context.DisplayFamily);

        return new MitigationAdvice(
            resolution,
            context.DisplayFamily,
            summary,
            Rank(digital),
            Rank(voice),
            Rank(cw));
    }

    private static List<MitigationRecommendation> Rank(List<MitigationRecommendation> items) =>
        items
            .OrderBy(r => r.Priority)
            .ThenBy(r => r.Id, StringComparer.Ordinal)
            .ToList();

    private static PassbandStats Analyze(IReadOnlyList<MitigationTrackInfo> interferers, MitigationContext ctx)
    {
        int active = interferers.Count(t => t.IsActive);
        if (active == 0)
        {
            active = ctx.ActiveInterfererCount;
        }

        int powerLine = interferers.Count(t => t.Category == SignalCategory.PowerLineBuzz);
        int broadband = interferers.Count(t => t.Category == SignalCategory.BroadbandNoise);
        int impulse = interferers.Count(t => t.Category == SignalCategory.ImpulseSpike);
        int steady = interferers.Count(t => t.Category == SignalCategory.SteadyCarrier);

        var speechBand = interferers
            .Where(t => t.AudioHz is >= 300 and <= 2700)
            .OrderByDescending(t => t.SnrDb)
            .ToList();

        var midBand = interferers
            .Where(t => t.AudioHz is >= 500 and <= 2000)
            .ToList();

        double midAvgSnr = midBand.Count > 0 ? midBand.Average(t => t.SnrDb) : 0;
        bool dense = active >= 8 || interferers.Count >= 12;
        bool hotAudio = ctx.PeakDbFs is float peak && peak > -10f;

        var strongestSteady = interferers
            .Where(t =>
                t.Category is SignalCategory.PowerLineBuzz or SignalCategory.SteadyCarrier
                    or SignalCategory.BroadbandNoise
                && t.DurationMs >= 10_000)
            .OrderByDescending(t => t.SnrDb)
            .Take(5)
            .ToList();

        return new PassbandStats(
            active,
            powerLine,
            broadband,
            impulse,
            steady,
            dense,
            hotAudio,
            midAvgSnr,
            speechBand,
            strongestSteady);
    }

    private static string BuildSummary(MitigationContext ctx, PassbandStats stats, ModeFamily family)
    {
        string density = stats.Dense
            ? $"Local RFI looks dense across the passband (~{stats.ActiveCount} active interferers)"
            : stats.ActiveCount > 0
                ? $"Tracking ~{stats.ActiveCount} interferer(s) in the current window"
                : "No strong interferers in the current window yet";

        string classes = DescribeDominant(stats);
        string focus = family switch
        {
            ModeFamily.Digital =>
                "For Digital, prioritize a wide filter, clean tones, and level control — do not apply Voice-style narrow filters.",
            ModeFamily.Voice =>
                "For Voice, prioritize intelligibility: filter width, notch on steady buzz, light NB, cautious NR.",
            ModeFamily.Cw =>
                "For CW, prioritize a narrow pitch-centered filter, light NB, and NR off.",
            _ => string.Empty,
        };

        return $"{density}. {classes} {focus}".Trim();
    }

    private static string DescribeDominant(PassbandStats stats)
    {
        var parts = new List<string>();
        if (stats.Broadband > 0)
        {
            parts.Add("broadband");
        }

        if (stats.PowerLine > 0)
        {
            parts.Add("power-line / buzz");
        }

        if (stats.Impulse > 0)
        {
            parts.Add("impulse spikes");
        }

        if (stats.Steady > 0)
        {
            parts.Add("steady carriers");
        }

        if (parts.Count == 0)
        {
            return "Class mix is still settling.";
        }

        return "Dominant classes: " + string.Join(", ", parts) + ".";
    }

    private static List<MitigationRecommendation> BuildDigital(MitigationContext ctx, PassbandStats stats)
    {
        var list = new List<MitigationRecommendation>();
        string dial = ctx.DialHz > 0 ? $"{ctx.DialHz / 1_000_000d:0.000} MHz" : "current dial";

        list.Add(new MitigationRecommendation(
            "digital-keep-dial",
            ModeFamily.Digital,
            $"Keep {dial} {ctx.CatMode}",
            "Stay on the active digital channel; do not retune away from an active decode/QSO to escape RFI.",
            "VFO / dial",
            "Do not QSY (manual only if hunting a quieter slice)",
            MitigationPriority.High,
            autoApplicable: false,
            caveat: "Optional quieter-slice hunt must never be auto-applied."));

        list.Add(new MitigationRecommendation(
            "digital-wide-filter",
            ModeFamily.Digital,
            "Keep a wide DATA/USB filter",
            stats.Dense
                ? $"~{stats.ActiveCount} tracks fill the passband; FT8/digital needs most of 200–2900 Hz."
                : "Digital modes need a wide decode passband; avoid voice-narrow widths.",
            "IF filter width",
            "~2.7–3.0 kHz (or radio DATA filter)",
            MitigationPriority.High,
            autoApplicable: true,
            caveat: "Voice-narrow filters would hurt FT8 — see Voice tab if you switch to phone.",
            machineControlName: Controls.FilterWidth,
            machineValue: "2700"));

        var dspPriority = stats.Dense || stats.Broadband > 0 || stats.PowerLine > 0
            ? MitigationPriority.High
            : MitigationPriority.Medium;
        list.Add(new MitigationRecommendation(
            "digital-agc-nr-nb",
            ModeFamily.Digital,
            "AGC Fast or Off; NR/NB off or minimal",
            "DSP that warps FSK/PSK tones hurts digital decode more than it helps against broadband/power-line hash.",
            "AGC / NR / NB",
            "AGC Fast (or Off); NR Off; NB Off",
            dspPriority,
            autoApplicable: true,
            machineControlName: Controls.Agc,
            machineValue: "Fast"));

        list.Add(new MitigationRecommendation(
            "digital-nr-off",
            ModeFamily.Digital,
            "Noise reduction off",
            "NR smears tone integrity for FT8/RTTY/PSK; leave it off for Digital.",
            "Noise reduction",
            "Off",
            dspPriority,
            autoApplicable: true,
            machineControlName: Controls.NoiseReduction,
            machineValue: "Off"));

        if (stats.MidAvgSnr >= ctx.SnrThresholdDb || stats.Dense)
        {
            list.Add(new MitigationRecommendation(
                "digital-quiet-slices",
                ModeFamily.Digital,
                "Decode in quieter audio slices",
                stats.MidAvgSnr > 0
                    ? $"Mid-band (~500–2000 Hz) averages ~{stats.MidAvgSnr:0} dB SNR — favor a clearer Rx offset in the digi app without moving the radio VFO."
                    : "Favor a clearer decode offset inside the existing passband without moving the radio VFO.",
                "WSJT-X / digi Rx offset",
                "Pick a quieter audio-Hz slice (manual)",
                MitigationPriority.Medium,
                autoApplicable: false,
                caveat: "Never auto-change WSJT-X."));
        }

        if (stats.HotAudio || ctx.PeakDbFs is not null)
        {
            string levelNote = ctx.PeakDbFs is float p
                ? $"Peak ~{p:0} dBFS on the capture path"
                : "Watch AF into the digi app";
            list.Add(new MitigationRecommendation(
                "digital-af-level",
                ModeFamily.Digital,
                "Level into WSJT-X / digi app",
                $"{levelNote}; lower radio AF slightly if peaks are hot. Manual only.",
                "AF / USB codec level",
                "Reduce AF so digi peaks stay out of clipping",
                MitigationPriority.Medium,
                autoApplicable: false,
                caveat: "Manual only — never auto-change WSJT-X."));
        }

        var killer = stats.StrongestSteady.FirstOrDefault(t => t.DurationMs >= 30_000 && t.SnrDb >= 50);
        if (killer is not null)
        {
            list.Add(new MitigationRecommendation(
                "digital-single-notch",
                ModeFamily.Digital,
                $"Single notch only if on decode offset (~{killer.AudioHz:0} Hz)",
                $"Long-lived {killer.Category} at ~{killer.AudioHz:0} Hz (~{killer.SnrDb:0} dB). Notch only if it sits on your decode tone; do not notch-hunt every BroadbandNoise track.",
                "Notch 1",
                $"Notch ~{killer.AudioHz:0} Hz (manual verify)",
                MitigationPriority.Low,
                autoApplicable: false,
                caveat: "Careful on Digital — notch can remove wanted tones.",
                machineControlName: Controls.Notch,
                machineValue: $"{killer.AudioHz:0}"));
        }
        else
        {
            list.Add(new MitigationRecommendation(
                "digital-single-notch",
                ModeFamily.Digital,
                "Single notch for a killer tone only",
                "Reserve notch for one steady carrier on your decode offset; skip notch-storms on broadband.",
                "Notch 1",
                "Use only if a steady tone sits on the decode offset",
                MitigationPriority.Low,
                autoApplicable: false));
        }

        return list;
    }

    private static List<MitigationRecommendation> BuildVoice(MitigationContext ctx, PassbandStats stats)
    {
        var list = new List<MitigationRecommendation>();

        var filterPriority = stats.Dense ? MitigationPriority.High : MitigationPriority.Medium;
        list.Add(new MitigationRecommendation(
            "voice-narrow-filter",
            ModeFamily.Voice,
            "Narrow IF filter slightly",
            stats.Dense
                ? $"~{stats.ActiveCount} tracks fill 0–{ctx.ViewMaxHz:0} Hz — ~1.8–2.1 kHz helps intelligibility."
                : "A moderately narrow SSB filter centered on speech improves SNR.",
            "IF filter width",
            "~1.8–2.1 kHz centered on desired pitch",
            filterPriority,
            autoApplicable: true,
            caveat: "Not for FT8/digital on a digi dial — see Digital tab.",
            machineControlName: Controls.FilterWidth,
            machineValue: "1800"));

        if (stats.SpeechBand.Count > 0)
        {
            var top = stats.SpeechBand.Take(2).ToList();
            string offsets = string.Join(" and/or ", top.Select(t => $"~{t.AudioHz:0} Hz"));
            list.Add(new MitigationRecommendation(
                "voice-notch-buzz",
                ModeFamily.Voice,
                $"Notch {offsets}",
                $"Persistent {top[0].Category} in the speech band (~{top[0].SnrDb:0} dB).",
                "Notch",
                $"Notch {offsets}",
                MitigationPriority.High,
                autoApplicable: true,
                machineControlName: Controls.Notch,
                machineValue: $"{top[0].AudioHz:0}"));
        }
        else
        {
            list.Add(new MitigationRecommendation(
                "voice-notch-buzz",
                ModeFamily.Voice,
                "Notch strongest steady buzz in the speech band",
                "When power-line / carrier offsets appear between ~300–2700 Hz, notch the strongest steady line.",
                "Notch",
                "Notch strongest steady offset in speech band",
                MitigationPriority.Medium,
                autoApplicable: false));
        }

        var nbPriority = stats.Impulse > 0 ? MitigationPriority.Medium : MitigationPriority.Low;
        list.Add(new MitigationRecommendation(
            "voice-nb-low",
            ModeFamily.Voice,
            "Noise blanker low",
            stats.Impulse > 0
                ? "Impulse / spike activity present — start NB at minimum and raise only if ticks remain."
                : "Keep NB low unless tick interference appears.",
            "Noise blanker",
            "Low / minimum",
            nbPriority,
            autoApplicable: true,
            machineControlName: Controls.NoiseBlanker,
            machineValue: "Low"));

        list.Add(new MitigationRecommendation(
            "voice-nr-mild",
            ModeFamily.Voice,
            "NR mild or off first",
            stats.Broadband > 0
                ? "BroadbandNoise is widespread — heavy NR smears voice; try mild/off first."
                : "Start with NR mild or off; increase only if speech stays clear.",
            "Noise reduction",
            "Mild or Off",
            MitigationPriority.Medium,
            autoApplicable: true,
            machineControlName: Controls.NoiseReduction,
            machineValue: "Off"));

        list.Add(new MitigationRecommendation(
            "voice-agc-fast",
            ModeFamily.Voice,
            "AGC Fast / Mid",
            "Avoid Slow AGC pumping on buzz + spikes.",
            "AGC",
            "Fast or Mid",
            MitigationPriority.Medium,
            autoApplicable: true,
            machineControlName: Controls.Agc,
            machineValue: "Fast"));

        if (stats.HotAudio || ctx.PeakDbFs is not null)
        {
            string levelNote = ctx.PeakDbFs is float p ? $"Peak ~{p:0} dBFS" : "Watch AF peaks";
            list.Add(new MitigationRecommendation(
                "voice-af-level",
                ModeFamily.Voice,
                "AF / USB codec level",
                $"{levelNote} — lower radio AF if the USB Audio path is hot.",
                "AF gain",
                "Reduce AF to avoid clipping",
                MitigationPriority.Low,
                autoApplicable: false));
        }

        return list;
    }

    private static List<MitigationRecommendation> BuildCw(MitigationContext ctx, PassbandStats stats)
    {
        var list = new List<MitigationRecommendation>();

        list.Add(new MitigationRecommendation(
            "cw-narrow-filter",
            ModeFamily.Cw,
            "Narrow CW filter (250–500 Hz)",
            stats.Dense
                ? "Dense hash across the passband — CW wins by rejecting most of it. Center on preferred pitch."
                : "Use a narrow CW filter centered on sidetone / pitch.",
            "CW filter width",
            "250–500 Hz (radio-dependent)",
            MitigationPriority.High,
            autoApplicable: true,
            machineControlName: Controls.FilterWidth,
            machineValue: "500"));

        string cluster = stats.MidAvgSnr > 0
            ? "Steer the CW window away from strongest mid-band noise (~800–1800 Hz) without dumping an in-progress QSO VFO unless hunting."
            : "Use IF shift / passband tune so the worst cluster sits outside the CW filter.";
        list.Add(new MitigationRecommendation(
            "cw-passband-shift",
            ModeFamily.Cw,
            "Passband / IF shift off worst cluster",
            cluster,
            "IF shift / passband tune",
            "Shift passband off the worst cluster (no blind QSY)",
            MitigationPriority.High,
            autoApplicable: false,
            caveat: "Do not abandon an active QSO VFO unless clearly hunting a quieter slice."));

        if (stats.StrongestSteady.Count > 0)
        {
            var line = stats.StrongestSteady[0];
            list.Add(new MitigationRecommendation(
                "cw-notch-one",
                ModeFamily.Cw,
                $"Notch one steady line in-filter (~{line.AudioHz:0} Hz)",
                $"If pitch lands on a steady {line.Category} (~{line.SnrDb:0} dB), notch that single line only.",
                "Notch",
                $"Notch ~{line.AudioHz:0} Hz when in-filter",
                MitigationPriority.Medium,
                autoApplicable: true,
                machineControlName: Controls.Notch,
                machineValue: $"{line.AudioHz:0}"));
        }
        else
        {
            list.Add(new MitigationRecommendation(
                "cw-notch-one",
                ModeFamily.Cw,
                "Notch one steady line in-filter only",
                "Skip notch-storm on broadband; notch only a single steady carrier inside the CW width.",
                "Notch",
                "Single in-filter notch only",
                MitigationPriority.Medium,
                autoApplicable: false));
        }

        list.Add(new MitigationRecommendation(
            "cw-nb-min",
            ModeFamily.Cw,
            "NB minimum for ticks",
            stats.Impulse > 0
                ? "ImpulseSpike present — start NB at minimum; raise only if needed."
                : "Keep NB at minimum unless tick interference appears.",
            "Noise blanker",
            "Minimum",
            MitigationPriority.Medium,
            autoApplicable: true,
            machineControlName: Controls.NoiseBlanker,
            machineValue: "Min"));

        list.Add(new MitigationRecommendation(
            "cw-nr-off",
            ModeFamily.Cw,
            "NR off",
            "Broadband NR smears weak CW — leave NR off.",
            "Noise reduction",
            "Off",
            MitigationPriority.Medium,
            autoApplicable: true,
            machineControlName: Controls.NoiseReduction,
            machineValue: "Off"));

        list.Add(new MitigationRecommendation(
            "cw-agc-fast",
            ModeFamily.Cw,
            "AGC Fast",
            "Matches bursty spikes + steady buzz; avoid Slow.",
            "AGC",
            "Fast (or radio CW-AGC)",
            MitigationPriority.Low,
            autoApplicable: true,
            machineControlName: Controls.Agc,
            machineValue: "Fast"));

        return list;
    }

    private sealed record PassbandStats(
        int ActiveCount,
        int PowerLine,
        int Broadband,
        int Impulse,
        int Steady,
        bool Dense,
        bool HotAudio,
        double MidAvgSnr,
        IReadOnlyList<MitigationTrackInfo> SpeechBand,
        IReadOnlyList<MitigationTrackInfo> StrongestSteady);
}
