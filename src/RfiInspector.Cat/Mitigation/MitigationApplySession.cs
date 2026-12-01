namespace RfiInspector.Cat;

/// <summary>
/// Tracks an opt-in apply session: pre-apply snapshot, applied batches, Undo, and Revert all.
/// Does not change radio mode or frequency.
/// </summary>
public sealed class MitigationApplySession
{
    private readonly IHrdMitigationClient _client;
    private readonly List<AppliedChangeEntry> _history = new();
    private readonly List<ApplyBatch> _batches = new();
    private IReadOnlyDictionary<string, string>? _sessionSnapshot;
    private string _sessionId = Guid.NewGuid().ToString("N");

    public MitigationApplySession(IHrdMitigationClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    public string SessionId => _sessionId;

    public IReadOnlyList<AppliedChangeEntry> History => _history;

    public bool HasActiveChanges => _history.Any(h => h.Status == AppliedChangeStatus.Applied);

    public bool CanUndo => _batches.Any(b => b.Entries.Any(e => e.Status == AppliedChangeStatus.Applied));

    /// <summary>
    /// Captures current control values before the first apply in this session.
    /// </summary>
    public async Task EnsureSnapshotAsync(
        IEnumerable<string> controlNames,
        CancellationToken cancellationToken = default)
    {
        if (_sessionSnapshot is not null)
        {
            return;
        }

        _sessionSnapshot = await _client.SnapshotAsync(controlNames, cancellationToken)
            .ConfigureAwait(false);
    }

    public IReadOnlyDictionary<string, string>? SessionSnapshot => _sessionSnapshot;

    /// <summary>
    /// Applies selected auto-applicable recommendations. Caller must have confirmed
    /// and verified Settings allow-apply is on.
    /// </summary>
    public async Task<ApplyBatchResult> ApplyAsync(
        IReadOnlyList<MitigationApplyRequest> requests,
        string modeFamily,
        string catMode,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requests);
        if (requests.Count == 0)
        {
            return new ApplyBatchResult(false, "No recommendations selected.", Array.Empty<AppliedChangeEntry>());
        }

        // Refuse mode / frequency controls unconditionally.
        foreach (var req in requests)
        {
            if (IsForbiddenControl(req.ControlName))
            {
                return new ApplyBatchResult(
                    false,
                    $"Refusing to change '{req.ControlName}' — mode and frequency are never auto-applied.",
                    Array.Empty<AppliedChangeEntry>());
            }
        }

        await EnsureSnapshotAsync(requests.Select(r => r.ControlName), cancellationToken)
            .ConfigureAwait(false);

        string batchId = Guid.NewGuid().ToString("N");
        var applied = new List<AppliedChangeEntry>();
        DateTimeOffset utc = DateTimeOffset.UtcNow;

        foreach (var req in requests)
        {
            var write = await _client.TrySetAsync(req.ControlName, req.TargetValue, cancellationToken)
                .ConfigureAwait(false);
            var entry = new AppliedChangeEntry(
                id: Guid.NewGuid().ToString("N"),
                batchId: batchId,
                sessionId: _sessionId,
                utc: utc,
                modeFamily: modeFamily,
                catMode: catMode,
                recommendationId: req.RecommendationId,
                controlName: write.ControlName,
                beforeValue: write.BeforeValue ?? "(unread)",
                afterValue: write.AfterValue,
                status: write.Success ? AppliedChangeStatus.Applied : AppliedChangeStatus.Failed,
                message: write.Message,
                scaffolded: write.Scaffolded);

            _history.Insert(0, entry);
            if (write.Success)
            {
                applied.Add(entry);
            }
        }

        if (applied.Count > 0)
        {
            _batches.Add(new ApplyBatch(batchId, applied));
        }

        bool ok = applied.Count > 0;
        string message = ok
            ? $"Applied {applied.Count} change(s)" + (_client.WritesToRadioEnabled
                ? " via Ham Radio Deluxe."
                : " (local scaffolding — Ham Radio Deluxe not modified).")
            : "No changes were applied.";
        return new ApplyBatchResult(ok, message, applied);
    }

    /// <summary>Restores values from the most recent successful apply batch.</summary>
    public async Task<ApplyBatchResult> UndoLastAsync(CancellationToken cancellationToken = default)
    {
        var batch = _batches.LastOrDefault(b => b.Entries.Any(e => e.Status == AppliedChangeStatus.Applied));
        if (batch is null)
        {
            return new ApplyBatchResult(false, "Nothing to undo.", Array.Empty<AppliedChangeEntry>());
        }

        var undone = new List<AppliedChangeEntry>();
        // Reverse order within the batch.
        foreach (var entry in batch.Entries.AsEnumerable().Reverse())
        {
            if (entry.Status != AppliedChangeStatus.Applied)
            {
                continue;
            }

            var write = await _client.TrySetAsync(entry.ControlName, entry.BeforeValue, cancellationToken)
                .ConfigureAwait(false);
            entry.Status = write.Success ? AppliedChangeStatus.Undone : AppliedChangeStatus.Failed;
            entry.Message = write.Success
                ? "Undone"
                : $"Undo failed: {write.Message}";
            undone.Add(entry);
        }

        return new ApplyBatchResult(
            undone.Count > 0,
            undone.Count > 0 ? $"Undid {undone.Count} change(s)." : "Undo failed.",
            undone);
    }

