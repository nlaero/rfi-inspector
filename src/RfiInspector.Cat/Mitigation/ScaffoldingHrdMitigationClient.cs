namespace RfiInspector.Cat;

/// <summary>
/// Safe scaffolding client for mitigation apply/undo.
/// Maintains an in-memory shadow of control values and <b>never</b> sends Ham Radio Deluxe
/// TCP set commands — writes stay local until a verified radio write path is enabled.
/// </summary>
public sealed class ScaffoldingHrdMitigationClient : IHrdMitigationClient
{
    private readonly object _gate = new();
    private readonly Dictionary<string, string> _shadow =
        new(StringComparer.OrdinalIgnoreCase);

    public ScaffoldingHrdMitigationClient()
    {
        // Sensible starting points so Undo/Revert demos have before → after text.
        _shadow["AGC"] = "Slow";
        _shadow["NR"] = "On";
        _shadow["NB"] = "Off";
        _shadow["Filter"] = "2400";
        _shadow["Notch"] = "Off";
    }

    public bool WritesToRadioEnabled => false;

    public string StatusMessage =>
        "Scaffolding only — Ham Radio Deluxe writes are disabled until verified (local shadow for Undo/Revert).";

    public Task<IReadOnlyDictionary<string, string>> SnapshotAsync(
        IEnumerable<string> controlNames,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(controlNames);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in controlNames)
            {
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                string key = name.Trim();
                if (_shadow.TryGetValue(key, out string? value))
                {
                    result[key] = value;
                }
                else
                {
                    result[key] = "(unread)";
                    _shadow[key] = "(unread)";
                }
            }

            return Task.FromResult<IReadOnlyDictionary<string, string>>(result);
        }
    }

    public Task<MitigationWriteResult> TrySetAsync(
        string controlName,
        string value,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(controlName))
        {
            throw new ArgumentException("Control name is required.", nameof(controlName));
        }

        ArgumentNullException.ThrowIfNull(value);
        cancellationToken.ThrowIfCancellationRequested();

        string key = controlName.Trim();
        string after = value.Trim();

        lock (_gate)
        {
            _shadow.TryGetValue(key, out string? before);
            _shadow[key] = after;
            return Task.FromResult(MitigationWriteResult.Ok(
                key,
                before ?? "(unread)",
                after,
                scaffolded: true,
                message: "Recorded locally — Ham Radio Deluxe was not changed (write path not verified)."));
        }
    }

    /// <summary>Test helper: seed or inspect the local shadow.</summary>
    public void Seed(string controlName, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(controlName);
        ArgumentNullException.ThrowIfNull(value);
        lock (_gate)
        {
            _shadow[controlName.Trim()] = value.Trim();
        }
    }

    public string? GetShadow(string controlName)
    {
        lock (_gate)
        {
            return _shadow.TryGetValue(controlName, out string? v) ? v : null;
        }
    }
}
