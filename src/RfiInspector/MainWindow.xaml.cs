using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using RfiInspector.Analysis;
using RfiInspector.Audio;
using RfiInspector.Cat;
using RfiInspector.Logging;
using RfiInspector.Updates;

namespace RfiInspector;

public partial class MainWindow : Window
{
    private readonly IAudioCaptureService _capture;
    private readonly SpectrumAnalyzer _analyzer;
    private readonly DetectionEngine _detection;
    private readonly FrequencySourceService _frequency;
    private readonly IEventStore _eventStore;
    private readonly DetectionEventLogger _eventLogger;
    private readonly UserSettingsStore _settingsStore;
    private readonly UserSettings _settings;
    private readonly AudioClipBuffer _clipBuffer;
    private readonly UpdateService _updates;
    private readonly MitigationAdvisor _mitigationAdvisor = new();
    private readonly ScaffoldingHrdMitigationClient _mitigationClient = new();
    private readonly MitigationApplySession _mitigationSession;
    private readonly SqliteMitigationStore _mitigationStore;
    private readonly SpectrumDisplay _spectrum = new();
    private readonly WaterfallDisplay _waterfall = new();
    private readonly HistoryTimelineDisplay _history = new();
    private readonly DispatcherTimer _uiTimer;
    private readonly List<SpectrumFrame> _frameScratch = new(8);
    private readonly Dictionary<int, string> _sourceClipPaths = new();
    private readonly Dictionary<int, string> _sourceLabels = new();
    private readonly ClipOnceTracker _clipOnce = new();
    private bool _historyScrollSync;
    private AudioLevelSample _latestLevel;
    private bool _hasLevel;
    private double _peakHoldLinear;
    private DateTimeOffset _peakHoldUntil;
    private SpectrumFrame? _latestSpectrum;
    private IReadOnlyList<InterfererMarker> _latestMarkers = Array.Empty<InterfererMarker>();
    private FrequencyReading? _latestCat;
    private DetectionResult? _latestDetection;
    private MitigationAdvice? _latestAdvice;
    private ModeFamily? _familyOverride;
    private ModeFamily? _lastResolvedFamily;
    private bool _catUiSync;
    private bool _settingsUiSync;
    private bool _deviceComboSync;
    private bool _historyUiSync;
    private bool _familyUiSync;
    private bool _updateCheckInProgress;
    private DateTimeOffset _lastLogUiRefresh = DateTimeOffset.MinValue;
    private DateTimeOffset _lastMitigationRefresh = DateTimeOffset.MinValue;
    private DateTimeOffset _sessionStartUtc = DateTimeOffset.UtcNow;
    private int _historyWindowMinutes = 60;
    private string? _preferredDeviceId;
    private string? _selectedClipPath;
    private int? _selectedSourceKey;

    public MainWindow()
        : this(
            new WasapiCaptureService(),
            analyzer: null,
            detection: null,
            frequency: null,
            eventStore: null,
            settingsStore: null)
    {
    }

    internal MainWindow(
        IAudioCaptureService capture,
        SpectrumAnalyzer? analyzer = null,
        DetectionEngine? detection = null,
        FrequencySourceService? frequency = null,
        IEventStore? eventStore = null,
        UserSettingsStore? settingsStore = null)
    {
        _capture = capture ?? throw new ArgumentNullException(nameof(capture));
        _analyzer = analyzer ?? new SpectrumAnalyzer();
        _detection = detection ?? new DetectionEngine();
        _settingsStore = settingsStore ?? new UserSettingsStore();
        _settings = _settingsStore.Load();
        _frequency = frequency ?? new FrequencySourceService(CreateCatSettingsFromUser(_settings));
        _eventStore = eventStore ?? CreateDefaultEventStore();
        _eventLogger = new DetectionEventLogger(_eventStore, TimeSpan.FromSeconds(5));
        _clipBuffer = new AudioClipBuffer(_settings.ClipDurationSeconds);
        _updates = new UpdateService();
        _mitigationSession = new MitigationApplySession(_mitigationClient);
        _mitigationStore = new SqliteMitigationStore(
            _eventStore is SqliteEventStore sqlite
                ? sqlite.DatabasePath
                : SqliteEventStore.DefaultDatabasePath);
        InitializeComponent();

        ApplyWindowLayoutFromSettings();
        VersionText.Text = $"v{AppVersion.Display}";

        _spectrum.SetViewRange(0, StftConfig.DefaultViewMaxHz);
        _waterfall.SetViewRange(0, StftConfig.DefaultViewMaxHz);
        _history.SetSnrViewRange(
            HistoryTimelineDisplay.DefaultMinSnrDb,
            HistoryTimelineDisplay.DefaultMaxSnrDb);
        _detection.Config.SnrThresholdDb = _settings.SnrThresholdDb;
        _preferredDeviceId = _settings.SelectedDeviceId;

        _capture.LevelMeasured += OnLevelMeasured;
        _capture.SamplesAvailable += OnSamplesAvailable;
        _capture.CaptureFailed += OnCaptureFailed;
        _frequency.ReadingChanged += OnFrequencyReadingChanged;

        _uiTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _uiTimer.Tick += OnUiTimerTick;

        Loaded += OnLoaded;
        Closed += OnClosed;
        LocationChanged += OnWindowLayoutChanged;
        SizeChanged += OnWindowLayoutChanged;
        StateChanged += OnWindowLayoutChanged;
    }

    private static IEventStore CreateDefaultEventStore() =>
        new SqliteEventStore(SqliteEventStore.DefaultDatabasePath);

    private static CatSettings CreateCatSettingsFromUser(UserSettings s)
    {
        var cat = new CatSettings
        {
            HamlibHost = s.HamlibHost,
            HamlibPort = s.HamlibPort,
            HrdHost = s.HrdHost,
            HrdPort = s.HrdPort,
            ManualFrequencyMhz = s.ManualFrequencyMhz,
            ManualMode = RadioMode.Normalize(s.ManualMode),
        };

        if (Enum.TryParse<FrequencySourceKind>(s.FrequencySource, ignoreCase: true, out var kind))
        {
            cat.ActiveSource = kind;
        }

        return cat;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        InitializeSettingsUi();
        InitializeCatUi();
        InitializeHistoryWindowUi();
        InitializeMitigationUi();
        RefreshDevices();
        RefreshLogUi(force: true);
        UpdateSettingsStatusText();
        SetIdleUi("Configure capture under Settings if needed, then Start monitoring.");
        PassbandText.Text = $"View: 0–{StftConfig.DefaultViewMaxHz:0} Hz";
        UpdateSnrThresholdLabel();
        UpdateCompactStatus();
        ClearDetectionsUi();
        RefreshRecommendations(force: true);
        _frequency.Start();
        ApplyFrequencyReading(_frequency.Latest);

        // Quiet launch check — only prompts when a newer release exists.
        _ = CheckForUpdatesAsync(interactive: false);
    }

    private void InitializeHistoryWindowUi()
    {
        _historyUiSync = true;
        try
        {
            HistoryWindowCombo.Items.Clear();
            HistoryWindowCombo.Items.Add(new HistoryWindowChoice(15, "Last 15 min"));
            HistoryWindowCombo.Items.Add(new HistoryWindowChoice(60, "Last hour"));
            HistoryWindowCombo.Items.Add(new HistoryWindowChoice(0, "Session"));
            HistoryWindowCombo.SelectedIndex = 1;
            _historyWindowMinutes = 60;
        }
        finally
        {
            _historyUiSync = false;
        }
    }

    private async void CheckUpdatesButton_OnClick(object sender, RoutedEventArgs e)
    {
        await CheckForUpdatesAsync(interactive: true).ConfigureAwait(true);
    }

