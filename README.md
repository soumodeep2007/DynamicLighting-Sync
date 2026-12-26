# DynamicLighting Sync

A lightweight, modular **.NET 8 WPF** desktop application packaged as a Windows 11 Dynamic Lighting (`com.microsoft.windows.lighting`) MSIX provider. Built to deliver **WASAPI Audio Sync with Smart Auto-Gain**, **Lazy Screen Color Sync**, and **24-Zone Manual / Ambient Presets** with per-zone brightness for any Windows `LampArray` keyboard (24-zone Lenovo LOQ, 4-zone laptops, or per-key RGB keyboards).

## Architecture

- **`LampManager.cs`**: Universal dynamic `LampArray` discovery (`LampCount` + normalized X/Y coordinates) and an exclusive state machine that stops and `Dispose()`s the active lighting engine before starting the next.
- **`ManualEffectsEngine.cs`**: `Static`, `Breathing`, `ColorWave`, and `DualColorSplit` modes with a 24-vertical-column interactive layout, 8-slot custom `#HEX` color palette, per-zone brightness (`0%–100%`), and speed slider.
- **`AudioSyncEngine.cs`**: WASAPI loopback visualizer (`AUDCLNT_STREAMFLAGS_LOOPBACK`) with Smart Auto-Gain leveling, Low / Mid / Peak beat colors, playback device selector (`Auto Default`, SteelSeries Sonar, USB speakers/headsets, etc.), Sensitivity, and Bass Boost sliders.
- **`ScreenSyncEngine.cs`**: Strictly lazy-loaded screen ambient capture downscaled to `64x36` at ~30 FPS with automatic letterbox cropping. Allocates `0%` CPU / `0 MB` capture resources when Screen Sync is inactive.
- **`SettingsService.cs`**: Persists preferences to `%LOCALAPPDATA%\DynamicLightingSync\settings.json`.
- **`MainWindow.xaml` / `MainWindow.xaml.cs`**: Dark Fluent-style UI, Master Brightness slider (`0%–100%`), System Tray icon with auto-restore on second launch, Auto-Pause on Battery / Screen Lock, and Start with Windows toggle.

## Windows 11 Dynamic Lighting Setup (Required for Background Control)

1. Open **Windows Settings** -> **Personalization** -> **Dynamic Lighting**.
2. Turn **ON** *Use Dynamic Lighting on my devices*.
3. Expand **Background light control**.
4. Drag **DynamicLighting Sync** to **#1** (above *Legion Lighting Controller* and *Windows Lighting*).

Once prioritized at #1, **DynamicLighting Sync** controls your keyboard lighting continuously in the background even while minimized to the system tray or gaming.

## Build, Package & Install

### Prerequisites
- **.NET 8 SDK**: Install via PowerShell (`winget install Microsoft.DotNet.SDK.8`)
- **Smart App Control**: If your Windows 11 PC has Smart App Control set to *Enforced*, Windows blocks locally compiled/self-signed `.exe` and `.msix` packages unless Smart App Control is turned **Off** in *Windows Security -> App & browser control -> Smart App Control settings*.

### Install (Self-Signed MSIX)
Download or clone this repository, open **Windows PowerShell** inside the extracted folder, and run:

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1
