using System.Diagnostics;
using System.Globalization;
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
    private readonly SpectrumDisplay _spectrum = new();
    private readonly WaterfallDisplay _waterfall = new();
    private readonly DispatcherTimer _uiTimer;
    private readonly List<SpectrumFrame> _frameScratch = new(8);
    private AudioLevelSample _latestLevel;
    private bool _hasLevel;
    private double _peakHoldLinear;
    private DateTimeOffset _peakHoldUntil;
    private SpectrumFrame? _latestSpectrum;
    private FrequencyReading? _latestCat;
    private bool _catUiSync;
    private bool _settingsUiSync;
    private bool _deviceComboSync;
    private bool _updateCheckInProgress;
    private DateTimeOffset _lastLogUiRefresh = DateTimeOffset.MinValue;
    private DateTimeOffset _lastClipUtc = DateTimeOffset.MinValue;
    private string? _preferredDeviceId;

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
        InitializeComponent();

        ApplyWindowLayoutFromSettings();
        VersionText.Text = $"v{AppVersion.Display}";

        _spectrum.SetViewRange(0, StftConfig.DefaultViewMaxHz);
        _waterfall.SetViewRange(0, StftConfig.DefaultViewMaxHz);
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
        RefreshDevices();
        RefreshLogUi(force: true);
        UpdateSettingsStatusText();
        SetIdleUi("Select a capture device, then Start monitoring.");
        PassbandText.Text = $"View: 0–{StftConfig.DefaultViewMaxHz:0} Hz";
        UpdateSnrThresholdLabel();
        ClearDetectionsUi();
        _frequency.Start();
        ApplyFrequencyReading(_frequency.Latest);

        // Quiet launch check — only prompts when a newer release exists.
        _ = CheckForUpdatesAsync(interactive: false);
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

        _eventStore.Dispose();
    }

    private void InitializeSettingsUi()
    {
        _settingsUiSync = true;
        try
        {
            SnrThresholdSlider.Value = _settings.SnrThresholdDb;
            SaveClipsCheckBox.IsChecked = _settings.SaveAudioClips;
        }
        finally
        {
            _settingsUiSync = false;
        }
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
            SyncUserSettingsFromCat(_frequency.Settings);
            _settingsStore.Save(_settings);
            UpdateSettingsStatusText();
        }
        catch
        {
            // Persistence must not break the monitoring loop.
        }
    }

    private void UpdateSettingsStatusText()
    {
        if (SettingsStatusText is null)
        {
            return;
        }

        string clips = _settings.SaveAudioClips
            ? $"clips on → {UserSettingsStore.ResolveClipDirectory(_settings)}"
            : "clips off";
        SettingsStatusText.Text = $"Settings: {_settingsStore.SettingsPath} · {clips}";
        SettingsStatusText.ToolTip = SettingsStatusText.Text;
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
    }

    private void StartButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (DeviceCombo.SelectedItem is not CaptureDeviceInfo device)
        {
            SetIdleUi("Choose a capture device first.");
            return;
        }

        try
        {
            ApplyCatSettingsFromUi();
            PersistSettings();
            _hasLevel = false;
            _peakHoldLinear = 0;
            _latestSpectrum = null;
            _analyzer.Reset();
            _detection.Reset();
            _clipBuffer.Clear();
            _clipBuffer.Configure(48_000, _settings.ClipDurationSeconds);
            _eventLogger.ResetDebounce();
            _detection.Config.SnrThresholdDb = (float)SnrThresholdSlider.Value;
            _spectrum.Clear();
            _waterfall.Clear();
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
            _spectrum.Render(_latestSpectrum);
        }
    }

    private void WaterfallHost_OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        int w = Math.Max(8, (int)e.NewSize.Width);
        int h = Math.Max(8, (int)e.NewSize.Height);
        _waterfall.EnsureSize(w, h);
        WaterfallImage.Source = _waterfall.Source;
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

        if (!_capture.IsMonitoring)
        {
            string hint = preferStationAudio && selected is not null
                && CaptureDevicePreference.LooksLikeRadioOrVac(selected.FriendlyName)
                ? $" · auto-selected station audio “{selected.FriendlyName}”"
                : preferStationAudio
                    && selected is not null
                    && (CaptureDevicePreference.LooksLikeBuiltInMic(selected.FriendlyName)
                        || CaptureDevicePreference.LooksLikeHeadset(selected.FriendlyName))
                    ? " · pick Microphone (USB Audio Device) / CODEC or CABLE (not Realtek Array or headset)"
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
            _waterfall.Push(_frameScratch[i]);
            lastDetection = _detection.Process(_frameScratch[i]);
        }

        _latestSpectrum = _frameScratch[^1];
        _spectrum.Render(_latestSpectrum);
        SpectrumImage.Source = _spectrum.Source;
        WaterfallImage.Source = _waterfall.Source;

        if (lastDetection is not null)
        {
            UpdateDetectionsUi(lastDetection);
            ConsiderLogging(lastDetection);
        }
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
            })
            .ToList();

        bool wantClip = ClipCaptureHelper.ShouldCapture(_settings, active)
            && ClipCaptureHelper.IntervalElapsed(result.Utc, _lastClipUtc, _settings);
        float[]? snapshot = null;
        int sampleRate = 0;
        if (wantClip)
        {
            snapshot = _clipBuffer.Snapshot();
            sampleRate = _clipBuffer.SampleRate;
        }

        long? id = _eventLogger.Consider(
            result.Utc,
            cat.FrequencyHz,
            cat.Mode,
            result.ActiveInterfererCount,
            active);

        if (id is not null && wantClip && snapshot is { Length: > 0 } && sampleRate > 0)
        {
            try
            {
                string dir = UserSettingsStore.ResolveClipDirectory(_settings);
                string path = ClipCaptureHelper.BuildClipFilePath(dir, id.Value, result.Utc);
                WavFileWriter.WriteMono16(path, snapshot, sampleRate);
                _eventStore.UpdateEventClipPath(id.Value, path);
                _lastClipUtc = result.Utc;
            }
            catch
            {
                // Clip write failure must not break monitoring / logging.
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
        }
        catch (Exception ex)
        {
            LogCountText.Text = $"SQLite error: {ex.Message}";
        }
    }

    private void UpdateDetectionsUi(DetectionResult result)
    {
        InterfererCountText.Text = $"Interferers: {result.ActiveInterfererCount}";

        // Active first (by SNR), then recent (by last-seen / frequency).
        var items = result.Tracks
            .OrderByDescending(t => t.IsActive)
            .ThenByDescending(t => t.SnrDb)
            .Take(40)
            .Select(t => new DetectionListItem(t))
            .ToList();
        DetectionsList.ItemsSource = items;
    }

    private void ClearDetectionsUi()
    {
        InterfererCountText.Text = "Interferers: 0";
        DetectionsList.ItemsSource = null;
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
