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

namespace RfiInspector;

public partial class MainWindow : Window
{
    private readonly IAudioCaptureService _capture;
    private readonly SpectrumAnalyzer _analyzer;
    private readonly DetectionEngine _detection;
    private readonly FrequencySourceService _frequency;
    private readonly IEventStore _eventStore;
    private readonly DetectionEventLogger _eventLogger;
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
    private DateTimeOffset _lastLogUiRefresh = DateTimeOffset.MinValue;

    public MainWindow()
        : this(
            new WasapiCaptureService(),
            new SpectrumAnalyzer(),
            new DetectionEngine(),
            new FrequencySourceService(),
            CreateDefaultEventStore())
    {
    }

    internal MainWindow(
        IAudioCaptureService capture,
        SpectrumAnalyzer? analyzer = null,
        DetectionEngine? detection = null,
        FrequencySourceService? frequency = null,
        IEventStore? eventStore = null)
    {
        _capture = capture ?? throw new ArgumentNullException(nameof(capture));
        _analyzer = analyzer ?? new SpectrumAnalyzer();
        _detection = detection ?? new DetectionEngine();
        _frequency = frequency ?? new FrequencySourceService();
        _eventStore = eventStore ?? CreateDefaultEventStore();
        _eventLogger = new DetectionEventLogger(_eventStore, TimeSpan.FromSeconds(5));
        InitializeComponent();

        _spectrum.SetViewRange(0, StftConfig.DefaultViewMaxHz);
        _waterfall.SetViewRange(0, StftConfig.DefaultViewMaxHz);
        _detection.Config.SnrThresholdDb = (float)SnrThresholdSlider.Value;
        UpdateSnrThresholdLabel();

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
    }