    private async Task CheckForUpdatesAsync(bool interactive)
    {
        if (_updateCheckInProgress)
        {
            return;
        }

        _updateCheckInProgress = true;
        CheckUpdatesButton.IsEnabled = false;
        try
        {
            if (interactive)
            {
                StatusText.Text = "Checking for updates…";
            }

            UpdateCheckResult result = await _updates.CheckAsync().ConfigureAwait(true);
            await HandleUpdateCheckResultAsync(result, interactive).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            if (interactive)
            {
                MessageBox.Show(
                    this,
                    $"Update check failed: {ex.Message}",
                    "RFI Inspector",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
        finally
        {
            _updateCheckInProgress = false;
            CheckUpdatesButton.IsEnabled = true;
        }
    }

    private async Task HandleUpdateCheckResultAsync(UpdateCheckResult result, bool interactive)
    {
        switch (result.Availability)
        {
            case UpdateAvailability.UpToDate:
            case UpdateAvailability.UpToDateNotInstalled:
                if (interactive)
                {
                    MessageBox.Show(
                        this,
                        result.Message ?? $"RFI Inspector {result.CurrentVersion} is up to date.",
                        "RFI Inspector",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }

                break;

            case UpdateAvailability.UpdateAvailable when result.VelopackUpdate is not null:
            {
                var answer = MessageBox.Show(
                    this,
                    $"{result.Message}\n\nDownload and install now? The app will restart.",
                    "Update available",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (answer != MessageBoxResult.Yes)
                {
                    StatusText.Text = $"Update {result.LatestVersion} available — use Check for updates when ready.";
                    return;
                }

                StatusText.Text = $"Downloading update {result.LatestVersion}…";
                try
                {
                    await _updates.DownloadAndApplyAsync(result.VelopackUpdate).ConfigureAwait(true);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        this,
                        $"Could not apply update: {ex.Message}",
                        "RFI Inspector",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }

                break;
            }

            case UpdateAvailability.UpdateAvailable:
            case UpdateAvailability.UpdateAvailableNotInstalled:
            {
                var answer = MessageBox.Show(
                    this,
                    $"{result.Message}\n\nOpen the GitHub Releases page?",
                    "Update available",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (answer == MessageBoxResult.Yes)
                {
                    OpenReleasesPage();
                }
                else
                {
                    StatusText.Text = result.Message ?? "Update available.";
                }

                break;
            }

            case UpdateAvailability.CheckFailed:
                if (interactive)
                {
                    MessageBox.Show(
                        this,
                        result.Message ?? "Update check failed.",
                        "RFI Inspector",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }

                break;
        }
    }

    private static void OpenReleasesPage()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = UpdateService.ReleasesPageUrl,
                UseShellExecute = true,
            });
        }
        catch
        {
            // Ignore browser launch failures.
        }
    }

    private async void OnClosed(object? sender, EventArgs e)
    {
        _uiTimer.Stop();
        PersistSettings();
        _capture.LevelMeasured -= OnLevelMeasured;
        _capture.SamplesAvailable -= OnSamplesAvailable;
        _capture.CaptureFailed -= OnCaptureFailed;
        _frequency.ReadingChanged -= OnFrequencyReadingChanged;
        LocationChanged -= OnWindowLayoutChanged;
        SizeChanged -= OnWindowLayoutChanged;
        StateChanged -= OnWindowLayoutChanged;
        _capture.Dispose();
        try
        {
            await _frequency.DisposeAsync().ConfigureAwait(true);
        }
        catch
        {
            // Best-effort shutdown.
        }

        _mitigationStore.Dispose();
        _eventStore.Dispose();
    }

    private void InitializeSettingsUi()
    {
        _settingsUiSync = true;
        try
        {
            SnrThresholdSlider.Value = _settings.SnrThresholdDb;
            SaveClipsCheckBox.IsChecked = _settings.SaveAudioClips;
            AllowMitigationApplyCheckBox.IsChecked = _settings.AllowMitigationApplyViaHrd;
            AllowApplyFilterCheckBox.IsChecked = _settings.AllowApplyFilter;
            AllowApplyNotchCheckBox.IsChecked = _settings.AllowApplyNotch;
            AllowApplyNrNbCheckBox.IsChecked = _settings.AllowApplyNrNb;
            AllowApplyAgcCheckBox.IsChecked = _settings.AllowApplyAgc;
            RememberFamilyOverrideCheckBox.IsChecked = _settings.RememberMitigationFamilyOverride;
            UpdateMitigationCategoryEnabledState();
        }
        finally
        {
            _settingsUiSync = false;
        }
    }

    private void InitializeMitigationUi()
    {
        if (_settings.RememberMitigationFamilyOverride
            && Enum.TryParse(_settings.LastMitigationFamilyOverride, ignoreCase: true, out ModeFamily remembered))
        {
            _familyOverride = remembered;
        }

        _familyUiSync = true;
        try
        {
            SelectFamilyRadio(_familyOverride ?? ModeFamily.Digital);
        }
        finally
        {
            _familyUiSync = false;
        }

        UpdateApplyControlsVisibility();
        RefreshAppliedChangesUi();
    }

    private void InitializeCatUi()
    {
        _catUiSync = true;
        try
        {
            FrequencySourceCombo.Items.Clear();
            FrequencySourceCombo.Items.Add(new FrequencySourceChoice(FrequencySourceKind.Hamlib));
            FrequencySourceCombo.Items.Add(new FrequencySourceChoice(FrequencySourceKind.Hrd));
            FrequencySourceCombo.Items.Add(new FrequencySourceChoice(FrequencySourceKind.Manual));
            SelectFrequencySource(_frequency.Settings.ActiveSource);

            ManualModeCombo.Items.Clear();
            foreach (var mode in RadioMode.CommonModes)
            {
                ManualModeCombo.Items.Add(mode);
            }

            ManualModeCombo.SelectedItem = RadioMode.Normalize(_frequency.Settings.ManualMode);
            HamlibHostBox.Text = _frequency.Settings.HamlibHost;
            HamlibPortBox.Text = _frequency.Settings.HamlibPort.ToString(CultureInfo.InvariantCulture);
            HrdHostBox.Text = _frequency.Settings.HrdHost;
            HrdPortBox.Text = _frequency.Settings.HrdPort.ToString(CultureInfo.InvariantCulture);
            ManualMhzBox.Text = _frequency.Settings.ManualFrequencyMhz.ToString("0.000", CultureInfo.InvariantCulture);
            UpdateSourcePanels();
        }
        finally
        {
            _catUiSync = false;
        }
    }

    private void ApplyWindowLayoutFromSettings()
    {
        if (_settings.WindowWidth >= MinWidth)
        {
            Width = _settings.WindowWidth;
        }

        if (_settings.WindowHeight >= MinHeight)
        {
            Height = _settings.WindowHeight;
        }

        if (_settings.WindowLeft is double left && _settings.WindowTop is double top)
        {
            // Only apply when on-screen-ish; otherwise keep CenterScreen from XAML.
            if (left > -10000 && top > -10000)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = left;
                Top = top;
            }
        }

        if (string.Equals(_settings.WindowState, "Maximized", StringComparison.OrdinalIgnoreCase))
        {
            WindowState = WindowState.Maximized;
        }
    }

    private void OnWindowLayoutChanged(object? sender, EventArgs e)
    {
        // Persist only restored geometry; Maximized keeps last Normal size.
        if (WindowState == WindowState.Normal)
        {
            _settings.WindowWidth = Width;
            _settings.WindowHeight = Height;
            _settings.WindowLeft = Left;
            _settings.WindowTop = Top;
        }

        _settings.WindowState = WindowState == WindowState.Maximized ? "Maximized" : "Normal";
    }

    private void RefreshButton_OnClick(object sender, RoutedEventArgs e) => RefreshDevices();

    private void DeviceCombo_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_settingsUiSync || _deviceComboSync)
        {
            return;
        }

        // Persist mid-session picks even if monitoring is never started.
        if (DeviceCombo.SelectedItem is CaptureDeviceInfo device)
        {
            _preferredDeviceId = device.Id;
            _settings.SelectedDeviceId = device.Id;
            PersistSettings();
            UpdateCompactStatus();
        }
    }

