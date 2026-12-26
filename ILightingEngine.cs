namespace DynamicLightingSync;

public enum LightingMode
{
    Manual = 0,
    AudioSync = 1,
    ScreenSync = 2
}

public enum ManualEffectPreset
{
    Static = 0,
    Breathing = 1,
    ColorWave = 2,
    DualColorSplit = 3
}

public enum ZoneAssignment
{
    Primary = 0,
    Secondary = 1,
    Off = 2
}

public interface ILightingEngine : IDisposable
{
    void Start();
    void Stop();
}
