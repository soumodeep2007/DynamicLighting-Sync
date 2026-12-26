using WinColor = Windows.UI.Color;

namespace DynamicLightingSync;

public sealed class ManualEffectsEngine : ILightingEngine
{
    private readonly LampManager _lampManager;
    private readonly Func<AppSettings> _getSettings;
    private CancellationTokenSource? _cts;
    private Task? _worker;

    public ManualEffectsEngine(LampManager lampManager, Func<AppSettings> getSettings)
    {
        _lampManager = lampManager;
        _getSettings = getSettings;
    }

    public void Start()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _worker = Task.Run(() => RunLoopAsync(token), token);
    }

    public void Stop()
    {
        if (_cts == null) return;
        try { _cts.Cancel(); } catch { }
        try { _worker?.Wait(400); } catch { }
    }

    private async Task RunLoopAsync(CancellationToken ct)
    {
        double phase = 0.0;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        double lastTime = 0;

        while (!ct.IsCancellationRequested)
        {
            var settings = _getSettings();
            var zones = _lampManager.Zones;
            int count = zones.Count;

            if (count > 0)
            {
                double now = sw.Elapsed.TotalSeconds;
                double dt = Math.Clamp(now - lastTime, 0.005, 0.2);
                lastTime = now;

                double speed = Math.Clamp(settings.ManualSpeed, 0.05, 1.0);
                phase += dt * (0.4 + speed * 3.6);

                var palette = new WinColor[settings.PaletteHexes.Count];
                for (int p = 0; p < palette.Length; p++)
                    palette[p] = ParseHex(settings.PaletteHexes[p], WinColor.FromArgb(255, 0, 180, 255));

                var primary = palette.Length > 0 ? palette[0] : WinColor.FromArgb(255, 0, 180, 255);
                var secondary = palette.Length > 1 ? palette[1] : WinColor.FromArgb(255, 255, 61, 127);

                var indices = settings.ZoneColorIndices;
                var zoneBright = settings.ZoneBrightnesses;
                var frame = new WinColor[count];

                for (int i = 0; i < count; i++)
                {
                    int slot = i < indices.Count ? indices[i] : 0;
                    double zb = i < zoneBright.Count ? Math.Clamp(zoneBright[i], 0.0, 1.0) : 1.0;

                    if (slot < 0 || zb <= 0.001)
                    {
                        frame[i] = WinColor.FromArgb(255, 0, 0, 0);
                        continue;
                    }

                    double nx = zones[i].NormX;
                    WinColor baseCol = slot < palette.Length ? palette[slot] : primary;

                    WinColor effectCol = settings.ManualPreset switch
                    {
                        ManualEffectPreset.Static => baseCol,
                        ManualEffectPreset.Breathing => Scale(baseCol, 0.12 + 0.88 * (0.5 + 0.5 * Math.Sin(phase * 1.6))),
                        ManualEffectPreset.ColorWave => HsvToColor((nx + phase * 0.18) % 1.0, 0.92, 1.0),
                        ManualEffectPreset.DualColorSplit => ComputeSplit(primary, secondary, nx, phase),
                        _ => baseCol
                    };

                    frame[i] = Scale(effectCol, zb);
                }

                _lampManager.ApplyColors(frame, settings.MasterBrightness);
            }

            int delayMs = settings.ManualPreset == ManualEffectPreset.Static ? 100 : 33;
            try { await Task.Delay(delayMs, ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    private static WinColor ComputeSplit(WinColor p, WinColor s, double nx, double phase)
    {
        double split = 0.5 + 0.25 * Math.Sin(phase * 0.8);
        double t = Math.Clamp((nx - (split - 0.12)) / 0.24, 0.0, 1.0);
        return WinColor.FromArgb(
            255,
            (byte)Math.Round(p.R + (s.R - p.R) * t),
            (byte)Math.Round(p.G + (s.G - p.G) * t),
            (byte)Math.Round(p.B + (s.B - p.B) * t));
    }

    private static WinColor Scale(WinColor c, double k) => WinColor.FromArgb(
        255,
        (byte)Math.Clamp((int)Math.Round(c.R * k), 0, 255),
        (byte)Math.Clamp((int)Math.Round(c.G * k), 0, 255),
        (byte)Math.Clamp((int)Math.Round(c.B * k), 0, 255));

    public static WinColor ParseHex(string hex, WinColor fallback)
    {
        try
        {
            string h = hex.Trim().TrimStart('#');
            if (h.Length == 6)
            {
                return WinColor.FromArgb(255,
                    Convert.ToByte(h.Substring(0, 2), 16),
                    Convert.ToByte(h.Substring(2, 2), 16),
                    Convert.ToByte(h.Substring(4, 2), 16));
            }
        }
        catch { }
        return fallback;
    }

    private static WinColor HsvToColor(double h, double s, double v)
    {
        h = (h % 1.0 + 1.0) % 1.0;
        double i = Math.Floor(h * 6);
        double f = h * 6 - i;
        double p = v * (1 - s);
        double q = v * (1 - f * s);
        double t = v * (1 - (1 - f) * s);
        var (r, g, b) = ((int)i % 6) switch
        {
            0 => (v, t, p),
            1 => (q, v, p),
            2 => (p, v, t),
            3 => (p, q, v),
            4 => (t, p, v),
            _ => (v, p, q)
        };
        return WinColor.FromArgb(255, (byte)(r * 255), (byte)(g * 255), (byte)(b * 255));
    }

    public void Dispose()
    {
        Stop();
        _cts?.Dispose();
        _cts = null;
    }
}
