using RfiInspector.Logging;
using Xunit;

namespace RfiInspector.Logging.Tests;

public sealed class SqliteMitigationStoreTests : IDisposable
{
    private readonly string _dir;
    private readonly string _dbPath;

    public SqliteMitigationStoreTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "rfi-inspector-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _dbPath = Path.Combine(_dir, "events.db");
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_dir))
            {
                Directory.Delete(_dir, recursive: true);
            }
        }
        catch
        {
            // Best-effort.
        }
    }

    [Fact]
    public void SnapshotAndAppliedChanges_RoundTrip()
    {
        using var store = new SqliteMitigationStore(_dbPath);
        string session = Guid.NewGuid().ToString("N");
        store.SaveSnapshot(
            session,
            "Digital",
            "USB",
            new Dictionary<string, string>
            {
                ["AGC"] = "Slow",
                ["NR"] = "On",
            });

        var snap = store.LoadSnapshot(session);
        Assert.Equal("Slow", snap["AGC"]);
        Assert.Equal("On", snap["NR"]);

        long id = store.InsertAppliedChange(new MitigationChangeRecord
        {
            Utc = DateTimeOffset.UtcNow,
            SessionId = session,
            BatchId = "batch1",
            ModeFamily = "Digital",
            CatMode = "USB",
            RecommendationId = "digital-agc-nr-nb",
            ControlName = "AGC",
            BeforeValue = "Slow",
            AfterValue = "Fast",
            Status = "Applied",
            Message = "ok",
            Scaffolded = true,
        });
        Assert.True(id > 0);

        var recent = store.GetRecentChanges(10);
        Assert.Contains(recent, r => r.ControlName == "AGC" && r.AfterValue == "Fast" && r.Scaffolded);

        store.UpdateAppliedChangeStatus("AGC", session, "Undone", "Undone");
        recent = store.GetRecentChanges(10);
        Assert.Contains(recent, r => r.ControlName == "AGC" && r.Status == "Undone");
    }
}
