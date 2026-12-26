using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DynamicLightingSync;

public partial class ColorPickerWindow : Window
{
    private static readonly string[] PresetColors =
    {
        "#00B4FF", "#38BDF8", "#22C55E", "#A855F7", "#FF3D7F", "#EF4444",
        "#F59E0B", "#EAB308", "#06B6D4", "#EC4899", "#FFFFFF", "#64748B"
    };

    private double _hue;
    private double _sat = 1.0;
    private double _val = 1.0;
    private bool _updating;
    private bool _draggingSv;
    private DateTime _lastDragUpdate = DateTime.MinValue;

    public string SelectedHex { get; private set; }

    public ColorPickerWindow(string initialHex)
    {
        InitializeComponent();
        SelectedHex = initialHex;

        var c = ParseMediaColor(initialHex);
        RgbToHsv(c.R, c.G, c.B, out _hue, out _sat, out _val);

        BuildQuickPresets();
        Loaded += (_, _) =>
        {
            _updating = true;
            HueSlider.Value = _hue;
            _updating = false;
            UpdateVisuals(updateHexText: true);
        };
    }

    private void BuildQuickPresets()
    {
        foreach (string hex in PresetColors)
        {
            var col = ParseMediaColor(hex);
            var btn = new System.Windows.Controls.Button
            {
                Height = 24,
                Margin = new Thickness(2.5),
                Background = new SolidColorBrush(col),
                BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(51, 65, 85)),
                BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand,
                Tag = hex
            };
            btn.Click += (s, _) =>
            {
                if (s is System.Windows.Controls.Button b && b.Tag is string h)
                {
                    var mc = ParseMediaColor(h);
                    RgbToHsv(mc.R, mc.G, mc.B, out _hue, out _sat, out _val);
                    _updating = true;
                    HueSlider.Value = _hue;
                    _updating = false;
                    UpdateVisuals(updateHexText: true);
                }
            };
            QuickPresetsGrid.Children.Add(btn);
        }
    }

    private void SvSurface_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _draggingSv = true;
        SvSurface.CaptureMouse();
        UpdateSvFromMouse(e.GetPosition(SvSurface), force: true);
    }

    private void SvSurface_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_draggingSv && e.LeftButton == MouseButtonState.Pressed)
            UpdateSvFromMouse(e.GetPosition(SvSurface), force: false);
    }

    private void SvSurface_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_draggingSv)
        {
            _draggingSv = false;
            SvSurface.ReleaseMouseCapture();
            UpdateSvFromMouse(e.GetPosition(SvSurface), force: true);
        }
    }

    private void UpdateSvFromMouse(System.Windows.Point pt, bool force)
    {
        var now = DateTime.UtcNow;
        if (!force && (now - _lastDragUpdate).TotalMilliseconds < 30)
            return;
        _lastDragUpdate = now;

        double w = Math.Max(1, SvSurface.ActualWidth);
        double h = Math.Max(1, SvSurface.ActualHeight);
        _sat = Math.Clamp(pt.X / w, 0.0, 1.0);
        _val = Math.Clamp(1.0 - pt.Y / h, 0.0, 1.0);
        UpdateVisuals(updateHexText: true);
    }

    private void HueSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updating) return;
        var now = DateTime.UtcNow;
        if ((now - _lastDragUpdate).TotalMilliseconds < 30)
        {
            _hue = e.NewValue;
            SvSurface.Background = new SolidColorBrush(HsvToColor(_hue, 1.0, 1.0));
            return;
        }
        _lastDragUpdate = now;
        _hue = e.NewValue;
        UpdateVisuals(updateHexText: true);
    }

    private void HexInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updating) return;
        string txt = HexInput.Text.Trim().TrimStart('#');
        if (txt.Length == 6 &&
            byte.TryParse(txt.Substring(0, 2), System.Globalization.NumberStyles.HexNumber, null, out byte r) &&
            byte.TryParse(txt.Substring(2, 2), System.Globalization.NumberStyles.HexNumber, null, out byte g) &&
            byte.TryParse(txt.Substring(4, 2), System.Globalization.NumberStyles.HexNumber, null, out byte b))
        {
            RgbToHsv(r, g, b, out _hue, out _sat, out _val);
            _updating = true;
            HueSlider.Value = _hue;
            _updating = false;
            UpdateVisuals(updateHexText: false);
        }
    }

    private void UpdateVisuals(bool updateHexText)
    {
        var pureHue = HsvToColor(_hue, 1.0, 1.0);
        SvSurface.Background = new SolidColorBrush(pureHue);

        var chosen = HsvToColor(_hue, _sat, _val);
        PreviewSwatch.Background = new SolidColorBrush(chosen);
        SelectedHex = $"#{chosen.R:X2}{chosen.G:X2}{chosen.B:X2}";

        if (updateHexText)
        {
            _updating = true;
            HexInput.Text = SelectedHex;
            _updating = false;
        }

        double w = SvSurface.ActualWidth > 0 ? SvSurface.ActualWidth : 318;
        double h = SvSurface.ActualHeight > 0 ? SvSurface.ActualHeight : 190;
        Canvas.SetLeft(SvMarker, _sat * w - 7);
        Canvas.SetTop(SvMarker, (1.0 - _val) * h - 7);
    }

    private void ApplyBtn_Click(object sender, RoutedEventArgs e)
    {
        SelectedHex = $"#{HsvToColor(_hue, _sat, _val).R:X2}{HsvToColor(_hue, _sat, _val).G:X2}{HsvToColor(_hue, _sat, _val).B:X2}";
        DialogResult = true;
        Close();
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private static System.Windows.Media.Color ParseMediaColor(string hex)
    {
        var wc = ManualEffectsEngine.ParseHex(hex, Windows.UI.Color.FromArgb(255, 0, 180, 255));
        return System.Windows.Media.Color.FromRgb(wc.R, wc.G, wc.B);
    }

    private static System.Windows.Media.Color HsvToColor(double hDeg, double s, double v)
    {
        double h = ((hDeg % 360.0) + 360.0) % 360.0 / 60.0;
        int i = (int)Math.Floor(h);
        double f = h - i;
        double p = v * (1 - s);
        double q = v * (1 - f * s);
        double t = v * (1 - (1 - f) * s);
        var (r, g, b) = (i % 6) switch
        {
            0 => (v, t, p),
            1 => (q, v, p),
            2 => (p, v, t),
            3 => (p, q, v),
            4 => (t, p, v),
            _ => (v, p, q)
        };
        return System.Windows.Media.Color.FromRgb((byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255));
    }

    private static void RgbToHsv(byte r, byte g, byte b, out double h, out double s, out double v)
    {
        double rd = r / 255.0, gd = g / 255.0, bd = b / 255.0;
        double max = Math.Max(rd, Math.Max(gd, bd));
        double min = Math.Min(rd, Math.Min(gd, bd));
        double delta = max - min;

        v = max;
        s = max <= 0 ? 0 : delta / max;

        if (delta <= 1e-6)
        {
            h = 0;
            return;
        }

        if (Math.Abs(max - rd) < 1e-6)
            h = 60.0 * (((gd - bd) / delta) % 6.0);
        else if (Math.Abs(max - gd) < 1e-6)
            h = 60.0 * (((bd - rd) / delta) + 2.0);
        else
            h = 60.0 * (((rd - gd) / delta) + 4.0);

        if (h < 0) h += 360.0;
    }
}
