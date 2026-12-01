using Xunit;

namespace RfiInspector.Audio.Tests;

public sealed class CaptureDevicePreferenceTests
{
    [Theory]
    [InlineData("USB Audio CODEC", true)]
    [InlineData("Microphone (USB Audio Device)", true)]
    [InlineData("CABLE Output (VB-Audio Virtual Cable)", true)]
    [InlineData("Microphone (AB13X USB Audio)", false)]
    [InlineData("Microphone Array (Realtek High Definition Audio(SST))", false)]
    [InlineData("Microphone (Realtek Audio)", false)]
    public void LooksLikeRadioOrVac_MatchesExpectedNames(string name, bool expected) =>
        Assert.Equal(expected, CaptureDevicePreference.LooksLikeRadioOrVac(name));

    [Theory]
    [InlineData("Microphone Array (Realtek High Definition Audio(SST))", true)]
    [InlineData("Internal Microphone", true)]
    [InlineData("Microphone (USB Audio Device)", false)]
    [InlineData("Microphone (AB13X USB Audio)", false)]
    public void LooksLikeBuiltInMic_MatchesExpectedNames(string name, bool expected) =>
        Assert.Equal(expected, CaptureDevicePreference.LooksLikeBuiltInMic(name));

    [Theory]
    [InlineData("Microphone (AB13X USB Audio)", true)]
    [InlineData("Microphone (USB Audio Device)", false)]
    [InlineData("Microphone Array (Realtek High Definition Audio(SST))", false)]
    public void LooksLikeHeadset_MatchesAb13x(string name, bool expected) =>
        Assert.Equal(expected, CaptureDevicePreference.LooksLikeHeadset(name));

    [Fact]
    public void Select_RadioPcScenario_PrefersUsbAudioDeviceOverRealtekAndAb13x()
    {
        // Exact friendly names from radio-pc v0.7.1 dropdown.
        var realtek = new CaptureDeviceInfo(
            "id-realtek",
            "Microphone Array (Realtek High Definition Audio(SST))",
            isDefault: true);
        var ab13x = new CaptureDeviceInfo("id-ab13x", "Microphone (AB13X USB Audio)", isDefault: false);
        var usb = new CaptureDeviceInfo("id-usb", "Microphone (USB Audio Device)", isDefault: false);

        var selected = CaptureDevicePreference.Select(
            new[] { realtek, ab13x, usb },
            preferredDeviceId: null,
            preferStationAudio: true);

        Assert.Same(usb, selected);
    }

    [Fact]
    public void Select_WithNoPreferred_PrefersCableOutputOverRealtekDefault()
    {
        var realtek = new CaptureDeviceInfo(
            "id-realtek",
            "Microphone Array (Realtek High Definition Audio(SST))",
            isDefault: true);
        var cable = new CaptureDeviceInfo("id-cable", "CABLE Output (VB-Audio Virtual Cable)", isDefault: false);

        var selected = CaptureDevicePreference.Select(new[] { realtek, cable }, preferredDeviceId: null);

        Assert.Same(cable, selected);
    }

    [Fact]
    public void Select_HonorsSavedDeviceIdFirst_EvenWhenBuiltIn()
    {
        var realtek = new CaptureDeviceInfo(
            "id-realtek",
            "Microphone Array (Realtek High Definition Audio(SST))",
            isDefault: true);
        var usb = new CaptureDeviceInfo("id-usb", "Microphone (USB Audio Device)", isDefault: false);

        var selected = CaptureDevicePreference.Select(
            new[] { realtek, usb },
            preferredDeviceId: "id-realtek",
            preferStationAudio: true);

        Assert.Same(realtek, selected);
    }

    [Fact]
    public void Select_HonorsPersistedUsbAudioDevice()
    {
        var realtek = new CaptureDeviceInfo(
            "id-realtek",
            "Microphone Array (Realtek High Definition Audio(SST))",
            isDefault: true);
        var usb = new CaptureDeviceInfo("id-usb", "Microphone (USB Audio Device)", isDefault: false);
        var ab13x = new CaptureDeviceInfo("id-ab13x", "Microphone (AB13X USB Audio)", isDefault: false);

        var selected = CaptureDevicePreference.Select(
            new[] { realtek, ab13x, usb },
            preferredDeviceId: "id-usb",
            preferStationAudio: true);

        Assert.Same(usb, selected);
    }

    [Fact]
    public void Select_WhenSavedMissing_FallsBackToUsbAudioDevice()
    {
        var realtek = new CaptureDeviceInfo(
            "id-realtek",
            "Microphone Array (Realtek High Definition Audio(SST))",
            isDefault: true);
        var usb = new CaptureDeviceInfo("id-usb", "Microphone (USB Audio Device)", isDefault: false);

        var selected = CaptureDevicePreference.Select(
            new[] { realtek, usb },
            preferredDeviceId: "id-gone",
            preferStationAudio: true);

        Assert.Same(usb, selected);
    }

    [Fact]
    public void Select_FallsBackToDefaultWhenNoRadioLikeDevice()
    {
        var realtek = new CaptureDeviceInfo(
            "id-realtek",
            "Microphone Array (Realtek High Definition Audio(SST))",
            isDefault: true);
        var other = new CaptureDeviceInfo("id-other", "Some Random Mic", isDefault: false);

        var selected = CaptureDevicePreference.Select(new[] { other, realtek }, preferredDeviceId: null);

        Assert.Same(realtek, selected);
    }

    [Fact]
    public void OrderForDisplay_PutsUsbAudioDeviceBeforeRealtekAndAb13x()
    {
        var realtek = new CaptureDeviceInfo(
            "id-realtek",
            "Microphone Array (Realtek High Definition Audio(SST))",
            isDefault: true);
        var ab13x = new CaptureDeviceInfo("id-ab13x", "Microphone (AB13X USB Audio)", isDefault: false);
        var usb = new CaptureDeviceInfo("id-usb", "Microphone (USB Audio Device)", isDefault: false);

        var ordered = CaptureDevicePreference.OrderForDisplay(new[] { realtek, ab13x, usb });

        Assert.Equal(usb, ordered[0]);
        Assert.Contains(ab13x, ordered);
        Assert.Contains(realtek, ordered);
        Assert.True(ordered.ToList().IndexOf(usb) < ordered.ToList().IndexOf(ab13x));
        Assert.True(ordered.ToList().IndexOf(usb) < ordered.ToList().IndexOf(realtek));
    }
}
