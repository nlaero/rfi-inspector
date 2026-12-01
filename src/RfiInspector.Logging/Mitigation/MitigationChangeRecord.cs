namespace RfiInspector.Logging;

/// <summary>Durable row for an applied / undone / reverted mitigation change.</summary>
public sealed class MitigationChangeRecord
{
    public long Id { get; init; }

    public DateTimeOffset Utc { get; init; }

    public string SessionId { get; init; } = string.Empty;

    public string BatchId { get; init; } = string.Empty;

    public string ModeFamily { get; init; } = string.Empty;

    public string CatMode { get; init; } = string.Empty;

    public string RecommendationId { get; init; } = string.Empty;

    public string ControlName { get; init; } = string.Empty;

    public string BeforeValue { get; init; } = string.Empty;

    public string AfterValue { get; init; } = string.Empty;

    public string Status { get; init; } = "Applied";

    public string? Message { get; init; }

    public bool Scaffolded { get; init; }
}

/// <summary>One control value from a pre-apply session snapshot.</summary>
public sealed class MitigationSnapshotRecord
{
    public long Id { get; init; }

    public DateTimeOffset Utc { get; init; }

    public string SessionId { get; init; } = string.Empty;

    public string ModeFamily { get; init; } = string.Empty;

    public string CatMode { get; init; } = string.Empty;

    public string ControlName { get; init; } = string.Empty;

    public string ControlValue { get; init; } = string.Empty;
}
