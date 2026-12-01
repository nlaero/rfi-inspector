using System.IO.Ports;
using System.Text;

namespace RfiInspector.Cat;

/// <summary>
/// Reads frequency/mode from Ham Radio Deluxe's 3rd-party serial port (Kenwood-style CAT).
/// </summary>
/// <remarks>
/// Setup (Windows): In HRD, enable Tools → Program Options → 3rd Party Software / Serial Port
/// (wording varies by HRD version), choose a COM port + baud, then select that same port here.
/// RFI Inspector polls by sending <c>FA;</c> / <c>IF;</c> and parsing replies.
/// </remarks>
public sealed class HrdSerialFrequencySource : IFrequencySource
{
    private readonly Func<CatSettings> _settings;
    private readonly Func<string, int, IHrdSerialPort> _portFactory;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly StringBuilder _buffer = new();
    private IHrdSerialPort? _port;
    private string? _openKey;
    private long _lastHz;
    private string _lastMode = RadioMode.Unknown;

    public HrdSerialFrequencySource(CatSettings settings)
        : this(() => settings)
    {
    }

    public HrdSerialFrequencySource(Func<CatSettings> settings)
        : this(settings, DefaultPortFactory)
    {
    }

    internal HrdSerialFrequencySource(
        Func<CatSettings> settings,
        Func<string, int, IHrdSerialPort> portFactory)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _portFactory = portFactory ?? throw new ArgumentNullException(nameof(portFactory));
    }

    public FrequencySourceKind Kind => FrequencySourceKind.Hrd;

    public async Task<FrequencyReading> PollAsync(CancellationToken cancellationToken = default)
    {
        var s = _settings() ?? throw new InvalidOperationException("CAT settings callback returned null.");
        string portName = string.IsNullOrWhiteSpace(s.HrdPortName) ? "COM3" : s.HrdPortName.Trim();
        int baud = s.HrdBaudRate <= 0 ? 9600 : s.HrdBaudRate;
        string key = $"{portName}@{baud}";

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            try
            {
                EnsurePort(portName, baud, key);
                // Ask for VFO-A frequency and IF status (mode).
                _port!.Write("FA;");
                _port.Write("IF;");
                await Task.Delay(80, cancellationToken).ConfigureAwait(false);

                string incoming = _port.ReadExisting();
                if (!string.IsNullOrEmpty(incoming))
                {
                    _buffer.Append(incoming);
                    if (_buffer.Length > 4096)
                    {
                        _buffer.Remove(0, _buffer.Length - 2048);
                    }
                }

                string chunk = _buffer.ToString();
                if (KenwoodCatParser.TryParse(chunk, out long hz, out string? mode))
                {
                    _lastHz = hz;
                    if (!string.IsNullOrWhiteSpace(mode))
                    {
                        _lastMode = RadioMode.Normalize(mode);
                    }

                    // Keep a short tail so overlapping frames still parse.
                    if (_buffer.Length > 256)
                    {
                        _buffer.Remove(0, _buffer.Length - 128);
                    }

                    return new FrequencyReading(
                        FrequencySourceKind.Hrd,
                        _lastHz,
                        _lastMode,
                        isConnected: true,
                        DateTimeOffset.UtcNow,
                        statusMessage: $"HRD serial {portName}");
                }

                if (_lastHz > 0)
                {
                    return new FrequencyReading(
                        FrequencySourceKind.Hrd,
                        _lastHz,
                        _lastMode,
                        isConnected: true,
                        DateTimeOffset.UtcNow,
                        statusMessage: $"HRD serial {portName} (waiting for CAT)");
                }

                return FrequencyReading.Disconnected(
                    FrequencySourceKind.Hrd,
                    $"HRD serial {portName}: no FA/IF data yet");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                DropPort();
                if (_lastHz > 0)
                {
                    return new FrequencyReading(
                        FrequencySourceKind.Hrd,
                        _lastHz,
                        _lastMode,
                        isConnected: false,
                        DateTimeOffset.UtcNow,
                        statusMessage: $"HRD disconnected ({ex.Message}) — last known");
                }

                return FrequencyReading.Disconnected(
                    FrequencySourceKind.Hrd,
                    $"HRD serial {portName}: {ex.Message}");
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            DropPort();
        }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
    }

    private void EnsurePort(string portName, int baud, string key)
    {
        if (_port is not null
            && string.Equals(_openKey, key, StringComparison.OrdinalIgnoreCase)
            && _port.IsOpen)
        {
            return;
        }

        DropPort();
        _port = _portFactory(portName, baud);
        _port.Open();
        _openKey = key;
        _buffer.Clear();
    }

    private void DropPort()
    {
        if (_port is not null)
        {
            try
            {
                if (_port.IsOpen)
                {
                    _port.Close();
                }
            }
            catch
            {
                // Ignore close errors during teardown.
            }

            _port.Dispose();
            _port = null;
        }

        _openKey = null;
        _buffer.Clear();
    }

    private static IHrdSerialPort DefaultPortFactory(string portName, int baud) =>
        new SerialPortAdapter(portName, baud);
}

internal interface IHrdSerialPort : IDisposable
{
    bool IsOpen { get; }

    void Open();

    void Close();

    void Write(string text);

    string ReadExisting();
}

internal sealed class SerialPortAdapter : IHrdSerialPort
{
    private readonly SerialPort _port;

    public SerialPortAdapter(string portName, int baudRate)
    {
        _port = new SerialPort(portName, baudRate, Parity.None, 8, StopBits.One)
        {
            Handshake = Handshake.None,
            ReadTimeout = 200,
            WriteTimeout = 200,
            NewLine = ";",
            Encoding = Encoding.ASCII,
        };
    }

    public bool IsOpen => _port.IsOpen;

    public void Open() => _port.Open();

    public void Close() => _port.Close();

    public void Write(string text) => _port.Write(text);

    public string ReadExisting() => _port.ReadExisting();

    public void Dispose() => _port.Dispose();
}
