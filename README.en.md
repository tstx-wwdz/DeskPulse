# DeskPulse

**[简体中文](./README.md) | English**

A native 64-bit Windows unified desktop hardware monitor & frosted-glass widget.  
Compiled from a single C# 5 source file (.NET Framework 4.x `csc.exe`) with **zero external dependencies** — no Python, no browser, no WebView2, no third-party runtimes required.

---

## Features

- **6 Visual Themes**:
  - **Refracted Glass (`refract`)**: Real-time backdrop capture via `WDA_EXCLUDEFROMCAPTURE`, precomputed rounded-rectangle SDF lookup-table refraction, half-resolution sliding BoxBlur, and edge chromatic dispersion (inspired by `ktiays/GlassExplorer`).
  - **Liquid Glass (`liquid27`)**: Multi-layer diagonal specular highlights and inner bevel shadows (inspired by pure-CSS liquid glass in `greyd097/yzrt`).
  - **Ice Frost (`ice`)** / **Obsidian (`obsidian`)** / **Minimal Glass (`glass`)** / **Amber Gaming (`amber`)**.
- **3 Adaptive Layouts**: Vertical Panel, 2-Column Grid, and Horizontal Status Bar — supports Compact/Standard row heights, dynamic scaling with `FontScale` (`80%–160%`) and cell height, and automatic safe sizing when switching layouts.
- **11 Real-Time Metrics**:
  - CPU usage, RAM usage, GPU temperature, GPU usage, GPU power (W), VRAM usage
  - System drive (`C:`), battery status, live network throughput (independent upload/download sparklines with peak scaling), FPS frame rate, system clock & uptime
- **Pointer-Synced Dynamic Lighting**:
  - Rotating dual-edge specular rim reflections following pointer angle, soft radial spotlight, and subtle opposing depth shading
  - Hovered metric row highlight with slim accent bar (respects Windows reduced-motion settings; timer stops automatically when idle for zero extra CPU)
- **Glasmio iOS 27-Style Settings Console**:
  - 3-tab segmented navigation: **Appearance & Glass** / **Display & Behavior** / **Metrics & Dock**
  - Custom GDI+ double-buffered switches, zero-latency sliders (synchronous thumb paint + coalesced preview + debounced save), segmented controls, theme swatch cards, ordered metric list, and click-to-add metric chips
  - Adaptive dark/light palette (`liquid27` uses crisp light mode and syncs the Windows 11 title bar automatically)

---

## Download & Run

### Portable Binary (Recommended)
1. Download `DeskPulse_Portable.zip` from the **Releases** page.
2. Extract and run `DeskPulse.exe` directly (a default `layout.json` is auto-created next to the executable on first launch, docked to the top-right corner of the primary display).
3. **Requirements**: Windows 10 / 11 (64-bit) with built-in .NET Framework 4.x.

### Build from Source (Windows PowerShell 5.1)
```powershell
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $csc /nologo /target:winexe /platform:x64 /optimize+ `
  /win32icon:"DeskPulse.ico" `
  /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll `
  /out:"DeskPulse.exe" "DeskPulse.cs"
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
3. **Screenshot Visibility in `refract` Theme**: The `refract` theme enables `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` so it can capture the desktop behind it without occlusion. Screenshot/capture tools will not see the panel in this mode (it displays normally to your eyes); switch to any of the other 5 themes if you need to capture it.
4. **Privacy**: All settings are stored locally in `layout.json` next to the executable; no data is uploaded anywhere.

---

## Credits & References

- [ktiays/GlassExplorer](https://github.com/ktiays/GlassExplorer) (real-time optical refraction & dynamic highlight concepts)
- [greyd097/yzrt](https://gitee.com/greyd097/yzrt/tree/master/) (pure-CSS liquid glass aesthetic & lighting references)
- **Glasmio** (iOS 27 Liquid Glass design tokens & control proportions)
