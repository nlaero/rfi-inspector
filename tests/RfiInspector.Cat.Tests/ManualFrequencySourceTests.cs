using RfiInspector.Cat;
using Xunit;

namespace RfiInspector.Cat.Tests;

public sealed class ManualFrequencySourceTests
{
    [Fact]
    public async Task PollAsync_ReturnsConfiguredMhzAndMode()
    {
        var settings = new CatSettings
        {
            ManualFrequencyMhz = 7.074,
            ManualMode = "usb",
        };
        var source = new ManualFrequencySource(settings);

        var reading = await source.PollAsync();

        Assert.Equal(FrequencySourceKind.Manual, reading.Source);
        Assert.True(reading.IsConnected);
        Assert.Equal(7_074_000L, reading.FrequencyHz);
        Assert.Equal(RadioMode.Usb, reading.Mode);
    }
}
