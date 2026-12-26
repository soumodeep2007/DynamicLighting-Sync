# DynamicLighting-Sync

A lightweight Windows 11 Dynamic Lighting (`HID LampArray`) sync application built with C# and WPF (.NET 8). Sync your compatible RGB keyboard, mouse, or peripherals with your screen colors, system audio, or custom ambient effects—with full background and system tray support.

---

## ✨ Features

* **Screen Sync:** Real-time ambient screen color matching (~30 FPS) with automatic letterbox cropping, saturation, and smoothing controls.
* **Audio Sync:** Reactive audio visualization using WASAPI loopback with device selection, smart auto-gain, bass boost, sensitivity sliders, and customizable 3-color gradients.
* **Manual & Ambient Effects:** Static, breathing, color waves, dual-color split, an 8-color palette, and interactive 24-column per-zone color & brightness customization.
* **Background & System Tray Support:** Keeps running seamlessly when minimized or hidden to the system tray.
* **Smart Auto-Pause:** Optional automatic pause on Windows lock screen or when running on battery power.

---

## 🚀 Installation

1. Download the latest release ZIP from the **[Releases](../../releases)** page and extract it (or clone this repository).
2. Right-click **`install.ps1`** and select **Run with PowerShell** (or run `.\install.ps1` from PowerShell).
   * *Note: This installs the self-signed certificate (`CN=DynamicLightingSyncDev`) to `LocalMachine\TrustedPeople` and `LocalMachine\Root`, builds/signs the MSIX if needed, and installs the `DynamicLightingSync` package.*
3. Open **DynamicLighting Sync** from the Windows Start Menu.

### Uninstalling
Right-click **`uninstall.ps1`** and select **Run with PowerShell** (or run `.\uninstall.ps1`) to cleanly remove the app, startup entry, and its certificate.

---

## ⚙️ Important Setup: Keep Lighting Active in the Background

Windows 11 enforces a priority list for background lighting apps. If you have other RGB software installed (such as **Lenovo Legion Space**, **ASUS Armoury Crate**, or **Razer Synapse**), Windows may hand lighting control back to those apps when you minimize **DynamicLighting Sync**.

To keep **DynamicLighting Sync** running in the background:

1. Open Windows **Settings** (`Win + I`) > **Personalization** > **Dynamic Lighting**.
2. Expand **Background light control**.
3. Drag **DynamicLighting Sync** to the **very top (#1)** of the list, above other lighting controllers.
4. *(Optional)* If you have a specific device card listed at the top of the Dynamic Lighting page, click into your device and ensure **DynamicLighting Sync** is also #1 under its device-specific **Background light control**.

---

## 🛠️ Troubleshooting

* **Lights stop when minimizing the app:** Make sure **DynamicLighting Sync** is ranked **#1** under *Settings > Personalization > Dynamic Lighting > Background light control*, and turn off competing ambient lighting modes inside third-party vendor apps (like Legion Space).
* **App doesn't appear in Background light control:** Launch **DynamicLighting Sync** from the Start Menu once so it initializes your `LampArray` device, then reopen Windows Settings.

---

## 💻 Building from Source

* **Requirements:** Windows 11 (Build 22621+), [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0), and `makeappx.exe` / `signtool.exe` (automatically restored via `Microsoft.Windows.SDK.BuildTools` on `dotnet restore`).
* Build, sign, and package/install directly from PowerShell:
  ```powershell
  .\install.ps1
  ```
* Or build the `.NET 8` project only with `dotnet build DynamicLightingSync.csproj -c Release` (and `.\install.ps1 -PackOnly` to build and sign `out\DynamicLightingSync.msix` without installing).
