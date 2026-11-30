using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace RfiInspector.Audio;

/// <summary>
/// Shared-mode WASAPI capture with RMS/peak level metering and mono sample delivery via NAudio.
/// </summary>
public sealed class WasapiCaptureService : IAudioCaptureService
{
    private readonly object _gate = new();
    private WasapiCapture? _capture;
    private WaveFormat? _waveFormat;
    private float[] _monoScratch = Array.Empty<float>();
    private bool _disposed;

    public bool IsMonitoring
    {
        get
        {
            lock (_gate)
            {
                return _capture is not null;
            }
        }
    }

    public event EventHandler<AudioLevelSample>? LevelMeasured;

    public event EventHandler<AudioSampleBlock>? SamplesAvailable;

    public event EventHandler<Exception>? CaptureFailed;

    public IReadOnlyList<CaptureDeviceInfo> GetCaptureDevices()
    {
        ThrowIfDisposed();

        using var enumerator = new MMDeviceEnumerator();
        string? defaultId = null;
        try
        {
            using var defaultDevice = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console);
            defaultId = defaultDevice.ID;
        }
        catch (COMException)
        {
            // No default capture device — still enumerate whatever is present.
        }

        var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
        var list = new List<CaptureDeviceInfo>(devices.Count);
        foreach (var device in devices)
        {
            using (device)
            {
                list.Add(new CaptureDeviceInfo(
                    device.ID,
                    device.FriendlyName,
                    defaultId is not null && string.Equals(device.ID, defaultId, StringComparison.Ordinal)));
            }
        }

        return list
            .OrderByDescending(d => d.IsDefault)
            .ThenBy(d => d.FriendlyName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public void StartMonitoring(string deviceId, int latencyMilliseconds = 20)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);

        if (latencyMilliseconds < 5)
        {
            latencyMilliseconds = 5;
        }

        lock (_gate)
        {
            if (_capture is not null)
            {
                throw new InvalidOperationException("Monitoring is already active. Stop first.");
            }

            using var enumerator = new MMDeviceEnumerator();
            var device = enumerator.GetDevice(deviceId);
            // Shared mode is the default ShareMode; useEventSync + short buffer for lower latency.
            var capture = new WasapiCapture(device, useEventSync: true, audioBufferMillisecondsLength: latencyMilliseconds)
            {
                ShareMode = AudioClientShareMode.Shared
            };
            _waveFormat = capture.WaveFormat;
            EnsureMonoScratch(_waveFormat);
            capture.DataAvailable += OnDataAvailable;
            capture.RecordingStopped += OnRecordingStopped;

            try
            {
                capture.StartRecording();
            }
            catch
            {
                capture.DataAvailable -= OnDataAvailable;
                capture.RecordingStopped -= OnRecordingStopped;
                capture.Dispose();
                _waveFormat = null;
                throw;
            }

            _capture = capture;
        }
    }

    public void StopMonitoring()
    {
        WasapiCapture? capture;
        lock (_gate)
        {
            capture = _capture;
            _capture = null;
            _waveFormat = null;
        }

        if (capture is null)
        {
            return;
        }

        capture.DataAvailable -= OnDataAvailable;
        capture.RecordingStopped -= OnRecordingStopped;
        try
        {
            capture.StopRecording();
        }
        catch
        {
            // Best-effort stop; dispose still runs.
        }

        capture.Dispose();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopMonitoring();
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0 || _waveFormat is null)
        {
            return;
        }

        var format = _waveFormat;
        int maxFrames = GuessMaxFrames(e.BytesRecorded, format);
        if (_monoScratch.Length < maxFrames)
        {
            _monoScratch = new float[maxFrames];
        }

        int frames = PcmSampleConverter.ToMonoFloat(e.Buffer, e.BytesRecorded, format, _monoScratch);
        var utc = DateTimeOffset.UtcNow;
        if (frames <= 0)
        {
            LevelMeasured?.Invoke(this, new AudioLevelSample(0f, 0f, utc));
            return;
        }

        var mono = _monoScratch.AsSpan(0, frames);
        var level = PcmSampleConverter.ComputeLevels(mono, utc);
        LevelMeasured?.Invoke(this, level);

        // Deliver samples after levels so a slow spectrum consumer cannot starve the meter.
        // Handlers must copy quickly; buffer is reused on the next callback.
        SamplesAvailable?.Invoke(this, new AudioSampleBlock(_monoScratch, frames, format.SampleRate, utc));
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception is null)
        {
            return;
        }

        lock (_gate)
        {
            if (_capture is not null)
            {
                _capture.DataAvailable -= OnDataAvailable;
                _capture.RecordingStopped -= OnRecordingStopped;
                _capture.Dispose();
                _capture = null;
                _waveFormat = null;
            }
        }

        CaptureFailed?.Invoke(this, e.Exception);
    }

    /// <summary>
    /// Level computation used by tests / diagnostics. Prefer the sample-path helpers for new code.
    /// </summary>
    internal static AudioLevelSample ComputeLevels(byte[] buffer, int bytesRecorded, WaveFormat format)
    {
        int maxFrames = GuessMaxFrames(bytesRecorded, format);
        var scratch = new float[Math.Max(1, maxFrames)];
        int frames = PcmSampleConverter.ToMonoFloat(buffer, bytesRecorded, format, scratch);
        return PcmSampleConverter.ComputeLevels(scratch.AsSpan(0, frames), DateTimeOffset.UtcNow);
    }

    private void EnsureMonoScratch(WaveFormat format)
    {
        // Generous scratch for ~100 ms at the device rate (shared-mode bursts are usually smaller).
        int needed = Math.Max(256, format.SampleRate / 10);
        if (_monoScratch.Length < needed)
        {
            _monoScratch = new float[needed];
        }
    }

    private static int GuessMaxFrames(int bytesRecorded, WaveFormat format)
    {
        int bytesPerFrame = Math.Max(1, format.Channels * (format.BitsPerSample / 8));
        if (format.BitsPerSample == 24)
        {
            bytesPerFrame = format.Channels * 3;
        }

        return Math.Max(1, bytesRecorded / bytesPerFrame);
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