    private void SnrThresholdSlider_OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_detection is null || _settingsUiSync)
        {
            return;
        }

        _detection.Config.SnrThresholdDb = (float)e.NewValue;
        _settings.SnrThresholdDb = (float)e.NewValue;
        UpdateSnrThresholdLabel();
    }

    private void SaveClipsCheckBox_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_settingsUiSync)
        {
            return;
        }

        _settings.SaveAudioClips = SaveClipsCheckBox.IsChecked == true;
        UpdateSettingsStatusText();
        PersistSettings();
    }

    private void FrequencySourceCombo_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_catUiSync || !TryGetSelectedFrequencySource(out var kind))
        {
            return;
        }

        _frequency.SetActiveSource(kind);
        UpdateSourcePanels();
        ApplyCatSettingsFromUi();
        // Ham Radio Deluxe CAT does not supply audio — re-run capture heuristics so we
        // do not stay on a built-in Realtek mic when a radio / VAC device is present.
        RefreshDevices();
        PersistSettings();
    }

    private void SelectFrequencySource(FrequencySourceKind kind)
    {
        foreach (var item in FrequencySourceCombo.Items)
        {
            if (item is FrequencySourceChoice choice && choice.Kind == kind)
            {
                FrequencySourceCombo.SelectedItem = choice;
                return;
            }
        }

        FrequencySourceCombo.SelectedIndex = FrequencySourceCombo.Items.Count > 0 ? 0 : -1;
    }

    private bool TryGetSelectedFrequencySource(out FrequencySourceKind kind)
    {
        if (FrequencySourceCombo.SelectedItem is FrequencySourceChoice choice)
        {
            kind = choice.Kind;
            return true;
        }

        kind = FrequencySourceKind.Manual;
        return false;
    }

    private void ManualModeCombo_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_catUiSync)
        {
            return;
        }

        ApplyCatSettingsFromUi();
        PersistSettings();
    }

    private void HamlibSettings_OnChanged(object sender, RoutedEventArgs e)
    {
        ApplyCatSettingsFromUi();
        PersistSettings();
    }

    private void HrdSettings_OnChanged(object sender, RoutedEventArgs e)
    {
        ApplyCatSettingsFromUi();
        PersistSettings();
    }

    private void ManualSettings_OnChanged(object sender, RoutedEventArgs e)
    {
        ApplyCatSettingsFromUi();
        PersistSettings();
    }

    private void CatSetting_OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ApplyCatSettingsFromUi();
            PersistSettings();
            e.Handled = true;
        }
    }

    private void UpdateSourcePanels()
    {
        var kind = TryGetSelectedFrequencySource(out var selected)
            ? selected
            : FrequencySourceKind.Manual;
        HamlibSettingsPanel.Visibility = kind == FrequencySourceKind.Hamlib ? Visibility.Visible : Visibility.Collapsed;
        HrdSettingsPanel.Visibility = kind == FrequencySourceKind.Hrd ? Visibility.Visible : Visibility.Collapsed;
        ManualSettingsPanel.Visibility = kind == FrequencySourceKind.Manual ? Visibility.Visible : Visibility.Collapsed;
        if (HrdAudioHintText is not null)
        {
            HrdAudioHintText.Visibility = kind == FrequencySourceKind.Hrd ? Visibility.Visible : Visibility.Collapsed;
        }

        // Mitigation apply is offered when Ham Radio Deluxe (or another writable CAT path later) is selected.
        if (MitigationApplySettingsPanel is not null)
        {
            MitigationApplySettingsPanel.Visibility =
                kind == FrequencySourceKind.Hrd ? Visibility.Visible : Visibility.Collapsed;
        }

        UpdateApplyControlsVisibility();
    }

    private void ApplyCatSettingsFromUi()
    {
        if (_catUiSync)
        {
            return;
        }

        var s = _frequency.Settings;
        s.HamlibHost = string.IsNullOrWhiteSpace(HamlibHostBox.Text) ? "127.0.0.1" : HamlibHostBox.Text.Trim();
        if (int.TryParse(HamlibPortBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int port)
            && port is > 0 and < 65536)
        {
            s.HamlibPort = port;
        }

        s.HrdHost = string.IsNullOrWhiteSpace(HrdHostBox.Text) ? "127.0.0.1" : HrdHostBox.Text.Trim();
        if (int.TryParse(HrdPortBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int hrdPort)
            && hrdPort is > 0 and < 65536)
        {
            s.HrdPort = hrdPort;
        }

        if (double.TryParse(ManualMhzBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double mhz)
            && mhz > 0)
        {
            s.ManualFrequencyMhz = mhz;
        }

        if (ManualModeCombo.SelectedItem is string mode)
        {
            s.ManualMode = RadioMode.Normalize(mode);
        }

        if (TryGetSelectedFrequencySource(out var kind))
        {
            s.ActiveSource = kind;
        }

        SyncUserSettingsFromCat(s);
    }

    private void SyncUserSettingsFromCat(CatSettings s)
    {
        _settings.FrequencySource = s.ActiveSource.ToString();
        _settings.HamlibHost = s.HamlibHost;
        _settings.HamlibPort = s.HamlibPort;
        _settings.HrdHost = s.HrdHost;
        _settings.HrdPort = s.HrdPort;
        _settings.ManualFrequencyMhz = s.ManualFrequencyMhz;
        _settings.ManualMode = s.ManualMode;
    }

    private void PersistSettings()
    {
        try
        {
            if (DeviceCombo.SelectedItem is CaptureDeviceInfo device)
            {
                _settings.SelectedDeviceId = device.Id;
                _preferredDeviceId = device.Id;
            }

            _settings.SnrThresholdDb = (float)SnrThresholdSlider.Value;
            _settings.SaveAudioClips = SaveClipsCheckBox.IsChecked == true;
            SyncMitigationSettingsFromUi();
            SyncUserSettingsFromCat(_frequency.Settings);
            _settingsStore.Save(_settings);
            UpdateSettingsStatusText();
        }
        catch
        {
            // Persistence must not break the monitoring loop.
        }
    }

    private void SyncMitigationSettingsFromUi()
    {
        if (AllowMitigationApplyCheckBox is null)
        {
            return;
        }

        _settings.AllowMitigationApplyViaHrd = AllowMitigationApplyCheckBox.IsChecked == true;
        _settings.AllowApplyFilter = AllowApplyFilterCheckBox.IsChecked == true;
        _settings.AllowApplyNotch = AllowApplyNotchCheckBox.IsChecked == true;
        _settings.AllowApplyNrNb = AllowApplyNrNbCheckBox.IsChecked == true;
        _settings.AllowApplyAgc = AllowApplyAgcCheckBox.IsChecked == true;
        _settings.RememberMitigationFamilyOverride = RememberFamilyOverrideCheckBox.IsChecked == true;
        _settings.LastMitigationFamilyOverride = _familyOverride?.ToString();
    }

    private void MitigationApplySettings_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_settingsUiSync)
        {
            return;
        }

        SyncMitigationSettingsFromUi();
        UpdateMitigationCategoryEnabledState();
        UpdateApplyControlsVisibility();
        PersistSettings();
        RefreshRecommendations(force: true);
    }

    private void UpdateMitigationCategoryEnabledState()
    {
        bool allow = AllowMitigationApplyCheckBox?.IsChecked == true;
        if (AllowApplyFilterCheckBox is not null)
        {
            AllowApplyFilterCheckBox.IsEnabled = allow;
        }

        if (AllowApplyNotchCheckBox is not null)
        {
            AllowApplyNotchCheckBox.IsEnabled = allow;
        }

        if (AllowApplyNrNbCheckBox is not null)
        {
            AllowApplyNrNbCheckBox.IsEnabled = allow;
        }

        if (AllowApplyAgcCheckBox is not null)
        {
            AllowApplyAgcCheckBox.IsEnabled = allow;
        }
    }

    private void UpdateApplyControlsVisibility()
    {
        bool hrd = TryGetSelectedFrequencySource(out var kind) && kind == FrequencySourceKind.Hrd;
        bool allow = hrd && _settings.AllowMitigationApplyViaHrd;
        if (ApplyControlsPanel is not null)
        {
            ApplyControlsPanel.Visibility = allow ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void UpdateSettingsStatusText()
    {
        string clipDir = UserSettingsStore.ResolveClipDirectory(_settings);
        string clips = _settings.SaveAudioClips
            ? $"clips on → {clipDir}"
            : "clips off";

        if (SettingsPathBox is not null)
        {
            SettingsPathBox.Text = _settingsStore.SettingsPath;
        }

        if (ClipsPathBox is not null)
        {
            ClipsPathBox.Text = clipDir;
        }

        if (SettingsStatusText is not null)
        {
            SettingsStatusText.Text = $"Persisted · {clips}";
            SettingsStatusText.ToolTip = $"{_settingsStore.SettingsPath} · {clips}";
        }
    }

    private void UpdateCompactStatus()
    {
        if (CompactStatusText is null)
        {
            return;
        }

        var reading = _latestCat ?? _frequency.Latest;
        string link = reading.IsConnected ? "Connected" : "Disconnected";
        string device = DeviceCombo.SelectedItem is CaptureDeviceInfo d
            ? d.FriendlyName
            : (_preferredDeviceId is not null ? "device set" : "no device");
        CompactStatusText.Text =
            $"{link} · {reading.FrequencyDisplay} {reading.Mode} · {device}";
        CompactStatusText.ToolTip = reading.StatusMessage is { Length: > 0 } msg
            ? $"{CompactStatusText.Text}\n{msg}"
            : CompactStatusText.Text;
    }

    private void OnFrequencyReadingChanged(object? sender, FrequencyReading reading)
    {
        Dispatcher.BeginInvoke(() => ApplyFrequencyReading(reading));
    }

    private void ApplyFrequencyReading(FrequencyReading reading)
    {
        _latestCat = reading;
        string link = reading.IsConnected ? "Connected" : "Disconnected";
        CatStatusText.Text = $"{link} · {reading.FrequencyDisplay} {reading.Mode} · {reading.Source.DisplayName()}";
        if (!string.IsNullOrWhiteSpace(reading.StatusMessage))
        {
            CatStatusText.ToolTip = reading.StatusMessage;
        }
        else
        {
            CatStatusText.ToolTip = CatStatusText.Text;
        }

        UpdateCompactStatus();
        RefreshRecommendations(force: false);
    }

    private void StartButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (DeviceCombo.SelectedItem is not CaptureDeviceInfo device)
        {
            SetIdleUi("Choose a capture device under Settings first.");
            return;
        }

        try
        {
            ApplyCatSettingsFromUi();
            PersistSettings();
            _hasLevel = false;
            _peakHoldLinear = 0;
            _latestSpectrum = null;
            _latestMarkers = Array.Empty<InterfererMarker>();
            _analyzer.Reset();
            _detection.Reset();
            _clipBuffer.Clear();
            _clipBuffer.Configure(48_000, _settings.ClipDurationSeconds);
            _eventLogger.ResetDebounce();
            _sessionStartUtc = DateTimeOffset.UtcNow;
            _sourceClipPaths.Clear();
            _clipOnce.Clear();
            _detection.Config.SnrThresholdDb = (float)SnrThresholdSlider.Value;
            _spectrum.Clear();
            _waterfall.Clear();
            _history.Clear();
            HistoryImage.Source = _history.Source;
            SyncHistoryLegend();
            ClearDetectionsUi();
            _capture.StartMonitoring(device.Id, latencyMilliseconds: 20);
            SetMonitoringUi($"Monitoring: {device.FriendlyName}");
            _uiTimer.Start();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"Could not start WASAPI capture:\n\n{ex.Message}",
                "RFI Inspector",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            SetIdleUi("Start failed — see error dialog.");
        }
    }

    private void StopButton_OnClick(object sender, RoutedEventArgs e)
    {
        PersistSettings();
        StopMonitoring("Monitoring stopped.");
    }

    private void ExportButton_OnClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var events = _eventStore.GetRecentEvents(limit: 10_000);
            if (events.Count == 0)
            {
                MessageBox.Show(
                    this,
                    "No events to export yet. Events are written when detections/interferers are active.",
                    "RFI Inspector",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            var dialog = new SaveFileDialog
            {
                Title = "Export RFI events",
                Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*",
                FileName = $"rfi-events-{DateTime.Now:yyyyMMdd-HHmmss}.csv",
                AddExtension = true,
                DefaultExt = ".csv",
            };

            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            CsvEventExporter.ExportToFile(events, dialog.FileName);
            StatusText.Text = $"Exported {events.Count} event(s) to {dialog.FileName}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"CSV export failed:\n\n{ex.Message}",
                "RFI Inspector",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void SpectrumHost_OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        int w = Math.Max(8, (int)e.NewSize.Width);
        int h = Math.Max(8, (int)e.NewSize.Height);
        _spectrum.EnsureSize(w, h);
        SpectrumImage.Source = _spectrum.Source;
        if (_latestSpectrum is not null)
        {
            _spectrum.Render(_latestSpectrum, _latestMarkers);
        }
    }

    private void WaterfallHost_OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        int w = Math.Max(8, (int)e.NewSize.Width);
        int h = Math.Max(8, (int)e.NewSize.Height);
        _waterfall.EnsureSize(w, h);
        _waterfall.SetActiveMarkers(_latestMarkers);
        WaterfallImage.Source = _waterfall.Source;
    }

    private void HistoryHost_OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        int w = Math.Max(8, (int)e.NewSize.Width);
        int h = Math.Max(8, (int)e.NewSize.Height);
        _history.EnsureSize(w, h);
        HistoryImage.Source = _history.Source;
        RefreshHistoryMap(force: true);
    }

    private void HistoryWindowCombo_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_historyUiSync)
        {
            return;
        }

        if (HistoryWindowCombo.SelectedItem is HistoryWindowChoice choice)
        {
            _historyWindowMinutes = choice.Minutes;
            RefreshHistoryMap(force: true);
        }
    }

    private void HistoryScrollBar_OnScroll(object sender, System.Windows.Controls.Primitives.ScrollEventArgs e) =>
        ApplyHistoryScrollFromBar();

    private void HistoryScrollBar_OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) =>
        ApplyHistoryScrollFromBar();

    private void HistoryLiveButton_OnClick(object sender, RoutedEventArgs e)
    {
        _history.FollowLive();
        SyncHistoryScrollBar();
        RefreshHistoryMap(force: true);
    }

    private void ApplyHistoryScrollFromBar()
    {
        if (_historyScrollSync || HistoryScrollBar is null)
        {
            return;
        }

        _history.SetScrollNorm(HistoryScrollBar.Value);
        RefreshHistoryMap(force: true);
    }

    private void SyncHistoryScrollBar()
    {
        if (HistoryScrollBar is null)
        {
            return;
        }

        _historyScrollSync = true;
        try
        {
            HistoryScrollBar.Value = _history.ScrollNorm;
        }
        finally
        {
            _historyScrollSync = false;
        }
    }

    private void HistoryImage_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (HistoryImage.Source is null || HistoryImage.ActualWidth <= 0 || HistoryImage.ActualHeight <= 0)
        {
            return;
        }

        var pos = e.GetPosition(HistoryImage);
        double scaleX = _history.Source is System.Windows.Media.Imaging.BitmapSource bmp
            ? bmp.PixelWidth / HistoryImage.ActualWidth
            : 1.0;
        double scaleY = _history.Source is System.Windows.Media.Imaging.BitmapSource bmpY
            ? bmpY.PixelHeight / HistoryImage.ActualHeight
            : 1.0;
        var hit = _history.HitTest(pos.X * scaleX, pos.Y * scaleY);
        if (hit is null)
        {
            HistorySelectionText.Text = "No line near click.";
            return;
        }

        ShowHistoryMarker(hit);
        SelectSourceInList(hit.SourceKey);
    }

    private void HistoryLegendItem_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TimelineLegendItem item })
        {
            return;
        }

        e.Handled = true;
        var marker = _history.FindLatestMarker(item.SourceKey);
        if (marker is not null)
        {
            ShowHistoryMarker(marker);
        }
        else
        {
            _selectedSourceKey = item.SourceKey;
            HistorySelectionText.Text = item.Label;
            SelectionDetailText.Text = item.Label;
            SyncSourceLabelEditor(item.SourceKey, item.Label);
        }

        SelectSourceInList(item.SourceKey);
    }

    private void SelectSourceInList(int sourceKey)
    {
        if (DetectionsList?.ItemsSource is not IEnumerable<DetectionListItem> items)
        {
            return;
        }

        var match = items.FirstOrDefault(i => i.SourceKey == sourceKey);
        if (match is not null)
        {
            DetectionsList.SelectedItem = match;
        }
    }

    private void DetectionsList_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DetectionsList.SelectedItem is DetectionListItem item)
        {
            ShowDetectionDetail(item);
        }
    }

    private void LogList_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LogList.SelectedItem is not LogListItem item)
        {
            return;
        }

        var det = item.Event.Detections?.OrderByDescending(d => d.SnrDb).FirstOrDefault();
        if (det is null)
        {
            SelectionDetailText.Text =
                $"{item.FrequencyText} · {item.TimeText} · interferers {item.Event.InterfererCount}"
                + (string.IsNullOrWhiteSpace(item.Event.ClipPath) ? string.Empty : $" · clip {Path.GetFileName(item.Event.ClipPath)}");
            _selectedClipPath = item.Event.ClipPath;
            OpenClipButton.IsEnabled = !string.IsNullOrWhiteSpace(_selectedClipPath) && File.Exists(_selectedClipPath);
            return;
        }

        string? clip = det.ClipPath ?? item.Event.ClipPath;
        string title = string.IsNullOrWhiteSpace(det.UserLabel)
            ? $"src {det.IdentityKey}"
            : det.UserLabel!;
        SelectionDetailText.Text =
            $"{title} · {det.AudioHz:0} Hz · {det.Classification} · {det.SnrDb:0.0} dB · {det.DurationMs} ms"
            + $" · radio {item.FrequencyText} · event {item.TimeText}"
            + (string.IsNullOrWhiteSpace(clip) ? string.Empty : $" · {Path.GetFileName(clip)}");
        _selectedClipPath = clip;
        _selectedSourceKey = det.IdentityKey;
        SyncSourceLabelEditor(det.IdentityKey, det.UserLabel);
        OpenClipButton.IsEnabled = !string.IsNullOrWhiteSpace(_selectedClipPath) && File.Exists(_selectedClipPath);
    }

    private void OpenClipButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_selectedClipPath) || !File.Exists(_selectedClipPath))
        {
            MessageBox.Show(
                this,
                "No clip file is available for this selection yet.",
                "RFI Inspector",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _selectedClipPath,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"Could not open clip:\n\n{ex.Message}",
                "RFI Inspector",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void ShowHistoryMarker(TimelineMarker marker)
    {
        var det = marker.Detection;
        var evt = marker.Event;
        string? clip = det.ClipPath ?? evt.ClipPath;
        string local = evt.Utc.ToLocalTime().ToString("HH:mm:ss");
        string title = string.IsNullOrWhiteSpace(det.UserLabel)
            ? $"src {det.IdentityKey}"
            : det.UserLabel!;
        HistorySelectionText.Text =
            $"{local} · {title} · {det.AudioHz:0} Hz · {det.Classification} · {det.SnrDb:0.0} dB"
            + $" · radio {(evt.RadioHz <= 0 ? "—" : $"{evt.RadioHz / 1_000_000d:0.000} MHz")} {evt.Mode}"
            + (string.IsNullOrWhiteSpace(clip) ? string.Empty : $" · {Path.GetFileName(clip)}");
        SelectionDetailText.Text = HistorySelectionText.Text;
        _selectedClipPath = clip;
        _selectedSourceKey = det.IdentityKey;
        SyncSourceLabelEditor(det.IdentityKey, det.UserLabel);
        OpenClipButton.IsEnabled = !string.IsNullOrWhiteSpace(_selectedClipPath) && File.Exists(_selectedClipPath);
    }

    private void ShowDetectionDetail(DetectionListItem item)
    {
        _selectedSourceKey = item.SourceKey;
        _selectedClipPath = item.ClipPath
            ?? (_sourceClipPaths.TryGetValue(item.SourceKey, out var path) ? path : null);
        string family = string.IsNullOrWhiteSpace(item.FamilyHint) ? string.Empty : $" · {item.FamilyHint}";
        SelectionDetailText.Text =
            $"{item.SourceTitleText} · {item.OffsetText} · {item.ClassificationText} · {item.SnrText} · {item.DurationText}"
            + $" · {item.StatusText} · {item.SeenRangeText} · radio {item.RadioText}{family}"
            + (string.IsNullOrWhiteSpace(_selectedClipPath)
                ? " · no clip yet"
                : $" · clip {Path.GetFileName(_selectedClipPath)}");
        SyncSourceLabelEditor(item.SourceKey, item.UserLabel);
        OpenClipButton.IsEnabled = !string.IsNullOrWhiteSpace(_selectedClipPath) && File.Exists(_selectedClipPath);
    }

    private void SyncSourceLabelEditor(int sourceKey, string? existingLabel)
    {
        if (SourceLabelBox is null || SaveSourceLabelButton is null)
        {
            return;
        }

        bool enabled = sourceKey > 0;
        SourceLabelBox.IsEnabled = enabled;
        SaveSourceLabelButton.IsEnabled = enabled;
        if (!enabled)
        {
            SourceLabelBox.Text = string.Empty;
            return;
        }

        if (_sourceLabels.TryGetValue(sourceKey, out var cached))
        {
            SourceLabelBox.Text = cached;
        }
        else
        {
            SourceLabelBox.Text = existingLabel ?? string.Empty;
        }
    }

    private void SourceLabelBox_OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            SaveSourceLabelButton_OnClick(sender, e);
        }
    }

    private void SaveSourceLabelButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_selectedSourceKey is not int sourceKey || sourceKey <= 0)
        {
            return;
        }

        string label = SourceLabelBox?.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(label))
        {
            MessageBox.Show(
                this,
                "Enter a short name for this source (for example “LED shop light”).",
                "RFI Inspector",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        try
        {
            _eventStore.UpsertSourceLabel(sourceKey, label, DateTimeOffset.UtcNow);
            _sourceLabels[sourceKey] = label;
            if (SelectionDetailText is not null && !SelectionDetailText.Text.Contains(label, StringComparison.Ordinal))
            {
                SelectionDetailText.Text = $"{label} · {SelectionDetailText.Text}";
            }

            // Refresh list/legend so the new name appears immediately.
            if (_latestDetection is not null)
            {
                UpdateDetectionsUi(_latestDetection);
            }

            RefreshHistoryMap(force: true);
            StatusText.Text = $"Labeled source {sourceKey} Hz as “{label}”.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"Could not save label:\n\n{ex.Message}",
                "RFI Inspector",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void RefreshDevices()
    {
        var previousId = (DeviceCombo.SelectedItem as CaptureDeviceInfo)?.Id ?? _preferredDeviceId;
        IReadOnlyList<CaptureDeviceInfo> devices;
        try
        {
            devices = _capture.GetCaptureDevices();
        }
        catch (Exception ex)
        {
            DeviceCombo.ItemsSource = null;
            SetIdleUi($"Device enumeration failed: {ex.Message}");
            return;
        }

        bool preferStationAudio = TryGetSelectedFrequencySource(out var freqKind)
            && freqKind == FrequencySourceKind.Hrd;

        CaptureDeviceInfo? selected = devices.Count == 0
            ? null
            : CaptureDevicePreference.Select(devices, previousId, preferStationAudio);

        _deviceComboSync = true;
        try
        {
            DeviceCombo.ItemsSource = devices;
            DeviceCombo.SelectedItem = selected;
        }
        finally
        {
            _deviceComboSync = false;
        }

        if (devices.Count == 0)
        {
            SetIdleUi("No active WASAPI capture devices found.");
            return;
        }

        if (selected is not null)
        {
            _preferredDeviceId = selected.Id;
            _settings.SelectedDeviceId = selected.Id;
            // Persist auto-pick / restored id (SelectionChanged suppressed during sync).
            PersistSettings();
        }

        UpdateCompactStatus();

        if (!_capture.IsMonitoring)
        {
            string hint = preferStationAudio && selected is not null
                && CaptureDevicePreference.LooksLikeRadioOrVac(selected.FriendlyName)
                ? $" · auto-selected station audio “{selected.FriendlyName}”"
                : preferStationAudio
                    && selected is not null
                    && (CaptureDevicePreference.LooksLikeBuiltInMic(selected.FriendlyName)
                        || CaptureDevicePreference.LooksLikeHeadset(selected.FriendlyName))
                    ? " · Settings: pick Microphone (USB Audio Device) / CODEC or CABLE (not Realtek Array or headset)"
                    : string.Empty;
            SetIdleUi($"{devices.Count} capture device(s) available{hint}.");
        }
    }

    private void StopMonitoring(string status)
    {
        _uiTimer.Stop();
        try
        {
            _capture.StopMonitoring();
        }
        catch (Exception ex)
        {
            status = $"Stop error: {ex.Message}";
        }

        _analyzer.Reset();
        _detection.Reset();
        _clipBuffer.Clear();
        ResetMeter();
        SetIdleUi(status);
        RefreshLogUi(force: true);
    }

    private void OnLevelMeasured(object? sender, AudioLevelSample sample)
    {
        _latestLevel = sample;
        _hasLevel = true;

        if (sample.Peak >= _peakHoldLinear || DateTimeOffset.UtcNow >= _peakHoldUntil)
        {
            _peakHoldLinear = sample.Peak;
            _peakHoldUntil = DateTimeOffset.UtcNow.AddMilliseconds(800);
        }
    }

    private void OnSamplesAvailable(object? sender, AudioSampleBlock block)
    {
        // Capture thread: enqueue into the ring buffer only — never run FFT/detection here.
        _analyzer.SetSampleRate(block.SampleRate);
        _analyzer.EnqueueSamples(block.AsSpan());
        _clipBuffer.Configure(block.SampleRate, _settings.ClipDurationSeconds);
        _clipBuffer.Write(block.AsSpan());
    }

    private void OnCaptureFailed(object? sender, Exception ex)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _uiTimer.Stop();
            _analyzer.Reset();
            _detection.Reset();
            _clipBuffer.Clear();
            ResetMeter();
            SetIdleUi($"Capture failed: {ex.Message}");
            MessageBox.Show(
                this,
                $"WASAPI capture stopped unexpectedly:\n\n{ex.Message}",
                "RFI Inspector",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        });
    }

    private void OnUiTimerTick(object? sender, EventArgs e)
    {
        if (_hasLevel)
        {
            var sample = _latestLevel;
            double trackWidth = Math.Max(0, ((FrameworkElement)RmsBar.Parent).ActualWidth);
            RmsBar.Width = trackWidth * Clamp01(sample.Rms);

            double peakX = trackWidth * Clamp01(_peakHoldLinear);
            PeakMarker.Margin = new Thickness(Math.Max(0, peakX - 1), 0, 0, 0);

            RmsText.Text = $"RMS: {sample.RmsDbFs:0.0} dBFS";
            PeakText.Text = $"Peak: {ToDbFs(_peakHoldLinear):0.0} dBFS";
        }

        _frameScratch.Clear();
        int produced = _analyzer.ProcessAvailable(_frameScratch, maxFrames: 8);
        if (produced == 0)
        {
            return;
        }

        DetectionResult? lastDetection = null;
        for (int i = 0; i < _frameScratch.Count; i++)
        {
            lastDetection = _detection.Process(_frameScratch[i]);
            var frameMarkers = BuildActiveMarkers(lastDetection);
            _waterfall.Push(_frameScratch[i], frameMarkers);
        }

        _latestSpectrum = _frameScratch[^1];
        _latestMarkers = lastDetection is null
            ? Array.Empty<InterfererMarker>()
            : BuildActiveMarkers(lastDetection);
        _spectrum.Render(_latestSpectrum, _latestMarkers);
        SpectrumImage.Source = _spectrum.Source;
        WaterfallImage.Source = _waterfall.Source;

        if (lastDetection is not null)
        {
            _latestDetection = lastDetection;
            UpdateDetectionsUi(lastDetection);
            ConsiderLogging(lastDetection);
            RefreshRecommendations(force: false);
        }
    }

    private static IReadOnlyList<InterfererMarker> BuildActiveMarkers(DetectionResult result)
    {
        var list = new List<InterfererMarker>();
        foreach (var track in result.Tracks)
        {
            if (!track.IsActive)
            {
                continue;
            }

            int sourceKey = track.SourceKey > 0
                ? track.SourceKey
                : SourceIdentity.BinKey(track.FrequencyHz);
            list.Add(new InterfererMarker(sourceKey, track.FrequencyHz));
        }

        return list;
    }

    private void ConsiderLogging(DetectionResult result)
    {
        var cat = _latestCat ?? _frequency.Latest;
        var active = result.Tracks
            .Where(t => t.IsActive)
            .Select(t => new NewLogDetection
            {
                AudioHz = t.FrequencyHz,
                SnrDb = t.SnrDb,
                Classification = t.Classification.Category.ToString(),
                DurationMs = (int)Math.Round(t.Duration.TotalMilliseconds),
                TrackId = t.TrackId,
                SourceKey = t.SourceKey > 0 ? t.SourceKey : SourceIdentity.BinKey(t.FrequencyHz),
                FamilyId = t.FamilyId,
            })
            .ToList();

        _clipOnce.PruneInactive(active.Select(d => d.SourceKey > 0 ? d.SourceKey : d.TrackId));

        // Continuous SQLite history for the rolling chart (interval / change debounce).
        long? id = _eventLogger.Consider(
            result.Utc,
            cat.FrequencyHz,
            cat.Mode,
            result.ActiveInterfererCount,
            active);

        // Clips: once per durable source_key until classification changes (or long inactive).
        // SNR/Hz jitter and history-log ticks must not re-write WAVs; honor ClipMinIntervalSeconds.
        var matching = ClipCaptureHelper.MatchingDetections(_settings, active);
        TimeSpan clipFloor = TimeSpan.FromSeconds(
            _settings.ClipMinIntervalSeconds < 1.0 ? 1.0 : _settings.ClipMinIntervalSeconds);
        var needingClip = _clipOnce.NeedingClip(matching, result.Utc, clipFloor);
        if (id is not null && needingClip.Count > 0)
        {
            float[] snapshot = _clipBuffer.Snapshot();
            int sampleRate = _clipBuffer.SampleRate;
            if (snapshot.Length > 0 && sampleRate > 0)
            {
                try
                {
                    string dir = UserSettingsStore.ResolveClipDirectory(_settings);
                    string? primaryClip = null;
                    foreach (var det in needingClip.OrderByDescending(d => d.SnrDb))
                    {
                        float[] isolated = BandLimitedClipIsolator.Isolate(
                            snapshot,
                            sampleRate,
                            det.AudioHz);
                        int sourceKey = det.SourceKey > 0 ? det.SourceKey : det.TrackId;
                        string path = ClipCaptureHelper.BuildClipFilePath(
                            dir,
                            id.Value,
                            sourceKey,
                            result.Utc);
                        WavFileWriter.WriteMono16(path, isolated, sampleRate);
                        _eventStore.UpdateDetectionClipPath(id.Value, det.TrackId, path);
                        _sourceClipPaths[sourceKey] = path;
                        _clipOnce.MarkClipped(det, result.Utc);
                        primaryClip ??= path;
                    }

                    if (primaryClip is not null)
                    {
                        _eventStore.UpdateEventClipPath(id.Value, primaryClip);
                    }
                }
                catch
                {
                    // Clip write failure must not break monitoring / logging.
                }
            }
        }

        if (id is not null)
        {
            RefreshLogUi(force: true);
        }
        else
        {
            RefreshLogUi(force: false);
        }
    }

    private void RefreshLogUi(bool force)
    {
        var now = DateTimeOffset.UtcNow;
        if (!force && now - _lastLogUiRefresh < TimeSpan.FromSeconds(2))
        {
            return;
        }

        _lastLogUiRefresh = now;
        try
        {
            int count = _eventStore.CountEvents();
            LogCountText.Text = $"SQLite · {count} event(s)";
            var recent = _eventStore.GetRecentEvents(limit: 40);
            LogList.ItemsSource = recent.Select(e => new LogListItem(e)).ToList();

            foreach (var kv in _eventStore.GetAllSourceLabels())
            {
                _sourceLabels[kv.Key] = kv.Value;
            }

            foreach (var evt in recent)
            {
                if (evt.Detections is null)
                {
                    continue;
                }

                foreach (var det in evt.Detections)
                {
                    if (!string.IsNullOrWhiteSpace(det.ClipPath))
                    {
                        _sourceClipPaths[det.IdentityKey] = det.ClipPath;
                    }

                    if (det.SourceKey > 0 && !string.IsNullOrWhiteSpace(det.UserLabel))
                    {
                        _sourceLabels[det.SourceKey] = det.UserLabel!;
                    }
                }
            }

            RefreshHistoryMap(force: true);
        }
        catch (Exception ex)
        {
            LogCountText.Text = $"SQLite error: {ex.Message}";
        }
    }

    private void RefreshHistoryMap(bool force)
    {
        _ = force;
        if (HistoryImage is null)
        {
            return;
        }

        try
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            DateTimeOffset historyFrom = _historyWindowMinutes <= 0
                ? _sessionStartUtc
                : now.AddMinutes(-_historyWindowMinutes);
            if (historyFrom > now)
            {
                historyFrom = now.AddMinutes(-1);
            }

            // Visible window ~1/4 of the selected history span (min 5 min), with scrollback over the rest.
            double visibleMinutes = _historyWindowMinutes <= 0
                ? Math.Max(5.0, (now - _sessionStartUtc).TotalMinutes / 4.0)
                : Math.Max(5.0, _historyWindowMinutes / 4.0);
            if (visibleMinutes > 60)
            {
                visibleMinutes = 60;
            }

            _history.SetHistorySpan(historyFrom, now, TimeSpan.FromMinutes(visibleMinutes));
            var events = _eventStore.GetEventsBetween(historyFrom, now.AddSeconds(1));
            _history.Render(events);
            HistoryImage.Source = _history.Source;
            SyncHistoryLegend();

            string fromLocal = _history.ViewFromUtc.ToLocalTime().ToString("HH:mm:ss");
            string toLocal = _history.ViewToUtc.ToLocalTime().ToString("HH:mm:ss");
            string follow = _history.IsFollowingLive ? " · live" : " · scrolled";
            int tracks = _history.Legend.Count;
            HistoryAxisText.Text =
                $"SNR (dB) vs time · showing {fromLocal}–{toLocal}{follow} · {tracks} source line{(tracks == 1 ? string.Empty : "s")} · click a line or legend";
            SyncHistoryScrollBar();
        }
        catch (Exception ex)
        {
            HistoryAxisText.Text = $"History map error: {ex.Message}";
        }
    }

    private void SyncHistoryLegend()
    {
        if (HistoryLegendList is null)
        {
            return;
        }

        var legend = _history.Legend;
        HistoryLegendList.ItemsSource = legend;
        if (HistoryLegendEmptyText is not null)
        {
            HistoryLegendEmptyText.Visibility =
                legend.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void UpdateDetectionsUi(DetectionResult result)
    {
        int distinctSources = result.Tracks
            .Where(t => t.IsActive)
            .Select(t => t.SourceKey > 0 ? t.SourceKey : SourceIdentity.BinKey(t.FrequencyHz))
            .Distinct()
            .Count();
        InterfererCountText.Text = $"Sources: {distinctSources} · clusters {result.ActiveInterfererCount}";

        var cat = _latestCat ?? _frequency.Latest;
        int? keepSourceKey = _selectedSourceKey
            ?? (DetectionsList.SelectedItem as DetectionListItem)?.SourceKey;

        var items = result.Tracks
            .OrderByDescending(t => t.IsActive)
            .ThenByDescending(t => t.SnrDb)
            .Take(40)
            .Select(t =>
            {
                int key = t.SourceKey > 0 ? t.SourceKey : SourceIdentity.BinKey(t.FrequencyHz);
                _sourceLabels.TryGetValue(key, out var label);
                _sourceClipPaths.TryGetValue(key, out var clip);
                return new DetectionListItem(t, cat.FrequencyHz, cat.Mode, clip, label);
            })
            .ToList();
        DetectionsList.ItemsSource = items;

        if (keepSourceKey is int sk)
        {
            var match = items.FirstOrDefault(i => i.SourceKey == sk);
            if (match is not null)
            {
                DetectionsList.SelectedItem = match;
            }
        }
    }

    private void ClearDetectionsUi()
    {
        InterfererCountText.Text = "Sources: 0";
        DetectionsList.ItemsSource = null;
        _selectedSourceKey = null;
        _selectedClipPath = null;
        _latestDetection = null;
        if (SelectionDetailText is not null)
        {
            SelectionDetailText.Text =
                "Select a source, chart line, or legend key for offset, class, SNR, duration, first/last seen, radio, and clip.";
        }

        if (OpenClipButton is not null)
        {
            OpenClipButton.IsEnabled = false;
        }

        if (SourceLabelBox is not null)
        {
            SourceLabelBox.Text = string.Empty;
            SourceLabelBox.IsEnabled = false;
        }

        if (SaveSourceLabelButton is not null)
        {
            SaveSourceLabelButton.IsEnabled = false;
        }
    }

    private void FamilyRadio_OnChecked(object sender, RoutedEventArgs e)
    {
        if (_familyUiSync)
        {
            return;
        }

        ModeFamily? selected = GetSelectedFamilyFromRadio();
        if (selected is null)
        {
            return;
        }

        _familyOverride = selected;
        if (_settings.RememberMitigationFamilyOverride)
        {
            _settings.LastMitigationFamilyOverride = selected.Value.ToString();
            PersistSettings();
        }

        RefreshRecommendations(force: true);
    }

    private ModeFamily? GetSelectedFamilyFromRadio()
    {
        if (FamilyDigitalRadio?.IsChecked == true)
        {
            return ModeFamily.Digital;
        }

        if (FamilyVoiceRadio?.IsChecked == true)
        {
            return ModeFamily.Voice;
        }

        if (FamilyCwRadio?.IsChecked == true)
        {
            return ModeFamily.Cw;
        }

        return null;
    }

    private void SelectFamilyRadio(ModeFamily family)
    {
        _familyUiSync = true;
        try
        {
            if (FamilyDigitalRadio is not null)
            {
                FamilyDigitalRadio.IsChecked = family == ModeFamily.Digital;
            }

            if (FamilyVoiceRadio is not null)
            {
                FamilyVoiceRadio.IsChecked = family == ModeFamily.Voice;
            }

            if (FamilyCwRadio is not null)
            {
                FamilyCwRadio.IsChecked = family == ModeFamily.Cw;
            }
        }
        finally
        {
            _familyUiSync = false;
        }
    }

    private ModeFamily GetDisplayFamily(ModeFamilyResolution resolution)
    {
        if (_settings.RememberMitigationFamilyOverride
            && Enum.TryParse(_settings.LastMitigationFamilyOverride, ignoreCase: true, out ModeFamily remembered))
        {
            _familyOverride ??= remembered;
        }

        if (_familyOverride is ModeFamily overrideFamily)
        {
            return overrideFamily;
        }

        return resolution.Family ?? ModeFamily.Digital;
    }

    private void RefreshRecommendations(bool force)
    {
        if (RecommendationsList is null)
        {
            return;
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (!force && (now - _lastMitigationRefresh).TotalSeconds < 2)
        {
            return;
        }

        _lastMitigationRefresh = now;

        var cat = _latestCat ?? _frequency.Latest;
        var resolution = ModeFamilyResolver.Resolve(cat.Mode, cat.FrequencyHz);

        // When CAT family changes and we are not remembering an override, follow CAT.
        if (!_settings.RememberMitigationFamilyOverride
            && resolution.Family is ModeFamily resolved
            && _lastResolvedFamily is ModeFamily previous
            && resolved != previous)
        {
            _familyOverride = null;
            SelectFamilyRadio(resolved);
            if (StatusText is not null)
            {
                StatusText.Text =
                    $"Mode is now {ModeFamilyResolver.DisplayName(resolved)} — review {ModeFamilyResolver.DisplayName(resolved)} recommendations.";
            }
        }

        if (resolution.Family is ModeFamily fam)
        {
            _lastResolvedFamily = fam;
            if (_familyOverride is null)
            {
                SelectFamilyRadio(fam);
            }
        }

        ModeFamily displayFamily = GetDisplayFamily(resolution);
        if (ModeUnknownBannerText is not null)
        {
            ModeUnknownBannerText.Visibility = resolution.IsUnknown
                ? Visibility.Visible
                : Visibility.Collapsed;
            ModeUnknownBannerText.Text = resolution.Reason;
        }

        var tracks = BuildMitigationTracks();
        float? rms = _hasLevel ? _latestLevel.RmsDbFs : null;
        float? peak = _hasLevel ? ToDbFs(_peakHoldLinear) : null;
        int activeCount = _latestDetection?.ActiveInterfererCount
            ?? tracks.Count(t => t.IsActive && !t.IsLegitimateTraffic);

        var context = new MitigationContext(
            tracks,
            cat.FrequencyHz,
            cat.Mode,
            resolution.Family,
            displayFamily,
            activeCount,
            (float)StftConfig.DefaultViewMaxHz,
            (float)SnrThresholdSlider.Value,
            rms,
            peak);

        _latestAdvice = _mitigationAdvisor.Build(context);
        if (RecommendationsHeaderText is not null)
        {
            RecommendationsHeaderText.Text = _latestAdvice.HeaderLine(cat.FrequencyHz);
        }

        if (RecommendationsSummaryText is not null)
        {
            RecommendationsSummaryText.Text = _latestAdvice.Summary;
        }

        bool allowSelect = _settings.AllowMitigationApplyViaHrd
            && TryGetSelectedFrequencySource(out var kind)
            && kind == FrequencySourceKind.Hrd;

        var previouslySelected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (RecommendationsList.ItemsSource is IEnumerable<RecommendationListItem> existing)
        {
            foreach (var item in existing.Where(i => i.IsSelected))
            {
                previouslySelected.Add(item.Id);
            }
        }

        var cards = _latestAdvice.ForFamily(displayFamily)
            .Select(r =>
            {
                var item = new RecommendationListItem(r, allowSelect && IsCategoryAllowed(r));
                if (previouslySelected.Contains(r.Id) && item.IsSelectable)
                {
                    item.IsSelected = true;
                }

                return item;
            })
            .ToList();
        RecommendationsList.ItemsSource = cards;
        UpdateApplyControlsVisibility();
    }

    private bool IsCategoryAllowed(MitigationRecommendation recommendation)
    {
        if (!_settings.AllowMitigationApplyViaHrd)
        {
            return false;
        }

        string control = recommendation.MachineControlName ?? recommendation.SuggestedControl;
        if (control.Contains("Filter", StringComparison.OrdinalIgnoreCase)
            || control.Contains("width", StringComparison.OrdinalIgnoreCase))
        {
            return _settings.AllowApplyFilter;
        }

        if (control.Contains("Notch", StringComparison.OrdinalIgnoreCase))
        {
            return _settings.AllowApplyNotch;
        }

        if (control.Contains("NR", StringComparison.OrdinalIgnoreCase)
            || control.Contains("NB", StringComparison.OrdinalIgnoreCase)
            || control.Contains("Noise", StringComparison.OrdinalIgnoreCase)
            || control.Contains("blanker", StringComparison.OrdinalIgnoreCase))
        {
            return _settings.AllowApplyNrNb;
        }

        if (control.Contains("AGC", StringComparison.OrdinalIgnoreCase))
        {
            return _settings.AllowApplyAgc;
        }

        // Combined AGC/NR/NB card — require AGC or NR/NB category.
        if (recommendation.Id.Contains("agc-nr", StringComparison.OrdinalIgnoreCase))
        {
            return _settings.AllowApplyAgc || _settings.AllowApplyNrNb;
        }

        return false;
    }

    private List<MitigationTrackInfo> BuildMitigationTracks()
    {
        if (_latestDetection is { Tracks.Count: > 0 })
        {
            return _latestDetection.Tracks
                .Select(MitigationTrackInfo.FromSignalTrack)
                .ToList();
        }

        // Fall back to SQLite window matching the history chart span.
        try
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            DateTimeOffset from = _historyWindowMinutes <= 0
                ? _sessionStartUtc
                : now.AddMinutes(-_historyWindowMinutes);
            var events = _eventStore.GetEventsBetween(from, now.AddSeconds(1));
            var tracks = new List<MitigationTrackInfo>();
            int id = 1;
            foreach (var evt in events)
            {
                foreach (var det in evt.Detections)
                {
                    tracks.Add(new MitigationTrackInfo(
                        id++,
                        det.AudioHz,
                        det.SnrDb,
                        MitigationTrackInfo.ParseCategory(det.Classification),
                        det.DurationMs,
                        intermittency: 0f,
                        isActive: true));
                }
            }

            return tracks;
        }
        catch
        {
            return [];
        }
    }

    private async void ApplySelectedButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (!_settings.AllowMitigationApplyViaHrd)
        {
            MessageBox.Show(
                this,
                "Enable “Allow applying recommended radio settings via Ham Radio Deluxe” under Settings first.",
                "RFI Inspector",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        if (RecommendationsList.ItemsSource is not IEnumerable<RecommendationListItem> items)
        {
            return;
        }

        var selected = items
            .Where(i => i.IsSelected && i.IsSelectable)
            .Select(i => i.Recommendation)
            .Where(r => r.AutoApplicable
                        && !string.IsNullOrWhiteSpace(r.MachineControlName)
                        && !string.IsNullOrWhiteSpace(r.MachineValue))
            .ToList();

        if (selected.Count == 0)
        {
            MessageBox.Show(
                this,
                "Select one or more auto-applicable recommendations in the active family first.",
                "RFI Inspector",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var cat = _latestCat ?? _frequency.Latest;
        ModeFamily family = GetDisplayFamily(ModeFamilyResolver.Resolve(cat.Mode, cat.FrequencyHz));
        string familyName = ModeFamilyResolver.DisplayName(family);

        var lines = selected.Select(r =>
            $"• {r.SuggestedControl}: → {r.MachineValue} ({r.Id})");
        string body =
            $"Apply {selected.Count} {familyName} suggestion(s) via Ham Radio Deluxe?\n"
            + $"(Mode family: {familyName} · CAT mode: {cat.Mode})\n\n"
            + string.Join("\n", lines)
            + "\n\nA snapshot of current values will be saved. You can Undo or Revert all."
            + "\n\nNote: this build uses a safe scaffolding client — Ham Radio Deluxe is not written until a verified path is enabled.";

        var answer = MessageBox.Show(
            this,
            body,
            "Apply via Ham Radio Deluxe",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Question);
        if (answer != MessageBoxResult.OK)
        {
            return;
        }

        var requests = selected
            .Select(r => new MitigationApplyRequest(r.Id, r.MachineControlName!, r.MachineValue!))
            .ToList();

        try
        {
            var result = await _mitigationSession.ApplyAsync(
                    requests,
                    familyName,
                    cat.Mode)
                .ConfigureAwait(true);

            if (_mitigationSession.SessionSnapshot is { } snap)
            {
                _mitigationStore.SaveSnapshot(
                    _mitigationSession.SessionId,
                    familyName,
                    cat.Mode,
                    snap);
            }

            foreach (var entry in result.Entries)
            {
                _mitigationStore.InsertAppliedChange(new MitigationChangeRecord
                {
                    Utc = entry.Utc,
                    SessionId = entry.SessionId,
                    BatchId = entry.BatchId,
                    ModeFamily = entry.ModeFamily,
                    CatMode = entry.CatMode,
                    RecommendationId = entry.RecommendationId,
                    ControlName = entry.ControlName,
                    BeforeValue = entry.BeforeValue,
                    AfterValue = entry.AfterValue,
                    Status = entry.Status.ToString(),
                    Message = entry.Message,
                    Scaffolded = entry.Scaffolded,
                });
            }

            RefreshAppliedChangesUi();
            StatusText.Text = result.Message;
            if (!result.Success)
            {
                MessageBox.Show(
                    this,
                    result.Message,
                    "RFI Inspector",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"Apply failed: {ex.Message}",
                "RFI Inspector",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private async void UndoLastButton_OnClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var result = await _mitigationSession.UndoLastAsync().ConfigureAwait(true);
            foreach (var entry in result.Entries)
            {
                _mitigationStore.UpdateAppliedChangeStatus(
                    entry.ControlName,
                    entry.SessionId,
                    entry.Status.ToString(),
                    entry.Message);
            }

            RefreshAppliedChangesUi();
            StatusText.Text = result.Message;
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"Undo failed: {ex.Message}",
                "RFI Inspector",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private async void RevertAllButton_OnClick(object sender, RoutedEventArgs e)
    {
        var confirm = MessageBox.Show(
            this,
            "Revert all applied mitigation changes to the pre-session snapshot?",
            "Revert all",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.OK)
        {
            return;
        }

        try
        {
            var result = await _mitigationSession.RevertAllAsync().ConfigureAwait(true);
            foreach (var entry in result.Entries)
            {
                _mitigationStore.UpdateAppliedChangeStatus(
                    entry.ControlName,
                    entry.SessionId,
                    entry.Status.ToString(),
                    entry.Message);
            }

            RefreshAppliedChangesUi();
            StatusText.Text = result.Message;
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"Revert failed: {ex.Message}",
                "RFI Inspector",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void CopyAppliedButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (AppliedChangesList.ItemsSource is not IEnumerable<AppliedChangeListItem> items)
        {
            return;
        }

        string text = string.Join(
            Environment.NewLine,
            items.Select(i => i.SummaryText));
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        try
        {
            Clipboard.SetText(text);
            StatusText.Text = "Applied changes copied to clipboard.";
        }
        catch
        {
            StatusText.Text = "Could not copy applied changes.";
        }
    }

    private void RefreshAppliedChangesUi()
    {
        if (AppliedChangesList is null || AppliedChangesExpander is null)
        {
            return;
        }

        var items = _mitigationSession.History
            .Select(e => new AppliedChangeListItem(e))
            .ToList();
        AppliedChangesList.ItemsSource = items;
        AppliedChangesExpander.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (items.Count > 0)
        {
            AppliedChangesExpander.IsExpanded = true;
        }

        if (UndoLastButton is not null)
        {
            UndoLastButton.IsEnabled = _mitigationSession.CanUndo;
        }

        if (RevertAllButton is not null)
        {
            RevertAllButton.IsEnabled = _mitigationSession.HasActiveChanges
                || _mitigationSession.SessionSnapshot is { Count: > 0 };
        }
    }

    private void UpdateSnrThresholdLabel()
    {
        if (SnrThresholdText is null || SnrThresholdSlider is null)
        {
            return;
        }

        SnrThresholdText.Text = $"{SnrThresholdSlider.Value:0} dB";
    }

    private void SetMonitoringUi(string status)
    {
        StartButton.IsEnabled = false;
        StopButton.IsEnabled = true;
        DeviceCombo.IsEnabled = false;
        RefreshButton.IsEnabled = false;
        StatusText.Text = status;
    }

    private void SetIdleUi(string status)
    {
        StartButton.IsEnabled = true;
        StopButton.IsEnabled = false;
        DeviceCombo.IsEnabled = true;
        RefreshButton.IsEnabled = true;
        StatusText.Text = status;
    }

    private void ResetMeter()
    {
        _hasLevel = false;
        _peakHoldLinear = 0;
        RmsBar.Width = 0;
        PeakMarker.Margin = new Thickness(0);
        RmsText.Text = "RMS: —";
        PeakText.Text = "Peak: —";
    }

    private static double Clamp01(double value)
    {
        if (value < 0d)
        {
            return 0;
        }

        if (value > 1d)
        {
            return 1;
        }

        return value;
    }

    private static float ToDbFs(double linear)
    {
        if (linear <= 1e-10)
        {
            return -100f;
        }

        return 20f * (float)Math.Log10(linear);
    }
}

/// <summary>Combo item for the history chart time-span selector.</summary>
internal sealed class HistoryWindowChoice
{
    public HistoryWindowChoice(int minutes, string label)
    {
        Minutes = minutes;
        Label = label;
    }

    /// <summary>0 = session start; otherwise minutes of scrollable history.</summary>
    public int Minutes { get; }

    public string Label { get; }

    public override string ToString() => Label;
}
