using RfiInspector.Cat;
using Xunit;

namespace RfiInspector.Cat.Tests;

public sealed class HrdTcpFrequencySourceTests
{
    [Fact]
    public async Task PollAsync_ReadsFrequencyAndModeOverMockTransport()
    {
        var settings = new CatSettings
        {
            HrdHost = "127.0.0.1",
            HrdPort = 7809,
        };

        var transport = new FakeHrdTransport();
        var source = new HrdTcpFrequencySource(
            () => settings,
            (_, _, _) => Task.FromResult<IHrdTcpTransport>(transport));

        var reading = await source.PollAsync();

        Assert.True(reading.IsConnected);
        Assert.Equal(14_250_000L, reading.FrequencyHz);
        Assert.Equal(RadioMode.Usb, reading.Mode);
        Assert.Equal(FrequencySourceKind.Hrd, reading.Source);
        Assert.Contains("Ham Radio Deluxe", reading.StatusMessage, StringComparison.Ordinal);
        Assert.Contains("get frequency", transport.Commands, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PollAsync_SurfacesClearErrorWhenTransportFails()
    {
        var settings = new CatSettings();
        var source = new HrdTcpFrequencySource(
            () => settings,
            (_, _, _) => throw new System.Net.Sockets.SocketException(
                (int)System.Net.Sockets.SocketError.ConnectionRefused));

        var reading = await source.PollAsync();

        Assert.False(reading.IsConnected);
        Assert.Contains("Ham Radio Deluxe", reading.StatusMessage, StringComparison.Ordinal);
        Assert.Contains("connection refused", reading.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DisplayName_UsesFullProductLabel()
    {
        Assert.Equal("Ham Radio Deluxe", FrequencySourceKind.Hrd.DisplayName());
        Assert.Equal("Hamlib", FrequencySourceKind.Hamlib.DisplayName());
        Assert.Equal("Manual", FrequencySourceKind.Manual.DisplayName());
        Assert.Equal("Ham Radio Deluxe", new FrequencySourceChoice(FrequencySourceKind.Hrd).ToString());
    }

    private sealed class FakeHrdTransport : IHrdTcpTransport
    {
        private bool _negotiated;

        public string Commands { get; private set; } = string.Empty;

        public bool IsConnected => true;

        public HrdTcpProtocolVersion Protocol { get; set; } = HrdTcpProtocolVersion.V5;

        public Task<string> SendCommandAsync(string command, CancellationToken cancellationToken)
        {
            Commands += command + "\n";
            string bare = command;
            int bracket = command.IndexOf(']');
            if (bracket >= 0 && bracket + 1 < command.Length)
            {
                bare = command[(bracket + 1)..].TrimStart();
            }

            if (bare.Equals("get context", StringComparison.OrdinalIgnoreCase))
            {
                _negotiated = true;
                return Task.FromResult("1");
            }

            if (bare.Equals("get radio", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult("FT-991");
            }

            if (bare.Equals("get dropdowns", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult("Mode,Filter");
            }

            if (bare.StartsWith("get frequency", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult("14250000");
            }

            if (bare.StartsWith("get dropdown-text", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult("USB");
            }

            return Task.FromResult(_negotiated ? string.Empty : string.Empty);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
