using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace DynamicLightingSync;

public partial class MainWindow : Window
{
    private readonly SettingsService _settingsService = new();
    private readonly LampManager _lampManager = new();
    private readonly List<Border> _paletteBorders = new();

    private AppSettings _settings = new();
    private WinForms.NotifyIcon? _trayIcon;
    private bool[] _selectedZones = Array.Empty<bool>();
    private bool _strokeStarted;
    private bool _isInitializing = true;
    private bool _isExiting;
    private bool _isScreenLocked;

    public MainWindow()
    {
        InitializeComponent();
        LoadWindowAndTrayIcons();
        ManualKeyboardView.ZonePainted += OnManualZonePainted;
        ManualKeyboardView.PaintStrokeEnded += () => _strokeStarted = false;
        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
        SystemEvents.SessionSwitch += SystemEvents_SessionSwitch;
        SystemEvents.PowerModeChanged += SystemEvents_PowerModeChanged;
    }

    private void LoadWindowAndTrayIcons()
    {
        System.Drawing.Icon? trayIco = null;
        try
        {
            var uri = new Uri("pack://application:,,,/Assets/app.ico", UriKind.Absolute);
            var streamInfo = System.Windows.Application.GetResourceStream(uri);
            if (streamInfo != null)
            {
                using var ms = new System.IO.MemoryStream();
                streamInfo.Stream.CopyTo(ms);
                ms.Position = 0;
                Icon = BitmapFrame.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                ms.Position = 0;
                trayIco = new System.Drawing.Icon(ms);
            }
        }
        catch { }

        trayIco ??= CreateFallbackTrayIcon();

        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("Open DynamicLighting Sync", null, (_, _) => RestoreFromTray());
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Mode: Manual & Presets", null, (_, _) => SwitchModeFromTray(LightingMode.Manual));
        menu.Items.Add("Mode: Audio Sync", null, (_, _) => SwitchModeFromTray(LightingMode.AudioSync));
        menu.Items.Add("Mode: Screen Color Sync", null, (_, _) => SwitchModeFromTray(LightingMode.ScreenSync));
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitApplication());

