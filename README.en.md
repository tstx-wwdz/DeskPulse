# DeskPulse

**[简体中文](./README.md) | English**

A native 64-bit Windows unified desktop hardware monitor & frosted-glass widget.  
Compiled from modular C# 5 source files under `src/` (.NET Framework 4.x `csc.exe`) into a **single zero-dependency** `DeskPulse.exe` — no Python, no browser, no WebView2, no third-party runtimes required.

---

## Features

- **5 Visual Themes**:
  - **Refracted Glass (`refract`)**: Real-time backdrop capture via `WDA_EXCLUDEFROMCAPTURE`, precomputed rounded-rectangle SDF lookup-table refraction, half-resolution sliding BoxBlur, and edge chromatic dispersion (inspired by `ktiays/GlassExplorer`).
  - **Ice Frost (`ice`)** / **Obsidian (`obsidian`)** / **Minimal Glass (`glass`)** / **Amber Gaming (`amber`)**.
- **3 Adaptive Layouts**: Vertical Panel, 2-Column Grid, and Horizontal Status Bar — supports Compact/Standard row heights, dynamic scaling with `FontScale` (`80%–160%`) and cell height, and automatic safe sizing when switching layouts.
- **11 Real-Time Metrics**:
  - CPU usage, RAM usage, GPU temperature, GPU usage, GPU power (W), VRAM usage
  - System drive (`C:`), battery status, live network throughput (independent upload/download sparklines with peak scaling), FPS frame rate, system clock & uptime
- **Pointer-Synced Dynamic Lighting**:
  - Rotating dual-edge specular rim reflections following pointer angle, soft radial spotlight, and subtle opposing depth shading
  - Hovered metric row highlight with slim accent bar (respects Windows reduced-motion settings; timer stops automatically when idle for zero extra CPU)
- **Glasmio iOS 27-Style Settings Console**:
  - 4-tab segmented navigation: **Appearance & Glass** / **Display & Behavior** / **Metrics & Dock** / **Alerts & More**
  - Custom GDI+ double-buffered switches, zero-latency sliders (synchronous thumb paint + coalesced preview + debounced save), segmented controls, theme swatch cards, ordered metric list, and click-to-add metric chips
  - Consistent dark semantic palette synced with the Windows 11 immersive dark title bar

---

## Download & Run

### Portable Binary (Recommended)
1. Download `DeskPulse_Portable.zip` from the **Releases** page.
2. Extract and run `DeskPulse.exe` directly (a default `layout.json` is auto-created next to the executable on first launch, docked to the top-right corner of the primary display).
3. **Requirements**: Windows 10 / 11 (64-bit) with built-in .NET Framework 4.x.

### Build from Source (Windows PowerShell 5.1)
```powershell
.\build.ps1
# or double-click build.bat
```
The script recursively collects all `.cs` files under `src\` and compiles them with the built-in .NET Framework 4.x `csc.exe` (`/warn:4 /warnaserror`) into a single `DeskPulse.exe`.

### Source Layout
```text
src/
  Program.cs
  Config/AppConfig.cs
  Theme/ThemePalette.cs, MetricCatalog.cs
  Native/Native.cs
  Telemetry/TelemetrySnapshot.cs, HistoryRing.cs, TelemetryService.cs
  Drawing/VectorIcons.cs, Gfx.cs, DarkMenuRenderer.cs
  Panel/DeskPulsePanel.{cs,Refract.cs,Animation.cs,Input.cs,Draw.cs}
  Console/GlasmioControls.cs, SettingsForm.cs
  Features/AlertEngine.cs, HistoryChartForm.cs, HoverHistoryPopup.cs
  App/DeskManager.cs
```

---

## Controls & Shortcuts

- **Right-click the panel or tray icon**: Open **Settings Console**, toggle themes, layouts, metrics, opacity, or quick dock positions.
- **Move**: Drag anywhere on the panel (snaps to screen edges and center).
- **Resize**: Drag the bottom-right grip to adjust width and height freely; **double-click the grip** to reset height to auto-fit.
- **Keyboard shortcuts** (when the panel is focused):
  - Arrow keys: nudge position (hold `Shift` for larger steps)
  - `Ctrl` + Arrow keys: resize width/height
  - `M`: cycle layout mode
  - `C`: toggle compact / standard row height
  - `L`: lock / unlock position
  - `S`: open settings console
  - `Esc`: close settings console

---

## Notes

1. **GPU Telemetry**: Collected asynchronously via silent `nvidia-smi` calls (requires an NVIDIA GPU and driver).
2. **FPS Metric**: Requires NVIDIA FrameViewSDK (`PresentMon_x64.exe`) and restarting DeskPulse as Administrator via the right-click menu ("Restart as Admin (Enable FPS)") for ETW capture.
3. **Screenshot Visibility in `refract` Theme**: The `refract` theme enables `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` so it can capture the desktop behind it without occlusion. External screenshot/capture tools will not see the panel in this mode; use the panel's right-click **Copy Panel Image / Save as PNG**, or switch to any of the other 4 themes.
4. **Privacy**: All settings are stored locally in `layout.json` next to the executable; no data is uploaded anywhere.

---

## Credits & References

- [ktiays/GlassExplorer](https://github.com/ktiays/GlassExplorer) (real-time optical refraction & dynamic highlight concepts)
- **Glasmio** (iOS 27 Liquid Glass design tokens & control proportions)
