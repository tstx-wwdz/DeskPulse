# Changelog

All notable changes to **DeskPulse** will be documented in this file.

## [3.2.0] - 2027-01-01

### Removed
- **Removed `liquid27` (液态玻璃) theme**: Streamlined theme palette to 5 dark-glass themes (`refract`, `ice`, `obsidian`, `glass`, `amber`). Legacy `layout.json` files configured with `"Theme": "liquid27"` automatically migrate to `"ice"` in `AppConfig.Normalize()`. The settings console now renders a balanced 3+2 theme swatch grid.

### Fixed
- **Panel outer focus ring**: Restrict the accent focus outline to active keyboard operation (`_focusViaKeyboard`) so clicking the panel, using panel actions, or closing the settings console no longer leaves a persistent outer border. Mouse clicks and screenshot exports (`CapturePanelBitmap`) keep the ring hidden.
- **Hover history popup reliability**:
  - Re-evaluate and schedule `HoverHistoryPopup` once edge auto-collapse finishes expanding (both animated and reduced-motion paths) and after finishing a drag/resize while the cursor stays on a metric cell.
  - Prevent stale `_pendingHoverCell` lockout when the dwell timer fires while skipped or hidden.
  - Allow hover preview while the settings console is open unless the popup would actually overlap `SettingsForm.Bounds`.
- **Edge auto-collapse wake/slide flicker**:
  - Included `Collapsing`/`Expanding`/`Collapsed` in `IsInteracting` so `DeskManager._frameTimer` no longer runs duplicate `BitBlt` captures during slide transitions.
  - Snapshotted one clean full-size destination backdrop (`_slideBg`) before sliding, cleared stale `_latestBg` before waking `DeskPulse-Vsync`, applied smooth frosted blur focus-pull (`6 → GlassBlur`) during the 200ms slide, and moved atomically via `UpdateLayeredWindow(dstX, dstY)` instead of calling `Form.Location` before rendering.
  - Fixed incomplete collapse caused by WinForms skipping `WM_MOVE` when `Location` matched the pre-moved ULW rect (yanking the window back on the settle frame), snapped edge-collapsed anchors flush with `WorkingArea` to eliminate the 6px cursor gap double-wake bounce, fixed `Gfx.Lerp` integer truncation, and skipped off-screen metric animations/captures while collapsed.
- **Pointer spotlight responsiveness**: Decoupled the cursor radial spotlight (`_spotX/_spotY`, 1:1 immediate tracking + ~120Hz throttled `OnMouseMove` push) from the rotating rim-light spring (`omega=32, zeta=0.92`, substepped) so the glow under the cursor no longer lags behind pointer motion.
- **Borderless auto-contrast text (`Theme == "refract"` + `Borderless`)**:
  - Guarded all `Theme == "refract"` capture branches with `&& !Borderless` so `SampleBackdropColor` is no longer skipped as dead code when the user keeps `refract` selected in borderless mode.
  - Triggered immediate backdrop resampling when toggling `Borderless` (context menu and settings console).
  - Upgraded `SampleBackdropColor` in borderless mode to read interior pixels directly behind transparent gaps using `_frameBmp`'s alpha mask (single screen read, accurate flush against screen edges and over small dialogs, while keeping `WDA_NONE` for screenshots).
  - Sped up auto-contrast response (~200ms stationary polling via `_contrastTimer`, 80ms drag throttle, `dt * 15` smooth cross-fade) and skipped redundant redraws when the sampled backdrop hasn't changed.

### Changed
- **Modular source layout (`partial class`)**: Split the single 9,600+ line `DeskPulse.cs` into 22 focused C# 5 source files under `src/` (`Config/`, `Theme/`, `Native/`, `Telemetry/`, `Drawing/`, `Panel/`, `Console/`, `Features/`, `App/`, `Program.cs`), splitting `DeskPulsePanel` into 5 partial files (`DeskPulsePanel.cs`, `Refract.cs`, `Animation.cs`, `Input.cs`, `Draw.cs`). Runtime behavior and zero-dependency single-exe output remain unchanged.
- **Build & CI**: Added `build.ps1`, `build.bat`, and `.github/workflows/build.yml` to compile all files under `src/` recursively with `/warn:4 /warnaserror`. Added `RELEASING.md`.

## [3.1.0] - 2026-12-31

### Added
- **Threshold alerts (`AlertEngine`)**: Configurable CPU, RAM, GPU temp, disk, and battery alerts with hysteresis, per-rule cooldown, quiet hours, and 3-pulse red alert border.
- **Interactive history charts (`HistoryChartForm` & `HoverHistoryPopup`)**: 1-hour timestamped ring buffer (`3600` points/metric), click-to-open detail chart (`1m / 10m / 1h`), and non-activating hover preview popup with wheel range switching.
- **Edge auto-collapse**: 6-state collapse machine recognizing outer `WorkingArea` edges, including panels partially past screen edges, with automatic clamp on expand and vsync pause when collapsed.
- **Global hotkeys**: `Ctrl+Alt+D` (toggle visibility) and `Ctrl+Alt+T` (toggle click-through escape hatch) with conflict balloon notification.
- **Panel screenshot export**: Copy panel image or save transparent PNG (un-premultiplied alpha in `refract` mode).
- **Update checker**: Daily throttled GitHub Releases check (TLS 1.2) with manual trigger in the settings console.
- **4th console tab (`告警与更多`)**: Houses alerts, auto-collapse, hotkeys, hover chart toggle, and update check controls.

### Fixed & Improved
- Optimized safe C# 5 refraction pipeline (17%–31% faster `RenderFast`), tone LUT, sparse overlay compositing, and split `_refractPadX/_refractPadY`.
- Added perimeter-weighted hash and `DwmFlush`-paced vsync background worker with double-buffered `_latestBg` to eliminate flicker and tearing during rapid background transitions.
- Fixed startup `NullReferenceException` when `EdgeCollapse` runs before `_frameTimer` initialization.

## [3.0.2] / [3.0.1] / [3.0.0]
- Initial public release series: 6 themes (`refract`, `liquid27`, `ice`, `obsidian`, `glass`, `amber`), 3 layouts, 11 telemetry metrics, pointer-synced dynamic glass lighting, and Glasmio-style native GDI+ settings console.