        _trayIcon = new WinForms.NotifyIcon
        {
            Text = "DynamicLighting Sync",
            Icon = trayIco,
            Visible = true,
            ContextMenuStrip = menu
        };
        _trayIcon.DoubleClick += (_, _) => RestoreFromTray();
    }

    private static System.Drawing.Icon CreateFallbackTrayIcon()
    {
        using var bmp = new Bitmap(16, 16);
        using var g = Graphics.FromImage(bmp);
        g.Clear(System.Drawing.Color.Transparent);
        using var b1 = new SolidBrush(System.Drawing.Color.FromArgb(255, 14, 165, 233));
        using var b2 = new SolidBrush(System.Drawing.Color.FromArgb(255, 255, 61, 127));
        g.FillEllipse(b1, 1, 1, 10, 10);
        g.FillEllipse(b2, 5, 5, 10, 10);
        return System.Drawing.Icon.FromHandle(bmp.GetHicon());
    }

    public void RestoreFromTray()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _settings = _settingsService.Load();
        _lampManager.StatusChanged += () => Dispatcher.Invoke(UpdateDeviceBanner);

        await _lampManager.InitializeAsync();
        EnsureZoneArrays();
        BuildPaletteButtons();
        ManualKeyboardView.BuildZones(_lampManager.LampCount);
        AudioKeyboardPreview.BuildZones(_lampManager.LampCount);
        ScreenKeyboardPreview.BuildZones(_lampManager.LampCount);
        RefreshAudioDevices();
        ApplySettingsToUi();

        _isInitializing = false;
        UpdateDeviceBanner();
        ActivateCurrentMode();
    }

    private void SwitchModeFromTray(LightingMode mode)
    {
        Dispatcher.Invoke(() =>
        {
            _settings.ActiveMode = mode;
            UpdateModeRadioButtons();
            SaveAndActivateMode();
        });
    }

    private void ExitApplication()
    {
        _isExiting = true;
        SystemEvents.SessionSwitch -= SystemEvents_SessionSwitch;
        SystemEvents.PowerModeChanged -= SystemEvents_PowerModeChanged;
        _lampManager.StopActiveEngine();
        _lampManager.Dispose();
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        System.Windows.Application.Current.Shutdown();
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_isExiting)
        {
            e.Cancel = true;
            Hide();
        }
    }

    private void UpdateDeviceBanner()
    {
        DeviceInfoText.Text = $"{_lampManager.DeviceName} • {_lampManager.LampCount} Dynamic Zones";
        if (!_lampManager.IsConnected)
        {
            AvailabilityText.Text = "No Device";
            AvailabilityBadge.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(127, 29, 29));
        }
        else if (_lampManager.IsAvailable)
        {
            AvailabilityText.Text = "Dynamic Lighting Active";
            AvailabilityBadge.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(6, 95, 70));
        }
        else
        {
            AvailabilityText.Text = "Set #1 in Windows Dynamic Lighting";
            AvailabilityBadge.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(146, 64, 14));
        }
    }

    private void EnsureZoneArrays()
    {
        int count = Math.Max(1, _lampManager.LampCount);
        while (_settings.ZoneColorIndices.Count < count)
            _settings.ZoneColorIndices.Add(0);
        if (_settings.ZoneColorIndices.Count > count && _lampManager.LampCount > 0)
            _settings.ZoneColorIndices.RemoveRange(count, _settings.ZoneColorIndices.Count - count);

        while (_settings.ZoneBrightnesses.Count < count)
            _settings.ZoneBrightnesses.Add(1.0);
        if (_settings.ZoneBrightnesses.Count > count && _lampManager.LampCount > 0)
            _settings.ZoneBrightnesses.RemoveRange(count, _settings.ZoneBrightnesses.Count - count);

        _selectedZones = new bool[count];
        Array.Fill(_selectedZones, true);
    }

    private void BuildPaletteButtons()
    {
        PalettePanel.Children.Clear();
        _paletteBorders.Clear();

        for (int i = 0; i < 8; i++)
        {
            int idx = i;
            var swatch = new Border
            {
                Width = 30,
                Height = 30,
                Margin = new Thickness(0, 0, 6, 0),
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(2),
                Cursor = System.Windows.Input.Cursors.Hand
            };

            swatch.MouseLeftButtonDown += (_, e) =>
            {
                _settings.SelectedPaletteIndex = idx;
                RefreshPaletteSelection();
                _settingsService.Save(_settings);

                if (e.ClickCount == 2)
                    OpenPaletteColorPicker(idx);
            };

            _paletteBorders.Add(swatch);
            PalettePanel.Children.Add(swatch);
        }
        RefreshPaletteSelection();
    }

    private void RefreshPaletteSelection()
    {
        for (int i = 0; i < _paletteBorders.Count && i < _settings.PaletteHexes.Count; i++)
        {
            var col = ParseMediaColor(_settings.PaletteHexes[i], System.Windows.Media.Color.FromRgb(0, 180, 255));
            _paletteBorders[i].Background = new SolidColorBrush(col);
            bool selected = _settings.SelectedPaletteIndex == i;
            _paletteBorders[i].BorderBrush = new SolidColorBrush(
                selected ? System.Windows.Media.Colors.White : System.Windows.Media.Color.FromRgb(55, 65, 81));
        }

        OffBrushBtn.BorderBrush = new SolidColorBrush(
            _settings.SelectedPaletteIndex < 0 ? System.Windows.Media.Colors.White : System.Windows.Media.Color.FromRgb(71, 85, 105));
    }

    private void OpenPaletteColorPicker(int idx)
    {
        if (idx < 0 || idx >= _settings.PaletteHexes.Count) return;
        var dlg = new ColorPickerWindow(_settings.PaletteHexes[idx]) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            _settings.PaletteHexes[idx] = dlg.SelectedHex;
            RefreshPaletteSelection();
            RefreshManualKeyboardColors();
            _settingsService.Save(_settings);
        }
    }

    private void OnManualZonePainted(int zoneIdx)
    {
        if (zoneIdx < 0 || zoneIdx >= _settings.ZoneColorIndices.Count) return;

        if (!_strokeStarted)
        {
            _strokeStarted = true;
            Array.Fill(_selectedZones, false);
        }
        _selectedZones[zoneIdx] = true;
        _settings.ZoneColorIndices[zoneIdx] = _settings.SelectedPaletteIndex;

        SyncZoneBrightnessSliderToSelection();
        RefreshManualKeyboardColors();
        _settingsService.Save(_settings);
    }

    private void SyncZoneBrightnessSliderToSelection()
    {
        double sum = 0;
        int cnt = 0;
        for (int i = 0; i < _selectedZones.Length && i < _settings.ZoneBrightnesses.Count; i++)
        {
            if (_selectedZones[i])
            {
                sum += _settings.ZoneBrightnesses[i];
                cnt++;
            }
        }
        double avg = cnt > 0 ? (sum / cnt) * 100.0 : 100.0;
        _isInitializing = true;
        ZoneBrightnessSlider.Value = Math.Round(avg);
        ZoneBrightnessVal.Text = $"{ZoneBrightnessSlider.Value:0}%";
        _isInitializing = false;
    }

    private void RefreshManualKeyboardColors()
    {
        int count = Math.Max(1, _lampManager.LampCount);
        var cols = new List<System.Windows.Media.Color>(count);
        for (int i = 0; i < count; i++)
        {
            int slot = i < _settings.ZoneColorIndices.Count ? _settings.ZoneColorIndices[i] : 0;
            double zb = i < _settings.ZoneBrightnesses.Count ? Math.Clamp(_settings.ZoneBrightnesses[i], 0.0, 1.0) : 1.0;

            if (slot < 0 || slot >= _settings.PaletteHexes.Count || zb <= 0.001)
            {
                cols.Add(System.Windows.Media.Color.FromRgb(18, 20, 26));
            }
            else
            {
                var c = ParseMediaColor(_settings.PaletteHexes[slot], System.Windows.Media.Color.FromRgb(0, 180, 255));
                cols.Add(System.Windows.Media.Color.FromRgb(
                    (byte)Math.Round(c.R * zb),
                    (byte)Math.Round(c.G * zb),
                    (byte)Math.Round(c.B * zb)));
            }
        }
        ManualKeyboardView.UpdateColors(cols, _selectedZones);
    }

    private void RefreshAudioColorButtons()
    {
        AudioLowColorBtn.Background = new SolidColorBrush(ParseMediaColor(_settings.AudioLowColorHex, System.Windows.Media.Color.FromRgb(0, 180, 255)));
        AudioMidColorBtn.Background = new SolidColorBrush(ParseMediaColor(_settings.AudioMidColorHex, System.Windows.Media.Color.FromRgb(168, 85, 247)));
        AudioPeakColorBtn.Background = new SolidColorBrush(ParseMediaColor(_settings.AudioPeakColorHex, System.Windows.Media.Color.FromRgb(255, 42, 109)));
    }

    private void ApplySettingsToUi()
    {
        UpdateModeRadioButtons();

        foreach (ComboBoxItem item in ManualPresetCombo.Items)
        {
            if (string.Equals(item.Tag?.ToString(), _settings.ManualPreset.ToString(), StringComparison.Ordinal))
            {
                ManualPresetCombo.SelectedItem = item;
                break;
            }
        }

        ManualSpeedSlider.Value = _settings.ManualSpeed;
        ManualSpeedVal.Text = $"{_settings.ManualSpeed:P0}";

        AudioAutoGainChk.IsChecked = _settings.AudioAutoGain;
        AudioSensSlider.Value = _settings.AudioSensitivity;
        AudioSensVal.Text = $"{_settings.AudioSensitivity:F1}x";
        AudioBassSlider.Value = _settings.AudioBassBoost;
        AudioBassVal.Text = $"{_settings.AudioBassBoost:F1}x";

        ScreenSatSlider.Value = _settings.ScreenSaturation;
        ScreenSatVal.Text = $"{_settings.ScreenSaturation:F1}x";
        ScreenSmoothSlider.Value = _settings.ScreenSmoothing;
        ScreenSmoothVal.Text = $"{_settings.ScreenSmoothing:P0}";

        BrightnessSlider.Value = Math.Round(_settings.MasterBrightness * 100);
        BrightnessVal.Text = $"{BrightnessSlider.Value:0}%";

        PauseBatteryChk.IsChecked = _settings.AutoPauseOnBattery;
        PauseLockChk.IsChecked = _settings.AutoPauseOnScreenLock;
        StartWinChk.IsChecked = _settings.StartWithWindows;

        SyncZoneBrightnessSliderToSelection();
        RefreshPaletteSelection();
        RefreshManualKeyboardColors();
        RefreshAudioColorButtons();
    }

    private void UpdateModeRadioButtons()
    {
        ModeManualBtn.IsChecked = _settings.ActiveMode == LightingMode.Manual;
        ModeAudioBtn.IsChecked = _settings.ActiveMode == LightingMode.AudioSync;
        ModeScreenBtn.IsChecked = _settings.ActiveMode == LightingMode.ScreenSync;

        ManualPanel.Visibility = _settings.ActiveMode == LightingMode.Manual ? Visibility.Visible : Visibility.Collapsed;
        AudioPanel.Visibility = _settings.ActiveMode == LightingMode.AudioSync ? Visibility.Visible : Visibility.Collapsed;
        ScreenPanel.Visibility = _settings.ActiveMode == LightingMode.ScreenSync ? Visibility.Visible : Visibility.Collapsed;

        if (_settings.ActiveMode != LightingMode.ScreenSync)
            ScreenStatusText.Text = "Screen Sync Status: Idle (0 MB allocated)";
    }

    private bool ShouldPauseForPower()
    {
        if (_settings.AutoPauseOnScreenLock && _isScreenLocked)
            return true;
        if (_settings.AutoPauseOnBattery && WinForms.SystemInformation.PowerStatus.PowerLineStatus == WinForms.PowerLineStatus.Offline)
            return true;
        return false;
    }

    private void ActivateCurrentMode()
    {
        if (ShouldPauseForPower())
        {
            _lampManager.StopActiveEngine();
            return;
        }

        ILightingEngine engine = _settings.ActiveMode switch
        {
            LightingMode.AudioSync => new AudioSyncEngine(
                _lampManager,
                () => _settings,
                (name, lvl, frame) => Dispatcher.BeginInvoke(() =>
                {
                    AudioTelemetryText.Text = $"Active Source: {name}";
                    AudioLevelBar.Value = Math.Clamp(lvl, 0.0, 1.0);
                    if (frame.Length > 0)
                        AudioKeyboardPreview.UpdateLiveColors(frame);
                })),
            LightingMode.ScreenSync => new ScreenSyncEngine(
                _lampManager,
                () => _settings,
                (status, frame) => Dispatcher.BeginInvoke(() =>
                {
                    ScreenStatusText.Text = status;
                    if (frame.Length > 0)
                        ScreenKeyboardPreview.UpdateLiveColors(frame);
                })),
            _ => new ManualEffectsEngine(_lampManager, () => _settings)
        };

        _lampManager.SwitchEngine(engine);
    }

    private void SaveAndActivateMode()
    {
        _settingsService.Save(_settings);
        ActivateCurrentMode();
    }

    private void ModeBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_isInitializing || sender is not System.Windows.Controls.RadioButton rb) return;
        if (Enum.TryParse<LightingMode>(rb.Tag?.ToString(), out var mode))
        {
            _settings.ActiveMode = mode;
            UpdateModeRadioButtons();
            SaveAndActivateMode();
        }
    }

    private void RefreshAudioDevices()
    {
        var devices = AudioSyncEngine.GetActivePlaybackDevices();
        AudioDeviceCombo.ItemsSource = devices;
        string target = devices.FirstOrDefault(d => string.Equals(d, _settings.AudioDeviceFilter, StringComparison.OrdinalIgnoreCase))
                        ?? devices.FirstOrDefault()
                        ?? "Auto";
        AudioDeviceCombo.SelectedItem = target;
    }

    private async void RefreshDeviceBtn_Click(object sender, RoutedEventArgs e)
    {
        await _lampManager.InitializeAsync();
        EnsureZoneArrays();
        ManualKeyboardView.BuildZones(_lampManager.LampCount);
        AudioKeyboardPreview.BuildZones(_lampManager.LampCount);
        ScreenKeyboardPreview.BuildZones(_lampManager.LampCount);
        RefreshManualKeyboardColors();
        UpdateDeviceBanner();
    }

    private void RefreshAudioBtn_Click(object sender, RoutedEventArgs e) => RefreshAudioDevices();

    private void AudioDeviceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || AudioDeviceCombo.SelectedItem is not string dev) return;
        _settings.AudioDeviceFilter = dev;
        _settingsService.Save(_settings);
    }

    private void AudioAutoGainChk_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        _settings.AudioAutoGain = AudioAutoGainChk.IsChecked == true;
        _settingsService.Save(_settings);
    }

    private void ManualPresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || ManualPresetCombo.SelectedItem is not ComboBoxItem item) return;
        if (Enum.TryParse<ManualEffectPreset>(item.Tag?.ToString(), out var preset))
        {
            _settings.ManualPreset = preset;
            _settingsService.Save(_settings);
        }
    }

    private void OffBrushBtn_Click(object sender, RoutedEventArgs e)
    {
        _settings.SelectedPaletteIndex = -1;
        RefreshPaletteSelection();
        _settingsService.Save(_settings);
    }

    private void EditSelectedColorBtn_Click(object sender, RoutedEventArgs e)
    {
        int idx = _settings.SelectedPaletteIndex >= 0 ? _settings.SelectedPaletteIndex : 0;
        OpenPaletteColorPicker(idx);
    }

    private void FillAllZonesBtn_Click(object sender, RoutedEventArgs e)
    {
        for (int i = 0; i < _settings.ZoneColorIndices.Count; i++)
            _settings.ZoneColorIndices[i] = _settings.SelectedPaletteIndex;
        RefreshManualKeyboardColors();
        _settingsService.Save(_settings);
    }

    private void SelectAllZonesBtn_Click(object sender, RoutedEventArgs e)
    {
        Array.Fill(_selectedZones, true);
        SyncZoneBrightnessSliderToSelection();
        RefreshManualKeyboardColors();
    }

    private void ZoneBrightnessSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializing) return;
        double val = Math.Clamp(e.NewValue / 100.0, 0.0, 1.0);
        ZoneBrightnessVal.Text = $"{e.NewValue:0}%";
        for (int i = 0; i < _selectedZones.Length && i < _settings.ZoneBrightnesses.Count; i++)
        {
            if (_selectedZones[i])
                _settings.ZoneBrightnesses[i] = val;
        }
        RefreshManualKeyboardColors();
        _settingsService.Save(_settings);
    }

    private void AudioColorBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn || btn.Tag is not string tag) return;
        string initial = tag switch
        {
            "Mid" => _settings.AudioMidColorHex,
            "Peak" => _settings.AudioPeakColorHex,
            _ => _settings.AudioLowColorHex
        };
        var dlg = new ColorPickerWindow(initial) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            if (tag == "Mid") _settings.AudioMidColorHex = dlg.SelectedHex;
            else if (tag == "Peak") _settings.AudioPeakColorHex = dlg.SelectedHex;
            else _settings.AudioLowColorHex = dlg.SelectedHex;
            RefreshAudioColorButtons();
            _settingsService.Save(_settings);
        }
    }

    private void ManualSpeedSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializing) return;
        _settings.ManualSpeed = e.NewValue;
        ManualSpeedVal.Text = $"{e.NewValue:P0}";
        _settingsService.Save(_settings);
    }

    private void AudioSensSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializing) return;
        _settings.AudioSensitivity = e.NewValue;
        AudioSensVal.Text = $"{e.NewValue:F1}x";
        _settingsService.Save(_settings);
    }

    private void AudioBassSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializing) return;
        _settings.AudioBassBoost = e.NewValue;
        AudioBassVal.Text = $"{e.NewValue:F1}x";
        _settingsService.Save(_settings);
    }

    private void ScreenSatSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializing) return;
        _settings.ScreenSaturation = e.NewValue;
        ScreenSatVal.Text = $"{e.NewValue:F1}x";
        _settingsService.Save(_settings);
    }

    private void ScreenSmoothSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializing) return;
        _settings.ScreenSmoothing = e.NewValue;
        ScreenSmoothVal.Text = $"{e.NewValue:P0}";
        _settingsService.Save(_settings);
    }

    private void BrightnessSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isInitializing) return;
        _settings.MasterBrightness = Math.Clamp(e.NewValue / 100.0, 0.0, 1.0);
        BrightnessVal.Text = $"{e.NewValue:0}%";
        _settingsService.Save(_settings);
    }

    private void PowerOption_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        _settings.AutoPauseOnBattery = PauseBatteryChk.IsChecked == true;
        _settings.AutoPauseOnScreenLock = PauseLockChk.IsChecked == true;
        SaveAndActivateMode();
    }

    private void StartWinChk_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        bool enable = StartWinChk.IsChecked == true;
        _settings.StartWithWindows = enable;
        _settingsService.Save(_settings);

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
            if (key == null) return;
            if (enable)
            {
                string? exe = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exe))
                    key.SetValue("DynamicLightingSync", $"\"{exe}\"");
            }
            else
            {
                key.DeleteValue("DynamicLightingSync", false);
            }
        }
        catch { }
    }

    private void SystemEvents_SessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock)
            _isScreenLocked = true;
        else if (e.Reason == SessionSwitchReason.SessionUnlock)
            _isScreenLocked = false;
        else
            return;

        Dispatcher.BeginInvoke(ActivateCurrentMode);
    }

    private void SystemEvents_PowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.StatusChange || e.Mode == PowerModes.Resume)
            Dispatcher.BeginInvoke(ActivateCurrentMode);
    }

    private static System.Windows.Media.Color ParseMediaColor(string hex, System.Windows.Media.Color fallback)
    {
        var wc = ManualEffectsEngine.ParseHex(hex, Windows.UI.Color.FromArgb(255, fallback.R, fallback.G, fallback.B));
        return System.Windows.Media.Color.FromRgb(wc.R, wc.G, wc.B);
    }
}
