using System.Windows;
using System.Windows.Threading;
using RfiInspector.Analysis;
using RfiInspector.Audio;

namespace RfiInspector;

public partial class MainWindow : Window
{
    private readonly IAudioCaptureService _capture;
    private readonly SpectrumAnalyzer _analyzer;
    private readonly DetectionEngine _detection;
    private readonly SpectrumDisplay _spectrum = new();
    private readonly WaterfallDisplay _waterfall = new();
    private readonly DispatcherTimer _uiTimer;
    private readonly List<SpectrumFrame> _frameScratch = new(8);
    private AudioLevelSample _latestLevel;
    private bool _hasLevel;
    private double _peakHoldLinear;
    private DateTimeOffset _peakHoldUntil;
    private SpectrumFrame? _latestSpectrum;

    public MainWindow()
        : this(new WasapiCaptureService(), new SpectrumAnalyzer(), new DetectionEngine())
    {
    }

    internal MainWindow(
        IAudioCaptureService capture,
        SpectrumAnalyzer? analyzer = null,
        DetectionEngine? detection = null)
    {
        _capture = capture ?? throw new ArgumentNullException(nameof(capture));
        _analyzer = analyzer ?? new SpectrumAnalyzer();
        _detection = detection ?? new DetectionEngine();
        InitializeComponent();

        _spectrum.SetViewRange(0, StftConfig.DefaultViewMaxHz);
        _waterfall.SetViewRange(0, StftConfig.DefaultViewMaxHz);
        // Slider default is 12 dB; keep engine in sync after XAML load.
        _detection.Config.SnrThresholdDb = (float)SnrThresholdSlider.Value;
        UpdateSnrThresholdLabel();

        _capture.LevelMeasured += OnLevelMeasured;
        _capture.SamplesAvailable += OnSamplesAvailable;
        _capture.CaptureFailed += OnCaptureFailed;

        _uiTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _uiTimer.Tick += OnUiTimerTick;

        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        RefreshDevices();
        SetIdleUi("Select a capture device, then Start monitoring.");
        PassbandText.Text = $"View: 0–{StftConfig.DefaultViewMaxHz:0} Hz";
        UpdateSnrThresholdLabel();
        ClearDetectionsUi();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _uiTimer.Stop();
        _capture.LevelMeasured -= OnLevelMeasured;
        _capture.SamplesAvailable -= OnSamplesAvailable;
        _capture.CaptureFailed -= OnCaptureFailed;
        _capture.Dispose();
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

    private void StartButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (DeviceCombo.SelectedItem is not CaptureDeviceInfo device)
        {
            SetIdleUi("Choose a capture device first.");
            return;
        }

        try
        {
            _hasLevel = false;
            _peakHoldLinear = 0;
            _latestSpectrum = null;
            _analyzer.Reset();
            _detection.Reset();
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
