# WindowCropper

A lightweight Windows desktop utility that lets you crop any live application window down to a selected rectangular region while keeping it fully interactive.

![WindowCropper Settings](docs/settings.png)

## Features

- **Interactive Cropping:** Select any region of an open window using a snip-style overlay, leaving only the chosen area visible and interactive.
- **DWM Thumbnail & Region Modes:** Supports live 60fps DWM Thumbnail rendering with mouse/scroll input forwarding as well as Win32 `SetWindowRgn` cropping.
- **Floating HUD:** Each cropped window gets a synchronized floating HUD with 8-way resize grips, drag-to-reposition, always-on-top pinning, and one-click restore.
- **Global Hotkeys:**
  - `Ctrl + Shift + X` — Start cropping a window region
  - `Ctrl + Shift + R` — Restore cropped window(s)
  - *(Customizable in Settings)*
- **System Tray & Preferences:** Runs quietly in the Windows system tray (re-launching opens Settings) with persistent settings (`%LocalAppData%\WindowCropper\settings.json`), System/Light/Dark theme support, default pin behavior, and optional launch on Windows startup.
- **Per-Monitor DPI Aware:** Built with `PerMonitorV2` DPI awareness for multi-monitor setups.

## Tech Stack

- **Framework:** .NET 10 (`net10.0-windows`)
- **UI:** WPF + Windows Forms (system tray integration)
- **Interop:** Win32 & DWM APIs (`DwmRegisterThumbnail`, `SetWindowRgn`, `WinEvent` hooks, global hotkeys)

## Getting Started

### Prerequisites
- Windows 10 / 11
- [.NET 10 SDK](https://dotnet.microsoft.com/download)

### Build & Run
```powershell
git clone https://github.com/devarnavjain/WindowCropper.git
cd WindowCropper
dotnet run --project src/WindowCropper/WindowCropper.csproj
```

### Run Tests
```powershell
dotnet test
```
