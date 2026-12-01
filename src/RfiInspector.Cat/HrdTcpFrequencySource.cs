using System.Net.Sockets;
using System.Text;

namespace RfiInspector.Cat;

/// <summary>
/// Reads frequency/mode from Ham Radio Deluxe Rig Control via its TCP IP Server
/// (default <c>127.0.0.1:7809</c>) — the same interface DM-780, Logbook, and WSJT-X use.
/// </summary>
/// <remarks>
/// No virtual COM ports or Ham Radio Deluxe UI changes are required when Rig Control is
/// already running with its stock IP Server (port 7809). Commands use the v5/v6 binary
/// framing; v4 text is tried automatically if v5 negotiation fails.
/// </remarks>
public sealed class HrdTcpFrequencySource : IFrequencySource
{
    private readonly Func<CatSettings> _settings;
    private readonly Func<string, int, CancellationToken, Task<IHrdTcpTransport>> _transportFactory;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IHrdTcpTransport? _transport;
    private string? _connectedEndpoint;
    private string? _contextPrefix;
    private string? _modeDropdownName;
    private long _lastHz;
    private string _lastMode = RadioMode.Unknown;

    public HrdTcpFrequencySource(CatSettings settings)
        : this(() => settings)
    {
    }

    public HrdTcpFrequencySource(Func<CatSettings> settings)
        : this(settings, DefaultTransportFactory)
    {
    }

