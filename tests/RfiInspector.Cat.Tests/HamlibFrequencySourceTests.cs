using RfiInspector.Cat;
using Xunit;

namespace RfiInspector.Cat.Tests;

public sealed class HamlibFrequencySourceTests
{
    [Fact]
    public async Task PollAsync_UsesTransportReplies()
    {
        var settings = new CatSettings
        {
            HamlibHost = "127.0.0.1",
            HamlibPort = 4532,
        };

        var transport = new FakeTransport();
        transport.Enqueue("f", "14074000\nRPRT 0");
        transport.Enqueue("m", "USB\n2700\nRPRT 0");

        var source = new HamlibFrequencySource(
            () => settings,
            (_, _, _) => Task.FromResult<IHamlibTransport>(transport));

        var reading = await source.PollAsync();

        Assert.True(reading.IsConnected);
        Assert.Equal(14_074_000L, reading.FrequencyHz);
        Assert.Equal(RadioMode.Usb, reading.Mode);
        Assert.Equal(FrequencySourceKind.Hamlib, reading.Source);
    }

    [Fact]
    public async Task PollAsync_ReturnsLastKnownOnFailure()
    {
        var settings = new CatSettings();
        var transport = new FakeTransport();
        // First poll: f + m succeed. Second poll: f throws.
        transport.Enqueue("f", "14074000");
        transport.Enqueue("m", "LSB\n2400");
        transport.FailOnCommand = "f";
        transport.FailAfterSuccessfulCommands = 2;

        int factoryCalls = 0;
        var source = new HamlibFrequencySource(
            () => settings,
            (_, _, _) =>
            {
                factoryCalls++;
                // Reuse same fake so FailAfterSuccessfulCommands accumulates across reconnect attempts.
                transport.IsConnected = true;
                return Task.FromResult<IHamlibTransport>(transport);
            });

        var first = await source.PollAsync();
        Assert.True(first.IsConnected);
        Assert.Equal(14_074_000L, first.FrequencyHz);
        Assert.Equal(RadioMode.Lsb, first.Mode);

        var second = await source.PollAsync();
        Assert.False(second.IsConnected);
        Assert.Equal(14_074_000L, second.FrequencyHz);
        Assert.Equal(RadioMode.Lsb, second.Mode);
        Assert.Contains("last known", second.StatusMessage, StringComparison.OrdinalIgnoreCase);
        Assert.True(factoryCalls >= 1);
    }

    [Fact]
    public async Task PollAsync_DisconnectedWhenNoLastKnown()
    {
        var settings = new CatSettings();
        var source = new HamlibFrequencySource(
            () => settings,
            (_, _, _) => throw new IOException("connection reset"));

        var disconnected = await source.PollAsync();
        Assert.False(disconnected.IsConnected);
        Assert.Equal(0, disconnected.FrequencyHz);
    }

    private sealed class FakeTransport : IHamlibTransport
    {
        private readonly Dictionary<string, Queue<string>> _replies = new(StringComparer.OrdinalIgnoreCase);
        private int _successfulCommands;

        public int FailAfterSuccessfulCommands { get; set; } = int.MaxValue;

        public string? FailOnCommand { get; set; }

        public bool IsConnected { get; set; } = true;

        public void Enqueue(string command, string reply)
        {
            if (!_replies.TryGetValue(command, out var q))
            {
                q = new Queue<string>();
                _replies[command] = q;
            }

            q.Enqueue(reply);
        }

        public Task<string> SendCommandAsync(string command, CancellationToken cancellationToken)
        {
            string key = command.Trim().TrimEnd('\n');
            if (_successfulCommands >= FailAfterSuccessfulCommands
                && (FailOnCommand is null
                    || string.Equals(key, FailOnCommand, StringComparison.OrdinalIgnoreCase)))
            {
                IsConnected = false;
                throw new IOException("boom");
            }

            _successfulCommands++;
            if (_replies.TryGetValue(key, out var q) && q.Count > 0)
            {
                return Task.FromResult(q.Dequeue());
            }

            return Task.FromResult(string.Empty);
        }

        public ValueTask DisposeAsync()
        {
            IsConnected = false;
            return ValueTask.CompletedTask;
        }
    }
}
