# DeskPulse

**简体中文 | [English](./README.en.md)**

一款原生 Windows 64 位一体化桌面监控面板与磨砂玻璃小组件。  
原生 C# 5 多文件源码结构（`src/` 下按职责拆分），由 .NET Framework 4.x `csc.exe` 一次编译为**单个零外部依赖**的 `DeskPulse.exe`（无需 Python / 浏览器 / WebView2 / 第三方运行库），开箱即用。

---

## 核心特性

- **5 套视觉主题**：
  - **折射玻璃（`refract`）**：基于 `WDA_EXCLUDEFROMCAPTURE` 实时透视采样背景，圆角 SDF 查找表折射 + 半分辨率滑动窗口 BoxBlur + 边缘色散（参考 `ktiays/GlassExplorer`）。
  - **冰蓝霜雾（`ice`）** / **暗夜黑曜石（`obsidian`）** / **透明极简（`glass`）** / **琥珀电竞（`amber`）**。
- **3 种自适应布局**：垂直面板、双列网格、横向状态栏；支持紧凑 / 标准行高切换，以及随字号（`80%–160%`）与单元格高度自动缩放，切换布局自动适配安全尺寸。
- **11 种实时指标**：
  - CPU 使用率、内存使用率、GPU 温度、GPU 使用率、GPU 功耗 (W)、显存占用 (VRAM)
  - 系统盘空间 (`C:`)、电池电量、网络实时速率（独立上下行历史曲线与峰值缩放）、FPS 帧率、系统时钟与运行时间
- **指针同步动态光影**：
  - 随指针角度旋转的双侧对称边缘高光、柔和径向光斑与对角微暗影立体感
  - 指针所在指标单元高亮底衬与强调细条（遵循系统减弱动画设置，静止自动停表零额外 CPU）
- **Glasmio iOS 27 风格控制台**：
  - 4 分页分段导航：**外观与质感** / **显示与交互** / **指标与停靠** / **告警与更多**
  - 原生 GDI+ 自绘胶囊开关、滑块（拖动直绘零延迟 + 合并预览 + 防抖落盘）、分段器、主题色板卡、有序指标列表与快捷添加胶囊组
  - 深色语义色板与 Windows 11 沉浸式深色标题栏

---

## 下载与运行

### 直接使用便携版（推荐）
1. 前往本仓库 **Releases** 页面下载 `DeskPulse_Portable.zip`。
2. 解压后双击 `DeskPulse.exe` 即可运行（首次启动会自动在同目录生成默认 `layout.json` 并停靠在主屏右上角）。
3. **系统要求**：Windows 10 / 11（64 位），自带 .NET Framework 4.x。

### 从源码自行编译（Windows PowerShell 5.1）
```powershell
.\build.ps1
# 或双击 build.bat
```
脚本会自动递归收集 `src\` 下所有 `.cs` 文件，使用系统自带 .NET Framework 4.x `csc.exe`（`/warn:4 /warnaserror`）生成单个 `DeskPulse.exe`。

### 源码结构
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

## 常用操作与快捷键

- **右键面板或系统托盘图标**：打开「控制台与设置…」、切换主题 / 布局 / 显示指标 / 透明度 / 快捷停靠位置。
- **拖拽移动**：按住面板任意空白处拖动，支持屏幕边缘与居中磁吸对齐。
- **自由缩放**：拖动右下角手柄可同时调整宽 × 高；**双击手柄**一键恢复自适应高度。
- **键盘快捷键**（聚焦面板后生效）：
  - 方向键：微调位置（按住 `Shift` 大步移动）
  - `Ctrl` + 方向键：调整面板宽高
  - `M`：切换布局模式
  - `C`：切换紧凑 / 标准行高
  - `L`：锁定 / 解锁位置
  - `S`：打开控制台
  - `Esc`：关闭控制台

---

## 说明与注意事项

1. **GPU 指标**：通过静默异步调用系统 `nvidia-smi` 采集（需 NVIDIA 显卡与驱动）。
2. **FPS 帧率指标**：需本机已安装 NVIDIA FrameViewSDK（`PresentMon_x64.exe`），并在右键菜单选择「**以管理员重启（启用 FPS）**」开启 ETW 追踪。
3. **折射玻璃截图限制**：`refract` 模式启用了官方 API `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` 以便无遮挡透视截取正后方桌面像素，因此外部截图/录屏工具在该模式下看不到面板本身；需要截图时可直接使用面板右键「**复制面板图片 / 保存为 PNG**」，或切到其余 4 套主题。
4. **隐私与配置**：用户配置自动保存在程序同目录的 `layout.json` 中，不上传任何数据。

---

## 致谢与视觉参考

- [ktiays/GlassExplorer](https://github.com/ktiays/GlassExplorer)（实时光学折射与动态高光思路）
- **Glasmio**（iOS 27 Liquid Glass 设计令牌与控件比例参考）
