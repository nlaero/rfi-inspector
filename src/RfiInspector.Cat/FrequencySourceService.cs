namespace RfiInspector.Cat;

/// <summary>
/// Owns the active frequency source, polls on a timer, and caches the last reading
/// for UI status and event stamping.
/// </summary>
public sealed class FrequencySourceService : IAsyncDisposable
{
    private readonly CatSettings _settings;
    private readonly Dictionary<FrequencySourceKind, IFrequencySource> _sources;
    private readonly object _gate = new();
    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;
    private FrequencyReading _latest;

    public FrequencySourceService(CatSettings? settings = null)
        : this(
            settings ?? new CatSettings(),
            CreateDefaultSources)
    {
    }

    internal FrequencySourceService(
        CatSettings settings,
        Func<CatSettings, IReadOnlyDictionary<FrequencySourceKind, IFrequencySource>> sourceFactory)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        var created = sourceFactory(_settings) ?? throw new ArgumentNullException(nameof(sourceFactory));
        _sources = new Dictionary<FrequencySourceKind, IFrequencySource>(created);
        _latest = new FrequencyReading(
            _settings.ActiveSource,
            _settings.ManualFrequencyHz,
            RadioMode.Normalize(_settings.ManualMode),
            isConnected: _settings.ActiveSource == FrequencySourceKind.Manual,
            DateTimeOffset.UtcNow,
            statusMessage: "Starting…");
    }

    public CatSettings Settings => _settings;

    public FrequencyReading Latest
    {
        get
        {
            lock (_gate)
            {
                return _latest;
            }
        }
    }

    public event EventHandler<FrequencyReading>? ReadingChanged;

    public void SetActiveSource(FrequencySourceKind kind)
    {
        _settings.ActiveSource = kind;
    }

    public void Start()
    {
        if (_loopTask is not null)
        {
            return;
        }

        _loopCts = new CancellationTokenSource();
        _loopTask = Task.Run(() => PollLoopAsync(_loopCts.Token));
    }

    public async Task StopAsync()
    {
        if (_loopCts is null)
        {
            return;
        }

        _loopCts.Cancel();
        try
        {
            if (_loopTask is not null)
            {
                await _loopTask.ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown.
        }
        finally
        {
            _loopCts.Dispose();
            _loopCts = null;
            _loopTask = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        foreach (var source in _sources.Values)
        {
            await source.DisposeAsync().ConfigureAwait(false);
        }

        _sources.Clear();
    }

    private async Task PollLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            FrequencySourceKind kind = _settings.ActiveSource;
            FrequencyReading reading;
            if (_sources.TryGetValue(kind, out var source))
            {
                try
                {
                    reading = await source.PollAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    reading = FrequencyReading.Disconnected(kind, ex.Message);
                }
            }
            else
            {
                reading = FrequencyReading.Disconnected(kind, $"No source registered for {kind}");
            }

            lock (_gate)
            {
                _latest = reading;
            }

            ReadingChanged?.Invoke(this, reading);

            TimeSpan delay = _settings.PollInterval <= TimeSpan.Zero
                ? TimeSpan.FromMilliseconds(500)
                : _settings.PollInterval;
            try
            {
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    private static IReadOnlyDictionary<FrequencySourceKind, IFrequencySource> CreateDefaultSources(
        CatSettings settings)
    {
        // Shared settings object so UI edits apply on the next poll.
        return new Dictionary<FrequencySourceKind, IFrequencySource>
        {
            [FrequencySourceKind.Hamlib] = new HamlibFrequencySource(settings),
            [FrequencySourceKind.Hrd] = new HrdSerialFrequencySource(settings),
            [FrequencySourceKind.Manual] = new ManualFrequencySource(settings),
        };
    }
}
