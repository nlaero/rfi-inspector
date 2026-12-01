using RfiInspector.Analysis;
using Xunit;

namespace RfiInspector.Analysis.Tests;

public sealed class MitigationAdvisorTests
{
    private readonly MitigationAdvisor _advisor = new();

    [Fact]
    public void Build_ProducesThreeSeparateRankedLists()
    {
        var advice = _advisor.Build(SampleDigitalContext());
        Assert.NotEmpty(advice.Digital);
        Assert.NotEmpty(advice.Voice);
        Assert.NotEmpty(advice.Cw);
        Assert.All(advice.Digital, r => Assert.Equal(ModeFamily.Digital, r.ModeFamily));
        Assert.All(advice.Voice, r => Assert.Equal(ModeFamily.Voice, r.ModeFamily));
        Assert.All(advice.Cw, r => Assert.Equal(ModeFamily.Cw, r.ModeFamily));
    }

    [Fact]
    public void Build_DigitalAt28074_RanksWideFilterAndLowDspHigh()
    {
        var advice = _advisor.Build(SampleDigitalContext());
        Assert.Equal(ModeFamily.Digital, advice.DisplayFamily);
        Assert.Contains("Digital", advice.Summary, StringComparison.OrdinalIgnoreCase);

        var digital = advice.Digital.ToList();
        Assert.True(digital.Count >= 4);

        int wideIdx = digital.FindIndex(r => r.Id == "digital-wide-filter");
        int agcIdx = digital.FindIndex(r => r.Id == "digital-agc-nr-nb");
        int voiceNarrowInDigital = digital.FindIndex(r =>
            r.Title.Contains("1.8", StringComparison.Ordinal) && r.Title.Contains("narrow", StringComparison.OrdinalIgnoreCase));

        Assert.True(wideIdx >= 0);
        Assert.True(agcIdx >= 0);
        Assert.Equal(MitigationPriority.High, digital[wideIdx].Priority);
        Assert.Equal(MitigationPriority.High, digital[agcIdx].Priority);
        Assert.True(wideIdx < digital.Count - 1);
        Assert.Equal(-1, voiceNarrowInDigital);

        // Voice list still has narrow filter for peek tab.
        Assert.Contains(advice.Voice, r => r.Id == "voice-narrow-filter");
    }

    [Fact]
    public void Build_ExcludesLegitimateTrafficFromBias()
    {
        var tracks = new List<MitigationTrackInfo>
        {
            new(1, 1500, 40, SignalCategory.Ft8Ft4, 15_000),
            new(2, 800, 65, SignalCategory.PowerLineBuzz, 40_000),
        };
        var ctx = new MitigationContext(
            tracks,
            28_074_000,
            "USB",
            ModeFamily.Digital,
            ModeFamily.Digital,
            activeInterfererCount: 1);
        var advice = _advisor.Build(ctx);
        Assert.Contains(advice.Digital, r => r.Id == "digital-keep-dial");
        Assert.DoesNotContain(advice.Summary, "FT8/FT4", StringComparison.Ordinal);
    }

    [Fact]
    public void Build_NeverMarksQsyOrWsjtxAutoApplicable()
    {
        var advice = _advisor.Build(SampleDigitalContext());
        Assert.All(
            advice.Digital.Concat(advice.Voice).Concat(advice.Cw),
            r =>
            {
                if (r.Id.Contains("keep-dial", StringComparison.Ordinal)
                    || r.Id.Contains("quiet-slices", StringComparison.Ordinal)
                    || r.Id.Contains("af-level", StringComparison.Ordinal)
                    || r.Id.Contains("passband", StringComparison.Ordinal))
                {
                    Assert.False(r.AutoApplicable);
                }
            });
    }

    [Fact]
    public void HeaderLine_SpellsOutHamRadioDeluxe()
    {
        var advice = _advisor.Build(SampleDigitalContext());
        string header = advice.HeaderLine(28_074_000);
        Assert.Contains("Ham Radio Deluxe", header, StringComparison.Ordinal);
        Assert.DoesNotContain("HRD", header, StringComparison.Ordinal);
        Assert.Contains("Digital", header, StringComparison.Ordinal);
    }

    private static MitigationContext SampleDigitalContext()
    {
        var tracks = new List<MitigationTrackInfo>
        {
            new(1, 689, 70, SignalCategory.PowerLineBuzz, 60_000),
            new(2, 838, 68, SignalCategory.PowerLineBuzz, 55_000),
            new(3, 1125, 62, SignalCategory.ImpulseSpike, 50),
            new(4, 1334, 64, SignalCategory.BroadbandNoise, 80_000),
            new(5, 1768, 63, SignalCategory.BroadbandNoise, 45_000),
            new(6, 1495, 66, SignalCategory.SteadyCarrier, 120_000),
            new(7, 900, 61, SignalCategory.BroadbandNoise, 30_000),
            new(8, 1100, 60, SignalCategory.BroadbandNoise, 25_000),
            new(9, 1300, 59, SignalCategory.PowerLineBuzz, 20_000),
            new(10, 1500, 58, SignalCategory.BroadbandNoise, 22_000),
            new(11, 1700, 57, SignalCategory.BroadbandNoise, 18_000),
            new(12, 1900, 56, SignalCategory.ImpulseSpike, 40),
            new(13, 2100, 55, SignalCategory.BroadbandNoise, 15_000),
            new(14, 500, 54, SignalCategory.PowerLineBuzz, 40_000),
            new(15, 2200, 53, SignalCategory.BroadbandNoise, 12_000),
            new(16, 2400, 52, SignalCategory.BroadbandNoise, 10_000),
            new(17, 600, 51, SignalCategory.PowerLineBuzz, 35_000),
            new(18, 750, 50, SignalCategory.BroadbandNoise, 28_000),
            new(19, 950, 49, SignalCategory.BroadbandNoise, 16_000),
            new(20, 1050, 48, SignalCategory.ImpulseSpike, 30),
            new(21, 1250, 47, SignalCategory.BroadbandNoise, 14_000),
            new(22, 1450, 46, SignalCategory.SteadyCarrier, 90_000),
        };

        return new MitigationContext(
            tracks,
            dialHz: 28_074_000,
            catMode: "USB",
            resolvedFamily: ModeFamily.Digital,
            displayFamily: ModeFamily.Digital,
            activeInterfererCount: 22,
            viewMaxHz: 3000,
            snrThresholdDb: 12,
            rmsDbFs: -19f,
            peakDbFs: -6f);
    }
}
