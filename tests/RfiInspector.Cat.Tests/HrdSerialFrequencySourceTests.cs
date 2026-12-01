using System.Text;
using RfiInspector.Cat;
using Xunit;

namespace RfiInspector.Cat.Tests;

public sealed class HrdSerialFrequencySourceTests
{
    [Fact]
    public async Task PollAsync_ParsesFaFromSerial()
    {
        var settings = new CatSettings
        {
            HrdPortName = "COM9",
            HrdBaudRate = 9600,
        };

        var port = new FakeSerialPort();
        port.SetIncoming("FA00014250000;");

        var source = new HrdSerialFrequencySource(
            () => settings,
            (_, _) => port);

        var reading = await source.PollAsync();

        Assert.True(reading.IsConnected);
        Assert.Equal(14_250_000L, reading.FrequencyHz);
        Assert.Equal(FrequencySourceKind.Hrd, reading.Source);
        Assert.Contains("FA;", port.Written, StringComparison.Ordinal);
    }

    private sealed class FakeSerialPort : IHrdSerialPort
    {
        private readonly StringBuilder _incoming = new();

        public string Written { get; private set; } = string.Empty;

        public bool IsOpen { get; private set; }

        public void SetIncoming(string text) => _incoming.Append(text);

        public void Open() => IsOpen = true;

        public void Close() => IsOpen = false;

        public void Write(string text) => Written += text;

        public string ReadExisting()
        {
            string s = _incoming.ToString();
            _incoming.Clear();
            return s;
        }

        public void Dispose() => IsOpen = false;
    }
}
