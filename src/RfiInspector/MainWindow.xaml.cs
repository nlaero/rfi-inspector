using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using RfiInspector.Audio;

namespace RfiInspector;

public partial class MainWindow : Window
{
    private readonly IAudioCaptureService _capture;
    private readonly DispatcherTimer _uiTimer;
    private AudioLevelSample _latestLevel;
    private bool _hasLevel;
    private double _peakHoldLinear;
    private DateTimeOffset _peakHoldUntil;

    public MainWindow()
        : this(new WasapiCaptureService())
    {
    }

    internal MainWindow(IAudioCaptureService capture)
    {
        _capture = capture ?? throw new ArgumentNullException(nameof(capture));
        InitializeComponent();

        _capture.LevelMeasured += OnLevelMeasured;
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
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _uiTimer.Stop();
        _capture.LevelMeasured -= OnLevelMeasured;
        _capture.CaptureFailed -= OnCaptureFailed;
        _capture.Dispose();
    }

    private void RefreshButton_OnClick(object sender, RoutedEventArgs e) => RefreshDevices();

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

    private void OnCaptureFailed(object? sender, Exception ex)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _uiTimer.Stop();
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
        if (!_hasLevel)
        {
            return;
        }

        var sample = _latestLevel;
        double trackWidth = Math.Max(0, ((FrameworkElement)RmsBar.Parent).ActualWidth);
        RmsBar.Width = trackWidth * Clamp01(sample.Rms);

        double peakX = trackWidth * Clamp01(_peakHoldLinear);
        PeakMarker.Margin = new Thickness(Math.Max(0, peakX - 1), 0, 0, 0);

        RmsText.Text = $"RMS: {sample.RmsDbFs:0.0} dBFS";
        PeakText.Text = $"Peak: {ToDbFs(_peakHoldLinear):0.0} dBFS";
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
