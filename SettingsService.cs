using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DynamicLightingSync;

public sealed class AppSettings
{
    public LightingMode ActiveMode { get; set; } = LightingMode.Manual;
    public ManualEffectPreset ManualPreset { get; set; } = ManualEffectPreset.ColorWave;

    public List<string> PaletteHexes { get; set; } = new()
    {
        "#00B4FF",
        "#FF3D7F",
        "#22C55E",
        "#F59E0B",
        "#A855F7",
        "#EF4444",
        "#06B6D4",
        "#FFFFFF"
    };

    public int SelectedPaletteIndex { get; set; } = 0;
    public List<int> ZoneColorIndices { get; set; } = new();
    public List<double> ZoneBrightnesses { get; set; } = new();

    public double MasterBrightness { get; set; } = 1.0;
    public double ManualSpeed { get; set; } = 0.5;

    public string AudioDeviceFilter { get; set; } = "Auto";
    public bool AudioAutoGain { get; set; } = true;
    public double AudioSensitivity { get; set; } = 1.0;
    public double AudioBassBoost { get; set; } = 1.4;
    public string AudioLowColorHex { get; set; } = "#00B4FF";
    public string AudioMidColorHex { get; set; } = "#A855F7";
    public string AudioPeakColorHex { get; set; } = "#FF2A6D";

    public double ScreenSaturation { get; set; } = 1.35;
    public double ScreenSmoothing { get; set; } = 0.65;

    public bool AutoPauseOnBattery { get; set; } = false;
    public bool AutoPauseOnScreenLock { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;
}

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public string SettingsPath { get; }

    public SettingsService()
    {
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DynamicLightingSync");
        Directory.CreateDirectory(dir);
        SettingsPath = Path.Combine(dir, "settings.json");
    }

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                string json = File.ReadAllText(SettingsPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded != null)
                {
                    if (loaded.ActiveMode == LightingMode.ScreenSync)
                        loaded.ActiveMode = LightingMode.Manual;

                    var defaults = new AppSettings().PaletteHexes;
                    if (loaded.PaletteHexes == null || loaded.PaletteHexes.Count == 0)
                        loaded.PaletteHexes = new List<string>(defaults);
                    while (loaded.PaletteHexes.Count < 8)
                        loaded.PaletteHexes.Add(defaults[loaded.PaletteHexes.Count]);
                    if (loaded.PaletteHexes.Count > 8)
                        loaded.PaletteHexes.RemoveRange(8, loaded.PaletteHexes.Count - 8);

                    loaded.ZoneColorIndices ??= new List<int>();
                    loaded.ZoneBrightnesses ??= new List<double>();
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to defaults if settings file is corrupt.
        }
        return new AppSettings();
    }

    public void Save(AppSettings settings)
    {
        try
        {
            string json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(SettingsPath, json);
        }
        catch
        {
            // Non-fatal if settings write fails.
        }
    }
}
