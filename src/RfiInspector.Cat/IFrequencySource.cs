namespace RfiInspector.Cat;

/// <summary>
/// Pollable radio-frequency / mode source (Hamlib, Ham Radio Deluxe, or Manual).
/// </summary>
public interface IFrequencySource : IAsyncDisposable
{
    FrequencySourceKind Kind { get; }

    /// <summary>
    /// Reads the current frequency and mode. Implementations should be resilient to
    /// transient disconnects and return <see cref="FrequencyReading.IsConnected"/> = false.
    /// </summary>
    Task<FrequencyReading> PollAsync(CancellationToken cancellationToken = default);
}
