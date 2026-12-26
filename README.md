# DynamicLighting Sync

A lightweight, modular **.NET 8 WPF** desktop application packaged as a **Windows 11 Dynamic Lighting (`com.microsoft.windows.lighting`) MSIX** provider. Built to deliver **Audio Sync**, **Lazy Screen Color Sync**, and **Manual / Ambient Zone Presets** for any Windows `LampArray` keyboard (24-zone Lenovo LOQ, 4-zone laptops, or per-key RGB keyboards).

## Architecture

- **`LampManager.cs`**: Universal dynamic `LampArray` discovery (`LampCount` + normalized X/Y coordinates) and an **exclusive state machine** that stops and `Dispose()`s the active lighting engine before starting the next.
- **`ManualEffectsEngine.cs`**: `Static`, `Breathing`, `ColorWave`, and `DualColorSplit` modes with an interactive per-zone grid (Primary / Secondary / Off) and speed slider.
- **`AudioSyncEngine.cs`**: WASAPI loopback visualizer (`AUDCLNT_STREAMFLAGS_LOOPBACK`) with an active playback device selector (`Auto`, `Default`, SteelSeries Sonar, USB speakers/headsets, etc.), **Sensitivity**, and **Bass Boost** sliders.
- **`ScreenSyncEngine.cs`**: Strictly **lazy** DXGI Desktop Duplication (`IDXGIOutputDuplication`) downsampled to `64x36` at ~30 FPS. Allocates **0% CPU / 0 MB** DXGI resources until Screen Sync is selected, and handles DRM frames, UAC, and display sleep safely.
- **`SettingsService.cs`**: Persists preferences to `%LOCALAPPDATA%\DynamicLightingSync\settings.json`.
- **`MainWindow.xaml` / `MainWindow.xaml.cs`**: Dark Fluent-style UI, Master Brightness slider (`0%–100%`), System Tray icon with quick mode switcher, Auto-Pause on Battery / Screen Lock, and Start with Windows toggle.

## Windows 11 Dynamic Lighting Setup (Required for Background Control)

1. Open **Windows Settings -> Personalization -> Dynamic Lighting**.
2. Turn **ON** *Use Dynamic Lighting on my devices*.
3. Expand **Background light control**.
4. Drag **DynamicLighting Sync** to **#1** (above `Legion Lighting Controller` and `Windows Lighting`).

Once prioritized at #1, `DynamicLighting Sync` can control your keyboard lighting continuously in the background even while minimized to the system tray or gaming.

## Build, Package & Install

### Prerequisites
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (`winget install Microsoft.DotNet.SDK.8`)
- `makeappx.exe` and `signtool.exe` (automatically restored via `Microsoft.Windows.SDK.BuildTools` NuGet package or Windows 10/11 SDK)

### Install (Self-Signed MSIX)
```powershell
.\install.ps1
```
This script:
1. Builds & publishes the `.NET 8` WPF app (`win-x64`).
2. Packs `out\DynamicLightingSync.msix` with `com.microsoft.windows.lighting` in `Package\AppXManifest.xml`.
3. Generates & trusts a self-signed certificate (`CN=DynamicLightingSyncDev`) in `LocalMachine\TrustedPeople` and `LocalMachine\Root`.
4. Installs the signed MSIX package via `Add-AppxPackage`.

### Uninstall
```powershell
.\uninstall.ps1
```
