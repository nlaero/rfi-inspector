using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace RfiInspector.Audio;

/// <summary>
/// Shared-mode WASAPI capture with RMS/peak level metering via NAudio.
/// </summary>
public sealed class WasapiCaptureService : IAudioCaptureService
{
    private readonly object _gate = new();
    private WasapiCapture? _capture;
    private WaveFormat? _waveFormat;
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

        var sample = ComputeLevels(e.Buffer, e.BytesRecorded, _waveFormat);
        LevelMeasured?.Invoke(this, sample);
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

    internal static AudioLevelSample ComputeLevels(byte[] buffer, int bytesRecorded, WaveFormat format)
    {
        var utc = DateTimeOffset.UtcNow;
        if (bytesRecorded <= 0 || format.Channels < 1)
        {
            return new AudioLevelSample(0f, 0f, utc);
        }

        double sumSquares = 0;
        float peak = 0f;
        int sampleCount = 0;

        // Mix all channels into a mono meter so stereo cables still read correctly.
        if (format.Encoding == WaveFormatEncoding.IeeeFloat && format.BitsPerSample == 32)
        {
            int floats = bytesRecorded / 4;
            for (int i = 0; i < floats; i++)
            {
                float sample = BitConverter.ToSingle(buffer, i * 4);
                float abs = Math.Abs(sample);
                if (abs > peak)
                {
                    peak = abs;
                }

                sumSquares += sample * sample;
                sampleCount++;
            }
        }
        else if (format.BitsPerSample == 16)
        {
            int shorts = bytesRecorded / 2;
            for (int i = 0; i < shorts; i++)
            {
                short s = BitConverter.ToInt16(buffer, i * 2);
                float sample = s / 32768f;
                float abs = Math.Abs(sample);
                if (abs > peak)
                {
                    peak = abs;
                }

                sumSquares += sample * sample;
                sampleCount++;
            }
        }
        else if (format.BitsPerSample == 24)
        {
            int bytesPerSample = 3;
            int frames = bytesRecorded / bytesPerSample;
            for (int i = 0; i < frames; i++)
            {
                int offset = i * bytesPerSample;
                int raw = buffer[offset] | (buffer[offset + 1] << 8) | (buffer[offset + 2] << 16);
                if ((raw & 0x800000) != 0)
                {
                    raw |= unchecked((int)0xFF000000);
                }

                float sample = raw / 8388608f;
                float abs = Math.Abs(sample);
                if (abs > peak)
                {
                    peak = abs;
                }

                sumSquares += sample * sample;
                sampleCount++;
            }
        }
        else if (format.BitsPerSample == 32 && format.Encoding == WaveFormatEncoding.Pcm)
        {
            int ints = bytesRecorded / 4;
            for (int i = 0; i < ints; i++)
            {
                int s = BitConverter.ToInt32(buffer, i * 4);
                float sample = s / 2147483648f;
                float abs = Math.Abs(sample);
                if (abs > peak)
                {
                    peak = abs;
                }

                sumSquares += sample * sample;
                sampleCount++;
            }
        }
        else
        {
            // Unsupported format — report silence rather than crash the capture loop.
            return new AudioLevelSample(0f, 0f, utc);
        }

        if (sampleCount == 0)
        {
            return new AudioLevelSample(0f, 0f, utc);
        }

        float rms = (float)Math.Sqrt(sumSquares / sampleCount);
        if (peak > 1f)
        {
            peak = 1f;
        }

        if (rms > 1f)
        {
            rms = 1f;
        }

        return new AudioLevelSample(rms, peak, utc);
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