    internal HrdTcpFrequencySource(
        Func<CatSettings> settings,
        Func<string, int, CancellationToken, Task<IHrdTcpTransport>> transportFactory)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _transportFactory = transportFactory ?? throw new ArgumentNullException(nameof(transportFactory));
    }

    public FrequencySourceKind Kind => FrequencySourceKind.Hrd;

    public async Task<FrequencyReading> PollAsync(CancellationToken cancellationToken = default)
    {
        var s = _settings() ?? throw new InvalidOperationException("CAT settings callback returned null.");
        string host = string.IsNullOrWhiteSpace(s.HrdHost) ? "127.0.0.1" : s.HrdHost.Trim();
        int port = s.HrdPort <= 0 ? HrdTcpProtocol.DefaultPort : s.HrdPort;
        string endpoint = $"{host}:{port}";

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            try
            {
                await EnsureConnectedAsync(host, port, endpoint, cancellationToken).ConfigureAwait(false);

                string freqRaw = await SendAsync("get frequency", prependContext: true, cancellationToken)
                    .ConfigureAwait(false);
                if (!HrdTcpProtocol.TryParseFrequencyHz(freqRaw, out long hz))
                {
                    throw new InvalidOperationException(
                        $"Unexpected frequency reply: {TrimForStatus(freqRaw)}");
                }

                string mode = _lastMode;
                if (!string.IsNullOrEmpty(_modeDropdownName))
                {
                    string modeRaw = await SendAsync(
                            $"get dropdown-text {{{_modeDropdownName}}}",
                            prependContext: true,
                            cancellationToken)
                        .ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(modeRaw))
                    {
                        mode = RadioMode.Normalize(modeRaw);
                    }
                }

                _lastHz = hz;
                _lastMode = mode;
                return new FrequencyReading(
                    FrequencySourceKind.Hrd,
                    hz,
                    mode,
                    isConnected: true,
                    DateTimeOffset.UtcNow,
                    statusMessage: $"Ham Radio Deluxe TCP {endpoint}");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await DropTransportAsync().ConfigureAwait(false);
                string detail = ClarifyError(endpoint, ex);
                if (_lastHz > 0)
                {
                    return new FrequencyReading(
                        FrequencySourceKind.Hrd,
                        _lastHz,
                        _lastMode,
                        isConnected: false,
                        DateTimeOffset.UtcNow,
                        statusMessage: $"Ham Radio Deluxe disconnected ({detail}) — last known");
                }

                return FrequencyReading.Disconnected(
                    FrequencySourceKind.Hrd,
                    $"Ham Radio Deluxe {endpoint}: {detail}");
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

        try
        {
            await NegotiateAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await DropTransportAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task NegotiateAsync(CancellationToken cancellationToken)
    {
        // Prefer v5/v6 binary (current Ham Radio Deluxe). Fall back to v4 text lines.
        try
        {
            _transport!.Protocol = HrdTcpProtocolVersion.V5;
            string context = await SendAsync("get context", prependContext: false, cancellationToken)
                .ConfigureAwait(false);
            SetContext(context);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await DropTransportAsync().ConfigureAwait(false);
            // Reconnect for a clean v4 attempt — partial v5 bytes confuse the older path.
            var s = _settings();
            string host = string.IsNullOrWhiteSpace(s.HrdHost) ? "127.0.0.1" : s.HrdHost.Trim();
            int port = s.HrdPort <= 0 ? HrdTcpProtocol.DefaultPort : s.HrdPort;
            _transport = await _transportFactory(host, port, cancellationToken).ConfigureAwait(false);
            _connectedEndpoint = $"{host}:{port}";
            _transport.Protocol = HrdTcpProtocolVersion.V4;
            string context = await SendAsync("get context", prependContext: false, cancellationToken)
                .ConfigureAwait(false);
            SetContext(context);
        }

        // Optional: confirm a radio is selected (empty ⇒ clear error).
        string radio = await SendAsync("get radio", prependContext: true, cancellationToken)
            .ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(radio))
        {
            throw new InvalidOperationException(
                "Rig Control reports no radio — connect a radio in Ham Radio Deluxe first.");
        }

        string dropdowns = await SendAsync("get dropdowns", prependContext: true, cancellationToken)
            .ConfigureAwait(false);
        _modeDropdownName = HrdTcpProtocol.FindModeDropdownName(dropdowns);
    }

    private void SetContext(string? context)
    {
        string trimmed = (context ?? string.Empty).Trim();
        _contextPrefix = string.IsNullOrEmpty(trimmed) ? null : $"[{trimmed}] ";
    }

    private async Task<string> SendAsync(
        string command,
        bool prependContext,
        CancellationToken cancellationToken)
    {
        if (_transport is null)
        {
            throw new InvalidOperationException("Not connected to Ham Radio Deluxe.");
        }

        string payload = prependContext && !string.IsNullOrEmpty(_contextPrefix)
            ? _contextPrefix + command
            : command;
        return await _transport.SendCommandAsync(payload, cancellationToken).ConfigureAwait(false);
    }

    private async Task DropTransportAsync()
    {
        if (_transport is not null)
        {
            await _transport.DisposeAsync().ConfigureAwait(false);
            _transport = null;
        }

        _connectedEndpoint = null;
        _contextPrefix = null;
        _modeDropdownName = null;
    }

    private static async Task<IHrdTcpTransport> DefaultTransportFactory(
        string host,
        int port,
        CancellationToken cancellationToken)
    {
        var client = new TcpClient();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            await client.ConnectAsync(host, port, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            client.Dispose();
            throw new TimeoutException($"Timed out connecting to Ham Radio Deluxe at {host}:{port}.");
        }
        catch
        {
            client.Dispose();
            throw;
        }

        client.NoDelay = true;
        return new TcpHrdTransport(client);
    }

    private static string ClarifyError(string endpoint, Exception ex)
    {
        if (ex is SocketException sock)
        {
            return sock.SocketErrorCode switch
            {
                SocketError.ConnectionRefused =>
                    $"connection refused — is Ham Radio Deluxe Rig Control running with its IP Server on {endpoint}?",
                SocketError.TimedOut => $"connection timed out to {endpoint}",
                SocketError.HostUnreachable or SocketError.NetworkUnreachable =>
                    $"host unreachable ({endpoint})",
                _ => sock.Message,
            };
        }

        if (ex is TimeoutException)
        {
            return ex.Message;
        }

        // UnauthorizedAccess / IO often wrap serial leftovers; keep message terse.
        string msg = ex.Message.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return msg.Length <= 160 ? msg : msg[..160] + "…";
    }

    private static string TrimForStatus(string raw)
    {
        string oneLine = raw.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return oneLine.Length <= 80 ? oneLine : oneLine[..80] + "…";
    }
}

internal enum HrdTcpProtocolVersion
{
    V5,
    V4,
}

/// <summary>Abstraction over the TCP stream for unit tests.</summary>
internal interface IHrdTcpTransport : IAsyncDisposable
{
    bool IsConnected { get; }

    HrdTcpProtocolVersion Protocol { get; set; }