    private static IEventStore CreateDefaultEventStore() =>
        new SqliteEventStore(SqliteEventStore.DefaultDatabasePath);

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        InitializeCatUi();
        RefreshDevices();
        RefreshLogUi(force: true);
        SetIdleUi("Select a capture device, then Start monitoring.");
        PassbandText.Text = $"View: 0–{StftConfig.DefaultViewMaxHz:0} Hz";
        UpdateSnrThresholdLabel();
        ClearDetectionsUi();
        _frequency.Start();
        ApplyFrequencyReading(_frequency.Latest);
    }

    private async void OnClosed(object? sender, EventArgs e)
    {
        _uiTimer.Stop();
        _capture.LevelMeasured -= OnLevelMeasured;
        _capture.SamplesAvailable -= OnSamplesAvailable;
        _capture.CaptureFailed -= OnCaptureFailed;
        _frequency.ReadingChanged -= OnFrequencyReadingChanged;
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

    private void InitializeCatUi()
    {
        _catUiSync = true;
        try
        {
            FrequencySourceCombo.Items.Clear();
            FrequencySourceCombo.Items.Add(FrequencySourceKind.Hamlib);
            FrequencySourceCombo.Items.Add(FrequencySourceKind.Hrd);
            FrequencySourceCombo.Items.Add(FrequencySourceKind.Manual);
            FrequencySourceCombo.SelectedItem = _frequency.Settings.ActiveSource;

            ManualModeCombo.Items.Clear();
            foreach (var mode in RadioMode.CommonModes)
            {
                ManualModeCombo.Items.Add(mode);
            }

            ManualModeCombo.SelectedItem = RadioMode.Normalize(_frequency.Settings.ManualMode);
            HamlibHostBox.Text = _frequency.Settings.HamlibHost;
            HamlibPortBox.Text = _frequency.Settings.HamlibPort.ToString(CultureInfo.InvariantCulture);
            HrdPortBox.Text = _frequency.Settings.HrdPortName;
            HrdBaudBox.Text = _frequency.Settings.HrdBaudRate.ToString(CultureInfo.InvariantCulture);
            ManualMhzBox.Text = _frequency.Settings.ManualFrequencyMhz.ToString("0.000", CultureInfo.InvariantCulture);
            UpdateSourcePanels();
        }
        finally
        {
            _catUiSync = false;
        }
    }

    private void RefreshButton_OnClick(object sender, RoutedEventArgs e) => RefreshDevices();

    private void SnrThresholdSlider_OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_detection is null)
        {
            return;
        }

        _detection.Config.SnrThresholdDb = (float)e.NewValue;
        UpdateSnrThresholdLabel();
    }

    private void FrequencySourceCombo_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_catUiSync || FrequencySourceCombo.SelectedItem is not FrequencySourceKind kind)
        {
            return;
        }

        _frequency.SetActiveSource(kind);
        UpdateSourcePanels();
        ApplyCatSettingsFromUi();
    }

    private void ManualModeCombo_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_catUiSync)
        {
            return;
        }

        ApplyCatSettingsFromUi();
    }

    private void HamlibSettings_OnChanged(object sender, RoutedEventArgs e) => ApplyCatSettingsFromUi();

    private void HrdSettings_OnChanged(object sender, RoutedEventArgs e) => ApplyCatSettingsFromUi();

    private void ManualSettings_OnChanged(object sender, RoutedEventArgs e) => ApplyCatSettingsFromUi();

    private void CatSetting_OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ApplyCatSettingsFromUi();
            e.Handled = true;
        }
    }

    private void UpdateSourcePanels()
    {
        var kind = FrequencySourceCombo.SelectedItem is FrequencySourceKind k
            ? k
            : FrequencySourceKind.Manual;
        HamlibSettingsPanel.Visibility = kind == FrequencySourceKind.Hamlib ? Visibility.Visible : Visibility.Collapsed;
        HrdSettingsPanel.Visibility = kind == FrequencySourceKind.Hrd ? Visibility.Visible : Visibility.Collapsed;
        ManualSettingsPanel.Visibility = kind == FrequencySourceKind.Manual ? Visibility.Visible : Visibility.Collapsed;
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

        s.HrdPortName = string.IsNullOrWhiteSpace(HrdPortBox.Text) ? "COM3" : HrdPortBox.Text.Trim();
        if (int.TryParse(HrdBaudBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int baud)
            && baud > 0)
        {
            s.HrdBaudRate = baud;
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

        if (FrequencySourceCombo.SelectedItem is FrequencySourceKind kind)
        {
            s.ActiveSource = kind;
        }
    }

    private void OnFrequencyReadingChanged(object? sender, FrequencyReading reading)
    {
        Dispatcher.BeginInvoke(() => ApplyFrequencyReading(reading));
    }

    private void ApplyFrequencyReading(FrequencyReading reading)
    {
        _latestCat = reading;
        string link = reading.IsConnected ? "Connected" : "Disconnected";
        CatStatusText.Text = $"{link} · {reading.FrequencyDisplay} {reading.Mode} · {reading.Source}";
        if (!string.IsNullOrWhiteSpace(reading.StatusMessage))
        {
            CatStatusText.ToolTip = reading.StatusMessage;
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
            _hasLevel = false;
            _peakHoldLinear = 0;
            _latestSpectrum = null;
            _analyzer.Reset();
            _detection.Reset();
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

    private void StopButton_OnClick(object sender, RoutedEventArgs e) => StopMonitoring("Monitoring stopped.");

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
        var previousId = (DeviceCombo.SelectedItem as CaptureDeviceInfo)?.Id;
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

        DeviceCombo.ItemsSource = devices;
        if (devices.Count == 0)
        {
            DeviceCombo.SelectedItem = null;
            SetIdleUi("No active WASAPI capture devices found.");
            return;
        }

        CaptureDeviceInfo? selected = null;
        if (previousId is not null)
        {
            selected = devices.FirstOrDefault(d => d.Id == previousId);
        }

        selected ??= devices.FirstOrDefault(d => d.IsDefault) ?? devices[0];
        DeviceCombo.SelectedItem = selected;

        if (!_capture.IsMonitoring)
        {
            SetIdleUi($"{devices.Count} capture device(s) available.");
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
    }

    private void OnCaptureFailed(object? sender, Exception ex)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _uiTimer.Stop();
            _analyzer.Reset();
            _detection.Reset();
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

        long? id = _eventLogger.Consider(
            result.Utc,
            cat.FrequencyHz,
            cat.Mode,
            result.ActiveInterfererCount,
            active);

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
