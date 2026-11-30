namespace RfiInspector.Audio;

/// <summary>
/// Enumerates WASAPI capture devices and runs shared-mode monitoring.
/// </summary>
public interface IAudioCaptureService : IDisposable
{
    IReadOnlyList<CaptureDeviceInfo> GetCaptureDevices();

    bool IsMonitoring { get; }

    /// <summary>Raised on a capture thread with the latest RMS/peak levels.</summary>
    event EventHandler<AudioLevelSample>? LevelMeasured;

    /// <summary>
    /// Raised on a capture thread with mono float samples.
    /// Handlers must return quickly; the sample buffer may be reused after the event.
    /// </summary>
    event EventHandler<AudioSampleBlock>? SamplesAvailable;

    /// <summary>Raised when capture stops unexpectedly (device removed, WASAPI error, etc.).</summary>
    event EventHandler<Exception>? CaptureFailed;

    /// <summary>
    /// Starts shared-mode WASAPI capture on the given device id.
    /// </summary>
    /// <param name="deviceId">MMDevice ID from <see cref="CaptureDeviceInfo.Id"/>.</param>
    /// <param name="latencyMilliseconds">Requested WASAPI latency; lower is more responsive.</param>
    void StartMonitoring(string deviceId, int latencyMilliseconds = 20);

    void StopMonitoring();
}