    Task<string> SendCommandAsync(string command, CancellationToken cancellationToken);
}

internal sealed class TcpHrdTransport : IHrdTcpTransport
{
    private readonly TcpClient _client;
    private readonly NetworkStream _stream;
    private readonly SemaphoreSlim _io = new(1, 1);
    private readonly byte[] _readBuffer = new byte[8192];
    private readonly MemoryStream _pending = new();

    public TcpHrdTransport(TcpClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _stream = client.GetStream();
        Protocol = HrdTcpProtocolVersion.V5;
    }

    public bool IsConnected => _client.Connected;

    public HrdTcpProtocolVersion Protocol { get; set; }

    public async Task<string> SendCommandAsync(string command, CancellationToken cancellationToken)
    {
        await _io.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            byte[] outbound = Protocol == HrdTcpProtocolVersion.V4
                ? HrdTcpProtocol.EncodeV4Command(command)
                : HrdTcpProtocol.EncodeV5Frame(command);

            await _stream.WriteAsync(outbound, cancellationToken).ConfigureAwait(false);
            await _stream.FlushAsync(cancellationToken).ConfigureAwait(false);

            return Protocol == HrdTcpProtocolVersion.V4
                ? await ReadV4ReplyAsync(cancellationToken).ConfigureAwait(false)
                : await ReadV5ReplyAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _io.Release();
        }
    }

    private async Task<string> ReadV5ReplyAsync(CancellationToken cancellationToken)
    {
        using var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        readTimeout.CancelAfter(TimeSpan.FromSeconds(2));

        while (true)
        {
            if (_pending.Length >= HrdTcpProtocol.HeaderSize)
            {
                byte[] snapshot = _pending.ToArray();
                try
                {
                    if (HrdTcpProtocol.TryDecodeV5Frame(snapshot, out string payload, out int frameLength))
                    {
                        int remain = snapshot.Length - frameLength;
                        _pending.SetLength(0);
                        if (remain > 0)
                        {
                            _pending.Write(snapshot, frameLength, remain);
                        }

                        return payload;
                    }
                }
                catch
                {
                    _pending.SetLength(0);
                    throw;
                }
            }

            int read;
            try
            {
                read = await _stream.ReadAsync(_readBuffer.AsMemory(0, _readBuffer.Length), readTimeout.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException("Timed out waiting for Ham Radio Deluxe TCP reply.");
            }

            if (read == 0)
            {
                throw new IOException("Ham Radio Deluxe closed the TCP connection.");
            }

            _pending.Write(_readBuffer, 0, read);
            if (_pending.Length > HrdTcpProtocol.MaxFrameSize)
            {
                _pending.SetLength(0);
                throw new InvalidOperationException("Ham Radio Deluxe TCP reply exceeded maximum size.");
            }
        }
    }

    private async Task<string> ReadV4ReplyAsync(CancellationToken cancellationToken)
    {
        using var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        readTimeout.CancelAfter(TimeSpan.FromSeconds(2));
        var sb = new StringBuilder();

        while (true)
        {
            if (_pending.Length > 0)
            {
                byte[] snapshot = _pending.ToArray();
                _pending.SetLength(0);
                sb.Append(Encoding.ASCII.GetString(snapshot));
                if (sb.Length > 0)
                {
                    // v4 replies are short text; stop after a brief idle once we have data.
                    try
                    {
                        await Task.Delay(40, readTimeout.Token).ConfigureAwait(false);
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

            if (!_stream.DataAvailable && sb.Length > 0)
            {
                break;
            }

            int read;
            try
            {
                read = await _stream.ReadAsync(_readBuffer.AsMemory(0, _readBuffer.Length), readTimeout.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                if (sb.Length > 0)
                {
                    break;
                }

                throw new TimeoutException("Timed out waiting for Ham Radio Deluxe TCP reply.");
            }

            if (read == 0)
            {
                break;
            }

            sb.Append(Encoding.ASCII.GetString(_readBuffer, 0, read));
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

        return sb.ToString().Trim().TrimEnd('\0');
    }

    public async ValueTask DisposeAsync()
    {
        _io.Dispose();
        await _pending.DisposeAsync().ConfigureAwait(false);
        await _stream.DisposeAsync().ConfigureAwait(false);
        _client.Dispose();
    }
}
