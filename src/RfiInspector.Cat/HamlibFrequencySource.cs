using System.Net.Sockets;
using System.Text;

namespace RfiInspector.Cat;

/// <summary>
/// TCP client for Hamlib <c>rigctld</c> (default <c>127.0.0.1:4532</c>).
/// Polls frequency (<c>f</c>) and mode (<c>m</c>).
/// </summary>
public sealed class HamlibFrequencySource : IFrequencySource
{
    private readonly Func<CatSettings> _settings;
    private readonly Func<string, int, CancellationToken, Task<IHamlibTransport>> _transportFactory;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IHamlibTransport? _transport;
    private string? _connectedEndpoint;
    private long _lastHz;
    private string _lastMode = RadioMode.Unknown;

    public HamlibFrequencySource(CatSettings settings)
        : this(() => settings)
    {
    }

    public HamlibFrequencySource(Func<CatSettings> settings)
        : this(settings, DefaultTransportFactory)
    {
    }

    internal HamlibFrequencySource(
        Func<CatSettings> settings,
        Func<string, int, CancellationToken, Task<IHamlibTransport>> transportFactory)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _transportFactory = transportFactory ?? throw new ArgumentNullException(nameof(transportFactory));
    }

    public FrequencySourceKind Kind => FrequencySourceKind.Hamlib;

    public async Task<FrequencyReading> PollAsync(CancellationToken cancellationToken = default)
    {
        var s = _settings() ?? throw new InvalidOperationException("CAT settings callback returned null.");
        string host = string.IsNullOrWhiteSpace(s.HamlibHost) ? "127.0.0.1" : s.HamlibHost.Trim();
        int port = s.HamlibPort <= 0 ? 4532 : s.HamlibPort;
        string endpoint = $"{host}:{port}";

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            try
            {
                await EnsureConnectedAsync(host, port, endpoint, cancellationToken).ConfigureAwait(false);
                string freqRaw = await _transport!.SendCommandAsync("f", cancellationToken).ConfigureAwait(false);
                if (!HamlibResponseParser.IsSuccessReport(freqRaw)
                    || !HamlibResponseParser.TryParseFrequency(freqRaw, out long hz))
                {
                    throw new InvalidOperationException($"Unexpected frequency reply: {TrimForStatus(freqRaw)}");
                }

                string modeRaw = await _transport.SendCommandAsync("m", cancellationToken).ConfigureAwait(false);
                string mode = _lastMode;
                if (HamlibResponseParser.IsSuccessReport(modeRaw)
                    && HamlibResponseParser.TryParseMode(modeRaw, out string parsedMode, out _))
                {
                    mode = parsedMode;
                }

                _lastHz = hz;
                _lastMode = mode;
                return new FrequencyReading(
                    FrequencySourceKind.Hamlib,
                    hz,
                    mode,
                    isConnected: true,
                    DateTimeOffset.UtcNow,
                    statusMessage: $"rigctld {endpoint}");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await DropTransportAsync().ConfigureAwait(false);
                if (_lastHz > 0)
                {
                    return new FrequencyReading(
                        FrequencySourceKind.Hamlib,
                        _lastHz,
                        _lastMode,
                        isConnected: false,
                        DateTimeOffset.UtcNow,
                        statusMessage: $"Disconnected ({ex.Message}) — last known");
                }

                return FrequencyReading.Disconnected(
                    FrequencySourceKind.Hamlib,
                    $"rigctld {endpoint}: {ex.Message}");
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
            await DropTransportAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
    }

    private async Task EnsureConnectedAsync(
        string host,
        int port,
        string endpoint,
        CancellationToken cancellationToken)
    {
        if (_transport is not null
            && string.Equals(_connectedEndpoint, endpoint, StringComparison.OrdinalIgnoreCase)
            && _transport.IsConnected)
        {
            return;
        }

        await DropTransportAsync().ConfigureAwait(false);
        _transport = await _transportFactory(host, port, cancellationToken).ConfigureAwait(false);
        _connectedEndpoint = endpoint;
    }

    private async Task DropTransportAsync()
    {
        if (_transport is not null)
        {
            await _transport.DisposeAsync().ConfigureAwait(false);
            _transport = null;
        }

        _connectedEndpoint = null;
    }

    private static async Task<IHamlibTransport> DefaultTransportFactory(
        string host,
        int port,
        CancellationToken cancellationToken)
    {
        var client = new TcpClient();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        await client.ConnectAsync(host, port, timeout.Token).ConfigureAwait(false);
        client.NoDelay = true;
        return new TcpHamlibTransport(client);
    }

    private static string TrimForStatus(string raw)
    {
        string oneLine = raw.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return oneLine.Length <= 80 ? oneLine : oneLine[..80] + "…";
    }
}

/// <summary>Abstraction over the TCP stream for unit tests.</summary>
internal interface IHamlibTransport : IAsyncDisposable
{
    bool IsConnected { get; }

    Task<string> SendCommandAsync(string command, CancellationToken cancellationToken);
}

internal sealed class TcpHamlibTransport : IHamlibTransport
{
    private readonly TcpClient _client;
    private readonly NetworkStream _stream;
    private readonly StreamReader _reader;
    private readonly SemaphoreSlim _io = new(1, 1);
    private readonly byte[] _writeBuffer = new byte[64];

    public TcpHamlibTransport(TcpClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _stream = client.GetStream();
        _reader = new StreamReader(_stream, Encoding.ASCII, detectEncodingFromByteOrderMarks: false, bufferSize: 256, leaveOpen: true);
    }

    public bool IsConnected => _client.Connected;

    public async Task<string> SendCommandAsync(string command, CancellationToken cancellationToken)
    {
        await _io.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string payload = command.EndsWith('\n') ? command : command + "\n";
            int byteCount = Encoding.ASCII.GetBytes(payload, _writeBuffer);
            await _stream.WriteAsync(_writeBuffer.AsMemory(0, byteCount), cancellationToken).ConfigureAwait(false);
            await _stream.FlushAsync(cancellationToken).ConfigureAwait(false);

            // rigctld replies with one or more lines; frequency is one line, mode is two.
            // Read until idle briefly or RPRT / blank after content.
            var sb = new StringBuilder();
            using var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            readTimeout.CancelAfter(TimeSpan.FromSeconds(2));

            while (true)
            {
                string? line;
                try
                {
                    line = await _reader.ReadLineAsync(readTimeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                if (line is null)
                {
                    break;
                }

                if (sb.Length > 0)
                {
                    sb.Append('\n');
                }

                sb.Append(line);

                if (line.StartsWith("RPRT", StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                // Mode command: mode name then passband — stop after second non-empty data line
                // when the first line was non-numeric (mode token). Handled by caller reading full reply;
                // for 'f' a single line is enough. Peek with DataAvailable.
                if (!_stream.DataAvailable && sb.Length > 0)
                {
                    // Small grace wait for a possible second line (mode + passband).
                    try
                    {
                        await Task.Delay(30, readTimeout.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }

                    if (!_stream.DataAvailable)
                    {
                        break;
                    }
                }
            }

            return sb.ToString();
        }
        finally
        {
            _io.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        _io.Dispose();
        _reader.Dispose();
        await _stream.DisposeAsync().ConfigureAwait(false);
        _client.Dispose();
    }
}
