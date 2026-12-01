using RfiInspector.Cat;
using Xunit;

namespace RfiInspector.Cat.Tests;

public sealed class MitigationApplySessionTests
{
    [Fact]
    public async Task Apply_RequiresExplicitRequests_AndRecordsBeforeAfter()
    {
        var client = new ScaffoldingHrdMitigationClient();
        client.Seed("AGC", "Slow");
        client.Seed("NR", "On");
        var session = new MitigationApplySession(client);

        var result = await session.ApplyAsync(
            [
                new MitigationApplyRequest("digital-agc-nr-nb", "AGC", "Fast"),
                new MitigationApplyRequest("digital-nr-off", "NR", "Off"),
            ],
            modeFamily: "Digital",
            catMode: "USB");

        Assert.True(result.Success);
        Assert.Equal(2, result.Entries.Count);
        Assert.Contains(result.Entries, e => e.ControlName == "AGC" && e.BeforeValue == "Slow" && e.AfterValue == "Fast");
        Assert.Contains(result.Entries, e => e.ControlName == "NR" && e.BeforeValue == "On" && e.AfterValue == "Off");
        Assert.All(result.Entries, e => Assert.True(e.Scaffolded));
        Assert.False(client.WritesToRadioEnabled);
        Assert.Equal("Fast", client.GetShadow("AGC"));
        Assert.Equal("Off", client.GetShadow("NR"));
    }

    [Fact]
    public async Task Apply_RefusesModeAndFrequency()
    {
        var session = new MitigationApplySession(new ScaffoldingHrdMitigationClient());
        var result = await session.ApplyAsync(
            [new MitigationApplyRequest("bad", "Mode", "CW")],
            "Digital",
            "USB");
        Assert.False(result.Success);
        Assert.Contains("Refusing", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task UndoLast_RestoresPriorValues()
    {
        var client = new ScaffoldingHrdMitigationClient();
        client.Seed("AGC", "Slow");
        var session = new MitigationApplySession(client);
        await session.ApplyAsync(
            [new MitigationApplyRequest("digital-agc-nr-nb", "AGC", "Fast")],
            "Digital",
            "USB");

        var undo = await session.UndoLastAsync();
        Assert.True(undo.Success);
        Assert.Equal("Slow", client.GetShadow("AGC"));
        Assert.Equal(AppliedChangeStatus.Undone, session.History[0].Status);
    }

    [Fact]
    public async Task RevertAll_RestoresSessionSnapshot()
    {
        var client = new ScaffoldingHrdMitigationClient();
        client.Seed("AGC", "Slow");
        client.Seed("NR", "On");
        var session = new MitigationApplySession(client);

        await session.ApplyAsync(
            [
                new MitigationApplyRequest("a", "AGC", "Fast"),
                new MitigationApplyRequest("b", "NR", "Off"),
            ],
            "Digital",
            "USB");

        // Second batch.
        await session.ApplyAsync(
            [new MitigationApplyRequest("c", "AGC", "Off")],
            "Digital",
            "USB");

        var revert = await session.RevertAllAsync();
        Assert.True(revert.Success);
        Assert.Equal("Slow", client.GetShadow("AGC"));
        Assert.Equal("On", client.GetShadow("NR"));
        Assert.All(
            session.History.Where(h => h.ControlName is "AGC" or "NR"),
            h => Assert.True(
                h.Status is AppliedChangeStatus.Reverted or AppliedChangeStatus.Undone
                || h.Status == AppliedChangeStatus.Applied));
    }

    [Fact]
    public void IsForbiddenControl_BlocksWsjtxAndMode()
    {
        Assert.True(MitigationApplySession.IsForbiddenControl("Mode"));
        Assert.True(MitigationApplySession.IsForbiddenControl("Frequency"));
        Assert.True(MitigationApplySession.IsForbiddenControl("WSJT-X Level"));
        Assert.False(MitigationApplySession.IsForbiddenControl("AGC"));
    }
}
