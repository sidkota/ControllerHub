# Controller Hub (`v0.9.0`)

A Windows system tray battery monitor, multi-controller accessories dashboard, and interactive 3D/HID tester for **Xbox** and **PlayStation** controllers (**Xbox Series X|S, Xbox Elite Series 2, Xbox One, Xbox 360, DualSense, DualSense Edge, DualShock 4**).

> **Pre-release (`v0.9.0`):** Core dashboard, 3D viewer, audio/haptics, and tray monitoring are ready for testing. DualShock 4 currently uses the DualSense 3D fallback mesh, and Xbox 3.5 mm jack audio applies to USB or Xbox Wireless Adapter connections (not Bluetooth).

## Download & Install (`v0.9.0`)
Pre-built standalone packages (no .NET SDK required) are published on the **[GitHub Releases](https://github.com/sidkota/ControllerHub/releases)** page:
- **Installer (Recommended):** Download `ControllerHub-0.9.0-Setup.exe` and run the wizard (adds Start Menu shortcut and clean uninstall).
- **Portable:** Download `ControllerHub-0.9.0-win-x64-portable.zip`, extract anywhere, and run `ControllerHub.exe`.

Requires **Windows 10/11 (x64)** and **Microsoft Edge WebView2 Runtime** (pre-installed on Windows 10/11).

## Features
- **Dynamic Controller Slots:** Automatically displays connected controllers with color-matched transparent studio PNG renders (`57` built-in colorways across Xbox & PlayStation) and a per-device Colorway Picker.
- **Auto Color & Hardware Detection:** Reads DualSense serial color codes, board revisions (`BDM-010`–`BDM-050`), firmware versions, and battery voltage (`mV`) over Sony HID, plus classifies Xbox Series / Elite 2 / One / 360 models by PID.
- **Switchable Xbox Battery Detection Modes:** Choose between **Auto**, **BLE GATT (`XBatteryStatus`)**, **Windows.Gaming.Input (WGI)**, or **XInput Tiers** in Settings.
- **Interactive 3D Viewport & Test Mode:** Offline Three.js `WebView2` 3D controller preview with real-time button travel, emissive highlights, shell color tinting, and optional 3D gyro orientation, paired with a 3-zone spatial input visualizer and deadzone/sensitivity calibration.
- **Per-Motor Vibration & Adaptive Triggers:** Left/Right grip motors, Xbox WGI impulse trigger motors, DualSense L2/R2 adaptive trigger resistance/weapon/vibration modes, and Lightbar RGB control.
- **Audio & Music-to-Haptics:** Play test tones or MP3/WAV audio to the DualSense built-in speaker, 3.5 mm headphone jack, and voice-coil haptic actuators (USB 4-channel WASAPI and Bluetooth `0x36` Opus + PCM streaming), plus Xbox 3.5 mm headphone jack testing over USB or Xbox Wireless Adapter.
- **System Tray Monitor:** Live tray battery icon & low-battery alerts with optional `.wav` warning sound.

## Build & Run
Requires **.NET 8+ SDK** (targeting `net8.0-windows10.0.19041.0`) and **Microsoft Edge WebView2 Runtime** (pre-installed on Windows 10/11).

```powershell
dotnet restore ControllerHub.sln
dotnet run --project ControllerHub.csproj
```

## Open-Source Attribution & Credits
Controller Hub builds upon the work, protocols, assets, and ideas of these open-source projects:

- **[NiyaShy/XB1ControllerBatteryIndicator](https://github.com/NiyaShy/XB1ControllerBatteryIndicator)** (`GPL-2.0`) — Original XInput system tray battery indicator, icons, and low-battery audio/toast alerts.
- **[tommaier123/XBatteryStatus](https://github.com/tommaier123/XBatteryStatus)** (`GPL-3.0`) — Bluetooth LE GATT Battery Service (`0x180F` / `0x2A19`) detection and percentage tray icons.
- **[daidr/dualsense-tester](https://github.com/daidr/dualsense-tester)** (`MIT`) — DualSense / DualSense Edge / DualShock 4 HID report layouts, CRC32 checksums, serial color map, adaptive triggers, and audio/haptic streaming protocol.
- **[KevzPeter/Online-Controller-Tester](https://github.com/KevzPeter/Online-Controller-Tester)** — Animated 3D controller rigs, button animation curves, and stick deadzone/sensitivity calibration logic.
- **Xbox Elite Controller 3D Model by [Rusfort](https://sketchfab.com/3d-models/xbox-elite-controller-32aad0ff25f7446b8afe649ea3cc9e43)** (`CC-BY-4.0`) — Used with required author attribution.
- **Libraries:** [HidSharp](https://www.zer7.com/software/hidsharp), [NAudio](https://github.com/naudio/NAudio), [Concentus](https://github.com/lostromb/concentus), [Microsoft.Web.WebView2](https://developer.microsoft.com/en-us/microsoft-edge/webview2/), and [Three.js](https://threejs.org/).

## License
Licensed under the **GNU General Public License v3.0 (GPL-3.0)** — see [LICENSE](LICENSE) and [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