    /// <summary>Restores the full pre-session snapshot and marks active rows Reverted.</summary>
    public async Task<ApplyBatchResult> RevertAllAsync(CancellationToken cancellationToken = default)
    {
        if (_sessionSnapshot is null || _sessionSnapshot.Count == 0)
        {
            return new ApplyBatchResult(false, "No session snapshot to revert.", Array.Empty<AppliedChangeEntry>());
        }

        var reverted = new List<AppliedChangeEntry>();
        foreach (var pair in _sessionSnapshot)
        {
            if (IsForbiddenControl(pair.Key))
            {
                continue;
            }

            var write = await _client.TrySetAsync(pair.Key, pair.Value, cancellationToken)
                .ConfigureAwait(false);
            if (!write.Success)
            {
                continue;
            }

            // Mark matching applied history rows.
            foreach (var entry in _history.Where(h =>
                         h.Status == AppliedChangeStatus.Applied
                         && string.Equals(h.ControlName, pair.Key, StringComparison.OrdinalIgnoreCase)))
            {
                entry.Status = AppliedChangeStatus.Reverted;
                entry.Message = "Reverted to session snapshot";
                reverted.Add(entry);
            }
        }

        _batches.Clear();
        return new ApplyBatchResult(
            true,
            $"Reverted session snapshot ({_sessionSnapshot.Count} control(s)).",
            reverted);
    }

    public void ResetSession()
    {
        _history.Clear();
        _batches.Clear();
        _sessionSnapshot = null;
        _sessionId = Guid.NewGuid().ToString("N");
    }

    public static bool IsForbiddenControl(string? controlName)
    {
        if (string.IsNullOrWhiteSpace(controlName))
        {
            return true;
        }

        string n = controlName.Trim();
        return n.Equals("Mode", StringComparison.OrdinalIgnoreCase)
               || n.Equals("Main Mode", StringComparison.OrdinalIgnoreCase)
               || n.Equals("Mode A", StringComparison.OrdinalIgnoreCase)
               || n.Equals("Frequency", StringComparison.OrdinalIgnoreCase)
               || n.Equals("VFO", StringComparison.OrdinalIgnoreCase)
               || n.Equals("Dial", StringComparison.OrdinalIgnoreCase)
               || n.Contains("WSJT", StringComparison.OrdinalIgnoreCase);
    }

    private sealed class ApplyBatch
    {
        public ApplyBatch(string batchId, List<AppliedChangeEntry> entries)
        {
            BatchId = batchId;
            Entries = entries;
        }

        public string BatchId { get; }

        public List<AppliedChangeEntry> Entries { get; }
    }
}

public sealed class MitigationApplyRequest
{
    public MitigationApplyRequest(string recommendationId, string controlName, string targetValue)
    {
        RecommendationId = recommendationId;
        ControlName = controlName;
        TargetValue = targetValue;
    }

    public string RecommendationId { get; }

    public string ControlName { get; }

    public string TargetValue { get; }
}

public sealed class ApplyBatchResult
{
    public ApplyBatchResult(bool success, string message, IReadOnlyList<AppliedChangeEntry> entries)
    {
        Success = success;
        Message = message;
        Entries = entries;
    }

    public bool Success { get; }

    public string Message { get; }

    public IReadOnlyList<AppliedChangeEntry> Entries { get; }
}

public enum AppliedChangeStatus
{
    Applied,
    Undone,
    Reverted,
    Failed,
}

public sealed class AppliedChangeEntry
{
    public AppliedChangeEntry(
        string id,
        string batchId,
        string sessionId,
        DateTimeOffset utc,
        string modeFamily,
        string catMode,
        string recommendationId,
        string controlName,
        string beforeValue,
        string afterValue,
        AppliedChangeStatus status,
        string message,
        bool scaffolded)
    {
        Id = id;
        BatchId = batchId;
        SessionId = sessionId;
        Utc = utc;
        ModeFamily = modeFamily;
        CatMode = catMode;
        RecommendationId = recommendationId;
        ControlName = controlName;
        BeforeValue = beforeValue;
        AfterValue = afterValue;
        Status = status;
        Message = message;
        Scaffolded = scaffolded;
    }

    public string Id { get; }

    public string BatchId { get; }

    public string SessionId { get; }

    public DateTimeOffset Utc { get; }

    public string ModeFamily { get; }

    public string CatMode { get; }

    public string RecommendationId { get; }

    public string ControlName { get; }

    public string BeforeValue { get; }

    public string AfterValue { get; }

    public AppliedChangeStatus Status { get; set; }

    public string Message { get; set; }

    public bool Scaffolded { get; }

    public string TimeText => Utc.ToLocalTime().ToString("HH:mm:ss");

    public string StatusText => Status.ToString();
}
