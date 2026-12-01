namespace RfiInspector.Cat;

/// <summary>
/// Operator-entered MHz + mode (always "connected").
/// </summary>
public sealed class ManualFrequencySource : IFrequencySource
{
    private readonly Func<CatSettings> _settings;

    public ManualFrequencySource(CatSettings settings)
        : this(() => settings)
    {
    }

    public ManualFrequencySource(Func<CatSettings> settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    }

    public FrequencySourceKind Kind => FrequencySourceKind.Manual;

    public Task<FrequencyReading> PollAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var s = _settings() ?? throw new InvalidOperationException("CAT settings callback returned null.");
        long hz = s.ManualFrequencyHz;
        string mode = RadioMode.Normalize(s.ManualMode);
        var reading = new FrequencyReading(
            FrequencySourceKind.Manual,
            hz,
            mode,
            isConnected: true,
            DateTimeOffset.UtcNow,
            statusMessage: "Manual entry");
        return Task.FromResult(reading);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
