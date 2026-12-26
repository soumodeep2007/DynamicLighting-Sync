using Windows.Devices.Enumeration;
using Windows.Devices.Lights;
using WinColor = Windows.UI.Color;

namespace DynamicLightingSync;

public sealed record LampZoneInfo(int Index, double NormX, double NormY, double RawX, double RawY);

public sealed class LampManager : IDisposable
{
    private readonly object _stateLock = new();
    private readonly object _hardwareLock = new();

    private LampArray? _lampArray;
    private int[] _allIndices = Array.Empty<int>();
    private ILightingEngine? _activeEngine;
    private bool _disposed;

    public string DeviceName { get; private set; } = "No LampArray Detected";
    public int LampCount { get; private set; }
    public bool IsConnected => _lampArray?.IsConnected ?? false;
    public bool IsAvailable => _lampArray?.IsAvailable ?? false;
    public IReadOnlyList<LampZoneInfo> Zones { get; private set; } = Array.Empty<LampZoneInfo>();

    public event Action? StatusChanged;

    public async Task InitializeAsync()
    {
        try
        {
            string selector = LampArray.GetDeviceSelector();
            var devices = await DeviceInformation.FindAllAsync(selector);
            if (devices.Count == 0)
            {
                DeviceName = "No Dynamic Lighting Keyboard Found";
                LampCount = 0;
                Zones = Array.Empty<LampZoneInfo>();
                StatusChanged?.Invoke();
                return;
            }

            var chosen = devices.FirstOrDefault(d => d.IsEnabled) ?? devices[0];
            var la = await LampArray.FromIdAsync(chosen.Id);

            lock (_hardwareLock)
            {
                if (_lampArray != null)
                {
                    _lampArray.AvailabilityChanged -= OnLampAvailabilityChanged;
                    if (_lampArray is object obj && obj is IDisposable disp) disp.Dispose();
                }

                _lampArray = la;
                DeviceName = chosen.Name;
                LampCount = la.LampCount;
                _allIndices = Enumerable.Range(0, LampCount).ToArray();
                Zones = BuildNormalizedZones(la);
                la.AvailabilityChanged += OnLampAvailabilityChanged;
            }
        }
        catch (Exception ex)
        {
            DeviceName = $"LampArray Error: {ex.Message}";
            LampCount = 0;
            Zones = Array.Empty<LampZoneInfo>();
        }

        StatusChanged?.Invoke();
    }

    private static IReadOnlyList<LampZoneInfo> BuildNormalizedZones(LampArray la)
    {
        int count = la.LampCount;
        if (count <= 0) return Array.Empty<LampZoneInfo>();

        var raw = new List<(int idx, double x, double y)>(count);
        double minX = double.MaxValue, maxX = double.MinValue;
        double minY = double.MaxValue, maxY = double.MinValue;

        for (int i = 0; i < count; i++)
        {
            var info = la.GetLampInfo(i);
            double x = info.Position.X;
            double y = info.Position.Y;
            raw.Add((i, x, y));
            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
        }

        double spanX = maxX - minX;
        double spanY = maxY - minY;
        var result = new List<LampZoneInfo>(count);

        foreach (var (idx, x, y) in raw)
        {
            double nx = spanX > 1e-5 ? (x - minX) / spanX : (count > 1 ? (double)idx / (count - 1) : 0.5);
            double ny = spanY > 1e-5 ? (y - minY) / spanY : 0.5;
            result.Add(new LampZoneInfo(idx, Math.Clamp(nx, 0.0, 1.0), Math.Clamp(ny, 0.0, 1.0), x, y));
        }
        return result;
    }

    private void OnLampAvailabilityChanged(LampArray sender, object args)
    {
        StatusChanged?.Invoke();
    }

    /// <summary>
    /// Exclusive State Machine: stops and disposes any running engine before starting the next one.
    /// </summary>
    public void SwitchEngine(ILightingEngine? nextEngine)
    {
        lock (_stateLock)
        {
            if (_disposed) return;

            if (_activeEngine != null)
            {
                try { _activeEngine.Stop(); } catch { }
                try { _activeEngine.Dispose(); } catch { }
                _activeEngine = null;
            }

            if (nextEngine != null)
            {
                _activeEngine = nextEngine;
                _activeEngine.Start();
            }
        }
    }

    public void StopActiveEngine()
    {
        SwitchEngine(null);
        TurnOff();
    }

    public void ApplyColors(WinColor[] colors, double masterBrightness)
    {
        if (colors.Length == 0) return;
        double scale = Math.Clamp(masterBrightness, 0.0, 1.0);

        lock (_hardwareLock)
        {
            if (_lampArray == null || !_lampArray.IsEnabled || _allIndices.Length == 0) return;
            int n = Math.Min(colors.Length, _allIndices.Length);
            var scaled = new WinColor[_allIndices.Length];
            for (int i = 0; i < n; i++)
            {
                var c = PunchForPhysicalLed(colors[i]);
                scaled[i] = WinColor.FromArgb(
                    255,
                    (byte)Math.Clamp((int)Math.Round(c.R * scale), 0, 255),
                    (byte)Math.Clamp((int)Math.Round(c.G * scale), 0, 255),
                    (byte)Math.Clamp((int)Math.Round(c.B * scale), 0, 255));
            }

            try
            {
                _lampArray.SetColorsForIndices(scaled, _allIndices);
            }
            catch
            {
                // Ignore transient disconnect errors during sleep/wake.
            }
        }
    }

    private static WinColor PunchForPhysicalLed(WinColor c)
    {
        double r = Math.Pow(c.R / 255.0, 1.35);
        double g = Math.Pow(c.G / 255.0, 1.35);
        double b = Math.Pow(c.B / 255.0, 1.35);

        double maxCh = Math.Max(r, Math.Max(g, b));
        double minCh = Math.Min(r, Math.Min(g, b));
        if (maxCh - minCh > 0.10)
        {
            double bleedFloor = maxCh * 0.45;
            if (r < bleedFloor) r *= 0.35;
            if (g < bleedFloor) g *= 0.35;
            if (b < bleedFloor) b *= 0.35;
        }

        return WinColor.FromArgb(
            255,
            (byte)Math.Clamp((int)Math.Round(r * 255.0), 0, 255),
            (byte)Math.Clamp((int)Math.Round(g * 255.0), 0, 255),
            (byte)Math.Clamp((int)Math.Round(b * 255.0), 0, 255));
    }

    public void TurnOff()
    {
        lock (_hardwareLock)
        {
            if (_lampArray == null || !_lampArray.IsEnabled) return;
            try
            {
                _lampArray.SetColor(WinColor.FromArgb(255, 0, 0, 0));
            }
            catch { }
        }
    }

    public void Dispose()
    {
        lock (_stateLock)
        {
            if (_disposed) return;
            _disposed = true;
            if (_activeEngine != null)
            {
                try { _activeEngine.Stop(); } catch { }
                try { _activeEngine.Dispose(); } catch { }
                _activeEngine = null;
            }
        }

        lock (_hardwareLock)
        {
            if (_lampArray != null)
            {
                _lampArray.AvailabilityChanged -= OnLampAvailabilityChanged;
                if (_lampArray is object obj && obj is IDisposable disp) disp.Dispose();
                _lampArray = null;
            }
        }
    }
}
