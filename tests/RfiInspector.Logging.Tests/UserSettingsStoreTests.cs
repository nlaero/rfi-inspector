using RfiInspector.Logging;
using Xunit;

namespace RfiInspector.Logging.Tests;

public sealed class UserSettingsStoreTests : IDisposable
{
    private readonly string _dir;
    private readonly string _path;

    public UserSettingsStoreTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "rfi-inspector-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _path = Path.Combine(_dir, "settings.json");
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_dir))
            {
                Directory.Delete(_dir, recursive: true);
            }
        }
        catch
        {
            // Best-effort.
        }
    }

    [Fact]
    public void Load_MissingFile_ReturnsDefaults()
    {
        var store = new UserSettingsStore(_path);
        var s = store.Load();
        Assert.Equal(12f, s.SnrThresholdDb);
        Assert.Equal("Manual", s.FrequencySource);
        Assert.True(s.SaveAudioClips);
        Assert.Contains("SteadyCarrier", s.ClipCategories);
        Assert.False(s.AllowMitigationApplyViaHrd);
        Assert.False(s.AllowApplyFilter);
        Assert.False(s.AllowApplyNotch);
        Assert.False(s.AllowApplyNrNb);
        Assert.False(s.AllowApplyAgc);
        Assert.False(s.RememberMitigationFamilyOverride);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsKeyFields()
    {
        var store = new UserSettingsStore(_path);
        var original = new UserSettings
        {
            SelectedDeviceId = "wasapi-device-1",
            SnrThresholdDb = 18f,
            WindowWidth = 1400,
            WindowHeight = 880,
            WindowLeft = 40,
            WindowTop = 50,
            WindowState = "Maximized",
            FrequencySource = "Hamlib",
            HamlibHost = "192.168.1.10",
            HamlibPort = 4533,
            HrdHost = "127.0.0.1",
            HrdPort = 7809,
            ManualFrequencyMhz = 7.074,
            ManualMode = "LSB",
            SaveAudioClips = true,
            ClipDurationSeconds = 4.5,
            ClipDirectory = Path.Combine(_dir, "clips"),
            ClipCategories = ["SteadyCarrier", "Unknown"],
            ClipMinIntervalSeconds = 20,
            AllowMitigationApplyViaHrd = true,
            AllowApplyFilter = true,
            AllowApplyNotch = false,
            AllowApplyNrNb = true,
            AllowApplyAgc = true,
            RememberMitigationFamilyOverride = true,
            LastMitigationFamilyOverride = "Digital",
        };

        store.Save(original);
        Assert.True(File.Exists(_path));

        var loaded = store.Load();
        Assert.Equal("wasapi-device-1", loaded.SelectedDeviceId);
        Assert.Equal(18f, loaded.SnrThresholdDb);
        Assert.Equal(1400, loaded.WindowWidth);
        Assert.Equal("Maximized", loaded.WindowState);
        Assert.Equal("Hamlib", loaded.FrequencySource);
        Assert.Equal("192.168.1.10", loaded.HamlibHost);
        Assert.Equal(4533, loaded.HamlibPort);
        Assert.Equal("127.0.0.1", loaded.HrdHost);
        Assert.Equal(7809, loaded.HrdPort);
        Assert.Equal(7.074, loaded.ManualFrequencyMhz, 3);
        Assert.Equal("LSB", loaded.ManualMode);
        Assert.True(loaded.SaveAudioClips);
        Assert.Equal(4.5, loaded.ClipDurationSeconds);
        Assert.Equal(2, loaded.ClipCategories.Count);
        Assert.Contains("SteadyCarrier", loaded.ClipCategories);
        Assert.True(loaded.AllowMitigationApplyViaHrd);
        Assert.True(loaded.AllowApplyFilter);
        Assert.False(loaded.AllowApplyNotch);
        Assert.True(loaded.AllowApplyNrNb);
        Assert.True(loaded.AllowApplyAgc);
        Assert.True(loaded.RememberMitigationFamilyOverride);
        Assert.Equal("Digital", loaded.LastMitigationFamilyOverride);
    }

    [Fact]
    public void Load_CorruptFile_ReturnsDefaults()
    {
        File.WriteAllText(_path, "{ not-json");
        var store = new UserSettingsStore(_path);
        var s = store.Load();
        Assert.Equal(12f, s.SnrThresholdDb);
    }

    [Fact]
    public void ResolveClipDirectory_UsesDefaultWhenUnset()
    {
        var s = new UserSettings { ClipDirectory = null };
        string dir = UserSettingsStore.ResolveClipDirectory(s);
        Assert.EndsWith(Path.Combine("RfiInspector", "clips"), dir, StringComparison.OrdinalIgnoreCase);
    }
}
