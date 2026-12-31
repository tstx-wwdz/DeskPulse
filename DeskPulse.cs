using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DeskPulse
{
    // =========================================================================
    // Configuration Models (backward-compatible with existing layout.json)
    // =========================================================================
    public class WidgetConfig
    {
        public string Id { get; set; }
        public string Metric { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public bool Locked { get; set; }
    }

    public class AppConfig
    {
        public string Theme { get; set; }
        public double Opacity { get; set; }
        public bool TopMost { get; set; }
        public bool LockAll { get; set; }
        public int CardRadius { get; set; }
        public int RefreshMs { get; set; }
        public bool Borderless { get; set; }
        public bool ClickThrough { get; set; }
        public bool ShowGrid { get; set; }
        public bool ShowStatusBadge { get; set; }
        public bool ShowPeakMarker { get; set; }
        public bool AutoContrastText { get; set; }
        public string ContrastMode { get; set; } // invert, bw

        // GlassExplorer real-time refraction parameters (used by "refract" theme)
        public int GlassRefraction { get; set; }   // 0..100 (inputInnerRefractionAmount)
        public int GlassBlur { get; set; }         // 0..20  (inputBlurRadius)
        public int GlassChroma { get; set; }       // 0..12  (chromatic dispersion)
        public bool GlassBoostWhite { get; set; }  // boostWhitePoint
        public bool PointerEffect { get; set; }    // pointer-synced dynamic lighting & specular rim
        public int FontScale { get; set; }         // 80..160 (%) default 120

        // Unified Panel Settings (v3)
        public string LayoutMode { get; set; } // vertical, grid, horizontal
        public bool CompactMode { get; set; }
        public int PanelX { get; set; }
        public int PanelY { get; set; }
        public int PanelWidth { get; set; }
        public int PanelHeight { get; set; }
        public bool HasPanelPos { get; set; }
        public List<string> Metrics { get; set; }

        // Legacy field kept in sync for compatibility
        public List<WidgetConfig> Widgets { get; set; }

        public AppConfig()
        {
            Theme = "glass";
            Opacity = 0.72;
            TopMost = false;
            LockAll = false;
            CardRadius = 16;
            RefreshMs = 1200;
            Borderless = false;
            ClickThrough = false;
            ShowGrid = true;
            ShowStatusBadge = true;
            ShowPeakMarker = true;
            AutoContrastText = false;
            ContrastMode = "bw";
            GlassRefraction = 48;
            GlassBlur = 3;
            GlassChroma = 3;
            GlassBoostWhite = false;
            PointerEffect = true;
            FontScale = 120;
            LayoutMode = "vertical";
            CompactMode = false;
            PanelWidth = 276;
            Metrics = new List<string>();
            Widgets = new List<WidgetConfig>();
        }

        public void Normalize()
        {
            if (string.IsNullOrEmpty(Theme)) Theme = "glass";
            if (Array.IndexOf(ThemePalette.Order, Theme) < 0) Theme = "ice";
            if (double.IsNaN(Opacity) || Opacity <= 0.05) Opacity = 0.72;
            Opacity = Math.Max(0.20, Math.Min(1.0, Opacity));
            if (CardRadius <= 0) CardRadius = 16;
            CardRadius = Math.Max(4, Math.Min(28, CardRadius));
            if (RefreshMs <= 0) RefreshMs = 1200;
            RefreshMs = Math.Max(500, Math.Min(5000, RefreshMs));
            if (LayoutMode != "vertical" && LayoutMode != "grid" && LayoutMode != "horizontal")
                LayoutMode = "vertical";
            if (ContrastMode != "invert" && ContrastMode != "bw")
                ContrastMode = "bw";
            GlassRefraction = Math.Max(0, Math.Min(100, GlassRefraction));
            GlassBlur = Math.Max(0, Math.Min(20, GlassBlur));
            GlassChroma = Math.Max(0, Math.Min(12, GlassChroma));
            if (FontScale <= 0) FontScale = 120;
            FontScale = Math.Max(80, Math.Min(160, FontScale));
            if (Widgets == null) Widgets = new List<WidgetConfig>();
            if (Metrics == null) Metrics = new List<string>();

            // Build valid metric whitelist from MetricCatalog
            var validMetrics = new HashSet<string>();
            foreach (var mt in MetricCatalog.All) validMetrics.Add(mt.Item1);

            // Migrate legacy scattered Widgets list cleanly on first v3 run
            if (Metrics.Count == 0 && Widgets.Count > 0)
            {
                var seen = new HashSet<string>();
                foreach (var w in Widgets)
                {
                    if (w != null && !string.IsNullOrEmpty(w.Metric) && validMetrics.Contains(w.Metric) && seen.Add(w.Metric))
                        Metrics.Add(w.Metric);
                }
            }
            // Filter null/empty, deduplicate, and drop unknown metric ids
            var clean = new List<string>();
            var dedup = new HashSet<string>();
            foreach (var m in Metrics)
            {
                if (!string.IsNullOrEmpty(m) && validMetrics.Contains(m) && dedup.Add(m))
                    clean.Add(m);
            }
            Metrics = clean;
            if (Metrics.Count == 0)
            {
                Metrics = new List<string> { "cpu", "ram", "gpu_temp", "net" };
            }

            if (!HasPanelPos)
            {
                var wa = Screen.PrimaryScreen.WorkingArea;
                if (Widgets.Count > 0 && Widgets[0] != null)
                {
                    PanelX = Math.Max(wa.Left + 8, Math.Min(wa.Right - 284, Widgets[0].X));
                    PanelY = Math.Max(wa.Top + 8, Math.Min(wa.Bottom - 200, Widgets[0].Y));
                }
                else
                {
                    PanelX = wa.Right - 276 - 20;
                    PanelY = wa.Top + 26;
                }
                HasPanelPos = true;
            }
            if (PanelWidth < 180) PanelWidth = 276;
        }
    }

    // =========================================================================
    // Semantic Design Tokens (ui-ux-pro-max Glassmorphism x Telemetry HUD)
    // =========================================================================
    public struct ThemeTokens
    {
        public string Id;
        public string Name;
        public Color CardBg;
        public Color CardBgEnd;
        public Color Border;
        public Color InnerHighlight;
        public Color Divider;
        public Color TextPrimary;
        public Color TextSecondary;
        public Color Accent;
        public Color Accent2;
        public Color Track;
        public Color GridLine;
        public Color Ok;
        public Color Warn;
        public Color Danger;
        public Color MenuBg;
        public Color MenuHover;
        public Color MenuBorder;
        public Color Shadow;
    }

    static class ThemePalette
    {
        public static readonly string[] Order = new[] { "refract", "liquid27", "ice", "obsidian", "glass", "amber" };

        public static ThemeTokens Get(string id)
        {
            switch (id)
            {
                case "refract":
                    // Real-time optical lens refraction inspired by ktiays/GlassExplorer (_UIViewGlass + CAFilter)
                    return new ThemeTokens
                    {
                        Id = "refract",
                        Name = "折射玻璃",
                        CardBg = Color.FromArgb(14, 22, 36),
                        CardBgEnd = Color.FromArgb(24, 34, 52),
                        Border = Color.FromArgb(120, 255, 255, 255),
                        InnerHighlight = Color.FromArgb(190, 255, 255, 255),
                        Divider = Color.FromArgb(46, 255, 255, 255),
                        TextPrimary = Color.FromArgb(255, 255, 255),
                        TextSecondary = Color.FromArgb(230, 238, 248),
                        Accent = Color.FromArgb(96, 200, 255),
                        Accent2 = Color.FromArgb(224, 242, 254),
                        Track = Color.FromArgb(72, 255, 255, 255),
                        GridLine = Color.FromArgb(38, 255, 255, 255),
                        Ok = Color.FromArgb(52, 211, 153),
                        Warn = Color.FromArgb(251, 191, 36),
                        Danger = Color.FromArgb(251, 113, 133),
                        MenuBg = Color.FromArgb(18, 24, 36),
                        MenuHover = Color.FromArgb(40, 56, 80),
                        MenuBorder = Color.FromArgb(78, 108, 146),
                        Shadow = Color.FromArgb(96, 0, 0, 0)
                    };
                case "liquid27":
                    // Verbatim port of https://gitee.com/greyd097/yzrt/tree/master/纯CSS液态玻璃/css/styles.css
                    return new ThemeTokens
                    {
                        Id = "liquid27",
                        Name = "液态玻璃",
                        CardBg = Color.FromArgb(255, 255, 255),             // background: rgba(255,255,255,0.04)
                        CardBgEnd = Color.FromArgb(250, 250, 252),
                        Border = Color.FromArgb(26, 51, 51, 51),            // border: 1px double rgba(51,51,51,0.08)
                        InnerHighlight = Color.FromArgb(230, 255, 255, 255),// inset ±2px ∓2px rgba(255,255,255,0.9)
                        Divider = Color.FromArgb(32, 62, 62, 62),
                        TextPrimary = Color.FromArgb(62, 62, 62),           // color: #3e3e3e
                        TextSecondary = Color.FromArgb(108, 108, 108),      // color: #6c6c6c / #777
                        Accent = Color.FromArgb(62, 62, 62),                // .start-btn .btn-icon { background: #3e3e3e }
                        Accent2 = Color.FromArgb(119, 119, 119),            // #777
                        Track = Color.FromArgb(34, 62, 62, 62),
                        GridLine = Color.FromArgb(36, 102, 102, 102),
                        Ok = Color.FromArgb(34, 139, 84),
                        Warn = Color.FromArgb(180, 95, 16),
                        Danger = Color.FromArgb(185, 42, 48),
                        MenuBg = Color.FromArgb(245, 245, 247),
                        MenuHover = Color.FromArgb(228, 230, 235),
                        MenuBorder = Color.FromArgb(196, 198, 204),
                        Shadow = Color.FromArgb(52, 0, 0, 0)                // 0 4px 8px rgba(0,0,0,0.2)
                    };
                case "obsidian":
                    return new ThemeTokens
                    {
                        Id = "obsidian",
                        Name = "暗夜黑曜石",
                        CardBg = Color.FromArgb(11, 11, 16),
                        CardBgEnd = Color.FromArgb(19, 22, 30),
                        Border = Color.FromArgb(60, 148, 163, 184),
                        InnerHighlight = Color.FromArgb(48, 255, 255, 255),
                        Divider = Color.FromArgb(26, 255, 255, 255),
                        TextPrimary = Color.FromArgb(248, 250, 252),
                        TextSecondary = Color.FromArgb(182, 194, 210),
                        Accent = Color.FromArgb(34, 211, 238),
                        Accent2 = Color.FromArgb(59, 130, 246),
                        Track = Color.FromArgb(48, 255, 255, 255),
                        GridLine = Color.FromArgb(28, 255, 255, 255),
                        Ok = Color.FromArgb(52, 211, 153),
                        Warn = Color.FromArgb(251, 191, 36),
                        Danger = Color.FromArgb(251, 113, 133),
                        MenuBg = Color.FromArgb(16, 18, 24),
                        MenuHover = Color.FromArgb(34, 42, 56),
                        MenuBorder = Color.FromArgb(52, 60, 74),
                        Shadow = Color.FromArgb(95, 0, 0, 0)
                    };
                case "glass":
                    return new ThemeTokens
                    {
                        Id = "glass",
                        Name = "透明极简",
                        CardBg = Color.FromArgb(10, 16, 30),
                        CardBgEnd = Color.FromArgb(20, 30, 52),
                        Border = Color.FromArgb(105, 224, 242, 254),
                        InnerHighlight = Color.FromArgb(80, 255, 255, 255),
                        Divider = Color.FromArgb(34, 224, 242, 254),
                        TextPrimary = Color.FromArgb(255, 255, 255),
                        TextSecondary = Color.FromArgb(226, 236, 248),
                        Accent = Color.FromArgb(125, 211, 252),
                        Accent2 = Color.FromArgb(224, 242, 254),
                        Track = Color.FromArgb(72, 255, 255, 255),
                        GridLine = Color.FromArgb(38, 224, 242, 254),
                        Ok = Color.FromArgb(110, 231, 183),
                        Warn = Color.FromArgb(252, 211, 77),
                        Danger = Color.FromArgb(253, 164, 175),
                        MenuBg = Color.FromArgb(17, 24, 39),
                        MenuHover = Color.FromArgb(38, 52, 76),
                        MenuBorder = Color.FromArgb(68, 86, 112),
                        Shadow = Color.FromArgb(88, 0, 0, 0)
                    };
                case "amber":
                    return new ThemeTokens
                    {
                        Id = "amber",
                        Name = "琥珀电竞",
                        CardBg = Color.FromArgb(22, 16, 18),
                        CardBgEnd = Color.FromArgb(34, 24, 24),
                        Border = Color.FromArgb(78, 251, 146, 60),
                        InnerHighlight = Color.FromArgb(48, 255, 237, 213),
                        Divider = Color.FromArgb(30, 253, 186, 116),
                        TextPrimary = Color.FromArgb(255, 247, 237),
                        TextSecondary = Color.FromArgb(214, 190, 174),
                        Accent = Color.FromArgb(251, 146, 60),
                        Accent2 = Color.FromArgb(253, 186, 116),
                        Track = Color.FromArgb(48, 255, 237, 213),
                        GridLine = Color.FromArgb(28, 253, 186, 116),
                        Ok = Color.FromArgb(74, 222, 128),
                        Warn = Color.FromArgb(251, 191, 36),
                        Danger = Color.FromArgb(251, 113, 133),
                        MenuBg = Color.FromArgb(24, 18, 20),
                        MenuHover = Color.FromArgb(52, 34, 30),
                        MenuBorder = Color.FromArgb(88, 54, 42),
                        Shadow = Color.FromArgb(92, 0, 0, 0)
                    };
                default: // ice
                    return new ThemeTokens
                    {
                        Id = "ice",
                        Name = "冰蓝霜雾",
                        CardBg = Color.FromArgb(11, 21, 36),
                        CardBgEnd = Color.FromArgb(19, 34, 56),
                        Border = Color.FromArgb(88, 125, 211, 252),
                        InnerHighlight = Color.FromArgb(56, 224, 242, 254),
                        Divider = Color.FromArgb(32, 125, 211, 252),
                        TextPrimary = Color.FromArgb(240, 249, 255),
                        TextSecondary = Color.FromArgb(186, 214, 236),
                        Accent = Color.FromArgb(56, 189, 248),
                        Accent2 = Color.FromArgb(125, 211, 252),
                        Track = Color.FromArgb(52, 186, 230, 253),
                        GridLine = Color.FromArgb(30, 125, 211, 252),
                        Ok = Color.FromArgb(52, 211, 153),
                        Warn = Color.FromArgb(251, 191, 36),
                        Danger = Color.FromArgb(251, 113, 133),
                        MenuBg = Color.FromArgb(13, 24, 40),
                        MenuHover = Color.FromArgb(28, 48, 76),
                        MenuBorder = Color.FromArgb(52, 82, 116),
                        Shadow = Color.FromArgb(88, 0, 0, 0)
                    };
            }
        }
    }

    static class MetricCatalog
    {
        public static readonly Tuple<string, string>[] All = new[]
        {
            Tuple.Create("cpu", "CPU 使用率"),
            Tuple.Create("ram", "内存使用率"),
            Tuple.Create("gpu_temp", "GPU 温度"),
            Tuple.Create("gpu_usage", "GPU 使用率"),
            Tuple.Create("gpu_power", "GPU 功耗"),
            Tuple.Create("vram", "显存占用 (VRAM)"),
            Tuple.Create("disk", "系统盘空间 (C:)"),
            Tuple.Create("battery", "电池电量"),
            Tuple.Create("net", "网络实时速率"),
            Tuple.Create("fps", "FPS 帧率"),
            Tuple.Create("clock", "系统时钟"),
        };

        public static string Title(string metric)
        {
            if (string.IsNullOrEmpty(metric)) return "";
            foreach (var t in All)
                if (t.Item1 == metric) return t.Item2;
            return metric.ToUpperInvariant();
        }
    }

    // =========================================================================
    // Native Win32 Interop
    // =========================================================================
    static class Native
    {
        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const int WS_EX_LAYERED = 0x00080000;
        public const int WS_EX_TRANSPARENT = 0x00000020;
        public const int ULW_ALPHA = 0x00000002;
        public const byte AC_SRC_OVER = 0x00;
        public const byte AC_SRC_ALPHA = 0x01;
        public const int SPI_GETCLIENTAREAANIMATION = 0x1042;
        public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        public const int DWMWCP_ROUND = 2;
        public const uint WDA_NONE = 0x00000000;
        public const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;

        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll", SetLastError = true)] public static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint dwAffinity);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool DestroyIcon(IntPtr hIcon);
        [DllImport("user32.dll")] public static extern bool SystemParametersInfo(int uiAction, int uiParam, ref bool pvParam, int fWinIni);
        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
        public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pprSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)] public static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)] public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
        [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)] public static extern IntPtr CreateCompatibleDC(IntPtr hDC);
        [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)] public static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)] public static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
        [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)] public static extern bool DeleteObject(IntPtr hObject);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
        [DllImport("dwmapi.dll")] public static extern int DwmGetCompositionTimingInfo(IntPtr hwnd, ref DWM_TIMING_INFO pTimingInfo);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct UNSIGNED_RATIO { public uint uiNumerator; public uint uiDenominator; }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct DWM_TIMING_INFO
        {
            public uint cbSize;
            public UNSIGNED_RATIO rateRefresh;
            public ulong qpcRefreshPeriod;
            public UNSIGNED_RATIO rateCompose;
            public ulong qpcVBlank;
            public ulong cRefresh;
            public uint cDXRefresh;
            public ulong qpcCompose;
            public ulong cFrame;
            public uint cDXPresent;
            public ulong cRefreshFrame;
            public ulong cFrameSubmitted;
            public uint cDXPresentSubmitted;
            public ulong cFrameConfirmed;
            public uint cDXPresentConfirmed;
            public ulong cRefreshConfirmed;
            public uint cDXRefreshConfirmed;
            public ulong cFramesLate;
            public uint cFramesOutstanding;
            public ulong cFrameDisplayed;
            public ulong qpcFrameDisplayed;
            public ulong cRefreshFrameDisplayed;
            public ulong cFrameComplete;
            public ulong qpcFrameComplete;
            public ulong cFramePending;
            public ulong qpcFramePending;
            public ulong cFramesDisplayed;
            public ulong cFramesComplete;
            public ulong cFramesPending;
            public ulong cFramesAvailable;
            public ulong cFramesDropped;
            public ulong cFramesMissed;
            public ulong cRefreshNextDisplayed;
            public ulong cRefreshNextPresented;
            public ulong cRefreshesDisplayed;
            public ulong cRefreshesPresented;
            public ulong cRefreshStarted;
            public ulong cPixelsReceived;
            public ulong cPixelsDrawn;
            public ulong cBuffersEmpty;
        }

        public static bool IsAdmin()
        {
            try
            {
                using (var id = System.Security.Principal.WindowsIdentity.GetCurrent())
                {
                    var pr = new System.Security.Principal.WindowsPrincipal(id);
                    return pr.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
                }
            }
            catch { return false; }
        }

        public static int GetDisplayRefreshHz()
        {
            try
            {
                var ti = new DWM_TIMING_INFO();
                ti.cbSize = (uint)Marshal.SizeOf(typeof(DWM_TIMING_INFO));
                if (DwmGetCompositionTimingInfo(IntPtr.Zero, ref ti) == 0 && ti.rateRefresh.uiDenominator > 0)
                {
                    double hz = (double)ti.rateRefresh.uiNumerator / ti.rateRefresh.uiDenominator;
                    if (hz >= 24 && hz <= 1000) return (int)Math.Round(hz);
                }
            }
            catch { }
            return 60;
        }

        public const uint SRCCOPY = 0x00CC0020;
        public const uint BI_RGB = 0;
        public const uint DIB_RGB_COLORS = 0;

        [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
        public static extern bool BitBlt(IntPtr hdcDest, int xDest, int yDest, int w, int h, IntPtr hdcSrc, int xSrc, int ySrc, uint rop);
        [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
        public static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFO
        {
            public BITMAPINFOHEADER bmiHeader;
            public uint bmiColors;
        }

        [DllImport("kernel32.dll")] public static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [DllImport("kernel32.dll")] public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern bool GetDiskFreeSpaceExW(string lpDirectoryName, out ulong freeAvailable, out ulong totalBytes, out ulong totalFree);
        [DllImport("kernel32.dll")] public static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS sps);
        [DllImport("kernel32.dll")] public static extern ulong GetTickCount64();

        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X; public int Y; public POINT(int x, int y) { X = x; Y = y; } }
        [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int CX; public int CY; public SIZE(int cx, int cy) { CX = cx; CY = cy; } }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SYSTEM_POWER_STATUS
        {
            public byte ACLineStatus;
            public byte BatteryFlag;
            public byte BatteryLifePercent;
            public byte SystemStatusFlag;
            public uint BatteryLifeTime;
            public uint BatteryFullLifeTime;
        }

        public static bool PrefersReducedMotion()
        {
            try
            {
                bool anim = true;
                if (SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, ref anim, 0))
                    return !anim;
            }
            catch { }
            return false;
        }

        public static void ApplyDarkTitleBar(IntPtr hwnd)
        {
            ApplyTitleBarMode(hwnd, true);
        }

        public static void ApplyTitleBarMode(IntPtr hwnd, bool isDark)
        {
            try
            {
                int dark = isDark ? 1 : 0;
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
                int round = DWMWCP_ROUND;
                DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
            }
            catch { }
        }
    }

    // =========================================================================
    // Telemetry Snapshot & Service
    // =========================================================================
    public class TelemetrySnapshot
    {
        public float CpuUsage;
        public float RamPercent;
        public float RamUsedGB;
        public float RamTotalGB = 16f;
        public float GpuTemp;
        public float GpuUsage;
        public float GpuPowerW;
        public int GpuClockMHz;
        public int VramUsedMB;
        public int VramTotalMB = 8151;
        public float DiskFreeGB;
        public float DiskTotalGB;
        public int BatteryPercent = 100;
        public bool IsAC = true;
        public bool IsCharging;
        public double NetDownKBps;
        public double NetUpKBps;
        public float Fps;
        public float FpsLow;
        public string FpsApp = "";
        public int DisplayRefreshHz = 60;
        public bool FpsActive;
        public bool FpsNeedsAdmin;
        public bool FpsToolFound;
        public string GpuName = "NVIDIA GPU";
        public int CpuCores = Environment.ProcessorCount;
        public TimeSpan Uptime;

        public List<float> CpuHist = new List<float>();
        public List<float> RamHist = new List<float>();
        public List<float> GpuTempHist = new List<float>();
        public List<float> GpuUsageHist = new List<float>();
        public List<float> GpuPowerHist = new List<float>();
        public List<float> NetDownHist = new List<float>();
        public List<float> NetUpHist = new List<float>();
        public List<float> FpsHist = new List<float>();
    }

    class TelemetryService
    {
        public readonly TelemetrySnapshot Data = new TelemetrySnapshot();
        private readonly object _lock = new object();
        private long _prevIdle, _prevKernel, _prevUser;
        private bool _hasCpuPrev;
        private long _prevBytesRecv, _prevBytesSent;
        private DateTime _prevNetTime = DateTime.UtcNow;
        private bool _hasNetPrev;
        private volatile bool _nvBusy;
        private int _tick;

        // Real per-app FPS streaming via installed PresentMon_x64.exe (requires Admin ETW rights)
        private const string PresentMonPath = @"C:\Program Files\NVIDIA Corporation\FrameViewSDK\bin\PresentMon_x64.exe";
        private readonly object _fpsLock = new object();
        private readonly Dictionary<uint, List<Tuple<DateTime, float>>> _frameSamples = new Dictionary<uint, List<Tuple<DateTime, float>>>();
        private readonly Dictionary<uint, string> _pidNames = new Dictionary<uint, string>();
        private Process _pmProc;
        private bool _fpsEnabled;
        private bool _fpsToolFound;
        private bool _fpsIsAdmin;
        private int _displayHz = 60;
        private int _selfPid;

        public TelemetryService()
        {
            _fpsToolFound = File.Exists(PresentMonPath);
            _fpsIsAdmin = Native.IsAdmin();
            _displayHz = Native.GetDisplayRefreshHz();
            _selfPid = Process.GetCurrentProcess().Id;
            Data.DisplayRefreshHz = _displayHz;
            Data.FpsToolFound = _fpsToolFound;
            Data.FpsNeedsAdmin = !_fpsIsAdmin;
        }

        public void SetFpsEnabled(bool enabled)
        {
            _fpsEnabled = enabled;
            if (enabled && _fpsToolFound && _fpsIsAdmin)
                StartPresentMon();
            else if (!enabled)
                StopPresentMon();
        }

        public void Stop()
        {
            StopPresentMon();
        }

        private void StartPresentMon()
        {
            lock (_fpsLock)
            {
                if (_pmProc != null && !_pmProc.HasExited) return;
                try
                {
                    var psi = new ProcessStartInfo(PresentMonPath,
                        "--output_stdout --no_console_stats --v1_metrics --stop_existing_session --session_name DeskPulseFPS")
                    {
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
                    // Drain stderr continuously so the pipe buffer never fills and deadlocks PresentMon
                    p.ErrorDataReceived += (s, e) => { };
                    p.Start();
                    p.BeginErrorReadLine();
                    _pmProc = p;
                    Task.Run(() => ReadPresentMonStream(p));
                }
                catch { _pmProc = null; }
            }
        }

        private void StopPresentMon()
        {
            lock (_fpsLock)
            {
                if (_pmProc != null)
                {
                    try { if (!_pmProc.HasExited) _pmProc.Kill(); } catch { }
                    try { _pmProc.Dispose(); } catch { }
                    _pmProc = null;
                }
                _frameSamples.Clear();
                _pidNames.Clear();
            }
        }

        private void ReadPresentMonStream(Process p)
        {
            try
            {
                int colApp = -1, colPid = -1, colMs = -1;
                string header = p.StandardOutput.ReadLine();
                if (string.IsNullOrWhiteSpace(header)) return;
                var hcols = header.Split(',');
                for (int i = 0; i < hcols.Length; i++)
                {
                    string h = hcols[i].Trim().ToLowerInvariant();
                    if (h == "application") colApp = i;
                    else if (h == "processid") colPid = i;
                    else if (h == "msbetweenpresents" || h == "frametime" || h == "msbetweendisplaychange")
                    {
                        if (colMs < 0 || h == "msbetweenpresents") colMs = i;
                    }
                }
                if (colApp < 0 || colPid < 0 || colMs < 0) return;

                string line;
                while ((line = p.StandardOutput.ReadLine()) != null)
                {
                    if (!_fpsEnabled || p.HasExited) break;
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    var parts = line.Split(',');
                    int maxCol = Math.Max(colApp, Math.Max(colPid, colMs));
                    if (parts.Length <= maxCol) continue;

                    uint pid;
                    if (!uint.TryParse(parts[colPid].Trim(), out pid) || pid == 0 || pid == (uint)_selfPid) continue;
                    float ms;
                    if (!float.TryParse(parts[colMs].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out ms)) continue;
                    if (ms <= 0.1f || ms > 5000f) continue;

                    string app = parts[colApp].Trim();
                    if (string.Equals(app, "dwm.exe", StringComparison.OrdinalIgnoreCase)) continue;
                    if (app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        app = app.Substring(0, app.Length - 4);

                    var now = DateTime.UtcNow;
                    lock (_fpsLock)
                    {
                        _pidNames[pid] = app;
                        List<Tuple<DateTime, float>> list;
                        if (!_frameSamples.TryGetValue(pid, out list))
                        {
                            list = new List<Tuple<DateTime, float>>();
                            _frameSamples[pid] = list;
                        }
                        list.Add(Tuple.Create(now, ms));
                        if (list.Count > 360) list.RemoveRange(0, list.Count - 240);
                    }
                }
            }
            catch { }
        }

        private void ComputeFpsSnapshot(out float fps, out float fpsLow, out string app, out bool active)
        {
            fps = 0f; fpsLow = 0f; app = ""; active = false;
            if (!_fpsEnabled || !_fpsToolFound || !_fpsIsAdmin) return;

            var cutoff = DateTime.UtcNow.AddMilliseconds(-1500);
            uint fgPid = 0;
            try
            {
                IntPtr fg = Native.GetForegroundWindow();
                if (fg != IntPtr.Zero) Native.GetWindowThreadProcessId(fg, out fgPid);
            }
            catch { }

            lock (_fpsLock)
            {
                active = (_pmProc != null && !_pmProc.HasExited);
                var stale = new List<uint>();
                uint bestPid = 0;
                int bestCount = 0;

                foreach (var kv in _frameSamples)
                {
                    var list = kv.Value;
                    while (list.Count > 0 && list[0].Item1 < cutoff) list.RemoveAt(0);
                    if (list.Count == 0) { stale.Add(kv.Key); continue; }
                    if (kv.Key == fgPid && list.Count >= 2)
                    {
                        bestPid = kv.Key;
                        bestCount = int.MaxValue;
                    }
                    else if (bestCount != int.MaxValue && list.Count > bestCount)
                    {
                        bestPid = kv.Key;
                        bestCount = list.Count;
                    }
                }
                foreach (var k in stale) { _frameSamples.Remove(k); _pidNames.Remove(k); }

                if (bestPid != 0)
                {
                    var samples = _frameSamples[bestPid];
                    double sumMs = 0;
                    var vals = new List<float>(samples.Count);
                    for (int i = 0; i < samples.Count; i++)
                    {
                        sumMs += samples[i].Item2;
                        vals.Add(samples[i].Item2);
                    }
                    if (sumMs > 0 && samples.Count > 0)
                    {
                        fps = (float)Math.Min(999.0, 1000.0 * samples.Count / sumMs);
                        vals.Sort(); // ascending frame time -> worst 1% is near end
                        int p99 = Math.Min(vals.Count - 1, (int)Math.Floor(vals.Count * 0.99));
                        if (vals[p99] > 0.1f) fpsLow = (float)Math.Min(fps, 1000.0 / vals[p99]);
                    }
                    string nm;
                    if (_pidNames.TryGetValue(bestPid, out nm)) app = nm;
                }
            }
        }

        public TelemetrySnapshot Snapshot()
        {
            lock (_lock)
            {
                return new TelemetrySnapshot
                {
                    CpuUsage = Data.CpuUsage,
                    RamPercent = Data.RamPercent,
                    RamUsedGB = Data.RamUsedGB,
                    RamTotalGB = Data.RamTotalGB,
                    GpuTemp = Data.GpuTemp,
                    GpuUsage = Data.GpuUsage,
                    GpuPowerW = Data.GpuPowerW,
                    GpuClockMHz = Data.GpuClockMHz,
                    VramUsedMB = Data.VramUsedMB,
                    VramTotalMB = Data.VramTotalMB,
                    DiskFreeGB = Data.DiskFreeGB,
                    DiskTotalGB = Data.DiskTotalGB,
                    BatteryPercent = Data.BatteryPercent,
                    IsAC = Data.IsAC,
                    IsCharging = Data.IsCharging,
                    NetDownKBps = Data.NetDownKBps,
                    NetUpKBps = Data.NetUpKBps,
                    Fps = Data.Fps,
                    FpsLow = Data.FpsLow,
                    FpsApp = Data.FpsApp,
                    DisplayRefreshHz = Data.DisplayRefreshHz,
                    FpsActive = Data.FpsActive,
                    FpsNeedsAdmin = Data.FpsNeedsAdmin,
                    FpsToolFound = Data.FpsToolFound,
                    GpuName = Data.GpuName,
                    CpuCores = Data.CpuCores,
                    Uptime = Data.Uptime,
                    CpuHist = Data.CpuHist.ToList(),
                    RamHist = Data.RamHist.ToList(),
                    GpuTempHist = Data.GpuTempHist.ToList(),
                    GpuUsageHist = Data.GpuUsageHist.ToList(),
                    GpuPowerHist = Data.GpuPowerHist.ToList(),
                    NetDownHist = Data.NetDownHist.ToList(),
                    NetUpHist = Data.NetUpHist.ToList(),
                    FpsHist = Data.FpsHist.ToList(),
                };
            }
        }

        private static void Push(List<float> list, float val, int max = 42)
        {
            list.Add(val);
            if (list.Count > max) list.RemoveAt(0);
        }

        public void Poll()
        {
            float cpu = ReadCpu();
            float ramPct, ramUsed, ramTotal;
            ReadRam(out ramPct, out ramUsed, out ramTotal);
            float diskFree, diskTotal;
            ReadDisk(out diskFree, out diskTotal);
            int batPct; bool isAc, isCh;
            ReadBattery(out batPct, out isAc, out isCh);
            double downKB, upKB;
            ReadNet(out downKB, out upKB);
            float fps, fpsLow; string fpsApp; bool fpsActive;
            ComputeFpsSnapshot(out fps, out fpsLow, out fpsApp, out fpsActive);

            lock (_lock)
            {
                Data.CpuUsage = cpu;
                Data.RamPercent = ramPct;
                Data.RamUsedGB = ramUsed;
                Data.RamTotalGB = ramTotal;
                Data.DiskFreeGB = diskFree;
                Data.DiskTotalGB = diskTotal;
                Data.BatteryPercent = batPct;
                Data.IsAC = isAc;
                Data.IsCharging = isCh;
                Data.NetDownKBps = downKB;
                Data.NetUpKBps = upKB;
                Data.Fps = fps;
                Data.FpsLow = fpsLow;
                Data.FpsApp = fpsApp;
                Data.FpsActive = fpsActive;
                Data.DisplayRefreshHz = _displayHz;
                Data.FpsNeedsAdmin = !_fpsIsAdmin;
                Data.FpsToolFound = _fpsToolFound;
                Data.Uptime = TimeSpan.FromMilliseconds(Native.GetTickCount64());
                Push(Data.CpuHist, cpu);
                Push(Data.RamHist, ramPct);
                Push(Data.NetDownHist, (float)downKB);
                Push(Data.NetUpHist, (float)upKB);
                if (fpsActive && fps > 0) Push(Data.FpsHist, fps);
            }

            _tick++;
            if (!_nvBusy && (_tick == 1 || _tick % 2 == 0))
            {
                _nvBusy = true;
                Task.Run(() =>
                {
                    try { ReadNvidia(); }
                    finally { _nvBusy = false; }
                });
            }
        }

        private float ReadCpu()
        {
            long idle, kernel, user;
            if (!Native.GetSystemTimes(out idle, out kernel, out user)) return 0f;
            if (!_hasCpuPrev)
            {
                _prevIdle = idle; _prevKernel = kernel; _prevUser = user; _hasCpuPrev = true;
                return 0f;
            }
            long dIdle = idle - _prevIdle;
            long dKern = kernel - _prevKernel;
            long dUser = user - _prevUser;
            _prevIdle = idle; _prevKernel = kernel; _prevUser = user;
            long total = dKern + dUser;
            if (total <= 0) return 0f;
            return Math.Max(0f, Math.Min(100f, (total - dIdle) * 100f / total));
        }

        private void ReadRam(out float pct, out float usedGB, out float totalGB)
        {
            var ms = new Native.MEMORYSTATUSEX();
            ms.dwLength = (uint)Marshal.SizeOf(typeof(Native.MEMORYSTATUSEX));
            if (Native.GlobalMemoryStatusEx(ref ms))
            {
                totalGB = ms.ullTotalPhys / (1024f * 1024f * 1024f);
                usedGB = (ms.ullTotalPhys - ms.ullAvailPhys) / (1024f * 1024f * 1024f);
                pct = ms.dwMemoryLoad;
                return;
            }
            pct = 0; usedGB = 0; totalGB = 16;
        }

        private void ReadDisk(out float freeGB, out float totalGB)
        {
            ulong freeAvail, total, free;
            if (Native.GetDiskFreeSpaceExW("C:\\", out freeAvail, out total, out free))
            {
                freeGB = free / (1024f * 1024f * 1024f);
                totalGB = total / (1024f * 1024f * 1024f);
                return;
            }
            freeGB = 0; totalGB = 0;
        }

        private void ReadBattery(out int pct, out bool isAc, out bool isCharging)
        {
            Native.SYSTEM_POWER_STATUS s;
            if (Native.GetSystemPowerStatus(out s))
            {
                pct = s.BatteryLifePercent <= 100 ? s.BatteryLifePercent : 100;
                isAc = s.ACLineStatus == 1;
                isCharging = (s.BatteryFlag & 8) != 0;
                return;
            }
            pct = 100; isAc = true; isCharging = false;
        }

        private void ReadNet(out double downKBps, out double upKBps)
        {
            long recv = 0, sent = 0;
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    var st = ni.GetIPv4Statistics();
                    recv += st.BytesReceived;
                    sent += st.BytesSent;
                }
            }
            catch { }

            var now = DateTime.UtcNow;
            if (!_hasNetPrev)
            {
                _prevBytesRecv = recv; _prevBytesSent = sent; _prevNetTime = now; _hasNetPrev = true;
                downKBps = 0; upKBps = 0; return;
            }
            double dt = Math.Max(0.2, (now - _prevNetTime).TotalSeconds);
            downKBps = Math.Max(0, (recv - _prevBytesRecv) / 1024.0 / dt);
            upKBps = Math.Max(0, (sent - _prevBytesSent) / 1024.0 / dt);
            _prevBytesRecv = recv; _prevBytesSent = sent; _prevNetTime = now;
        }

        private void ReadNvidia()
        {
            try
            {
                var psi = new ProcessStartInfo("nvidia-smi",
                    "--query-gpu=name,temperature.gpu,utilization.gpu,memory.used,memory.total,power.draw,clocks.gr --format=csv,noheader,nounits")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psi))
                {
                    if (p == null) return;
                    string firstLine = null;
                    var lineReady = new object();
                    p.OutputDataReceived += (s, e) =>
                    {
                        if (!string.IsNullOrWhiteSpace(e.Data))
                        {
                            lock (lineReady)
                            {
                                if (firstLine == null) firstLine = e.Data;
                            }
                        }
                    };
                    p.ErrorDataReceived += (s, e) => { };
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();

                    if (!p.WaitForExit(2000))
                    {
                        try { p.Kill(); } catch { }
                        return;
                    }
                    p.WaitForExit(); // flush async output handlers

                    string line;
                    lock (lineReady) { line = firstLine; }
                    if (string.IsNullOrWhiteSpace(line)) return;

                    var parts = line.Split(',');
                    if (parts.Length < 7) return;
                    string gName = parts[0].Trim();
                    gName = gName.Replace("NVIDIA GeForce ", "").Replace(" GPU", "").Trim();
                    float temp, usage, vUsed, vTotal, power;
                    int clk;
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    var ns = System.Globalization.NumberStyles.Float;
                    float.TryParse(parts[1].Trim(), ns, inv, out temp);
                    float.TryParse(parts[2].Trim(), ns, inv, out usage);
                    float.TryParse(parts[3].Trim(), ns, inv, out vUsed);
                    float.TryParse(parts[4].Trim(), ns, inv, out vTotal);
                    float.TryParse(parts[5].Trim(), ns, inv, out power);
                    int.TryParse(parts[6].Trim(), System.Globalization.NumberStyles.Integer, inv, out clk);
                    lock (_lock)
                    {
                        if (!string.IsNullOrEmpty(gName)) Data.GpuName = gName;
                        Data.GpuTemp = temp;
                        Data.GpuUsage = usage;
                        Data.VramUsedMB = (int)Math.Round(vUsed);
                        if (vTotal > 0) Data.VramTotalMB = (int)Math.Round(vTotal);
                        Data.GpuPowerW = power;
                        Data.GpuClockMHz = clk;
                        Push(Data.GpuTempHist, temp);
                        Push(Data.GpuUsageHist, usage);
                        Push(Data.GpuPowerHist, power);
                    }
                }
            }
            catch { }
        }
    }

    // =========================================================================
    // Vector Icon Library (consistent 1.35px stroke, zero emoji)
    // =========================================================================
    static class VectorIcons
    {
        public static void DrawMetric(Graphics g, string metric, RectangleF r, Color color, TelemetrySnapshot snap)
        {
            float cx = r.X + r.Width / 2f;
            float cy = r.Y + r.Height / 2f;
            float s = Math.Min(r.Width, r.Height);
            using (var pen = new Pen(color, Math.Max(1.2f, s * 0.11f)))
            using (var brush = new SolidBrush(color))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;

                switch (metric)
                {
                    case "cpu":
                        float cw = s * 0.56f;
                        g.DrawRectangle(pen, cx - cw / 2f, cy - cw / 2f, cw, cw);
                        float pin = s * 0.16f;
                        for (int i = -1; i <= 1; i += 2)
                        {
                            float o = i * cw * 0.24f;
                            g.DrawLine(pen, cx + o, cy - cw / 2f, cx + o, cy - cw / 2f - pin);
                            g.DrawLine(pen, cx + o, cy + cw / 2f, cx + o, cy + cw / 2f + pin);
                            g.DrawLine(pen, cx - cw / 2f, cy + o, cx - cw / 2f - pin, cy + o);
                            g.DrawLine(pen, cx + cw / 2f, cy + o, cx + cw / 2f + pin, cy + o);
                        }
                        g.FillRectangle(brush, cx - s * 0.13f, cy - s * 0.13f, s * 0.26f, s * 0.26f);
                        break;

                    case "ram":
                        g.DrawRectangle(pen, r.X + s * 0.08f, cy - s * 0.22f, s * 0.84f, s * 0.40f);
                        for (int i = 0; i < 3; i++)
                        {
                            float bx = r.X + s * (0.20f + i * 0.23f);
                            g.FillRectangle(brush, bx, cy - s * 0.12f, s * 0.13f, s * 0.20f);
                        }
                        g.DrawLine(pen, r.X + s * 0.18f, cy + s * 0.30f, r.X + s * 0.42f, cy + s * 0.30f);
                        g.DrawLine(pen, r.X + s * 0.58f, cy + s * 0.30f, r.X + s * 0.82f, cy + s * 0.30f);
                        break;

                    case "gpu_temp":
                        float bw = s * 0.24f;
                        g.DrawLine(pen, cx - bw / 2f, r.Y + s * 0.12f, cx - bw / 2f, cy + s * 0.12f);
                        g.DrawLine(pen, cx + bw / 2f, r.Y + s * 0.12f, cx + bw / 2f, cy + s * 0.12f);
                        g.DrawArc(pen, cx - bw / 2f, r.Y + s * 0.05f, bw, bw, 180, 180);
                        float br = s * 0.20f;
                        g.DrawEllipse(pen, cx - br, r.Bottom - br * 2f - s * 0.06f, br * 2f, br * 2f);
                        g.FillEllipse(brush, cx - br * 0.58f, r.Bottom - br * 1.58f - s * 0.06f, br * 1.16f, br * 1.16f);
                        g.DrawLine(pen, cx, cy - s * 0.16f, cx, r.Bottom - br - s * 0.06f);
                        break;

                    case "gpu_usage":
                        g.DrawLines(pen, new[]
                        {
                            new PointF(r.X + s * 0.06f, cy + s * 0.04f),
                            new PointF(r.X + s * 0.28f, cy + s * 0.04f),
                            new PointF(r.X + s * 0.40f, r.Y + s * 0.18f),
                            new PointF(r.X + s * 0.58f, r.Bottom - s * 0.16f),
                            new PointF(r.X + s * 0.72f, cy + s * 0.04f),
                            new PointF(r.X + s * 0.94f, cy + s * 0.04f)
                        });
                        break;

                    case "gpu_power":
                        g.DrawLines(pen, new[]
                        {
                            new PointF(cx + s * 0.08f, r.Y + s * 0.08f),
                            new PointF(cx - s * 0.22f, cy + s * 0.06f),
                            new PointF(cx + s * 0.04f, cy + s * 0.06f),
                            new PointF(cx - s * 0.08f, r.Bottom - s * 0.08f),
                            new PointF(cx + s * 0.22f, cy - s * 0.06f),
                            new PointF(cx - s * 0.04f, cy - s * 0.06f),
                            new PointF(cx + s * 0.08f, r.Y + s * 0.08f)
                        });
                        break;

                    case "vram":
                        for (int i = 0; i < 3; i++)
                        {
                            float oy = r.Y + s * (0.20f + i * 0.27f);
                            g.DrawLine(pen, r.X + s * 0.16f, oy, cx, oy - s * 0.11f);
                            g.DrawLine(pen, cx, oy - s * 0.11f, r.Right - s * 0.16f, oy);
                            g.DrawLine(pen, r.X + s * 0.16f, oy, cx, oy + s * 0.11f);
                            g.DrawLine(pen, cx, oy + s * 0.11f, r.Right - s * 0.16f, oy);
                        }
                        break;

                    case "disk":
                        g.DrawEllipse(pen, r.X + s * 0.14f, r.Y + s * 0.12f, s * 0.72f, s * 0.26f);
                        g.DrawLine(pen, r.X + s * 0.14f, r.Y + s * 0.25f, r.X + s * 0.14f, r.Bottom - s * 0.25f);
                        g.DrawLine(pen, r.Right - s * 0.14f, r.Y + s * 0.25f, r.Right - s * 0.14f, r.Bottom - s * 0.25f);
                        g.DrawArc(pen, r.X + s * 0.14f, r.Bottom - s * 0.38f, s * 0.72f, s * 0.26f, 0, 180);
                        break;

                    case "battery":
                        g.DrawRectangle(pen, r.X + s * 0.06f, cy - s * 0.24f, s * 0.76f, s * 0.48f);
                        g.FillRectangle(brush, r.X + s * 0.86f, cy - s * 0.11f, s * 0.10f, s * 0.22f);
                        float bp = snap != null ? Math.Max(0.12f, Math.Min(1f, snap.BatteryPercent / 100f)) : 0.7f;
                        g.FillRectangle(brush, r.X + s * 0.16f, cy - s * 0.14f, s * 0.56f * bp, s * 0.28f);
                        break;

                    case "net":
                        float x1 = cx - s * 0.18f, x2 = cx + s * 0.18f;
                        g.DrawLine(pen, x1, r.Y + s * 0.14f, x1, r.Bottom - s * 0.16f);
                        g.DrawLine(pen, x1 - s * 0.16f, r.Bottom - s * 0.32f, x1, r.Bottom - s * 0.16f);
                        g.DrawLine(pen, x1 + s * 0.16f, r.Bottom - s * 0.32f, x1, r.Bottom - s * 0.16f);
                        g.DrawLine(pen, x2, r.Bottom - s * 0.14f, x2, r.Y + s * 0.16f);
                        g.DrawLine(pen, x2 - s * 0.16f, r.Y + s * 0.32f, x2, r.Y + s * 0.16f);
                        g.DrawLine(pen, x2 + s * 0.16f, r.Y + s * 0.32f, x2, r.Y + s * 0.16f);
                        break;

                    case "fps":
                        g.DrawRectangle(pen, r.X + s * 0.08f, r.Y + s * 0.18f, s * 0.84f, s * 0.64f);
                        g.DrawLine(pen, r.X + s * 0.24f, cy + s * 0.14f, r.X + s * 0.38f, cy - s * 0.12f);
                        g.DrawLine(pen, r.X + s * 0.38f, cy - s * 0.12f, cx + s * 0.04f, cy + s * 0.06f);
                        g.DrawLine(pen, cx + s * 0.04f, cy + s * 0.06f, r.Right - s * 0.22f, cy - s * 0.16f);
                        break;

                    case "clock":
                        g.DrawEllipse(pen, r.X + s * 0.10f, r.Y + s * 0.10f, s * 0.80f, s * 0.80f);
                        var now = DateTime.Now;
                        double hAng = ((now.Hour % 12) + now.Minute / 60.0) * Math.PI / 6.0 - Math.PI / 2.0;
                        double mAng = now.Minute * Math.PI / 30.0 - Math.PI / 2.0;
                        g.DrawLine(pen, cx, cy, cx + (float)Math.Cos(hAng) * s * 0.20f, cy + (float)Math.Sin(hAng) * s * 0.20f);
                        g.DrawLine(pen, cx, cy, cx + (float)Math.Cos(mAng) * s * 0.28f, cy + (float)Math.Sin(mAng) * s * 0.28f);
                        break;
                }
            }
        }

        public static void DrawLayoutIcon(Graphics g, RectangleF r, string mode, Color color)
        {
            float p = r.Width * 0.22f;
            var box = new RectangleF(r.X + p, r.Y + p, r.Width - p * 2f, r.Height - p * 2f);
            using (var pen = new Pen(color, 1.3f))
            {
                pen.LineJoin = LineJoin.Round;
                g.DrawRectangle(pen, box.X, box.Y, box.Width, box.Height);
                if (mode == "vertical")
                {
                    g.DrawLine(pen, box.X, box.Y + box.Height * 0.5f, box.Right, box.Y + box.Height * 0.5f);
                }
                else if (mode == "grid")
                {
                    g.DrawLine(pen, box.X + box.Width * 0.5f, box.Y, box.X + box.Width * 0.5f, box.Bottom);
                    g.DrawLine(pen, box.X, box.Y + box.Height * 0.5f, box.Right, box.Y + box.Height * 0.5f);
                }
                else // horizontal
                {
                    g.DrawLine(pen, box.X + box.Width * 0.5f, box.Y, box.X + box.Width * 0.5f, box.Bottom);
                }
            }
        }

        public static void DrawGear(Graphics g, RectangleF r, Color color)
        {
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            float outer = r.Width * 0.30f;
            float tooth = r.Width * 0.10f;
            using (var pen = new Pen(color, 1.3f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawEllipse(pen, cx - outer * 0.62f, cy - outer * 0.62f, outer * 1.24f, outer * 1.24f);
                for (int i = 0; i < 6; i++)
                {
                    double a = i * Math.PI / 3.0;
                    float x1 = cx + (float)Math.Cos(a) * (outer * 0.68f);
                    float y1 = cy + (float)Math.Sin(a) * (outer * 0.68f);
                    float x2 = cx + (float)Math.Cos(a) * (outer + tooth * 0.35f);
                    float y2 = cy + (float)Math.Sin(a) * (outer + tooth * 0.35f);
                    g.DrawLine(pen, x1, y1, x2, y2);
                }
            }
        }

        public static void DrawLock(Graphics g, RectangleF r, bool locked, Color color)
        {
            float s = Math.Min(r.Width, r.Height) * 0.56f;
            float x = r.X + (r.Width - s) / 2f;
            float y = r.Y + (r.Height - s) / 2f;
            using (var pen = new Pen(color, 1.3f))
            {
                pen.LineJoin = LineJoin.Round;
                float shackleShift = locked ? 0f : -s * 0.10f;
                g.DrawArc(pen, x + s * 0.22f, y + s * 0.04f + shackleShift, s * 0.56f, s * 0.46f, 180, 180);
                g.DrawLine(pen, x + s * 0.22f, y + s * 0.27f + shackleShift, x + s * 0.22f, y + s * 0.46f);
                if (locked)
                    g.DrawLine(pen, x + s * 0.78f, y + s * 0.27f, x + s * 0.78f, y + s * 0.46f);
                using (var br = new SolidBrush(color))
                    g.FillRectangle(br, x + s * 0.14f, y + s * 0.44f, s * 0.72f, s * 0.50f);
            }
        }
    }

    // =========================================================================
    // Graphics Helper Utilities
    // =========================================================================
    static class Gfx
    {
        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float maxR = Math.Min(r.Width, r.Height) / 2f;
            float rad = Math.Max(0.5f, Math.Min(radius, maxR));
            float d = rad * 2f;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static Color Lerp(Color a, Color b, float t)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            return Color.FromArgb(
                (int)(a.A + (b.A - a.A) * t),
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        public static Color WithAlpha(Color c, int alpha)
        {
            return Color.FromArgb(Math.Max(0, Math.Min(255, alpha)), c.R, c.G, c.B);
        }

        public static Color ShadowBaseColor = Color.Black;

        // Shared UI-thread StringFormat instances (avoids per-frame GDI handle leaks)
        public static readonly StringFormat FmtEllipsisNoWrap = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        public static readonly StringFormat FmtMidEllipsisNoWrap = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        public static readonly StringFormat FmtCenter = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        public static readonly StringFormat FmtCenterNoWrap = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        public static readonly StringFormat FmtCenterEllipsisNoWrap = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        public static readonly StringFormat FmtFarCenter = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };
        public static readonly StringFormat FmtFarBottomEllipsisNoWrap = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Far, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };

        public static double LinearChannel(int c)
        {
            double s = c / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        public static double RelativeLuminance(Color c)
        {
            return 0.2126 * LinearChannel(c.R) + 0.7152 * LinearChannel(c.G) + 0.0722 * LinearChannel(c.B);
        }

        public static double ContrastRatio(Color a, Color b)
        {
            double la = RelativeLuminance(a);
            double lb = RelativeLuminance(b);
            double hi = Math.Max(la, lb), lo = Math.Min(la, lb);
            return (hi + 0.05) / (lo + 0.05);
        }

        public static Color InvertWithContrast(Color bg, Color lightTarget, Color darkTarget)
        {
            var inv = Color.FromArgb(255, 255 - bg.R, 255 - bg.G, 255 - bg.B);
            if (ContrastRatio(inv, bg) >= 7.0) return inv;

            // Prioritize legibility: push inverted hue toward dark or light until WCAG AAA (7.0:1) is reached
            Color anchor = RelativeLuminance(bg) > 0.48 ? darkTarget : lightTarget;
            for (int step = 1; step <= 12; step++)
            {
                var cand = Lerp(inv, anchor, step / 12f);
                if (ContrastRatio(cand, bg) >= 7.0) return cand;
            }
            return anchor;
        }

        public static void DrawShadowString(Graphics g, string text, Font font, Brush brush, float x, float y, bool shadow, int shadowAlpha)
        {
            if (shadow)
            {
                using (var sb = new SolidBrush(Color.FromArgb(shadowAlpha, ShadowBaseColor.R, ShadowBaseColor.G, ShadowBaseColor.B)))
                    g.DrawString(text, font, sb, x, y + 1f);
            }
            g.DrawString(text, font, brush, x, y);
        }

        public static void DrawShadowString(Graphics g, string text, Font font, Brush brush, RectangleF rect, StringFormat fmt, bool shadow, int shadowAlpha)
        {
            if (shadow)
            {
                var sr = new RectangleF(rect.X, rect.Y + 1f, rect.Width, rect.Height);
                using (var sb = new SolidBrush(Color.FromArgb(shadowAlpha, ShadowBaseColor.R, ShadowBaseColor.G, ShadowBaseColor.B)))
                    g.DrawString(text, font, sb, sr, fmt);
            }
            g.DrawString(text, font, brush, rect, fmt);
        }
    }

    // =========================================================================
    // Dark Fluent Context Menu Renderer
    // =========================================================================
    class DarkMenuColorTable : ProfessionalColorTable
    {
        private readonly ThemeTokens _t;
        public DarkMenuColorTable(ThemeTokens t) { _t = t; UseSystemColors = false; }
        public override Color MenuBorder { get { return _t.MenuBorder; } }
        public override Color MenuItemBorder { get { return Color.Transparent; } }
        public override Color MenuItemSelected { get { return _t.MenuHover; } }
        public override Color MenuItemSelectedGradientBegin { get { return _t.MenuHover; } }
        public override Color MenuItemSelectedGradientEnd { get { return _t.MenuHover; } }
        public override Color ToolStripDropDownBackground { get { return _t.MenuBg; } }
        public override Color ImageMarginGradientBegin { get { return _t.MenuBg; } }
        public override Color ImageMarginGradientMiddle { get { return _t.MenuBg; } }
        public override Color ImageMarginGradientEnd { get { return _t.MenuBg; } }
        public override Color SeparatorDark { get { return Gfx.WithAlpha(_t.MenuBorder, 140); } }
        public override Color SeparatorLight { get { return Color.Transparent; } }
    }

    class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        private readonly ThemeTokens _t;
        public DarkMenuRenderer(ThemeTokens t) : base(new DarkMenuColorTable(t))
        {
            _t = t;
            RoundedEdges = true;
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (var br = new SolidBrush(_t.MenuBg))
                e.Graphics.FillRectangle(br, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using (var pen = new Pen(_t.MenuBorder, 1f))
                e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            if (e.Item.Selected && e.Item.Enabled)
            {
                var r = new RectangleF(4, 2, e.Item.Width - 8, e.Item.Height - 4);
                using (var path = Gfx.RoundRect(r, 6))
                using (var br = new SolidBrush(_t.MenuHover))
                    e.Graphics.FillPath(br, path);
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = !e.Item.Enabled ? Gfx.WithAlpha(_t.TextSecondary, 110)
                        : (e.Item.Tag as string == "danger" ? _t.Danger : _t.TextPrimary);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = e.ImageRectangle;
            using (var br = new SolidBrush(Gfx.WithAlpha(_t.Accent, 42)))
            using (var pen = new Pen(_t.Accent, 1.8f))
            {
                g.FillEllipse(br, r.X + 2, r.Y + 2, r.Width - 4, r.Height - 4);
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
                g.DrawLines(pen, new[]
                {
                    new PointF(cx - 4f, cy + 0.2f),
                    new PointF(cx - 1f, cy + 3.2f),
                    new PointF(cx + 4.5f, cy - 2.8f)
                });
            }
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = _t.TextSecondary;
            base.OnRenderArrow(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using (var pen = new Pen(Gfx.WithAlpha(_t.MenuBorder, 140), 1f))
                e.Graphics.DrawLine(pen, 10, y, e.Item.Width - 10, y);
        }
    }

    // =========================================================================
    // Unified Glass Telemetry Panel (single UpdateLayeredWindow form!)
    // =========================================================================
    class MetricAnimState
    {
        public float DisplayPct;
        public float TargetPct;
        public float DisplayVal;
        public float TargetVal;
        public float PeakPct;
        public bool Init;
    }

    class DeskPulsePanel : Form
    {
        private readonly DeskManager _mgr;
        private TelemetrySnapshot _snap;
        private readonly Dictionary<string, MetricAnimState> _anims = new Dictionary<string, MetricAnimState>();

        // Interaction state
        private bool _hover, _focused, _hoverGrip, _dragCandidate, _dragging, _resizing;
        private int _hoverBtn = -1; // 0=layout, 1=settings, 2=lock
        private Point _dragStartMouse, _dragStartForm;
        private Size _resizeStartSize;
        private bool _snapX, _snapY;
        private float _hoverAnim;
        private bool _dirty = true;
        private float _lightX = 0.28f, _lightY = 0.12f;
        private float _lightVx, _lightVy;
        private float _targetLightX = 0.28f, _targetLightY = 0.12f;
        private float _lensPresence;
        private int _hoverCellIndex = -1;
        private float _hoverCellFade;
        private int _lastDrawnHoverCell = -1;

        // Real-time GlassExplorer SDF lens refraction state (persistent native DIB BitBlt + LUT + two-layer cache)
        private IntPtr _screenDc;
        private IntPtr _capDc;
        private IntPtr _capDib;
        private IntPtr _capDibOld;
        private IntPtr _capDibBits;
        private int _capDibW, _capDibH;
        private IntPtr _ulwDc;
        private IntPtr _frameDib;
        private IntPtr _frameDibOld;
        private IntPtr _frameDibBits;
        private int _frameDibW, _frameDibH;
        private Bitmap _glassBmp;
        private Bitmap _overlayBmp;
        private Graphics _overlayG;
        private byte[] _overlayBuf;
        private byte[] _shadowBuf;
        private Bitmap _shadowBmp;
        private Bitmap _frameBmp;
        private Graphics _frameG;
        private bool _overlayDirty = true;
        private int _shadowW, _shadowH;
        private float _shadowRad = -1f;
        private bool _refractBusy;
        private byte[] _refractBg;
        private int _refractBgW, _refractBgH;
        private int _refractPad;
        private byte[] _halfSrc, _halfTmp, _halfDst;
        private byte[] _outBuf;
        private DateTime _lastRefractCap = DateTime.MinValue;
        private bool _wdaActive;
        private long _lastBgHash;

        // Precomputed SDF bevel lookup table (rebuilt ONLY on resize/radius/refraction/chroma change)
        private int _lutW, _lutH, _lutRefract = -1, _lutChroma = -1;
        private float _lutRad = -1f;
        private byte[] _lutFlags;   // 0=out, 1=flat center fast path, 2=bevel, 3=bevel+chroma
        private byte[] _lutAlpha;
        private float[] _lutOx, _lutOy;
        private float[] _lutRdx, _lutRdy, _lutBdx, _lutBdy;
        private byte[] _lutSpec;
        private byte[] _lutEdgeDark;

        // Adaptive contrast backdrop sampling state
        private Color _sampledBg = Color.FromArgb(15, 23, 42);
        private Color _smoothBg = Color.FromArgb(15, 23, 42);
        private float _bgLightBlend; // 0 = dark backdrop, 1 = light backdrop
        private bool _bgIsLight;
        private bool _hasSampledBg;
        private DateTime _lastBgSample = DateTime.MinValue;

        private const int ShadowMargin = 4;
        private const int GripHit = 22;
        private const int DragThreshold = 4;

        private readonly string _fontDisplay = "Segoe UI Variable Display";
        private readonly string _fontMono = "Cascadia Mono";
        private readonly string _fontCjk = "Microsoft YaHei UI";

        public DeskPulsePanel(DeskManager mgr, TelemetrySnapshot snap)
        {
            _mgr = mgr;
            _snap = snap;

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            TabStop = true;

            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, false);

            SyncTargets(snap, true);
            RecalcLayoutSize(true);
            Location = new Point(mgr.Config.PanelX, mgr.Config.PanelY);
            TopMost = mgr.Config.TopMost;
            ContextMenuStrip = mgr.BuildContextMenu();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW;
                if (_mgr != null && _mgr.Config.ClickThrough)
                    cp.ExStyle |= Native.WS_EX_TRANSPARENT;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            SyncCaptureAffinity();
            if (_mgr.Config.Theme == "refract") CaptureRefractBackdrop(true);
            else if (_mgr.Config.AutoContrastText) SampleBackdropColor(true);
            RenderLayered();
        }

        private void SyncCaptureAffinity()
        {
            if (!IsHandleCreated) return;
            bool want = (_mgr.Config.Theme == "refract" && !_mgr.Config.Borderless);
            if (want == _wdaActive) return;
            try
            {
                if (Native.SetWindowDisplayAffinity(Handle, want ? Native.WDA_EXCLUDEFROMCAPTURE : Native.WDA_NONE))
                    _wdaActive = want;
            }
            catch { }
        }

        private void ReleaseCaptureDib()
        {
            if (_capDc != IntPtr.Zero)
            {
                if (_capDibOld != IntPtr.Zero) { Native.SelectObject(_capDc, _capDibOld); _capDibOld = IntPtr.Zero; }
                if (_capDib != IntPtr.Zero) { Native.DeleteObject(_capDib); _capDib = IntPtr.Zero; }
                Native.DeleteDC(_capDc);
                _capDc = IntPtr.Zero;
            }
            _capDibBits = IntPtr.Zero;
            _capDibW = 0; _capDibH = 0;
        }

        private bool EnsureCaptureDib(int cw, int ch)
        {
            if (_screenDc == IntPtr.Zero) _screenDc = Native.GetDC(IntPtr.Zero);
            if (_capDc != IntPtr.Zero && _capDibW == cw && _capDibH == ch) return true;
            ReleaseCaptureDib();
            if (_screenDc == IntPtr.Zero) return false;
            _capDc = Native.CreateCompatibleDC(_screenDc);
            if (_capDc == IntPtr.Zero) return false;
            var bi = new Native.BITMAPINFO();
            bi.bmiHeader.biSize = (uint)Marshal.SizeOf(typeof(Native.BITMAPINFOHEADER));
            bi.bmiHeader.biWidth = cw;
            bi.bmiHeader.biHeight = -ch; // top-down DIB matches our row order!
            bi.bmiHeader.biPlanes = 1;
            bi.bmiHeader.biBitCount = 32;
            bi.bmiHeader.biCompression = Native.BI_RGB;
            _capDib = Native.CreateDIBSection(_capDc, ref bi, Native.DIB_RGB_COLORS, out _capDibBits, IntPtr.Zero, 0);
            if (_capDib == IntPtr.Zero || _capDibBits == IntPtr.Zero)
            {
                ReleaseCaptureDib();
                return false;
            }
            _capDibOld = Native.SelectObject(_capDc, _capDib);
            _capDibW = cw; _capDibH = ch;
            return true;
        }

        private void ReleaseFrameDib()
        {
            if (_ulwDc != IntPtr.Zero)
            {
                if (_frameDibOld != IntPtr.Zero) { Native.SelectObject(_ulwDc, _frameDibOld); _frameDibOld = IntPtr.Zero; }
                if (_frameDib != IntPtr.Zero) { Native.DeleteObject(_frameDib); _frameDib = IntPtr.Zero; }
                Native.DeleteDC(_ulwDc);
                _ulwDc = IntPtr.Zero;
            }
            _frameDibBits = IntPtr.Zero;
            _frameDibW = 0; _frameDibH = 0;
        }

        private bool EnsureFrameDib(int w, int h)
        {
            if (_screenDc == IntPtr.Zero) _screenDc = Native.GetDC(IntPtr.Zero);
            if (_ulwDc != IntPtr.Zero && _frameDibW == w && _frameDibH == h) return true;
            ReleaseFrameDib();
            if (_screenDc == IntPtr.Zero) return false;
            _ulwDc = Native.CreateCompatibleDC(_screenDc);
            if (_ulwDc == IntPtr.Zero) return false;
            var bi = new Native.BITMAPINFO();
            bi.bmiHeader.biSize = (uint)Marshal.SizeOf(typeof(Native.BITMAPINFOHEADER));
            bi.bmiHeader.biWidth = w;
            bi.bmiHeader.biHeight = -h;
            bi.bmiHeader.biPlanes = 1;
            bi.bmiHeader.biBitCount = 32;
            bi.bmiHeader.biCompression = Native.BI_RGB;
            _frameDib = Native.CreateDIBSection(_ulwDc, ref bi, Native.DIB_RGB_COLORS, out _frameDibBits, IntPtr.Zero, 0);
            if (_frameDib == IntPtr.Zero || _frameDibBits == IntPtr.Zero)
            {
                ReleaseFrameDib();
                return false;
            }
            _frameDibOld = Native.SelectObject(_ulwDc, _frameDib);
            _frameDibW = w; _frameDibH = h;
            return true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ReleaseCaptureDib();
                ReleaseFrameDib();
                if (_screenDc != IntPtr.Zero) { Native.ReleaseDC(IntPtr.Zero, _screenDc); _screenDc = IntPtr.Zero; }
                if (_glassBmp != null) { _glassBmp.Dispose(); _glassBmp = null; }
                if (_overlayG != null) { _overlayG.Dispose(); _overlayG = null; }
                if (_overlayBmp != null) { _overlayBmp.Dispose(); _overlayBmp = null; }
                if (_shadowBmp != null) { _shadowBmp.Dispose(); _shadowBmp = null; }
                if (_frameG != null) { _frameG.Dispose(); _frameG = null; }
                if (_frameBmp != null) { _frameBmp.Dispose(); _frameBmp = null; }
            }
            base.Dispose(disposing);
        }

        // Returns true if backdrop pixels actually changed (skips redundant render on static desktop!)
        // Uses cached foreground _overlayBmp so live background frames skip ALL GDI+ text/icon/sparkline redraws!
        public bool RefreshRefractLive()
        {
            if (_refractBusy) return false;
            if (!IsHandleCreated || !Visible || _mgr.Config.Theme != "refract" || _mgr.Config.Borderless) return false;
            if (!_wdaActive) SyncCaptureAffinity();
            if (!_wdaActive) return false;
            if (_dragging || _resizing) return false; // mousemove handles live capture during drag/resize

            _refractBusy = true;
            try
            {
                bool prevLight = _bgIsLight;
                if (!CaptureRefractBackdrop(false)) return false;
                bool contrastFlipped = (_mgr.Config.AutoContrastText && prevLight != _bgIsLight);
                RenderLayered(contrastFlipped || _overlayDirty);
                return true;
            }
            finally { _refractBusy = false; }
        }

        private bool CaptureRefractBackdrop(bool force)
        {
            if (!IsHandleCreated || !Visible) return false;
            if (!_wdaActive) return false;
            var now = DateTime.UtcNow;
            if (!force && (now - _lastRefractCap).TotalMilliseconds < 12) return false;
            _lastRefractCap = now;

            try
            {
                int pad = Math.Max(10, Math.Min(32, 10 + _mgr.Config.GlassRefraction / 4));
                var vs = SystemInformation.VirtualScreen;
                int sx = Math.Max(vs.Left, Left - pad);
                int sy = Math.Max(vs.Top, Top - pad);
                int ex = Math.Min(vs.Right, Right + pad);
                int ey = Math.Min(vs.Bottom, Bottom + pad);
                int cw = ex - sx, ch = ey - sy;
                if (cw < 16 || ch < 16) return false;

                if (!EnsureCaptureDib(cw, ch)) return false;
                // Direct native GDI BitBlt into persistent top-down DIBSection (zero LockBits / Graphics wrapper!)
                if (!Native.BitBlt(_capDc, 0, 0, cw, ch, _screenDc, sx, sy, Native.SRCCOPY)) return false;

                int stride = cw * 4;
                int len = stride * ch;
                if (_refractBg == null || _refractBg.Length != len) _refractBg = new byte[len];
                Marshal.Copy(_capDibBits, _refractBg, 0, len);

                bool sizeChanged = (cw != _refractBgW || ch != _refractBgH);
                _refractBgW = cw;
                _refractBgH = ch;
                _refractPad = Math.Min(Left - sx, Top - sy);

                // Fast sparse fingerprint hash (64 points) — skip full blur/shader/ULW if background is static!
                long hash = 17;
                int stepX = Math.Max(4, cw / 8);
                int stepY = Math.Max(4, ch / 8);
                for (int y = stepY / 2; y < ch; y += stepY)
                {
                    int row = y * stride;
                    for (int x = stepX / 2; x < cw; x += stepX)
                    {
                        int idx = row + x * 4;
                        hash = hash * 31 + ((_refractBg[idx] << 16) | (_refractBg[idx + 1] << 8) | _refractBg[idx + 2]);
                    }
                }
                if (!force && !sizeChanged && hash == _lastBgHash)
                    return false;
                _lastBgHash = hash;

                // Compute real behind-panel center luminance FREE from this buffer (for AutoContrastText!)
                if (_mgr.Config.AutoContrastText)
                {
                    double sr = 0, sg = 0, sb = 0; int cnt = 0;
                    int lxStep = Math.Max(8, _refractBgW / 8);
                    int lyStep = Math.Max(8, _refractBgH / 8);
                    for (int y = lyStep; y < _refractBgH - lyStep; y += lyStep)
                    {
                        int row = y * stride;
                        for (int x = lxStep; x < _refractBgW - lxStep; x += lxStep)
                        {
                            int idx = row + x * 4;
                            sb += _refractBg[idx]; sg += _refractBg[idx + 1]; sr += _refractBg[idx + 2]; cnt++;
                        }
                    }
                    if (cnt > 0)
                    {
                        var avg = Color.FromArgb(255, (int)(sr / cnt), (int)(sg / cnt), (int)(sb / cnt));
                        _sampledBg = avg;
                        double lum = Gfx.RelativeLuminance(avg);
                        if (!_hasSampledBg) { _bgIsLight = lum > 0.48; _smoothBg = avg; _bgLightBlend = _bgIsLight ? 1f : 0f; _hasSampledBg = true; }
                        else if (lum > 0.52) _bgIsLight = true;
                        else if (lum < 0.42) _bgIsLight = false;
                        if (force) { _smoothBg = avg; _bgLightBlend = _bgIsLight ? 1f : 0f; }
                    }
                }
                return true;
            }
            catch { return false; }
        }

        private void EnsureRefractLut(int outW, int outH, RectangleF card, float rad, int refractAmt, int chromaAmt)
        {
            if (_lutW == outW && _lutH == outH && Math.Abs(_lutRad - rad) < 0.1f && _lutRefract == refractAmt && _lutChroma == chromaAmt && _lutFlags != null)
                return;

            _lutW = outW; _lutH = outH; _lutRad = rad; _lutRefract = refractAmt; _lutChroma = chromaAmt;
            int total = outW * outH;
            _lutFlags = new byte[total];
            _lutAlpha = new byte[total];
            _lutOx = new float[total];
            _lutOy = new float[total];
            _lutRdx = new float[total];
            _lutRdy = new float[total];
            _lutBdx = new float[total];
            _lutBdy = new float[total];
            _lutSpec = new byte[total];
            _lutEdgeDark = new byte[total];

            float cx = card.X + card.Width * 0.5f;
            float cy = card.Y + card.Height * 0.5f;
            float hw = card.Width * 0.5f;
            float hh = card.Height * 0.5f;
            float r = Math.Max(2f, Math.Min(rad, Math.Min(hw, hh)));
            float bezel = Math.Max(10f, Math.Min(Math.Min(hw, hh) * 0.65f, 18f + refractAmt * 0.36f));
            float refractStrength = refractAmt * 0.42f;
            float chromaSpread = chromaAmt * 0.09f;
            const float lx = -0.58f, ly = -0.81f;

            for (int y = 0; y < outH; y++)
            {
                float py = y + 0.5f - cy;
                float ay = Math.Abs(py) - (hh - r);
                int row = y * outW;
                for (int x = 0; x < outW; x++)
                {
                    float px = x + 0.5f - cx;
                    float ax = Math.Abs(px) - (hw - r);
                    float qx = ax > 0f ? ax : 0f;
                    float qy = ay > 0f ? ay : 0f;
                    float extLen = (float)Math.Sqrt(qx * qx + qy * qy);
                    float inner = Math.Min(Math.Max(ax, ay), 0f);
                    float sd = extLen + inner - r;
                    if (sd >= 1.0f) continue;

                    int idx = row + x;
                    float alphaF = sd <= -0.2f ? 1f : Math.Max(0f, Math.Min(1f, (1.0f - sd) / 1.2f));
                    _lutAlpha[idx] = (byte)(alphaF * 255f);
                    float distIn = -sd;

                    if (distIn >= bezel)
                    {
                        _lutFlags[idx] = 1; // Flat interior fast-path!
                        continue;
                    }

                    float nx = 0f, ny = 0f;
                    if (extLen > 0.001f) { nx = (px < 0f ? -qx : qx) / extLen; ny = (py < 0f ? -qy : qy) / extLen; }
                    else if (ax > ay) nx = px < 0f ? -1f : 1f;
                    else ny = py < 0f ? -1f : 1f;

                    float u = 1f - Math.Max(0f, distIn) / bezel;
                    float smooth = u * u * (3f - 2f * u);
                    float disp = -smooth * u * refractStrength;
                    _lutOx[idx] = nx * disp;
                    _lutOy[idx] = ny * disp;

                    float ndl = nx * lx + ny * ly;
                    float edgeBand = (float)Math.Exp(-Math.Max(0f, distIn) * 0.42f);
                    float spec = Math.Max(0f, ndl) * edgeBand * 0.72f + Math.Max(0f, -ndl) * edgeBand * 0.28f;
                    _lutSpec[idx] = (byte)Math.Min(255f, spec * 195f);

                    if (distIn >= 0f && distIn < 1.6f)
                        _lutEdgeDark[idx] = (byte)Math.Min(255f, (1f - distIn / 1.6f) * 62f);

                    if (chromaSpread > 0.01f && Math.Abs(disp) > 0.1f)
                    {
                        _lutFlags[idx] = 3;
                        _lutRdx[idx] = nx * disp * (1f - chromaSpread);
                        _lutRdy[idx] = ny * disp * (1f - chromaSpread);
                        _lutBdx[idx] = nx * disp * (1f + chromaSpread);
                        _lutBdy[idx] = ny * disp * (1f + chromaSpread);
                    }
                    else
                    {
                        _lutFlags[idx] = 2;
                    }
                }
            }
        }

        // Fast 2-pass sliding BoxBlur on reusable half-resolution buffers (~8x faster than full-res!)
        private byte[] BoxBlurHalf(byte[] src, int srcW, int srcH, int radius, out int hw, out int hh)
        {
            hw = Math.Max(4, srcW / 2);
            hh = Math.Max(4, srcH / 2);
            int halfLen = hw * hh * 4;
            if (_halfSrc == null || _halfSrc.Length != halfLen)
            {
                _halfSrc = new byte[halfLen];
                _halfTmp = new byte[halfLen];
                _halfDst = new byte[halfLen];
            }
            int srcStride = srcW * 4;
            int dstStride = hw * 4;

            // 2x2 downsample
            for (int y = 0; y < hh; y++)
            {
                int sy = y * 2;
                int sRow0 = sy * srcStride;
                int sRow1 = Math.Min(srcH - 1, sy + 1) * srcStride;
                int dRow = y * dstStride;
                for (int x = 0; x < hw; x++)
                {
                    int sx = x * 2;
                    int sx1 = Math.Min(srcW - 1, sx + 1);
                    int i00 = sRow0 + sx * 4, i10 = sRow0 + sx1 * 4;
                    int i01 = sRow1 + sx * 4, i11 = sRow1 + sx1 * 4;
                    int o = dRow + x * 4;
                    _halfSrc[o] = (byte)((src[i00] + src[i10] + src[i01] + src[i11]) >> 2);
                    _halfSrc[o + 1] = (byte)((src[i00 + 1] + src[i10 + 1] + src[i01 + 1] + src[i11 + 1]) >> 2);
                    _halfSrc[o + 2] = (byte)((src[i00 + 2] + src[i10 + 2] + src[i01 + 2] + src[i11 + 2]) >> 2);
                    _halfSrc[o + 3] = 255;
                }
            }

            int r = Math.Max(1, radius);
            int div = r * 2 + 1;
            int invDiv = (65536 + div / 2) / div; // fixed-point reciprocal (avoids integer division inside inner loop!)
            int passes = radius >= 3 ? 2 : 1;
            byte[] input = _halfSrc;
            for (int p = 0; p < passes; p++)
            {
                // Horizontal pass
                for (int y = 0; y < hh; y++)
                {
                    int row = y * dstStride;
                    int sumB = 0, sumG = 0, sumR = 0;
                    for (int k = -r; k <= r; k++)
                    {
                        int cx = k < 0 ? 0 : (k >= hw ? hw - 1 : k);
                        int idx = row + cx * 4;
                        sumB += input[idx]; sumG += input[idx + 1]; sumR += input[idx + 2];
                    }
                    int xEndFast = hw - r - 1;
                    for (int x = 0; x < hw; x++)
                    {
                        int o = row + x * 4;
                        _halfTmp[o] = (byte)((sumB * invDiv) >> 16);
                        _halfTmp[o + 1] = (byte)((sumG * invDiv) >> 16);
                        _halfTmp[o + 2] = (byte)((sumR * invDiv) >> 16);
                        int ax = (x >= r && x < xEndFast) ? (x + r + 1) : Math.Min(hw - 1, x + r + 1);
                        int sx = (x >= r && x < xEndFast) ? (x - r) : Math.Max(0, x - r);
                        int iAdd = row + ax * 4;
                        int iSub = row + sx * 4;
                        sumB += input[iAdd] - input[iSub];
                        sumG += input[iAdd + 1] - input[iSub + 1];
                        sumR += input[iAdd + 2] - input[iSub + 2];
                    }
                }
                // Vertical pass
                for (int x = 0; x < hw; x++)
                {
                    int col = x * 4;
                    int sumB = 0, sumG = 0, sumR = 0;
                    for (int k = -r; k <= r; k++)
                    {
                        int cy = k < 0 ? 0 : (k >= hh ? hh - 1 : k);
                        int idx = cy * dstStride + col;
                        sumB += _halfTmp[idx]; sumG += _halfTmp[idx + 1]; sumR += _halfTmp[idx + 2];
                    }
                    for (int y = 0; y < hh; y++)
                    {
                        int o = y * dstStride + col;
                        _halfDst[o] = (byte)((sumB * invDiv) >> 16);
                        _halfDst[o + 1] = (byte)((sumG * invDiv) >> 16);
                        _halfDst[o + 2] = (byte)((sumR * invDiv) >> 16);
                        int iAdd = Math.Min(hh - 1, y + r + 1) * dstStride + col;
                        int iSub = Math.Max(0, y - r) * dstStride + col;
                        sumB += _halfTmp[iAdd] - _halfTmp[iSub];
                        sumG += _halfTmp[iAdd + 1] - _halfTmp[iSub + 1];
                        sumR += _halfTmp[iAdd + 2] - _halfTmp[iSub + 2];
                    }
                }
                input = _halfDst;
            }
            return _halfDst;
        }

        private static void SampleBilinearFast(byte[] buf, int w, int h, float fx, float fy, out int r, out int g, out int b)
        {
            if (fx < 0f) fx = 0f; else if (fx > w - 1.001f) fx = w - 1.001f;
            if (fy < 0f) fy = 0f; else if (fy > h - 1.001f) fy = h - 1.001f;
            int x0 = (int)fx, y0 = (int)fy;
            int tx = (int)((fx - x0) * 256f);
            int ty = (int)((fy - y0) * 256f);
            int itx = 256 - tx, ity = 256 - ty;
            int stride = w * 4;
            int i00 = y0 * stride + x0 * 4;
            int i10 = i00 + 4;
            int i01 = i00 + stride;
            int i11 = i01 + 4;
            int w00 = itx * ity, w10 = tx * ity, w01 = itx * ty, w11 = tx * ty;
            b = (buf[i00] * w00 + buf[i10] * w10 + buf[i01] * w01 + buf[i11] * w11) >> 16;
            g = (buf[i00 + 1] * w00 + buf[i10 + 1] * w10 + buf[i01 + 1] * w01 + buf[i11 + 1] * w11) >> 16;
            r = (buf[i00 + 2] * w00 + buf[i10 + 2] * w10 + buf[i01 + 2] * w01 + buf[i11 + 2] * w11) >> 16;
        }

        private void RenderRefractCard(Graphics targetG, RectangleF card, float rad, AppConfig cfg, ThemeTokens th)
        {
            if (_refractBg == null || _refractBgW < 16 || _refractBgH < 16) return;

            int outW = Math.Max(1, Width), outH = Math.Max(1, Height);
            EnsureRefractLut(outW, outH, card, rad, cfg.GlassRefraction, cfg.GlassChroma);

            // Half-resolution fast blur when GlassBlur > 0; direct full-res crisp capture when GlassBlur == 0!
            byte[] src; int srcW, srcH; float scale;
            if (cfg.GlassBlur > 0)
            {
                int blurHalfR = Math.Max(1, (cfg.GlassBlur + 1) / 2);
                src = BoxBlurHalf(_refractBg, _refractBgW, _refractBgH, blurHalfR, out srcW, out srcH);
                scale = 0.5f;
            }
            else
            {
                src = _refractBg; srcW = _refractBgW; srcH = _refractBgH; scale = 1f;
            }

            int outLen = outW * outH * 4;
            if (_outBuf == null || _outBuf.Length != outLen)
            {
                _outBuf = new byte[outLen];
            }

            bool boostWhite = cfg.GlassBoostWhite;
            int veilA = (int)Math.Max(0, Math.Min(140, Math.Round(cfg.Opacity * 92)));
            int invVeilA = 256 - veilA;
            int veilR = (_bgIsLight && cfg.AutoContrastText) ? 248 : 12;
            int veilG = (_bgIsLight && cfg.AutoContrastText) ? 250 : 18;
            int veilB = (_bgIsLight && cfg.AutoContrastText) ? 255 : 32;
            int offX = Math.Max(0, Math.Min(_refractBgW - outW, _refractPad));
            int offY = Math.Max(0, Math.Min(_refractBgH - outH, _refractPad));
            int srcStride = srcW * 4;

            for (int y = 0; y < outH; y++)
            {
                int rowLut = y * outW;
                int rowOut = rowLut * 4;
                int srcRowBase = Math.Min(srcH - 1, (int)((y + offY) * scale)) * srcStride;
                float syBase = (y + offY) * scale;

                for (int x = 0; x < outW; x++)
                {
                    int li = rowLut + x;
                    byte flag = _lutFlags[li];
                    if (flag == 0) continue;

                    int rr, gg, bb;
                    if (flag == 1)
                    {
                        // Flat center ultra-fast integer path!
                        int sxI = Math.Min(srcW - 1, (int)((x + offX) * scale));
                        int si = srcRowBase + sxI * 4;
                        bb = src[si]; gg = src[si + 1]; rr = src[si + 2];
                    }
                    else
                    {
                        float sxBase = (x + offX) * scale;
                        if (flag == 3)
                        {
                            int dummy;
                            SampleBilinearFast(src, srcW, srcH, sxBase + _lutRdx[li] * scale, syBase + _lutRdy[li] * scale, out rr, out dummy, out dummy);
                            SampleBilinearFast(src, srcW, srcH, sxBase + _lutOx[li] * scale, syBase + _lutOy[li] * scale, out dummy, out gg, out dummy);
                            SampleBilinearFast(src, srcW, srcH, sxBase + _lutBdx[li] * scale, syBase + _lutBdy[li] * scale, out dummy, out dummy, out bb);
                        }
                        else
                        {
                            SampleBilinearFast(src, srcW, srcH, sxBase + _lutOx[li] * scale, syBase + _lutOy[li] * scale, out rr, out gg, out bb);
                        }
                    }

                    if (boostWhite)
                    {
                        rr = (rr * 286 >> 8) + 16;
                        gg = (gg * 286 >> 8) + 16;
                        bb = (bb * 288 >> 8) + 18;
                    }

                    rr = (rr * invVeilA + veilR * veilA) >> 8;
                    gg = (gg * invVeilA + veilG * veilA) >> 8;
                    bb = (bb * invVeilA + veilB * veilA) >> 8;

                    if (flag != 1)
                    {
                        int spAdd = _lutSpec[li];
                        if (spAdd > 0) { rr += spAdd; gg += spAdd; bb += spAdd; }
                        int ed = _lutEdgeDark[li];
                        if (ed > 0)
                        {
                            int keep = 256 - ed;
                            rr = (rr * keep) >> 8;
                            gg = (gg * keep) >> 8;
                            bb = (bb * keep) >> 8;
                        }
                    }

                    if (rr > 255) rr = 255; else if (rr < 0) rr = 0;
                    if (gg > 255) gg = 255; else if (gg < 0) gg = 0;
                    if (bb > 255) bb = 255; else if (bb < 0) bb = 0;

                    int a = _lutAlpha[li];
                    int o = rowOut + x * 4;
                    if (a == 255)
                    {
                        _outBuf[o] = (byte)bb;
                        _outBuf[o + 1] = (byte)gg;
                        _outBuf[o + 2] = (byte)rr;
                        _outBuf[o + 3] = 255;
                    }
                    else
                    {
                        _outBuf[o] = (byte)((bb * a) / 255);
                        _outBuf[o + 1] = (byte)((gg * a) / 255);
                        _outBuf[o + 2] = (byte)((rr * a) / 255);
                        _outBuf[o + 3] = (byte)a;
                    }
                }
            }

            if (_glassBmp == null || _glassBmp.Width != outW || _glassBmp.Height != outH)
            {
                if (_glassBmp != null) _glassBmp.Dispose();
                _glassBmp = new Bitmap(outW, outH, PixelFormat.Format32bppPArgb);
            }
            var outBd = _glassBmp.LockBits(new Rectangle(0, 0, outW, outH), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            Marshal.Copy(_outBuf, 0, outBd.Scan0, outLen);
            _glassBmp.UnlockBits(outBd);
            targetG.DrawImageUnscaled(_glassBmp, 0, 0);
        }

        private RectangleF CardRect
        {
            get { return new RectangleF(ShadowMargin, ShadowMargin - 1, Width - ShadowMargin * 2, Height - ShadowMargin * 2); }
        }

        private RectangleF HeaderBtnRect(int idx)
        {
            var c = CardRect;
            float sz = 20f;
            float y = _mgr.Config.LayoutMode == "horizontal" ? c.Y + 4f : c.Y + 6f;
            float rightEdge = c.Right - 9f;
            float x = rightEdge - (2 - idx) * (sz + 3f) - sz;
            return new RectangleF(x, y, sz, sz);
        }

        private RectangleF GripRect
        {
            get
            {
                var c = CardRect;
                return new RectangleF(c.Right - GripHit, c.Bottom - GripHit, GripHit, GripHit);
            }
        }

        public void RecalcLayoutSize(bool clampToScreen)
        {
            var cfg = _mgr.Config;
            int count = Math.Max(1, cfg.Metrics.Count);
            float userFs = Math.Max(0.85f, Math.Min(1.50f, cfg.FontScale / 100f));
            float fontW = Math.Max(1.0f, 1.0f + (userFs - 1.0f) * 0.55f);
            float fontH = Math.Max(1.0f, 1.0f + (userFs - 1.0f) * 0.30f);
            var wa = Screen.FromPoint(new Point(cfg.PanelX, cfg.PanelY)).WorkingArea;
            int w, h, minH;

            if (cfg.LayoutMode == "grid")
            {
                int cols = count == 1 ? 1 : 2;
                int rows = (count + cols - 1) / cols;
                int minCellW = cols == 1 ? 236 : (int)Math.Round(216 * fontW);
                int minW = Math.Min(wa.Width - 24, cols * minCellW);
                int autoW = Math.Min(wa.Width - 24, cols == 1 ? (int)Math.Round(280 * fontW) : (int)Math.Round(468 * fontW));
                int cellH = (int)Math.Round((cfg.CompactMode ? 62 : 102) * fontH);
                int autoH = 36 + rows * cellH + 4 + ShadowMargin * 2;
                minH = 36 + rows * (cfg.CompactMode ? 52 : 82) + ShadowMargin * 2;
                w = cfg.PanelWidth >= minW ? Math.Min(920, cfg.PanelWidth) : autoW;
                h = cfg.PanelHeight > 0 ? Math.Max(minH, Math.Min(960, cfg.PanelHeight)) : autoH;
            }
            else if (cfg.LayoutMode == "horizontal")
            {
                int minCellW = (int)Math.Round((cfg.CompactMode ? 176 : 196) * fontW);
                int autoCellW = (int)Math.Round((cfg.CompactMode ? 198 : 228) * fontW);
                int maxScreenW = Math.Max(280, wa.Width - 24);
                int minW = Math.Min(maxScreenW, count * minCellW + 16);
                int desiredW = Math.Min(maxScreenW, count * autoCellW + 16);
                w = cfg.PanelWidth >= minW ? Math.Min(maxScreenW, cfg.PanelWidth) : desiredW;
                int autoH = (int)Math.Round((cfg.CompactMode ? 66 : 108) * fontH) + ShadowMargin * 2;
                minH = (cfg.CompactMode ? 56 : 88) + ShadowMargin * 2;
                int maxH = cfg.CompactMode ? 132 : 210;
                h = cfg.PanelHeight > 0 ? Math.Max(minH, Math.Min(maxH, cfg.PanelHeight)) : autoH;
            }
            else // vertical
            {
                int rowH = cfg.CompactMode ? 58 : 94;
                int autoH = 36 + count * rowH + 6 + ShadowMargin * 2;
                minH = 36 + count * (cfg.CompactMode ? 46 : 70) + ShadowMargin * 2;
                w = Math.Max(228, Math.Min(600, cfg.PanelWidth > 0 ? cfg.PanelWidth : 292));
                h = cfg.PanelHeight > 0 ? Math.Max(minH, Math.Min(1000, cfg.PanelHeight)) : autoH;
            }

            Size = new Size(w, h);

            if (clampToScreen)
            {
                int nx = Math.Max(wa.Left + 4, Math.Min(wa.Right - w - 4, cfg.PanelX));
                int ny = Math.Max(wa.Top + 4, Math.Min(wa.Bottom - h - 4, cfg.PanelY));
                cfg.PanelX = nx;
                cfg.PanelY = ny;
                Location = new Point(nx, ny);
            }
            _dirty = true;
        }

        public void ApplySnap(TelemetrySnapshot snap)
        {
            _snap = snap;
            if (_mgr.Config.Theme == "refract") CaptureRefractBackdrop(false);
            else if (_mgr.Config.AutoContrastText) SampleBackdropColor(false);
            SyncTargets(snap, Native.PrefersReducedMotion());
            _dirty = true;
            if (Native.PrefersReducedMotion())
                RenderLayered();
        }

        public void RenderLivePreview(bool allowRecapture)
        {
            if (!IsHandleCreated || !Visible) return;
            if (_mgr.Config.Theme == "refract" && (allowRecapture || _refractBg == null || _refractBgW < 16))
            {
                CaptureRefractBackdrop(allowRecapture);
            }
            _dirty = false;
            RenderLayered();
        }

        public void ApplyVisualSettings(bool relayout)
        {
            ApplyVisualSettings(relayout, false);
        }

        public void ApplyVisualSettings(bool relayout, bool resampleBackdrop)
        {
            TopMost = _mgr.Config.TopMost;
            SyncCaptureAffinity();
            if (IsHandleCreated)
            {
                int ex = Native.GetWindowLong(Handle, -20);
                bool hasTrans = (ex & Native.WS_EX_TRANSPARENT) != 0;
                if (hasTrans != _mgr.Config.ClickThrough)
                {
                    if (_mgr.Config.ClickThrough) ex |= Native.WS_EX_TRANSPARENT;
                    else ex &= ~Native.WS_EX_TRANSPARENT;
                    Native.SetWindowLong(Handle, -20, ex);
                }
            }
            if (relayout) RecalcLayoutSize(true);
            if (_mgr.Config.Theme == "refract") CaptureRefractBackdrop(true);
            else if (_mgr.Config.AutoContrastText && (resampleBackdrop || !_hasSampledBg))
                SampleBackdropColor(true);
            _dirty = true;
            RenderLayered();
        }

        public void RefreshContextMenu(ContextMenuStrip newMenu)
        {
            var old = ContextMenuStrip;
            ContextMenuStrip = newMenu;
            if (old != null && old != newMenu && !old.Visible)
                old.Dispose();
        }

        private void SampleBackdropColor(bool immediate)
        {
            if (!IsHandleCreated || !Visible) return;
            var now = DateTime.UtcNow;
            if (!immediate && (now - _lastBgSample).TotalMilliseconds < 300) return;
            _lastBgSample = now;

            try
            {
                var sc = Screen.FromHandle(Handle).Bounds;
                var samples = new List<Color>(24);
                int pad = 5;

                // Only 4 single-strip reads (instead of 24 separate DWM GPU stalls!)
                int topY = Math.Max(sc.Top, Top - pad);
                int botY = Math.Min(sc.Bottom - 1, Bottom + pad);
                int leftX = Math.Max(sc.Left, Left - pad);
                int rightX = Math.Min(sc.Right - 1, Right + pad);
                int spanX1 = Math.Max(sc.Left, Left), spanX2 = Math.Min(sc.Right, Right);
                int spanY1 = Math.Max(sc.Top, Top), spanY2 = Math.Min(sc.Bottom, Bottom);
                int w = spanX2 - spanX1;
                int h = spanY2 - spanY1;

                if (w >= 4)
                {
                    using (var hBmp = new Bitmap(w, 1, PixelFormat.Format32bppArgb))
                    using (var g = Graphics.FromImage(hBmp))
                    {
                        g.CopyFromScreen(spanX1, topY, 0, 0, new Size(w, 1));
                        for (int i = 0; i < 6; i++) samples.Add(hBmp.GetPixel(Math.Min(w - 1, (int)(w * (i + 0.5) / 6.0)), 0));
                        g.CopyFromScreen(spanX1, botY, 0, 0, new Size(w, 1));
                        for (int i = 0; i < 6; i++) samples.Add(hBmp.GetPixel(Math.Min(w - 1, (int)(w * (i + 0.5) / 6.0)), 0));
                    }
                }
                if (h >= 4)
                {
                    using (var vBmp = new Bitmap(1, h, PixelFormat.Format32bppArgb))
                    using (var g = Graphics.FromImage(vBmp))
                    {
                        g.CopyFromScreen(leftX, spanY1, 0, 0, new Size(1, h));
                        for (int i = 0; i < 6; i++) samples.Add(vBmp.GetPixel(0, Math.Min(h - 1, (int)(h * (i + 0.5) / 6.0))));
                        g.CopyFromScreen(rightX, spanY1, 0, 0, new Size(1, h));
                        for (int i = 0; i < 6; i++) samples.Add(vBmp.GetPixel(0, Math.Min(h - 1, (int)(h * (i + 0.5) / 6.0))));
                    }
                }

                if (samples.Count == 0) return;

                // Trimmed mean (drop brightest & darkest 20% outliers so stray thin borders don't hijack polarity)
                samples.Sort((a, b) => Gfx.RelativeLuminance(a).CompareTo(Gfx.RelativeLuminance(b)));
                int trim = Math.Max(0, samples.Count / 5);
                int start = trim, end = Math.Max(start + 1, samples.Count - trim);
                double sr = 0, sg = 0, sb = 0;
                int cnt = 0;
                for (int i = start; i < end; i++)
                {
                    sr += samples[i].R; sg += samples[i].G; sb += samples[i].B; cnt++;
                }
                var avg = Color.FromArgb(255, (int)Math.Round(sr / cnt), (int)Math.Round(sg / cnt), (int)Math.Round(sb / cnt));
                _sampledBg = avg;

                // Hysteresis avoids flicker on borderline mid-gray backgrounds
                double lum = Gfx.RelativeLuminance(avg);
                if (!_hasSampledBg) _bgIsLight = lum > 0.48;
                else if (lum > 0.52) _bgIsLight = true;
                else if (lum < 0.42) _bgIsLight = false;

                if (immediate || !_hasSampledBg || Native.PrefersReducedMotion())
                {
                    _smoothBg = avg;
                    _bgLightBlend = _bgIsLight ? 1f : 0f;
                    _hasSampledBg = true;
                }
                _dirty = true;
                _mgr.KickAnimation();
            }
            catch { }
        }

        private ThemeTokens ResolveTheme(ThemeTokens baseTh, AppConfig cfg)
        {
            if (!cfg.AutoContrastText || !_hasSampledBg)
            {
                Gfx.ShadowBaseColor = (baseTh.Id == "liquid27") ? Color.White : Color.Black;
                return baseTh;
            }

            var t = baseTh;
            float lightT = _bgLightBlend;
            // Preserve each theme's subtle hue identity even in bright adaptive frost mode
            Color lightSurface = Gfx.Lerp(Color.FromArgb(242, 246, 250), baseTh.Accent, 0.14f);
            Color lightSurfaceEnd = Gfx.Lerp(Color.FromArgb(228, 234, 242), baseTh.Accent2, 0.16f);
            Color darkInk = Color.FromArgb(15, 23, 42);
            Color darkInkSub = Color.FromArgb(51, 65, 85);
            Color lightInk = Color.FromArgb(248, 250, 252);
            Color lightInkSub = Color.FromArgb(203, 213, 225);

            // Effective card background color: borderless uses raw sampled backdrop; card mode adapts frost polarity
            Color effCardBg = cfg.Borderless ? _smoothBg : Gfx.Lerp(baseTh.CardBg, lightSurface, lightT);
            Color effCardEnd = cfg.Borderless ? _smoothBg : Gfx.Lerp(baseTh.CardBgEnd, lightSurfaceEnd, lightT);

            if (!cfg.Borderless)
            {
                t.CardBg = effCardBg;
                t.CardBgEnd = effCardEnd;
                t.Border = Gfx.Lerp(baseTh.Border, Color.FromArgb(95, 15, 23, 42), lightT);
                t.InnerHighlight = Gfx.Lerp(baseTh.InnerHighlight, Color.FromArgb(120, 255, 255, 255), lightT);
                t.Divider = Gfx.Lerp(baseTh.Divider, Color.FromArgb(34, 15, 23, 42), lightT);
                t.Track = Gfx.Lerp(baseTh.Track, Color.FromArgb(46, 15, 23, 42), lightT);
                t.GridLine = Gfx.Lerp(baseTh.GridLine, Color.FromArgb(38, 15, 23, 42), lightT);
                t.Shadow = Gfx.Lerp(baseTh.Shadow, Color.FromArgb(44, 15, 23, 42), lightT);
            }
            else
            {
                t.Track = Gfx.Lerp(baseTh.Track, Color.FromArgb(62, 15, 23, 42), lightT);
                t.GridLine = Gfx.Lerp(baseTh.GridLine, Color.FromArgb(48, 15, 23, 42), lightT);
                t.Divider = Gfx.Lerp(baseTh.Divider, Color.FromArgb(44, 15, 23, 42), lightT);
            }

            if (cfg.ContrastMode == "invert")
            {
                // Opposite/complementary hue derived from sampled backdrop, pushed up to WCAG AAA (7:1) readability
                Color oppPrimary = Gfx.InvertWithContrast(_smoothBg, lightInk, darkInk);
                Color oppSub = Gfx.Lerp(oppPrimary, _bgIsLight ? darkInkSub : lightInkSub, 0.35f);
                if (Gfx.ContrastRatio(oppSub, effCardBg) < 4.6)
                    oppSub = _bgIsLight ? darkInkSub : lightInkSub;
                t.TextPrimary = oppPrimary;
                t.TextSecondary = oppSub;
                if (_bgIsLight)
                {
                    // Darken each theme's own accent hue for crisp contrast on bright glass
                    t.Accent = Gfx.Lerp(baseTh.Accent, darkInk, 0.42f);
                    t.Accent2 = Gfx.Lerp(baseTh.Accent2, darkInk, 0.50f);
                    t.Ok = Color.FromArgb(4, 120, 87);
                    t.Warn = Color.FromArgb(146, 64, 14);
                    t.Danger = Color.FromArgb(159, 18, 57);
                }
            }
            else // "bw" readability-first high-contrast polarity (default)
            {
                t.TextPrimary = Gfx.Lerp(lightInk, darkInk, lightT);
                t.TextSecondary = Gfx.Lerp(lightInkSub, darkInkSub, lightT);
                if (_bgIsLight)
                {
                    t.Accent = Gfx.Lerp(baseTh.Accent, darkInk, 0.44f);
                    t.Accent2 = Gfx.Lerp(baseTh.Accent2, darkInk, 0.52f);
                    t.Ok = Color.FromArgb(4, 120, 87);
                    t.Warn = Color.FromArgb(146, 64, 14);
                    t.Danger = Color.FromArgb(159, 18, 57);
                }
            }

            // Flip subtle text shadow polarity (soft white halo behind dark ink, dark shadow behind light text)
            Gfx.ShadowBaseColor = _bgIsLight ? Color.White : Color.Black;
            return t;
        }

        private MetricAnimState GetAnim(string metric)
        {
            MetricAnimState st;
            if (!_anims.TryGetValue(metric, out st))
            {
                st = new MetricAnimState();
                _anims[metric] = st;
            }
            return st;
        }

        private void SyncTargets(TelemetrySnapshot snap, bool immediate)
        {
            if (snap == null) return;
            foreach (var metric in _mgr.Config.Metrics)
            {
                var st = GetAnim(metric);
                float val = 0f, pct = 0f;
                List<float> hist = null;
                switch (metric)
                {
                    case "cpu": val = snap.CpuUsage; pct = snap.CpuUsage; hist = snap.CpuHist; break;
                    case "ram": val = snap.RamPercent; pct = snap.RamPercent; hist = snap.RamHist; break;
                    case "gpu_temp": val = snap.GpuTemp; pct = Math.Min(100f, snap.GpuTemp / 95f * 100f); hist = snap.GpuTempHist; break;
                    case "gpu_usage": val = snap.GpuUsage; pct = snap.GpuUsage; hist = snap.GpuUsageHist; break;
                    case "gpu_power": val = snap.GpuPowerW; pct = Math.Min(100f, snap.GpuPowerW / 140f * 100f); hist = snap.GpuPowerHist; break;
                    case "vram":
                        pct = snap.VramTotalMB > 0 ? snap.VramUsedMB * 100f / snap.VramTotalMB : 0f;
                        val = pct; break;
                    case "disk":
                        pct = snap.DiskTotalGB > 0 ? (snap.DiskTotalGB - snap.DiskFreeGB) * 100f / snap.DiskTotalGB : 0f;
                        val = snap.DiskFreeGB; break;
                    case "battery": val = snap.BatteryPercent; pct = snap.BatteryPercent; break;
                    case "net":
                        float peak = GetNetScaleMax(snap);
                        pct = peak > 0 ? (float)Math.Min(100.0, (snap.NetDownKBps + snap.NetUpKBps) / peak * 100.0) : 0f;
                        val = (float)snap.NetDownKBps; break;
                    case "fps":
                        float hzMax = Math.Max(60f, snap.DisplayRefreshHz);
                        if (snap.FpsHist != null && snap.FpsHist.Count > 0) hzMax = Math.Max(hzMax, snap.FpsHist.Max());
                        pct = snap.Fps > 0 ? Math.Min(100f, snap.Fps / hzMax * 100f) : 0f;
                        val = snap.Fps; break;
                    case "clock":
                        pct = DateTime.Now.Second * 100f / 60f;
                        val = DateTime.Now.Second; break;
                }
                st.TargetPct = Math.Max(0f, Math.Min(100f, pct));
                st.TargetVal = val;

                if (hist != null && hist.Count > 0)
                {
                    float m = hist.Max();
                    if (metric == "gpu_temp") st.PeakPct = Math.Min(100f, m / 95f * 100f);
                    else if (metric == "gpu_power") st.PeakPct = Math.Min(100f, m / 140f * 100f);
                    else if (metric == "fps") st.PeakPct = Math.Min(100f, m / Math.Max(60f, snap.DisplayRefreshHz) * 100f);
                    else st.PeakPct = Math.Min(100f, m);
                }
                else
                {
                    st.PeakPct = Math.Max(st.PeakPct, st.TargetPct);
                }

                if (immediate || !st.Init)
                {
                    st.DisplayPct = st.TargetPct;
                    st.DisplayVal = st.TargetVal;
                    st.Init = true;
                }
            }
        }

        private static float GetNetScaleMax(TelemetrySnapshot snap)
        {
            float m = 128f;
            if (snap == null) return m;
            if (snap.NetDownHist != null && snap.NetDownHist.Count > 0) m = Math.Max(m, snap.NetDownHist.Max());
            if (snap.NetUpHist != null && snap.NetUpHist.Count > 0) m = Math.Max(m, snap.NetUpHist.Max());
            return m * 1.15f;
        }

        public bool StepAnimation(float dt)
        {
            if (!IsHandleCreated || !Visible) return false;
            bool reduced = Native.PrefersReducedMotion();
            bool animating = false;
            float targetHover = _hover ? 1f : 0f;

            if (reduced)
            {
                if (Math.Abs(_hoverAnim - targetHover) > 0.001f) { _hoverAnim = targetHover; _dirty = true; }
                if (_lensPresence > 0.001f) { _lensPresence = 0f; _lightVx = 0f; _lightVy = 0f; _dirty = true; }
                if (_hoverCellFade > 0.001f) { _hoverCellFade = 0f; _dirty = true; }
                float tl = _bgIsLight ? 1f : 0f;
                if (Math.Abs(_bgLightBlend - tl) > 0.001f) { _bgLightBlend = tl; _dirty = true; }
                _smoothBg = _sampledBg;
                foreach (var kv in _anims)
                {
                    if (Math.Abs(kv.Value.DisplayPct - kv.Value.TargetPct) > 0.01f) { kv.Value.DisplayPct = kv.Value.TargetPct; _dirty = true; }
                    if (Math.Abs(kv.Value.DisplayVal - kv.Value.TargetVal) > 0.01f) { kv.Value.DisplayVal = kv.Value.TargetVal; _dirty = true; }
                }
            }
            else
            {
                float hRate = _hover ? 12f : 9f;
                if (Math.Abs(_hoverAnim - targetHover) > 0.01f)
                {
                    _hoverAnim += (targetHover - _hoverAnim) * Math.Min(1f, dt * hRate);
                    _dirty = true; animating = true;
                }
                else _hoverAnim = targetHover;

                if (_mgr.Config.AutoContrastText && _hasSampledBg)
                {
                    float targetLight = _bgIsLight ? 1f : 0f;
                    if (Math.Abs(_bgLightBlend - targetLight) > 0.01f)
                    {
                        _bgLightBlend += (targetLight - _bgLightBlend) * Math.Min(1f, dt * 8f);
                        _dirty = true; animating = true;
                    }
                    else _bgLightBlend = targetLight;

                    if (Math.Abs(_smoothBg.R - _sampledBg.R) > 1 || Math.Abs(_smoothBg.G - _sampledBg.G) > 1 || Math.Abs(_smoothBg.B - _sampledBg.B) > 1)
                    {
                        _smoothBg = Gfx.Lerp(_smoothBg, _sampledBg, Math.Min(1f, dt * 8f));
                        _dirty = true; animating = true;
                    }
                    else _smoothBg = _sampledBg;
                }

                // Spring-damped pointer light & lens tracking across ALL themes (inspired by GlassExplorer spring physics: duration ~0.3, bounce ~0.12)
                float wantLens = (_mgr.Config.PointerEffect && _hover && !_mgr.Config.Borderless) ? 1f : 0f;
                float lensRate = wantLens > _lensPresence ? 13f : 6.5f;
                if (Math.Abs(_lensPresence - wantLens) > 0.008f)
                {
                    _lensPresence += (wantLens - _lensPresence) * Math.Min(1f, dt * lensRate);
                    _dirty = true; animating = true;
                }
                else _lensPresence = wantLens;

                if (_mgr.Config.PointerEffect && (_lensPresence > 0.008f || _hover))
                {
                    const float omega = 19.5f; // snappy ~0.3s settle
                    const float zeta = 0.78f;  // subtle organic bounce (~12% feel)
                    float dx = _targetLightX - _lightX;
                    float dy = _targetLightY - _lightY;
                    float ax = omega * omega * dx - 2f * zeta * omega * _lightVx;
                    float ay = omega * omega * dy - 2f * zeta * omega * _lightVy;
                    float sdt = Math.Min(0.033f, dt);
                    _lightVx += ax * sdt;
                    _lightVy += ay * sdt;
                    _lightX += _lightVx * sdt;
                    _lightY += _lightVy * sdt;
                    if (_lightX < 0f) { _lightX = 0f; _lightVx = 0f; } else if (_lightX > 1f) { _lightX = 1f; _lightVx = 0f; }
                    if (_lightY < 0f) { _lightY = 0f; _lightVy = 0f; } else if (_lightY > 1f) { _lightY = 1f; _lightVy = 0f; }

                    if (Math.Abs(dx) > 0.002f || Math.Abs(dy) > 0.002f || Math.Abs(_lightVx) > 0.015f || Math.Abs(_lightVy) > 0.015f)
                    {
                        _dirty = true;
                        animating = true;
                    }
                    else
                    {
                        _lightX = _targetLightX; _lightY = _targetLightY;
                        _lightVx = 0f; _lightVy = 0f;
                    }
                }
                else if (Math.Abs(_lightX - _targetLightX) > 0.004f || Math.Abs(_lightY - _targetLightY) > 0.004f)
                {
                    _lightX = _targetLightX; _lightY = _targetLightY;
                    _lightVx = 0f; _lightVy = 0f;
                }

                float wantCellFade = (_mgr.Config.PointerEffect && _hover && _hoverCellIndex >= 0 && !_dragging && !_resizing) ? 1f : 0f;
                if (wantCellFade > 0f) _lastDrawnHoverCell = _hoverCellIndex;
                if (Math.Abs(_hoverCellFade - wantCellFade) > 0.01f)
                {
                    _hoverCellFade += (wantCellFade - _hoverCellFade) * Math.Min(1f, dt * 12f);
                    _dirty = true; animating = true;
                }
                else
                {
                    _hoverCellFade = wantCellFade;
                    if (wantCellFade == 0f) _lastDrawnHoverCell = -1;
                }

                float vRate = 7.5f;
                foreach (var kv in _anims)
                {
                    var st = kv.Value;
                    if (Math.Abs(st.DisplayPct - st.TargetPct) > 0.08f)
                    {
                        st.DisplayPct += (st.TargetPct - st.DisplayPct) * Math.Min(1f, dt * vRate);
                        _dirty = true; animating = true;
                    }
                    else st.DisplayPct = st.TargetPct;

                    if (Math.Abs(st.DisplayVal - st.TargetVal) > 0.08f)
                    {
                        st.DisplayVal += (st.TargetVal - st.DisplayVal) * Math.Min(1f, dt * vRate);
                        _dirty = true; animating = true;
                    }
                    else st.DisplayVal = st.TargetVal;
                }
            }

            if (_dirty) { _dirty = false; RenderLayered(); }
            return animating;
        }

        // ---- Interaction ----
        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hover = true;
            if (_mgr.Config.PointerEffect && Width > 0 && Height > 0)
            {
                var pt = PointToClient(Cursor.Position);
                var c = CardRect;
                float nx = c.Width > 0 ? Math.Max(0.02f, Math.Min(0.98f, (pt.X - c.X) / c.Width)) : 0.5f;
                float ny = c.Height > 0 ? Math.Max(0.02f, Math.Min(0.98f, (pt.Y - c.Y) / c.Height)) : 0.5f;
                if (_lensPresence < 0.05f) { _lightX = nx; _lightY = ny; _lightVx = 0f; _lightVy = 0f; }
                _targetLightX = nx; _targetLightY = ny;
                _hoverCellIndex = HitMetricCell(pt);
            }
            _dirty = true;
            _mgr.KickAnimation();
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false; _hoverBtn = -1; _hoverGrip = false; _hoverCellIndex = -1;
            _targetLightX = 0.28f; _targetLightY = 0.12f;
            Cursor = Cursors.Default;
            _dirty = true;
            _mgr.KickAnimation();
        }

        private RectangleF GetMetricCellRect(int index)
        {
            var cfg = _mgr.Config;
            var card = CardRect;
            int count = cfg.Metrics.Count;
            if (count == 0 || index < 0 || index >= count) return RectangleF.Empty;
            float contentTop = cfg.LayoutMode == "horizontal" ? card.Y : card.Y + 36f;
            if (cfg.LayoutMode == "grid")
            {
                int cols = count == 1 ? 1 : 2;
                int rows = (count + cols - 1) / cols;
                float cw = card.Width / cols;
                float ch = (card.Bottom - contentTop) / rows;
                int col = index % cols, row = index / cols;
                return new RectangleF(card.X + col * cw, contentTop + row * ch, cw, ch);
            }
            if (cfg.LayoutMode == "horizontal")
            {
                float cw = card.Width / count;
                return new RectangleF(card.X + index * cw, card.Y, cw, card.Height);
            }
            float rh = (card.Bottom - contentTop - 4f) / count;
            return new RectangleF(card.X, contentTop + index * rh, card.Width, rh);
        }

        private int HitMetricCell(Point p)
        {
            var cfg = _mgr.Config;
            int count = cfg.Metrics.Count;
            for (int i = 0; i < count; i++)
                if (GetMetricCellRect(i).Contains(p)) return i;
            return -1;
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); _focused = true; RenderLayered(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); _focused = false; RenderLayered(); }

        private int HitHeaderButton(Point p)
        {
            if (!_hover) return -1;
            for (int i = 0; i < 3; i++)
                if (HeaderBtnRect(i).Contains(p)) return i;
            return -1;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Focus();

            int btn = HitHeaderButton(e.Location);
            if (btn >= 0)
            {
                if (btn == 0) _mgr.CycleLayoutMode();
                else if (btn == 1) _mgr.OpenSettings();
                else if (btn == 2) { _mgr.Config.LockAll = !_mgr.Config.LockAll; _mgr.RefreshAllVisuals(false); }
                return;
            }
            if (_mgr.Config.LockAll) return;

            if (GripRect.Contains(e.Location))
            {
                if (e.Clicks == 2)
                {
                    // Double-click corner grip resets height to auto-fit!
                    _mgr.Config.PanelHeight = 0;
                    RecalcLayoutSize(false);
                    if (_mgr.Config.Theme == "refract") CaptureRefractBackdrop(true);
                    RenderLayered();
                    _mgr.SaveConfig();
                    return;
                }
                _resizing = true;
                _dragStartMouse = Cursor.Position;
                _resizeStartSize = Size;
                Capture = true;
            }
            else
            {
                _dragCandidate = true;
                _dragStartMouse = Cursor.Position;
                _dragStartForm = Location;
                Capture = true;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_resizing)
            {
                var cur = Cursor.Position;
                int count = Math.Max(1, _mgr.Config.Metrics.Count);
                float userFsR = Math.Max(0.85f, Math.Min(1.50f, _mgr.Config.FontScale / 100f));
                float fontWR = Math.Max(1.0f, 1.0f + (userFsR - 1.0f) * 0.55f);
                int minW = _mgr.Config.LayoutMode == "grid"
                    ? ((count == 1 ? 1 : 2) * (int)Math.Round(216 * fontWR))
                    : (_mgr.Config.LayoutMode == "horizontal"
                        ? (count * (int)Math.Round((_mgr.Config.CompactMode ? 176 : 196) * fontWR) + 16)
                        : 212);
                var waR = Screen.FromPoint(cur).WorkingArea;
                minW = Math.Min(waR.Width - 24, minW);
                int maxW = _mgr.Config.LayoutMode == "grid" ? 920 : (_mgr.Config.LayoutMode == "horizontal" ? (waR.Width - 24) : 560);
                int rows = _mgr.Config.LayoutMode == "grid" ? (count + (count == 1 ? 1 : 2) - 1) / (count == 1 ? 1 : 2) : count;
                int minH = _mgr.Config.LayoutMode == "horizontal"
                    ? ((_mgr.Config.CompactMode ? 56 : 88) + ShadowMargin * 2)
                    : (36 + rows * (_mgr.Config.CompactMode ? 50 : 78) + ShadowMargin * 2);
                int maxH = _mgr.Config.LayoutMode == "horizontal" ? (_mgr.Config.CompactMode ? 132 : 210) : 960;
                int nw = Math.Max(minW, Math.Min(maxW, _resizeStartSize.Width + (cur.X - _dragStartMouse.X)));
                int nh = Math.Max(minH, Math.Min(maxH, _resizeStartSize.Height + (cur.Y - _dragStartMouse.Y)));
                if (nw != Width || nh != Height)
                {
                    _mgr.Config.PanelWidth = nw;
                    _mgr.Config.PanelHeight = nh;
                    RecalcLayoutSize(false);
                    if (_mgr.Config.Theme == "refract") CaptureRefractBackdrop(true);
                    RenderLayered();
                }
                return;
            }

            if (_dragCandidate && !_dragging)
            {
                var cur = Cursor.Position;
                if (Math.Abs(cur.X - _dragStartMouse.X) >= DragThreshold || Math.Abs(cur.Y - _dragStartMouse.Y) >= DragThreshold)
                    _dragging = true;
            }

            if (_dragging)
            {
                var cur = Cursor.Position;
                int nx = _dragStartForm.X + (cur.X - _dragStartMouse.X);
                int ny = _dragStartForm.Y + (cur.Y - _dragStartMouse.Y);
                var wa = Screen.FromPoint(cur).WorkingArea;
                bool sx = false, sy = false;
                if (Math.Abs(nx - wa.Left) < 14) { nx = wa.Left + 6; sx = true; }
                else if (Math.Abs((nx + Width) - wa.Right) < 14) { nx = wa.Right - Width - 6; sx = true; }
                else if (Math.Abs((nx + Width / 2) - (wa.Left + wa.Width / 2)) < 12) { nx = wa.Left + (wa.Width - Width) / 2; sx = true; }

                if (Math.Abs(ny - wa.Top) < 14) { ny = wa.Top + 6; sy = true; }
                else if (Math.Abs((ny + Height) - wa.Bottom) < 14) { ny = wa.Bottom - Height - 6; sy = true; }

                bool changed = (sx != _snapX || sy != _snapY);
                _snapX = sx; _snapY = sy;
                Location = new Point(nx, ny);
                _mgr.Config.PanelX = nx;
                _mgr.Config.PanelY = ny;
                _mgr.Config.HasPanelPos = true;
                if (_mgr.Config.Theme == "refract") { CaptureRefractBackdrop(false); RenderLayered(changed); }
                else if (_mgr.Config.AutoContrastText) SampleBackdropColor(false);
                if (changed && _mgr.Config.Theme != "refract") RenderLayered();
                return;
            }

            int hb = HitHeaderButton(e.Location);
            bool hg = _hover && !_mgr.Config.LockAll && GripRect.Contains(e.Location);
            if (_mgr.Config.PointerEffect && Width > 0 && Height > 0)
            {
                _hover = true;
                var c = CardRect;
                float nx = c.Width > 0 ? Math.Max(0.02f, Math.Min(0.98f, (e.X - c.X) / c.Width)) : 0.5f;
                float ny = c.Height > 0 ? Math.Max(0.02f, Math.Min(0.98f, (e.Y - c.Y) / c.Height)) : 0.5f;
                if (_lensPresence < 0.04f) { _lightX = nx; _lightY = ny; _lightVx = 0f; _lightVy = 0f; }
                _targetLightX = nx;
                _targetLightY = ny;
                int hc = HitMetricCell(e.Location);
                if (hc != _hoverCellIndex) { _hoverCellIndex = hc; _dirty = true; }
                _mgr.KickAnimation();
            }
            if (hb != _hoverBtn || hg != _hoverGrip)
            {
                _hoverBtn = hb;
                _hoverGrip = hg;
                _dirty = true;
                RenderLayered();
            }

            if (hb >= 0) Cursor = Cursors.Hand;
            else if (hg) Cursor = Cursors.SizeNWSE;
            else if (!_mgr.Config.LockAll) Cursor = Cursors.SizeAll;
            else Cursor = Cursors.Default;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_dragging || _resizing || _dragCandidate)
            {
                bool changed = _dragging || _resizing;
                _dragCandidate = false; _dragging = false; _resizing = false;
                _snapX = false; _snapY = false;
                Capture = false;
                if (changed)
                {
                    if (_mgr.Config.Theme == "refract") CaptureRefractBackdrop(true);
                    else if (_mgr.Config.AutoContrastText) SampleBackdropColor(true);
                    RenderLayered();
                    _mgr.SaveConfig();
                }
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.L) { _mgr.Config.LockAll = !_mgr.Config.LockAll; _mgr.RefreshAllVisuals(false); e.Handled = true; return; }
            if (e.KeyCode == Keys.M) { _mgr.CycleLayoutMode(); e.Handled = true; return; }
            if (e.KeyCode == Keys.C) { _mgr.Config.CompactMode = !_mgr.Config.CompactMode; _mgr.RefreshAllVisuals(true); e.Handled = true; return; }
            if (e.KeyCode == Keys.S) { _mgr.OpenSettings(); e.Handled = true; return; }
            if (_mgr.Config.LockAll) return;

            int step = e.Shift ? 10 : 2;
            if (e.Control)
            {
                int nw = Width, nh = Height;
                if (e.KeyCode == Keys.Left) nw -= step * 2;
                else if (e.KeyCode == Keys.Right) nw += step * 2;
                else if (e.KeyCode == Keys.Up) nh -= step * 2;
                else if (e.KeyCode == Keys.Down) nh += step * 2;
                else return;
                _mgr.Config.PanelWidth = Math.Max(212, Math.Min(1200, nw));
                _mgr.Config.PanelHeight = Math.Max(48, Math.Min(960, nh));
                RecalcLayoutSize(false);
                if (_mgr.Config.Theme == "refract") CaptureRefractBackdrop(true);
                RenderLayered(); _mgr.SaveConfig(); e.Handled = true;
            }
            else
            {
                int nx = Left, ny = Top;
                if (e.KeyCode == Keys.Left) nx -= step;
                else if (e.KeyCode == Keys.Right) nx += step;
                else if (e.KeyCode == Keys.Up) ny -= step;
                else if (e.KeyCode == Keys.Down) ny += step;
                else return;
                Location = new Point(nx, ny);
                _mgr.Config.PanelX = nx; _mgr.Config.PanelY = ny;
                _mgr.SaveConfig(); e.Handled = true;
            }
        }

        // ---- Metric Formatting ----
        private static string FmtRate(double kbps)
        {
            if (kbps >= 10240) return (kbps / 1024.0).ToString("0") + " MB/s";
            if (kbps >= 1024) return (kbps / 1024.0).ToString("0.0") + " MB/s";
            return kbps.ToString("0") + " KB/s";
        }

        private static string FmtRateShort(double kbps)
        {
            if (kbps >= 1024) return (kbps / 1024.0).ToString("0.0") + "M";
            return kbps.ToString("0") + "K";
        }

        private void GetMetricDisplay(string metric, ThemeTokens th, out string tag, out string mainVal, out string unit,
            out string sub, out string statusText, out Color statusColor, out float pct, out float peakPct,
            out List<float> hist, out float histMax, out Color accent)
        {
            var st = GetAnim(metric);
            tag = MetricCatalog.Title(metric);
            mainVal = "--"; unit = ""; sub = ""; statusText = ""; statusColor = th.Ok;
            pct = st.DisplayPct; peakPct = st.PeakPct; hist = null; histMax = 100f; accent = th.Accent;
            if (_snap == null) return;

            switch (metric)
            {
                case "cpu":
                    tag = "CPU";
                    mainVal = Math.Round(st.DisplayVal).ToString("0"); unit = "%";
                    sub = _snap.CpuCores + " 逻辑核心";
                    hist = _snap.CpuHist;
                    if (_snap.CpuUsage >= 85) { accent = th.Danger; statusText = "高负载"; statusColor = th.Danger; }
                    else if (_snap.CpuUsage >= 60) { accent = th.Warn; statusText = "繁忙"; statusColor = th.Warn; }
                    else { statusText = "正常"; statusColor = th.Ok; }
                    break;
                case "ram":
                    tag = "内存 RAM";
                    mainVal = Math.Round(st.DisplayVal).ToString("0"); unit = "%";
                    sub = string.Format("{0:0.0} / {1:0.0} GB", _snap.RamUsedGB, _snap.RamTotalGB);
                    hist = _snap.RamHist;
                    if (_snap.RamPercent >= 88) { accent = th.Danger; statusText = "紧张"; statusColor = th.Danger; }
                    else if (_snap.RamPercent >= 72) { accent = th.Warn; statusText = "偏高"; statusColor = th.Warn; }
                    else { statusText = "充足"; statusColor = th.Ok; }
                    break;
                case "gpu_temp":
                    tag = "GPU 温度";
                    mainVal = _snap.GpuTemp > 0 ? Math.Round(st.DisplayVal).ToString("0") : "--";
                    unit = _snap.GpuTemp > 0 ? "°C" : "";
                    sub = _snap.GpuName;
                    hist = _snap.GpuTempHist; histMax = 95f;
                    if (_snap.GpuTemp <= 0) { statusText = "待机"; statusColor = th.TextSecondary; }
                    else if (_snap.GpuTemp >= 82) { accent = th.Danger; statusText = "过热"; statusColor = th.Danger; }
                    else if (_snap.GpuTemp >= 68) { accent = th.Warn; statusText = "偏热"; statusColor = th.Warn; }
                    else { statusText = "凉爽"; statusColor = th.Ok; }
                    break;
                case "gpu_usage":
                    tag = "GPU 占用";
                    mainVal = Math.Round(st.DisplayVal).ToString("0"); unit = "%";
                    sub = _snap.GpuClockMHz > 0 ? _snap.GpuClockMHz + " MHz" : _snap.GpuName;
                    hist = _snap.GpuUsageHist;
                    accent = Color.FromArgb(74, 222, 128);
                    if (_snap.GpuUsage >= 88) { accent = th.Danger; statusText = "满载"; statusColor = th.Danger; }
                    else if (_snap.GpuUsage >= 50) { statusText = "活跃"; statusColor = th.Ok; }
                    else { statusText = "空闲"; statusColor = th.TextSecondary; }
                    break;
                case "gpu_power":
                    tag = "GPU 功耗";
                    mainVal = _snap.GpuPowerW > 0 ? st.DisplayVal.ToString("0.0") : "--";
                    unit = _snap.GpuPowerW > 0 ? "W" : "";
                    sub = _snap.GpuClockMHz > 0 ? _snap.GpuClockMHz + " MHz" : "NVIDIA RTX";
                    hist = _snap.GpuPowerHist; histMax = 140f;
                    if (_snap.GpuPowerW >= 105) { accent = th.Warn; statusText = "高性能"; statusColor = th.Warn; }
                    else if (_snap.GpuPowerW > 0) { statusText = "节能"; statusColor = th.Ok; }
                    break;
                case "vram":
                    tag = "显存 VRAM";
                    mainVal = Math.Round(st.DisplayVal).ToString("0"); unit = "%";
                    sub = string.Format("{0} / {1} MB", _snap.VramUsedMB, _snap.VramTotalMB);
                    accent = Color.FromArgb(167, 139, 250);
                    if (st.TargetPct >= 88) { accent = th.Danger; statusText = "爆显存"; statusColor = th.Danger; }
                    else if (st.TargetPct >= 70) { accent = th.Warn; statusText = "偏高"; statusColor = th.Warn; }
                    else { statusText = "正常"; statusColor = th.Ok; }
                    break;
                case "disk":
                    tag = "系统盘 C:";
                    mainVal = Math.Round(st.DisplayVal).ToString("0"); unit = "GB";
                    sub = string.Format("可用 / {0:0} GB", _snap.DiskTotalGB);
                    accent = Color.FromArgb(129, 140, 248);
                    if (st.TargetPct >= 90) { accent = th.Danger; statusText = "空间紧"; statusColor = th.Danger; }
                    else if (st.TargetPct >= 78) { accent = th.Warn; statusText = "偏满"; statusColor = th.Warn; }
                    else { statusText = "充裕"; statusColor = th.Ok; }
                    break;
                case "battery":
                    tag = "电池";
                    mainVal = Math.Round(st.DisplayVal).ToString("0"); unit = "%";
                    sub = _snap.IsAC ? (_snap.IsCharging ? "AC 充电中" : "AC 供电") : "电池供电";
                    if (_snap.BatteryPercent <= 20 && !_snap.IsAC) { accent = th.Danger; statusText = "低电量"; statusColor = th.Danger; }
                    else if (_snap.IsCharging) { accent = th.Ok; statusText = "充电中"; statusColor = th.Ok; }
                    else if (_snap.IsAC) { accent = th.Ok; statusText = "已接电"; statusColor = th.Ok; }
                    else { statusText = "续航"; statusColor = th.TextSecondary; }
                    break;
                case "net":
                    tag = "网络速率";
                    mainVal = "↓ " + FmtRate(_snap.NetDownKBps); unit = "";
                    sub = "↑ " + FmtRate(_snap.NetUpKBps);
                    hist = _snap.NetDownHist; histMax = GetNetScaleMax(_snap);
                    if (_snap.NetDownKBps >= 5120) { statusText = "高速"; statusColor = th.Ok; }
                    else if (_snap.NetDownKBps + _snap.NetUpKBps > 8) { statusText = "在线"; statusColor = th.Accent; }
                    else { statusText = "静默"; statusColor = th.TextSecondary; }
                    break;
                case "fps":
                    tag = "FPS 帧率";
                    accent = Color.FromArgb(52, 211, 153);
                    if (!_snap.FpsToolFound)
                    {
                        mainVal = "--"; unit = "FPS";
                        sub = _snap.DisplayRefreshHz + "Hz · 缺组件";
                        statusText = "不可用"; statusColor = th.TextSecondary;
                    }
                    else if (_snap.FpsNeedsAdmin)
                    {
                        mainVal = "--"; unit = "FPS";
                        sub = "需管理员 · " + _snap.DisplayRefreshHz + "Hz";
                        statusText = "待授权"; statusColor = th.Warn;
                        accent = th.Warn;
                    }
                    else if (_snap.Fps <= 0.1f)
                    {
                        mainVal = "--"; unit = "FPS";
                        sub = "等待画面 · " + _snap.DisplayRefreshHz + "Hz";
                        statusText = "待机"; statusColor = th.TextSecondary;
                    }
                    else
                    {
                        mainVal = Math.Round(st.DisplayVal).ToString("0"); unit = "FPS";
                        sub = !string.IsNullOrEmpty(_snap.FpsApp)
                            ? (_snap.FpsLow > 0 ? string.Format("{0} · 1% {1:0}", _snap.FpsApp, _snap.FpsLow) : _snap.FpsApp)
                            : (_snap.DisplayRefreshHz + "Hz");
                        hist = _snap.FpsHist;
                        histMax = Math.Max(_snap.DisplayRefreshHz, _snap.FpsHist.Count > 0 ? _snap.FpsHist.Max() * 1.1f : 60f);
                        if (_snap.Fps >= Math.Min(60, _snap.DisplayRefreshHz * 0.7f)) { statusText = "流畅"; statusColor = th.Ok; }
                        else if (_snap.Fps >= 30) { statusText = "一般"; statusColor = th.Warn; accent = th.Warn; }
                        else { statusText = "偏低"; statusColor = th.Danger; accent = th.Danger; }
                    }
                    break;
                case "clock":
                    var now = DateTime.Now;
                    tag = now.ToString("MM月dd日 ddd");
                    mainVal = now.ToString("HH:mm"); unit = ":" + now.ToString("ss");
                    sub = string.Format("运行 {0}h {1}m", (int)_snap.Uptime.TotalHours, _snap.Uptime.Minutes);
                    pct = now.Second * 100f / 60f;
                    break;
            }
        }

        // ---- True Per-Pixel Alpha Layered Rendering (with two-layer foreground cache for refract mode!) ----
        private void EnsureFrameBuffers(int w, int h)
        {
            if (_frameBmp == null || _frameBmp.Width != w || _frameBmp.Height != h)
            {
                if (_frameG != null) { _frameG.Dispose(); _frameG = null; }
                if (_frameBmp != null) { _frameBmp.Dispose(); _frameBmp = null; }
                _frameBmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
                _frameG = Graphics.FromImage(_frameBmp);
                _frameG.SmoothingMode = SmoothingMode.AntiAlias;
                _frameG.PixelOffsetMode = PixelOffsetMode.HighQuality;
                _frameG.CompositingQuality = CompositingQuality.HighQuality;
                _frameG.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                _overlayDirty = true;
            }
        }

        private void EnsureOverlayBuffer(int w, int h)
        {
            if (_overlayBmp == null || _overlayBmp.Width != w || _overlayBmp.Height != h)
            {
                if (_overlayG != null) { _overlayG.Dispose(); _overlayG = null; }
                if (_overlayBmp != null) { _overlayBmp.Dispose(); _overlayBmp = null; }
                _overlayBmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
                _overlayG = Graphics.FromImage(_overlayBmp);
                _overlayG.SmoothingMode = SmoothingMode.AntiAlias;
                _overlayG.PixelOffsetMode = PixelOffsetMode.HighQuality;
                _overlayG.CompositingQuality = CompositingQuality.HighQuality;
                _overlayG.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                _overlayDirty = true;
            }
        }

        // Zero-GDI+ fused refract + shadow + cached foreground composite directly into _outBuf!
        private void ComposeRefractToBuf(int outW, int outH, RectangleF card, float rad, AppConfig cfg)
        {
            if (_refractBg == null || _refractBgW < 16 || _refractBgH < 16) return;
            EnsureRefractLut(outW, outH, card, rad, cfg.GlassRefraction, cfg.GlassChroma);

            byte[] src; int srcW, srcH; float scale;
            if (cfg.GlassBlur > 0)
            {
                int blurHalfR = Math.Max(1, (cfg.GlassBlur + 1) / 2);
                src = BoxBlurHalf(_refractBg, _refractBgW, _refractBgH, blurHalfR, out srcW, out srcH);
                scale = 0.5f;
            }
            else
            {
                src = _refractBg; srcW = _refractBgW; srcH = _refractBgH; scale = 1f;
            }

            int outLen = outW * outH * 4;
            if (_outBuf == null || _outBuf.Length != outLen) _outBuf = new byte[outLen];

            bool boostWhite = cfg.GlassBoostWhite;
            int veilA = (int)Math.Max(0, Math.Min(140, Math.Round(cfg.Opacity * 92)));
            int invVeilA = 256 - veilA;
            int veilR = (_bgIsLight && cfg.AutoContrastText) ? 248 : 12;
            int veilG = (_bgIsLight && cfg.AutoContrastText) ? 250 : 18;
            int veilB = (_bgIsLight && cfg.AutoContrastText) ? 255 : 32;
            int offX = Math.Max(0, Math.Min(_refractBgW - outW, _refractPad));
            int offY = Math.Max(0, Math.Min(_refractBgH - outH, _refractPad));
            int srcStride = srcW * 4;
            bool hasSh = (_shadowBuf != null && _shadowBuf.Length == outLen);
            bool hasOv = (_overlayBuf != null && _overlayBuf.Length == outLen);

            for (int y = 0; y < outH; y++)
            {
                int rowLut = y * outW;
                int rowOut = rowLut * 4;
                int srcRowBase = Math.Min(srcH - 1, (int)((y + offY) * scale)) * srcStride;
                float syBase = (y + offY) * scale;

                for (int x = 0; x < outW; x++)
                {
                    int li = rowLut + x;
                    int o = rowOut + x * 4;
                    byte flag = _lutFlags[li];
                    int db = 0, dg = 0, dr = 0, da = 0;

                    if (flag == 0)
                    {
                        if (hasSh) { db = _shadowBuf[o]; dg = _shadowBuf[o + 1]; dr = _shadowBuf[o + 2]; da = _shadowBuf[o + 3]; }
                    }
                    else
                    {
                        int rr, gg, bb;
                        if (flag == 1)
                        {
                            int sxI = Math.Min(srcW - 1, (int)((x + offX) * scale));
                            int si = srcRowBase + sxI * 4;
                            bb = src[si]; gg = src[si + 1]; rr = src[si + 2];
                        }
                        else
                        {
                            float sxBase = (x + offX) * scale;
                            if (flag == 3)
                            {
                                int dummy;
                                SampleBilinearFast(src, srcW, srcH, sxBase + _lutRdx[li] * scale, syBase + _lutRdy[li] * scale, out rr, out dummy, out dummy);
                                SampleBilinearFast(src, srcW, srcH, sxBase + _lutOx[li] * scale, syBase + _lutOy[li] * scale, out dummy, out gg, out dummy);
                                SampleBilinearFast(src, srcW, srcH, sxBase + _lutBdx[li] * scale, syBase + _lutBdy[li] * scale, out dummy, out dummy, out bb);
                            }
                            else
                            {
                                SampleBilinearFast(src, srcW, srcH, sxBase + _lutOx[li] * scale, syBase + _lutOy[li] * scale, out rr, out gg, out bb);
                            }
                        }

                        if (boostWhite)
                        {
                            rr = (rr * 286 >> 8) + 16;
                            gg = (gg * 286 >> 8) + 16;
                            bb = (bb * 288 >> 8) + 18;
                        }

                        rr = (rr * invVeilA + veilR * veilA) >> 8;
                        gg = (gg * invVeilA + veilG * veilA) >> 8;
                        bb = (bb * invVeilA + veilB * veilA) >> 8;

                        if (flag != 1)
                        {
                            int spAdd = _lutSpec[li];
                            if (spAdd > 0) { rr += spAdd; gg += spAdd; bb += spAdd; }
                            int ed = _lutEdgeDark[li];
                            if (ed > 0)
                            {
                                int keep = 256 - ed;
                                rr = (rr * keep) >> 8;
                                gg = (gg * keep) >> 8;
                                bb = (bb * keep) >> 8;
                            }
                        }

                        if (rr > 255) rr = 255; else if (rr < 0) rr = 0;
                        if (gg > 255) gg = 255; else if (gg < 0) gg = 0;
                        if (bb > 255) bb = 255; else if (bb < 0) bb = 0;

                        int a = _lutAlpha[li];
                        if (a == 255)
                        {
                            db = bb; dg = gg; dr = rr; da = 255;
                        }
                        else
                        {
                            int pm = a + 1;
                            db = (bb * pm) >> 8;
                            dg = (gg * pm) >> 8;
                            dr = (rr * pm) >> 8;
                            da = a;
                            if (hasSh)
                            {
                                int sa = _shadowBuf[o + 3];
                                if (sa > 0)
                                {
                                    int invA = 256 - a;
                                    db += (_shadowBuf[o] * invA) >> 8;
                                    dg += (_shadowBuf[o + 1] * invA) >> 8;
                                    dr += (_shadowBuf[o + 2] * invA) >> 8;
                                    da += (sa * invA) >> 8;
                                }
                            }
                        }
                    }

                    // Porter-Duff SrcOver blend cached foreground overlay pixel directly (zero GDI+ DrawImage!)
                    if (hasOv)
                    {
                        int oa = _overlayBuf[o + 3];
                        if (oa == 255)
                        {
                            db = _overlayBuf[o]; dg = _overlayBuf[o + 1]; dr = _overlayBuf[o + 2]; da = 255;
                        }
                        else if (oa > 0)
                        {
                            int invOa = 256 - oa;
                            db = _overlayBuf[o] + ((db * invOa) >> 8);
                            dg = _overlayBuf[o + 1] + ((dg * invOa) >> 8);
                            dr = _overlayBuf[o + 2] + ((dr * invOa) >> 8);
                            da = oa + ((da * invOa) >> 8);
                            if (db > 255) db = 255;
                            if (dg > 255) dg = 255;
                            if (dr > 255) dr = 255;
                            if (da > 255) da = 255;
                        }
                    }

                    _outBuf[o] = (byte)db;
                    _outBuf[o + 1] = (byte)dg;
                    _outBuf[o + 2] = (byte)dr;
                    _outBuf[o + 3] = (byte)da;
                }
            }
        }

        private void EnsureShadowBuffer(int w, int h, RectangleF card, float rad)
        {
            if (_shadowBmp != null && _shadowW == w && _shadowH == h && Math.Abs(_shadowRad - rad) < 0.1f) return;
            if (_shadowBmp != null) { _shadowBmp.Dispose(); _shadowBmp = null; }
            _shadowBmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            using (var sg = Graphics.FromImage(_shadowBmp))
            {
                sg.SmoothingMode = SmoothingMode.AntiAlias;
                sg.Clear(Color.Transparent);
                var shRect = new RectangleF(card.X, card.Y + 3f, card.Width, card.Height);
                using (var sp = Gfx.RoundRect(shRect, rad + 1f))
                using (var sb = new SolidBrush(Color.FromArgb(62, 0, 0, 0)))
                    sg.FillPath(sb, sp);
            }
            int len = w * h * 4;
            if (_shadowBuf == null || _shadowBuf.Length != len) _shadowBuf = new byte[len];
            var bd = _shadowBmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            Marshal.Copy(bd.Scan0, _shadowBuf, 0, len);
            _shadowBmp.UnlockBits(bd);
            _shadowW = w; _shadowH = h; _shadowRad = rad;
        }

        public void RenderLayered()
        {
            RenderLayered(true);
        }

        public void RenderLayered(bool rebuildOverlay)
        {
            if (!IsHandleCreated || Width <= 0 || Height <= 0) return;
            var cfg = _mgr.Config;
            int w = Width, h = Height;

            if (cfg.Theme == "refract" && !cfg.Borderless)
            {
                var card = CardRect;
                float r = Math.Min(Math.Max(cfg.CardRadius, 22f), Math.Min(card.Width, card.Height) / 3.0f);
                EnsureShadowBuffer(w, h, card, r);
                EnsureOverlayBuffer(w, h);

                if (rebuildOverlay || _overlayDirty)
                {
                    _overlayG.CompositingMode = CompositingMode.SourceCopy;
                    _overlayG.Clear(Color.Transparent);
                    _overlayG.CompositingMode = CompositingMode.SourceOver;
                    DrawPanel(_overlayG, true);
                    int ovLen = w * h * 4;
                    if (_overlayBuf == null || _overlayBuf.Length != ovLen) _overlayBuf = new byte[ovLen];
                    var obd = _overlayBmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                    Marshal.Copy(obd.Scan0, _overlayBuf, 0, ovLen);
                    _overlayBmp.UnlockBits(obd);
                    _overlayDirty = false;
                }

                // Ultra-fast zero-GDI+ path: single fused buffer pass -> direct DIBSection -> UpdateLayeredWindow!
                if (_refractBg != null && _refractBgW >= 16 && _refractBgH >= 16 && EnsureFrameDib(w, h))
                {
                    ComposeRefractToBuf(w, h, card, r, cfg);
                    Marshal.Copy(_outBuf, 0, _frameDibBits, w * h * 4);
                    PushFrameDib(w, h);
                    return;
                }
            }

            EnsureFrameBuffers(w, h);
            _frameG.CompositingMode = CompositingMode.SourceCopy;
            _frameG.Clear(Color.Transparent);
            _frameG.CompositingMode = CompositingMode.SourceOver;
            DrawPanel(_frameG, false);
            PushBitmap(_frameBmp);
        }

        private void PushFrameDib(int w, int h)
        {
            if (_screenDc == IntPtr.Zero || _ulwDc == IntPtr.Zero) return;
            var size = new Native.SIZE(w, h);
            var src = new Native.POINT(0, 0);
            var dst = new Native.POINT(Left, Top);
            var blend = new Native.BLENDFUNCTION
            {
                BlendOp = Native.AC_SRC_OVER,
                SourceConstantAlpha = 255,
                AlphaFormat = Native.AC_SRC_ALPHA
            };
            Native.UpdateLayeredWindow(Handle, _screenDc, ref dst, ref size, _ulwDc, ref src, 0, ref blend, Native.ULW_ALPHA);
        }

        private void PushBitmap(Bitmap bmp)
        {
            IntPtr hBmp = IntPtr.Zero, oldBmp = IntPtr.Zero, tmpDc = IntPtr.Zero;
            try
            {
                if (_screenDc == IntPtr.Zero) _screenDc = Native.GetDC(IntPtr.Zero);
                tmpDc = Native.CreateCompatibleDC(_screenDc);
                hBmp = bmp.GetHbitmap(Color.FromArgb(0));
                oldBmp = Native.SelectObject(tmpDc, hBmp);
                var size = new Native.SIZE(bmp.Width, bmp.Height);
                var src = new Native.POINT(0, 0);
                var dst = new Native.POINT(Left, Top);
                var blend = new Native.BLENDFUNCTION
                {
                    BlendOp = Native.AC_SRC_OVER,
                    SourceConstantAlpha = 255,
                    AlphaFormat = Native.AC_SRC_ALPHA
                };
                Native.UpdateLayeredWindow(Handle, _screenDc, ref dst, ref size, tmpDc, ref src, 0, ref blend, Native.ULW_ALPHA);
            }
            finally
            {
                if (oldBmp != IntPtr.Zero) Native.SelectObject(tmpDc, oldBmp);
                if (hBmp != IntPtr.Zero) Native.DeleteObject(hBmp);
                if (tmpDc != IntPtr.Zero) Native.DeleteDC(tmpDc);
            }
        }

        private void DrawPanel(Graphics g)
        {
            DrawPanel(g, false);
        }

        private void DrawPanel(Graphics g, bool overlayOnly)
        {
            var cfg = _mgr.Config;
            bool isLiquid = cfg.Theme == "liquid27";
            bool isRefract = cfg.Theme == "refract";
            var th = ResolveTheme(ThemePalette.Get(cfg.Theme), cfg);
            var card = CardRect;
            float baseR = (isLiquid || isRefract) ? Math.Max(cfg.CardRadius, 22f) : cfg.CardRadius;
            float r = Math.Min(baseR, Math.Min(card.Width, card.Height) / 3.0f);
            bool borderless = cfg.Borderless;
            double effOpacity = isLiquid
                ? Math.Max(0.18, Math.Min(0.84, cfg.Opacity * 0.72 + 0.08))
                : Math.Max(0.28, Math.Min(0.96, cfg.Opacity * 0.90 + 0.14));
            int bgAlpha = borderless ? (int)(_hoverAnim * 56) : (int)Math.Round(effOpacity * 255);
            bool shadow = borderless || cfg.Opacity < 0.72 || isLiquid || isRefract;
            int shAlpha = borderless ? (_bgIsLight && cfg.AutoContrastText ? 125 : 150) : (_bgIsLight && cfg.AutoContrastText ? 90 : (isRefract ? 140 : (isLiquid ? 132 : 112)));

            bool yzrtExact = isLiquid && !(cfg.AutoContrastText && _hasSampledBg && !_bgIsLight);
            // ---- Unified Card Shell (GlassExplorer real-time refraction mode!) ----
            if (isRefract && !borderless)
            {
                if (!overlayOnly)
                {
                    // Soft outer drop shadow beneath the glass slab
                    var shRect = new RectangleF(card.X, card.Y + 3f, card.Width, card.Height);
                    using (var sp = Gfx.RoundRect(shRect, r + 1f))
                    using (var sb = new SolidBrush(Color.FromArgb(62, 0, 0, 0)))
                        g.FillPath(sb, sp);

                    RenderRefractCard(g, card, r, cfg, th);
                }

                // Subtle snap guide border if snapping
                if (_snapX || _snapY)
                {
                    using (var sp = Gfx.RoundRect(card, r))
                    using (var pen = new Pen(Gfx.WithAlpha(th.Accent, 220), 1.5f))
                        g.DrawPath(pen, sp);
                }
            }
            else if (isLiquid && !borderless)
            {
                // Exact yzrt background: rgba(255,255,255,0.04) — crystal clear!
                // Opacity slider gently scales crystal veil only between 0.04 (clear) and 0.36 (milky)
                int crystalA = Math.Max(10, Math.Min(92, (int)Math.Round(10 + (cfg.Opacity - 0.25) * 90)));
                if (!yzrtExact) crystalA = Math.Max(46, Math.Min(215, (int)Math.Round(effOpacity * 255)));

                // Outer shadow: 0 4px 8px rgba(0, 0, 0, 0.2) — multi-pass feathered soft drop shadow
                for (int i = 4; i >= 1; i--)
                {
                    var shR = new RectangleF(card.X - i * 0.4f, card.Y + i * 0.9f, card.Width + i * 0.8f, card.Height + i * 0.6f);
                    using (var sp = Gfx.RoundRect(shR, r + i * 0.5f))
                    using (var sb = new SolidBrush(Color.FromArgb(14, 0, 0, 0)))
                        g.FillPath(sb, sp);
                }

                // Base fill: rgba(255, 255, 255, 0.04) (or adaptive dark glass when AutoContrastText over dark wallpaper)
                Color baseFill = yzrtExact ? Color.FromArgb(crystalA, 255, 255, 255) : Color.FromArgb(crystalA, 18, 22, 30);
                using (var path = Gfx.RoundRect(card, r))
                using (var bb = new SolidBrush(baseFill))
                    g.FillPath(bb, path);

                using (var path = Gfx.RoundRect(card, r))
                {
                    g.SetClip(path);

                    // ::before -> top:35%, left:50%, w-16, h-16, border:1px solid rgba(0,0,0,0.9), filter:blur(8px)
                    var beforeRect = new RectangleF(card.X + 8f, card.Y + card.Height * 0.35f, card.Width - 16f, card.Height - 16f);
                    float beforeR = Math.Max(4f, r - 6f);
                    float[] bWidths = new[] { 16f, 11f, 7f, 3.5f };
                    int[] bAlphas = new[] { 10, 14, 20, 26 };
                    for (int k = 0; k < bWidths.Length; k++)
                    {
                        using (var bp = Gfx.RoundRect(beforeRect, beforeR))
                        using (var bPen = new Pen(Color.FromArgb(bAlphas[k], 0, 0, 0), bWidths[k]))
                        { bPen.LineJoin = LineJoin.Round; g.DrawPath(bPen, bp); }
                    }

                    // box-shadow: inset 0 0 2px rgba(0, 0, 0, 0.8)
                    using (var idPen = new Pen(Color.FromArgb(145, 0, 0, 0), 2.1f))
                        g.DrawPath(idPen, path);

                    // box-shadow: inset 6px -6px 1px -6px & inset -6px 6px 1px -6px rgba(255,255,255,0.55)
                    var in6a = new RectangleF(card.X + 4f, card.Y - 4f, card.Width, card.Height);
                    var in6b = new RectangleF(card.X - 4f, card.Y + 4f, card.Width, card.Height);
                    using (var p6a = Gfx.RoundRect(in6a, r))
                    using (var p6b = Gfx.RoundRect(in6b, r))
                    using (var w6 = new Pen(Color.FromArgb(140, 255, 255, 255), 3.0f))
                    { g.DrawPath(w6, p6a); g.DrawPath(w6, p6b); }

                    // box-shadow: inset 2px -2px 1px -1px & inset -2px 2px 1px -1px rgba(255,255,255,0.9)
                    var in2a = new RectangleF(card.X + 2f, card.Y - 2f, card.Width, card.Height);
                    var in2b = new RectangleF(card.X - 2f, card.Y + 2f, card.Width, card.Height);
                    using (var p2a = Gfx.RoundRect(in2a, r))
                    using (var p2b = Gfx.RoundRect(in2b, r))
                    using (var w2 = new Pen(Color.FromArgb(230, 255, 255, 255), 2.0f))
                    { g.DrawPath(w2, p2a); g.DrawPath(w2, p2b); }

                    // .circle-overlay -> w-9, h-9, border: 1px solid rgba(255,255,255,0.2), filter: blur(1px)
                    var overlayRect = new RectangleF(card.X + 4.5f, card.Y + 4.5f, card.Width - 9f, card.Height - 9f);
                    using (var op = Gfx.RoundRect(overlayRect, Math.Max(2f, r - 4.5f)))
                    using (var open1 = new Pen(Color.FromArgb(30, 255, 255, 255), 2.6f))
                    using (var open2 = new Pen(Color.FromArgb(52, 255, 255, 255), 1.0f))
                    { g.DrawPath(open1, op); g.DrawPath(open2, op); }

                    // ::after -> 45deg linear-gradient(white 0.8 -> transparent 20% -> transparent 80% -> white 0.8), filter: blur(3px)
                    using (var afterGrad = new LinearGradientBrush(card, Color.Transparent, Color.Transparent, LinearGradientMode.BackwardDiagonal))
                    {
                        afterGrad.InterpolationColors = new ColorBlend(4)
                        {
                            Colors = new[]
                            {
                                Color.FromArgb(204, 255, 255, 255),
                                Color.FromArgb(0, 255, 255, 255),
                                Color.FromArgb(0, 255, 255, 255),
                                Color.FromArgb(204, 255, 255, 255)
                            },
                            Positions = new[] { 0f, 0.22f, 0.78f, 1f }
                        };
                        using (var agWide = new Pen(afterGrad, 7f))
                        using (var agCore = new Pen(afterGrad, 3f))
                        { g.DrawPath(agWide, path); g.DrawPath(agCore, path); }
                    }

                    g.ResetClip();
                }

                // border: 1px double rgba(51, 51, 51, 0.08)
                Color outerBorder = (_snapX || _snapY) ? Gfx.WithAlpha(th.TextPrimary, 190) : Color.FromArgb(28, 51, 51, 51);
                using (var path = Gfx.RoundRect(card, r))
                using (var penOut = new Pen(outerBorder, 1.0f))
                    g.DrawPath(penOut, path);
                var doubleIn = new RectangleF(card.X + 1.5f, card.Y + 1.5f, card.Width - 3f, card.Height - 3f);
                using (var dPath = Gfx.RoundRect(doubleIn, Math.Max(1f, r - 1.5f)))
                using (var penIn = new Pen(Color.FromArgb(18, 51, 51, 51), 0.9f))
                    g.DrawPath(penIn, dPath);

                // Keep yzrt #3e3e3e text crisp (no heavy white outline halo over dark wallpapers)
                Gfx.ShadowBaseColor = yzrtExact ? Color.White : Color.Black;
                shadow = !yzrtExact;
                shAlpha = yzrtExact ? 0 : 125;
            }
            else if (!borderless)
            {
                // Non-liquid themes keep original crisp glass card rendering
                var shRect = new RectangleF(card.X, card.Y + 2f, card.Width, card.Height);
                using (var sp = Gfx.RoundRect(shRect, r + 1f))
                using (var sb = new SolidBrush(Gfx.WithAlpha(th.Shadow, (int)(th.Shadow.A * Math.Max(0.45, cfg.Opacity)))))
                    g.FillPath(sb, sp);

                using (var path = Gfx.RoundRect(card, r))
                using (var bg = new LinearGradientBrush(card,
                    Gfx.WithAlpha(th.CardBg, bgAlpha),
                    Gfx.WithAlpha(th.CardBgEnd, Math.Min(255, bgAlpha + 14)),
                    LinearGradientMode.ForwardDiagonal))
                    g.FillPath(bg, path);

                using (var path = Gfx.RoundRect(card, r))
                {
                    g.SetClip(path);
                    float glowH = Math.Min(110f, card.Height * 0.45f);
                    using (var gl = new LinearGradientBrush(new RectangleF(card.X, card.Y, card.Width, glowH),
                        Gfx.WithAlpha(th.Accent, (int)(26 + _hoverAnim * 16)), Gfx.WithAlpha(th.Accent, 0), LinearGradientMode.Vertical))
                        g.FillRectangle(gl, card.X, card.Y, card.Width, glowH);

                    using (var hl = new LinearGradientBrush(new RectangleF(card.X, card.Y, card.Width, 2f),
                        Gfx.WithAlpha(th.InnerHighlight, (int)(th.InnerHighlight.A * 0.95f)),
                        Gfx.WithAlpha(th.InnerHighlight, 10), LinearGradientMode.Horizontal))
                        g.FillRectangle(hl, card.X + r * 0.45f, card.Y + 0.8f, card.Width - r * 0.9f, 1.15f);
                    g.ResetClip();
                }

                Color bCol = (_snapX || _snapY) ? Gfx.WithAlpha(th.Accent, 225) : Gfx.Lerp(th.Border, Gfx.WithAlpha(th.Accent, 170), _hoverAnim);
                using (var path = Gfx.RoundRect(card, r))
                using (var pen = new Pen(bCol, (_snapX || _snapY) ? 1.5f : 1.15f))
                    g.DrawPath(pen, path);
            }
            else if (_hoverAnim > 0.02f)
            {
                using (var path = Gfx.RoundRect(card, r))
                using (var bg = new SolidBrush(Gfx.WithAlpha(th.CardBg, bgAlpha)))
                using (var pen = new Pen(Gfx.WithAlpha(th.Accent, (int)(110 * _hoverAnim)), 1f))
                { g.FillPath(bg, path); g.DrawPath(pen, path); }
            }

            if (_focused)
            {
                var fr = new RectangleF(card.X - 1.5f, card.Y - 1.5f, card.Width + 3f, card.Height + 3f);
                using (var fp = Gfx.RoundRect(fr, r + 1.5f))
                using (var pen = new Pen(Gfx.WithAlpha(th.Accent, 220), 2f))
                    g.DrawPath(pen, fp);
            }

            // ---- Pointer-Synced Dynamic Glass Effects (GlassExplorer + yzrt fusion) ----
            if (cfg.PointerEffect && !borderless && !Native.PrefersReducedMotion() && _lensPresence > 0.01f)
            {
                DrawPointerOverlay(g, card, r, th, cfg, isRefract, isLiquid, yzrtExact);
            }

            // ---- Unified Header Bar (vertical & grid modes) ----
            float contentTop = card.Y;
            if (cfg.LayoutMode != "horizontal")
            {
                float headerH = 36f;
                contentTop = card.Y + headerH;
                float uScale = Math.Max(0.85f, Math.Min(1.35f, cfg.FontScale / 100f));

                // Subtle pulse dot + brand + uptime
                using (var dotBr = new SolidBrush(th.Ok))
                    g.FillEllipse(dotBr, card.X + 14f, card.Y + 15f, 6.5f, 6.5f);
                using (var bf = new Font(_fontDisplay, 12.2f * uScale, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var bb = new SolidBrush(th.TextPrimary))
                    Gfx.DrawShadowString(g, "DeskPulse", bf, bb, card.X + 26f, card.Y + (headerH - bf.Height) / 2f, shadow, shAlpha);

                if (_snap != null && _hoverAnim < 0.7f && card.Width >= 230)
                {
                    string meta = string.Format("运行 {0}h {1}m", (int)_snap.Uptime.TotalHours, _snap.Uptime.Minutes);
                    using (var mf = new Font(_fontCjk, 10.5f * uScale, FontStyle.Regular, GraphicsUnit.Pixel))
                    using (var mb = new SolidBrush(Gfx.WithAlpha(th.TextSecondary, (int)(225 * (1f - _hoverAnim * 1.15f)))))
                    {
                        var msz = g.MeasureString(meta, mf);
                        float rightOff = cfg.LockAll ? 34f : 14f;
                        Gfx.DrawShadowString(g, meta, mf, mb, card.Right - rightOff - msz.Width, card.Y + (headerH - msz.Height) / 2f, shadow, shAlpha);
                    }
                }

                // Header hairline divider
                if (!borderless)
                {
                    using (var dp = new Pen(th.Divider, 1f))
                        g.DrawLine(dp, card.X + 12f, contentTop, card.Right - 12f, contentTop);
                }
            }

            // ---- Draw Metric Cells Inside Unified Panel ----
            var metrics = cfg.Metrics;
            int count = metrics.Count;
            if (count == 0) return;

            if (cfg.LayoutMode == "grid")
            {
                int cols = count == 1 ? 1 : 2;
                int rows = (count + cols - 1) / cols;
                float cw = card.Width / cols;
                float ch = (card.Bottom - contentTop) / rows;
                for (int i = 0; i < count; i++)
                {
                    int col = i % cols, row = i / cols;
                    var cell = new RectangleF(card.X + col * cw, contentTop + row * ch, cw, ch);
                    DrawMetricCell(g, metrics[i], cell, th, cfg, cfg.CompactMode, shadow, shAlpha);
                    if (!borderless)
                    {
                        using (var dp = new Pen(th.Divider, 1f))
                        {
                            if (col > 0) g.DrawLine(dp, cell.X, cell.Y + 10f, cell.X, cell.Bottom - 10f);
                            if (row > 0 && col == 0) g.DrawLine(dp, card.X + 12f, cell.Y, card.Right - 12f, cell.Y);
                        }
                    }
                }
            }
            else if (cfg.LayoutMode == "horizontal")
            {
                float cw = card.Width / count;
                for (int i = 0; i < count; i++)
                {
                    var cell = new RectangleF(card.X + i * cw, card.Y, cw, card.Height);
                    DrawMetricCell(g, metrics[i], cell, th, cfg, cfg.CompactMode, shadow, shAlpha);
                    if (!borderless && i > 0)
                    {
                        using (var dp = new Pen(th.Divider, 1f))
                            g.DrawLine(dp, cell.X, cell.Y + 12f, cell.X, cell.Bottom - 12f);
                    }
                }
            }
            else // vertical
            {
                float rh = (card.Bottom - contentTop - 4f) / count;
                for (int i = 0; i < count; i++)
                {
                    var cell = new RectangleF(card.X, contentTop + i * rh, card.Width, rh);
                    DrawMetricCell(g, metrics[i], cell, th, cfg, cfg.CompactMode, shadow, shAlpha);
                    if (!borderless && i > 0)
                    {
                        using (var dp = new Pen(th.Divider, 1f))
                            g.DrawLine(dp, card.X + 14f, cell.Y, card.Right - 14f, cell.Y);
                    }
                }
            }

            // ---- Hover Toolbar (Layout / Settings / Lock) ----
            if (_hoverAnim > 0.04f || cfg.LockAll)
            {
                float alphaMul = _hoverAnim > 0.04f ? _hoverAnim : 0.72f;
                for (int i = 0; i < 3; i++)
                {
                    if (_hoverAnim <= 0.04f && i != 2) continue; // when not hovered, only show lock badge if locked
                    var br = HeaderBtnRect(i);
                    bool hovered = (_hoverBtn == i && _hoverAnim > 0.1f);
                    if (hovered || (cfg.LayoutMode == "horizontal" && _hoverAnim > 0.1f))
                    {
                        using (var bp = Gfx.RoundRect(br, 6f))
                        using (var bbg = new SolidBrush(hovered ? Gfx.WithAlpha(th.Accent, 65) : Gfx.WithAlpha(th.CardBg, 190)))
                            g.FillPath(bbg, bp);
                    }
                    Color ic = hovered ? th.TextPrimary : Gfx.WithAlpha(i == 2 && cfg.LockAll ? th.Accent : th.TextSecondary, (int)(235 * alphaMul));
                    if (i == 0) VectorIcons.DrawLayoutIcon(g, br, cfg.LayoutMode, ic);
                    else if (i == 1) VectorIcons.DrawGear(g, br, ic);
                    else VectorIcons.DrawLock(g, br, cfg.LockAll, ic);
                }
            }

            // ---- Bottom-Right 2D Resize Grip (drag to resize Width x Height, double-click to auto-fit) ----
            if (!cfg.LockAll)
            {
                float gripAlpha = _hoverGrip ? 1f : Math.Max(0.28f, _hoverAnim * 0.85f);
                Color gc = Gfx.WithAlpha(_hoverGrip ? th.Accent : th.TextSecondary, (int)(225 * gripAlpha));
                using (var gp = new Pen(gc, _hoverGrip ? 1.7f : 1.3f))
                {
                    gp.StartCap = LineCap.Round;
                    gp.EndCap = LineCap.Round;
                    float rx = card.Right - 5f, ry = card.Bottom - 5f;
                    g.DrawLine(gp, rx - 9f, ry, rx, ry - 9f);
                    g.DrawLine(gp, rx - 5f, ry, rx, ry - 5f);
                    g.DrawLine(gp, rx - 1.5f, ry, rx, ry - 1.5f);
                }
            }
        }

        private void DrawPointerOverlay(Graphics g, RectangleF card, float r, ThemeTokens th, AppConfig cfg, bool isRefract, bool isLiquid, bool yzrtExact)
        {
            float lp = _lensPresence;
            float px = card.X + _lightX * card.Width;
            float py = card.Y + _lightY * card.Height;
            float cx = card.X + card.Width * 0.5f;
            float cy = card.Y + card.Height * 0.5f;
            float dx = px - cx;
            float dy = py - cy;
            float nx = card.Width > 0 ? Math.Max(-1f, Math.Min(1f, dx / (card.Width * 0.5f))) : 0f;
            float ny = card.Height > 0 ? Math.Max(-1f, Math.Min(1f, dy / (card.Height * 0.5f))) : 0f;
            float angleDeg = (float)(Math.Atan2(dy, dx) * 180.0 / Math.PI);

            using (var clipPath = Gfx.RoundRect(card, r))
            {
                var state = g.Save();
                g.SetClip(clipPath);

                // 1) Hovered metric cell subtle sheen + thin accent bar (keeps text contrast intact!)
                if (_hoverCellFade > 0.02f && _lastDrawnHoverCell >= 0 && _lastDrawnHoverCell < cfg.Metrics.Count)
                {
                    var cell = GetMetricCellRect(_lastDrawnHoverCell);
                    if (!cell.IsEmpty)
                    {
                        var pill = new RectangleF(cell.X + 5f, cell.Y + 3f, Math.Max(4f, cell.Width - 10f), Math.Max(4f, cell.Height - 6f));
                        float pillR = Math.Min(11f, Math.Min(pill.Width, pill.Height) * 0.25f);
                        Color cellTint = isLiquid && yzrtExact
                            ? Color.FromArgb((int)(28 * _hoverCellFade), 255, 255, 255)
                            : Gfx.WithAlpha(isRefract ? Color.White : th.Accent, (int)((isRefract ? 18 : 20) * _hoverCellFade));
                        using (var pp = Gfx.RoundRect(pill, pillR))
                        using (var pb = new SolidBrush(cellTint))
                            g.FillPath(pb, pp);

                        Color barCol = Gfx.WithAlpha(isLiquid && yzrtExact ? th.TextPrimary : th.Accent, (int)(165 * _hoverCellFade));
                        using (var bp = new Pen(barCol, 2.2f))
                        {
                            bp.StartCap = LineCap.Round;
                            bp.EndCap = LineCap.Round;
                            if (cfg.LayoutMode == "horizontal")
                                g.DrawLine(bp, pill.X + 10f, pill.Bottom - 2f, pill.Right - 10f, pill.Bottom - 2f);
                            else
                                g.DrawLine(bp, pill.X + 2.5f, pill.Y + 10f, pill.X + 2.5f, pill.Bottom - 10f);
                        }
                    }
                }

                // 2) Cursor-synced radial caustic spotlight (subtle on refract where real optical lens renders!)
                float spotR = Math.Max(82f, Math.Min(156f, Math.Min(card.Width, card.Height) * 0.52f));
                using (var spotPath = new GraphicsPath())
                {
                    spotPath.AddEllipse(px - spotR, py - spotR, spotR * 2f, spotR * 2f);
                    using (var pgb = new PathGradientBrush(spotPath))
                    {
                        Color coreCol;
                        if (isRefract)
                            coreCol = Color.FromArgb((int)(26 * lp), 255, 255, 255);
                        else if (isLiquid)
                            coreCol = Color.FromArgb((int)((yzrtExact ? 58 : 40) * lp), 255, 255, 255);
                        else
                            coreCol = Gfx.WithAlpha(Gfx.Lerp(th.Accent, Color.White, 0.55f), (int)(36 * lp));
                        pgb.CenterColor = coreCol;
                        pgb.SurroundColors = new[] { Color.FromArgb(0, coreCol.R, coreCol.G, coreCol.B) };
                        g.FillPath(pgb, spotPath);
                    }
                }

                // 3) yzrt/CSS水滴 dual offset specular glints (gives liquid depth across non-refract themes too!)
                if (!isRefract)
                {
                    float g1R = Math.Max(14f, Math.Min(26f, spotR * 0.16f));
                    float g1x = px - nx * 6f - g1R * 0.85f;
                    float g1y = py - ny * 6f - g1R * 0.85f;
                    using (var gp = new GraphicsPath())
                    {
                        gp.AddEllipse(g1x, g1y, g1R * 1.4f, g1R * 1.0f);
                        using (var pgb = new PathGradientBrush(gp))
                        {
                            int ga = (int)((isLiquid ? 68 : 34) * lp);
                            pgb.CenterColor = Color.FromArgb(ga, 255, 255, 255);
                            pgb.SurroundColors = new[] { Color.FromArgb(0, 255, 255, 255) };
                            g.FillPath(pgb, gp);
                        }
                    }

                    // yzrt/纯CSS液态玻璃 directional inset bevel shifts toward pointer side
                    var shA = new RectangleF(card.X + nx * 2.8f, card.Y + ny * 2.8f, card.Width, card.Height);
                    var shB = new RectangleF(card.X - nx * 2.8f, card.Y - ny * 2.8f, card.Width, card.Height);
                    using (var pA = Gfx.RoundRect(shA, r))
                    using (var pB = Gfx.RoundRect(shB, r))
                    using (var penHi = new Pen(Color.FromArgb((int)((isLiquid ? 125 : 42) * lp), 255, 255, 255), 1.8f))
                    using (var penLo = new Pen(Color.FromArgb((int)((isLiquid ? 46 : 32) * lp), 0, 0, 0), 1.6f))
                    {
                        g.DrawPath(penLo, pA);
                        g.DrawPath(penHi, pB);
                    }
                }

                // 4) GlassExplorer highlightsDisplayAngle + yzrt/纯CSS液态玻璃 rotating dual opposing rim specular!
                using (var rimGrad = new LinearGradientBrush(card, Color.Transparent, Color.Transparent, angleDeg))
                {
                    int aNear = (int)((isLiquid ? 225 : (isRefract ? 195 : 165)) * lp);
                    int aFar = (int)((isLiquid ? 145 : (isRefract ? 115 : 85)) * lp);
                    Color cNear = isRefract || isLiquid ? Color.FromArgb(aNear, 255, 255, 255) : Gfx.WithAlpha(Gfx.Lerp(th.Accent, Color.White, 0.72f), aNear);
                    Color cFar = isRefract || isLiquid ? Color.FromArgb(aFar, 255, 255, 255) : Gfx.WithAlpha(th.Accent2, aFar);
                    rimGrad.InterpolationColors = new ColorBlend(4)
                    {
                        Colors = new[]
                        {
                            cFar,
                            Color.FromArgb(0, cFar.R, cFar.G, cFar.B),
                            Color.FromArgb(0, cNear.R, cNear.G, cNear.B),
                            cNear
                        },
                        Positions = new[] { 0f, 0.28f, 0.68f, 1f }
                    };
                    using (var penSoft = new Pen(rimGrad, isRefract ? 4.2f : 3.2f))
                    using (var penCrisp = new Pen(rimGrad, 1.45f))
                    {
                        g.DrawPath(penSoft, clipPath);
                        g.DrawPath(penCrisp, clipPath);
                    }
                }

                // 5) Subtle directional edge shadow inside opposite corner (yzrt/真实拟态旋钮 tactile 3D tilt depth)
                float oppX = card.X + card.Width * (0.5f - nx * 0.45f);
                float oppY = card.Y + card.Height * (0.5f - ny * 0.45f);
                float shadR = Math.Max(card.Width, card.Height) * 0.55f;
                using (var sp = new GraphicsPath())
                {
                    sp.AddEllipse(oppX - shadR, oppY - shadR, shadR * 2f, shadR * 2f);
                    using (var pgb = new PathGradientBrush(sp))
                    {
                        int sa = (int)((isLiquid && yzrtExact ? 18 : 26) * lp);
                        pgb.CenterColor = Color.FromArgb(sa, 0, 0, 0);
                        pgb.SurroundColors = new[] { Color.FromArgb(0, 0, 0, 0) };
                        g.FillPath(pgb, sp);
                    }
                }

                g.Restore(state);
            }
        }

        private void DrawMetricCell(Graphics g, string metric, RectangleF cell, ThemeTokens th, AppConfig cfg, bool compact, bool shadow, int shAlpha)
        {
            string tag, mainVal, unit, sub, statusText;
            Color statusColor, accent;
            float pct, peakPct, histMax;
            List<float> hist;
            GetMetricDisplay(metric, th, out tag, out mainVal, out unit, out sub, out statusText, out statusColor, out pct, out peakPct, out hist, out histMax, out accent);

            float padX = 14f;
            float padY = compact ? 6f : 8f;
            float innerW = cell.Width - padX * 2f;
            bool isNet = metric == "net";
            bool isClock = metric == "clock";

            // Dynamic font scale: respects user FontScale slider AND smoothly scales with resized cell height!
            float userFs = Math.Max(0.80f, Math.Min(1.60f, cfg.FontScale / 100f));
            float refH = compact ? 58f : 94f;
            float cellBoost = Math.Max(0.86f, Math.Min(1.38f, (float)Math.Sqrt(Math.Max(0.5, cell.Height / refH))));
            float fs = Math.Max(0.82f, Math.Min(1.62f, userFs * cellBoost));

            if (compact)
            {
                // Crisp, readable 1-row compact strip: Icon + Tag/Sub | Big KPI | Thin bottom progress bar
                float iconS = Math.Max(14f, Math.Min(21f, 13.5f * fs));
                float cBarH = Math.Max(3.5f, Math.Min(5f, 3.4f * fs));
                float cBarY = cell.Bottom - padY - cBarH;
                VectorIcons.DrawMetric(g, metric, new RectangleF(cell.X + padX, cell.Y + (cBarY - cell.Y - iconS) / 2f, iconS, iconS), accent, _snap);

                float cValSize = Math.Max(15f, Math.Min(36f, (isNet ? 14f : 21f) * fs));
                string vFont = (isNet || isClock) ? _fontMono : _fontDisplay;

                // Ensure value + unit never collides with the icon & label on narrow resized cells
                float maxValW = Math.Max(48f, cell.Width - padX * 2f - iconS - 16f - 54f);
                float valW;
                while (cValSize > 12f)
                {
                    using (var tfm = new Font(vFont, cValSize, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var ufm = new Font(vFont, Math.Max(9.5f, cValSize * 0.56f), FontStyle.Regular, GraphicsUnit.Pixel))
                    {
                        var vsm = g.MeasureString(mainVal, tfm, new PointF(0, 0), StringFormat.GenericTypographic);
                        var usm = string.IsNullOrEmpty(unit) ? SizeF.Empty : g.MeasureString(unit, ufm, new PointF(0, 0), StringFormat.GenericTypographic);
                        if (vsm.Width + usm.Width + 2f <= maxValW) break;
                        cValSize -= 1f;
                    }
                }
                using (var vf = new Font(vFont, cValSize, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var uf = new Font(vFont, Math.Max(9.5f, cValSize * 0.56f), FontStyle.Regular, GraphicsUnit.Pixel))
                using (var vb = new SolidBrush(th.TextPrimary))
                using (var ub = new SolidBrush(th.TextSecondary))
                {
                    var vsz = g.MeasureString(mainVal, vf, new PointF(0, 0), StringFormat.GenericTypographic);
                    var usz = string.IsNullOrEmpty(unit) ? SizeF.Empty : g.MeasureString(unit, uf, new PointF(0, 0), StringFormat.GenericTypographic);
                    valW = vsz.Width + usz.Width + (string.IsNullOrEmpty(unit) ? 0f : 2f);
                    float vx = cell.Right - padX - valW;
                    float vy = cell.Y + (cBarY - cell.Y - vsz.Height) / 2f;
                    Gfx.DrawShadowString(g, mainVal, vf, vb, vx, vy, shadow, shAlpha);
                    if (!string.IsNullOrEmpty(unit))
                        Gfx.DrawShadowString(g, unit, uf, ub, vx + vsz.Width + 2f, vy + vsz.Height - usz.Height - 2f, shadow, shAlpha);
                }

                float tagSz = Math.Max(11.5f, Math.Min(18f, 11.8f * fs));
                float subSz = Math.Max(10f, Math.Min(15f, 10f * fs));
                float textLeft = cell.X + padX + iconS + 8f;
                float textW = Math.Max(40f, cell.Right - padX - valW - 8f - textLeft);
                float midY = cell.Y + (cBarY - cell.Y) / 2f;
                float lineGap = 1f;
                float totalTextH = tagSz * 1.15f + (string.IsNullOrEmpty(sub) ? 0f : subSz * 1.15f + lineGap);
                float tTop = midY - totalTextH / 2f - 1f;

                using (var tf = new Font(_fontCjk, tagSz, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var tb = new SolidBrush(th.TextPrimary))
                {
                    Gfx.DrawShadowString(g, tag, tf, tb, new RectangleF(textLeft, tTop, textW, tagSz * 1.35f), Gfx.FmtEllipsisNoWrap, shadow, shAlpha);
                }
                if (!string.IsNullOrEmpty(sub))
                {
                    using (var sf = new Font(isNet ? _fontMono : _fontCjk, subSz, FontStyle.Regular, GraphicsUnit.Pixel))
                    using (var sb = new SolidBrush(th.TextSecondary))
                    {
                        Gfx.DrawShadowString(g, sub, sf, sb, new RectangleF(textLeft, tTop + tagSz * 1.22f + lineGap, textW, subSz * 1.35f), Gfx.FmtEllipsisNoWrap, shadow, shAlpha);
                    }
                }

                DrawProgressBar(g, new RectangleF(cell.X + padX, cBarY, innerW, cBarH), pct, peakPct, accent, th, cfg.ShowPeakMarker && !isClock && !isNet);
                return;
            }

            // ---- Normal Rich Telemetry Cell ----
            // Row 1: Vector Icon + Label + Semantic Status Pill
            float tagFontSz = Math.Max(11.5f, Math.Min(17.5f, 12f * fs));
            float headerH = Math.Max(16f, tagFontSz * 1.38f);
            float iconSize = Math.Max(13.5f, Math.Min(19f, 13.5f * fs));
            float hy = cell.Y + padY;
            VectorIcons.DrawMetric(g, metric, new RectangleF(cell.X + padX, hy + (headerH - iconSize) / 2f, iconSize, iconSize), accent, _snap);
            using (var tf = new Font(_fontCjk, tagFontSz, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var tb = new SolidBrush(th.TextSecondary))
            {
                Gfx.DrawShadowString(g, tag, tf, tb, new RectangleF(cell.X + padX + iconSize + 6f, hy, innerW - iconSize - 62f, headerH), Gfx.FmtMidEllipsisNoWrap, shadow, shAlpha);
            }

            // Hide status pill cleanly in horizontal mode only when hover toolbar occupies top-right
            bool hidePillForToolbar = (cfg.LayoutMode == "horizontal" && _hoverAnim > 0.25f && cell.Right >= CardRect.Right - 4f);
            if (cfg.ShowStatusBadge && !string.IsNullOrEmpty(statusText) && !hidePillForToolbar && cell.Width >= 150f)
            {
                float badgeSz = Math.Max(10f, Math.Min(13.5f, 10f * fs));
                using (var bf = new Font(_fontCjk, badgeSz, FontStyle.Bold, GraphicsUnit.Pixel))
                {
                    var bsz = g.MeasureString(statusText, bf);
                    float pw = bsz.Width + 11f, ph = Math.Max(16f, badgeSz * 1.55f);
                    var pill = new RectangleF(cell.Right - padX - pw, hy + (headerH - ph) / 2f, pw, ph);
                    using (var pp = Gfx.RoundRect(pill, ph / 2f))
                    using (var pbg = new SolidBrush(Gfx.WithAlpha(statusColor, 50)))
                    using (var pbd = new Pen(Gfx.WithAlpha(statusColor, 108), 0.9f))
                    { g.FillPath(pbg, pp); g.DrawPath(pbd, pp); }
                    using (var pt = new SolidBrush(Gfx.Lerp(statusColor, _bgIsLight && cfg.AutoContrastText ? Color.Black : Color.White, _bgIsLight && cfg.AutoContrastText ? 0.28f : 0.45f)))
                    {
                        g.DrawString(statusText, bf, pt, pill, Gfx.FmtCenter);
                    }
                }
            }

            // Row 2: KPI Value + Unit (left) & Metadata Subtitle (right)
            float valSize = Math.Max(16f, Math.Min(44f, (isNet ? 16.5f : (isClock ? 24f : 26f)) * fs));
            string mainFont = (isNet || isClock) ? _fontMono : _fontDisplay;
            float kpiY = hy + headerH + 2f;
            float valBottomY = kpiY + valSize * 1.04f;
            float rightX = cell.X + padX;

            using (var vf = new Font(mainFont, valSize, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var uf = new Font(mainFont, Math.Max(11f, valSize * 0.48f), FontStyle.Regular, GraphicsUnit.Pixel))
            using (var vb = new SolidBrush(th.TextPrimary))
            using (var ub = new SolidBrush(th.TextSecondary))
            {
                float topTrim = (isNet || isClock) ? 0f : valSize * 0.17f;
                var vsz = g.MeasureString(mainVal, vf, new PointF(0, 0), StringFormat.GenericTypographic);
                Gfx.DrawShadowString(g, mainVal, vf, vb, cell.X + padX - 1f, kpiY - topTrim, shadow, shAlpha);
                rightX = cell.X + padX + vsz.Width + (isNet ? 0f : 2f);
                if (!string.IsNullOrEmpty(unit))
                {
                    var usz = g.MeasureString(unit, uf, new PointF(0, 0), StringFormat.GenericTypographic);
                    float uy = valBottomY - usz.Height + ((isNet || isClock) ? 0f : valSize * 0.11f);
                    Gfx.DrawShadowString(g, unit, uf, ub, rightX, uy, shadow, shAlpha);
                    rightX += usz.Width;
                }
            }

            if (!string.IsNullOrEmpty(sub))
            {
                float availR = cell.Right - padX - (rightX + 6f);
                if (availR >= 44f)
                {
                    float subSz = Math.Max(10.5f, Math.Min(15f, 10.6f * fs));
                    using (var sf = new Font(isNet ? _fontMono : _fontCjk, subSz, FontStyle.Regular, GraphicsUnit.Pixel))
                    using (var sb = new SolidBrush(th.TextSecondary))
                    {
                        Gfx.DrawShadowString(g, sub, sf, sb, new RectangleF(rightX + 6f, valBottomY - subSz * 1.4f, availR, subSz * 1.55f), Gfx.FmtFarBottomEllipsisNoWrap, shadow, shAlpha);
                    }
                }
            }

            // Row 3: Smooth Bézier Sparkline (strictly bounded between KPI and bar!)
            float barH = Math.Max(4f, Math.Min(6f, 4f * Math.Min(1.3f, fs)));
            float barY = cell.Bottom - padY - barH;
            float sparkTop = valBottomY + (isNet ? 6f : 4f);
            float sparkH = barY - 4f - sparkTop;

            if (hist != null && hist.Count >= 2 && sparkH >= 12f && innerW >= 70f)
            {
                var chRect = new RectangleF(cell.X + padX, sparkTop, innerW, sparkH);
                if (cfg.ShowGrid)
                {
                    using (var gp = new Pen(th.GridLine, 1f))
                    {
                        gp.DashPattern = new[] { 3f, 3f };
                        float my = chRect.Y + chRect.Height * 0.5f;
                        g.DrawLine(gp, chRect.X, my, chRect.Right - 4f, my);
                    }
                }
                if (isNet)
                {
                    var plot = sparkH >= 22f ? new RectangleF(chRect.X, chRect.Y + 11f, chRect.Width, chRect.Height - 11f) : chRect;
                    DrawSmoothSparkline(g, plot, _snap.NetUpHist, histMax, Gfx.WithAlpha(th.TextSecondary, 195), true, false);
                    DrawSmoothSparkline(g, plot, _snap.NetDownHist, histMax, accent, false, true);
                    if (sparkH >= 22f)
                    {
                        float pkSz = Math.Max(9.5f, Math.Min(12.5f, 9.8f * fs));
                        using (var pf = new Font(_fontCjk, pkSz, FontStyle.Regular, GraphicsUnit.Pixel))
                        using (var pmf = new Font(_fontMono, pkSz, FontStyle.Regular, GraphicsUnit.Pixel))
                        using (var pb = new SolidBrush(Gfx.WithAlpha(th.TextSecondary, 215)))
                        {
                            Gfx.DrawShadowString(g, "峰值", pf, pb, chRect.X, chRect.Y - 2f, shadow, shAlpha);
                            Gfx.DrawShadowString(g, FmtRateShort(histMax / 1.15f), pmf, pb, chRect.X + pkSz * 2.4f, chRect.Y - 2f, shadow, shAlpha);
                        }
                    }
                }
                else
                {
                    DrawSmoothSparkline(g, chRect, hist, histMax, accent, false, true);
                }
            }

            // Row 4: Progress track + peak hold marker
            DrawProgressBar(g, new RectangleF(cell.X + padX, barY, innerW, barH), pct, peakPct, accent, th, cfg.ShowPeakMarker && !isClock && !isNet);
        }

        private static void DrawProgressBar(Graphics g, RectangleF barRect, float pct, float peakPct, Color accent, ThemeTokens th, bool showPeak)
        {
            using (var bp = Gfx.RoundRect(barRect, barRect.Height / 2f))
            using (var tb = new SolidBrush(th.Track))
                g.FillPath(tb, bp);

            float clamped = Math.Max(0f, Math.Min(100f, pct));
            float fw = barRect.Width * clamped / 100f;
            if (fw >= barRect.Height)
            {
                var fillRect = new RectangleF(barRect.X, barRect.Y, fw, barRect.Height);
                using (var fp = Gfx.RoundRect(fillRect, barRect.Height / 2f))
                using (var fb = new LinearGradientBrush(fillRect, accent, th.Accent2, LinearGradientMode.Horizontal))
                    g.FillPath(fb, fp);
            }

            if (showPeak && peakPct > 5f && peakPct > clamped + 3f)
            {
                float px = barRect.X + barRect.Width * Math.Min(1f, peakPct / 100f);
                using (var pkPen = new Pen(Gfx.WithAlpha(th.TextPrimary, 215), 1.8f))
                    g.DrawLine(pkPen, px, barRect.Y - 1.5f, px, barRect.Bottom + 1.5f);
            }
        }

        private static void DrawSmoothSparkline(Graphics g, RectangleF rect, List<float> hist, float maxVal, Color color, bool dashed, bool liveDot)
        {
            if (hist == null || hist.Count < 2 || rect.Width < 12f || rect.Height < 8f) return;
            float denom = Math.Max(1f, maxVal);
            int n = hist.Count;
            var pts = new PointF[n];
            float plotLeft = rect.X;
            float plotRight = rect.Right - 4.5f;
            float plotW = Math.Max(4f, plotRight - plotLeft);
            for (int i = 0; i < n; i++)
            {
                float x = plotLeft + (float)i / (n - 1) * plotW;
                float v = Math.Max(0f, Math.Min(denom, hist[i]));
                float y = rect.Bottom - 2f - (v / denom) * (rect.Height - 5f);
                pts[i] = new PointF(x, y);
            }

            if (!dashed)
            {
                using (var area = new GraphicsPath())
                {
                    area.AddLine(plotLeft, rect.Bottom, pts[0].X, pts[0].Y);
                    area.AddCurve(pts, 0.3f);
                    area.AddLine(pts[n - 1].X, pts[n - 1].Y, pts[n - 1].X, rect.Bottom);
                    area.CloseFigure();
                    using (var ab = new LinearGradientBrush(rect, Gfx.WithAlpha(color, 88), Gfx.WithAlpha(color, 4), LinearGradientMode.Vertical))
                        g.FillPath(ab, area);
                }
            }

            using (var pen = new Pen(Gfx.WithAlpha(color, dashed ? 180 : 240), dashed ? 1.25f : 1.75f))
            {
                pen.LineJoin = LineJoin.Round;
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                if (dashed) pen.DashPattern = new[] { 3f, 3f };
                g.DrawCurve(pen, pts, 0.3f);
            }

            if (liveDot)
            {
                var last = pts[n - 1];
                using (var halo = new SolidBrush(Gfx.WithAlpha(color, 72)))
                    g.FillEllipse(halo, last.X - 4f, last.Y - 4f, 8f, 8f);
                using (var dot = new SolidBrush(Gfx.Lerp(color, Color.White, 0.4f)))
                    g.FillEllipse(dot, last.X - 2.1f, last.Y - 2.1f, 4.2f, 4.2f);
            }
        }
    }

    // =========================================================================
    // Glasmio (iOS 27 Liquid Glass) Design Tokens & Native GDI+ Console Controls
    // Inspired by Glasmio-main (GlassTokens.kt, GlasmioTheme.kt, GlassControls.kt, GlasmioSlider.kt)
    // =========================================================================
    struct GlasmioConsoleTokens
    {
        public bool IsDark;
        public Color GroupedBg;
        public Color CardBg;
        public Color CardBorder;
        public Color CardHighlight;
        public Color Separator;
        public Color TextPrimary;
        public Color TextSecondary;
        public Color TextTertiary;
        public Color Accent;
        public Color Accent2;
        public Color OnAccent;
        public Color SwitchOn;
        public Color SwitchOff;
        public Color SegmentedBg;
        public Color SegmentedThumb;
        public Color SegmentedThumbBorder;
        public Color ButtonBg;
        public Color ButtonHover;
        public Color ButtonBorder;
        public Color TrackBg;
        public Color RowHover;
        public Color RowSelected;
        public Color Danger;

        public static GlasmioConsoleTokens FromTheme(string themeId)
        {
            var th = ThemePalette.Get(themeId);
            bool isDark = themeId != "liquid27";
            if (!isDark)
            {
                // Matches Glasmio defaultGlassColors(isDark = false)
                Color accent = Color.FromArgb(0, 136, 255);
                return new GlasmioConsoleTokens
                {
                    IsDark = false,
                    GroupedBg = Color.FromArgb(242, 242, 246),
                    CardBg = Color.FromArgb(255, 255, 255),
                    CardBorder = Color.FromArgb(20, 0, 0, 0),
                    CardHighlight = Color.FromArgb(200, 255, 255, 255),
                    Separator = Color.FromArgb(230, 230, 235),
                    TextPrimary = Color.FromArgb(20, 20, 24),
                    TextSecondary = Color.FromArgb(108, 108, 114),
                    TextTertiary = Color.FromArgb(156, 156, 162),
                    Accent = accent,
                    Accent2 = Color.FromArgb(56, 189, 248),
                    OnAccent = Color.White,
                    SwitchOn = Color.FromArgb(52, 199, 89),
                    SwitchOff = Color.FromArgb(209, 209, 214),
                    SegmentedBg = Color.FromArgb(228, 228, 234),
                    SegmentedThumb = Color.FromArgb(255, 255, 255),
                    SegmentedThumbBorder = Color.FromArgb(24, 0, 0, 0),
                    ButtonBg = Color.FromArgb(236, 236, 242),
                    ButtonHover = Color.FromArgb(224, 224, 232),
                    ButtonBorder = Color.FromArgb(24, 0, 0, 0),
                    TrackBg = Color.FromArgb(224, 224, 230),
                    RowHover = Color.FromArgb(242, 244, 248),
                    RowSelected = Color.FromArgb(226, 239, 255),
                    Danger = Color.FromArgb(220, 50, 58)
                };
            }

            // Dark tokens adapted cleanly per DeskPulse theme without color overflow
            Color groupedBg = Color.FromArgb(
                Math.Max(8, Math.Min(26, th.MenuBg.R - 3)),
                Math.Max(10, Math.Min(28, th.MenuBg.G - 3)),
                Math.Max(14, Math.Min(36, th.MenuBg.B - 2)));
            Color cardBg = Color.FromArgb(
                Math.Min(46, th.MenuBg.R + 12),
                Math.Min(50, th.MenuBg.G + 13),
                Math.Min(62, th.MenuBg.B + 16));
            Color segBg = Color.FromArgb(
                Math.Min(64, cardBg.R + 14),
                Math.Min(68, cardBg.G + 14),
                Math.Min(82, cardBg.B + 16));
            Color segThumb = Color.FromArgb(
                Math.Min(92, cardBg.R + 34),
                Math.Min(96, cardBg.G + 34),
                Math.Min(110, cardBg.B + 36));
            Color onAcc = Gfx.RelativeLuminance(th.Accent) > 0.45 ? Color.FromArgb(10, 14, 21) : Color.White;

            return new GlasmioConsoleTokens
            {
                IsDark = true,
                GroupedBg = groupedBg,
                CardBg = cardBg,
                CardBorder = Color.FromArgb(30, 255, 255, 255),
                CardHighlight = Color.FromArgb(36, 255, 255, 255),
                Separator = Color.FromArgb(24, 255, 255, 255),
                TextPrimary = Color.FromArgb(248, 250, 252),
                TextSecondary = Color.FromArgb(176, 184, 198),
                TextTertiary = Color.FromArgb(120, 128, 142),
                Accent = th.Accent,
                Accent2 = th.Accent2,
                OnAccent = onAcc,
                SwitchOn = Color.FromArgb(48, 209, 88),
                SwitchOff = Color.FromArgb(72, 72, 78),
                SegmentedBg = segBg,
                SegmentedThumb = segThumb,
                SegmentedThumbBorder = Color.FromArgb(38, 255, 255, 255),
                ButtonBg = Color.FromArgb(Math.Min(74, cardBg.R + 16), Math.Min(78, cardBg.G + 16), Math.Min(92, cardBg.B + 18)),
                ButtonHover = Color.FromArgb(Math.Min(96, cardBg.R + 28), Math.Min(100, cardBg.G + 28), Math.Min(116, cardBg.B + 30)),
                ButtonBorder = Color.FromArgb(36, 255, 255, 255),
                TrackBg = Color.FromArgb(74, 78, 90),
                RowHover = Color.FromArgb(Math.Min(68, cardBg.R + 12), Math.Min(72, cardBg.G + 12), Math.Min(86, cardBg.B + 14)),
                RowSelected = Gfx.Lerp(cardBg, th.Accent, 0.22f),
                Danger = Color.FromArgb(255, 82, 92)
            };
        }
    }

    // Glasmio inset grouped card container with continuous rounded border & hairline specular top edge
    class GlasmioCardPanel : Panel
    {
        public GlasmioConsoleTokens Tokens;
        public float RadiusPx = 16f;
        public int[] RowSeparatorYs;
        public int SeparatorInset = 14;

        public GlasmioCardPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        public void SetTokens(GlasmioConsoleTokens t)
        {
            Tokens = t;
            BackColor = t.GroupedBg;
            foreach (Control c in Controls)
            {
                var sw = c as GlasmioSwitch; if (sw != null) { sw.SetTokens(t, t.CardBg); continue; }
                var sl = c as GlasmioSlider; if (sl != null) { sl.SetTokens(t, t.CardBg); continue; }
                var sg = c as GlasmioSegmentedControl; if (sg != null) { sg.SetTokens(t, t.CardBg); continue; }
                var bt = c as GlasmioButton; if (bt != null) { bt.SetTokens(t, t.CardBg); continue; }
                var ml = c as GlasmioMetricList; if (ml != null) { ml.SetTokens(t, t.CardBg); continue; }
                var lbl = c as Label;
                if (lbl != null)
                {
                    lbl.BackColor = t.CardBg;
                    string role = lbl.Tag as string;
                    lbl.ForeColor = role == "muted" ? t.TextSecondary : (role == "accent" ? t.Accent : t.TextPrimary);
                }
            }
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Tokens.GroupedBg);

            var rect = new RectangleF(0.5f, 0.5f, Width - 2f, Height - 2f);
            float r = Math.Min(RadiusPx, Math.Min(rect.Width, rect.Height) * 0.48f);

            using (var path = Gfx.RoundRect(rect, r))
            using (var bg = new SolidBrush(Tokens.CardBg))
            using (var border = new Pen(Tokens.CardBorder, 1f))
            {
                g.FillPath(bg, path);
                g.DrawPath(border, path);
            }

            // Subtle Glasmio top specular hairline inside card
            using (var hl = new LinearGradientBrush(
                new RectangleF(rect.X, rect.Y, rect.Width, 2f),
                Color.FromArgb(0, Tokens.CardHighlight.R, Tokens.CardHighlight.G, Tokens.CardHighlight.B),
                Color.FromArgb(0, Tokens.CardHighlight.R, Tokens.CardHighlight.G, Tokens.CardHighlight.B),
                LinearGradientMode.Horizontal))
            {
                hl.InterpolationColors = new ColorBlend(3)
                {
                    Colors = new[]
                    {
                        Color.FromArgb(0, 255, 255, 255),
                        Tokens.CardHighlight,
                        Color.FromArgb(0, 255, 255, 255)
                    },
                    Positions = new[] { 0f, 0.5f, 1f }
                };
                using (var hp = new Pen(hl, 1f))
                    g.DrawLine(hp, rect.X + r * 0.65f, rect.Y + 1f, rect.Right - r * 0.65f, rect.Y + 1f);
            }

            if (RowSeparatorYs != null)
            {
                using (var sp = new Pen(Tokens.Separator, 1f))
                {
                    foreach (int sy in RowSeparatorYs)
                        g.DrawLine(sp, SeparatorInset, sy + 0.5f, Width - SeparatorInset, sy + 0.5f);
                }
            }
        }
    }

    // Glasmio iOS 27 elastic pill switch (#30D158 / #34C759 track + elevated white thumb)
    class GlasmioSwitch : Control
    {
        private bool _checked;
        private float _pos;
        private bool _hover;
        private bool _pressed;
        private GlasmioConsoleTokens _t;
        private Color _hostBg;
        private readonly System.Windows.Forms.Timer _anim;
        private readonly float _s;
        public event EventHandler CheckedChanged;

        public GlasmioSwitch(float dpiScale)
        {
            _s = dpiScale;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            TabStop = true;
            _anim = new System.Windows.Forms.Timer { Interval = 16 };
            _anim.Tick += (s, e) =>
            {
                float target = _checked ? 1f : 0f;
                if (Native.PrefersReducedMotion() || Math.Abs(_pos - target) < 0.01f)
                {
                    _pos = target;
                    _anim.Stop();
                }
                else
                {
                    _pos += (target - _pos) * 0.28f;
                }
                Invalidate();
            };
        }

        public bool Checked
        {
            get { return _checked; }
            set
            {
                if (_checked == value) return;
                _checked = value;
                if (Native.PrefersReducedMotion() || !IsHandleCreated) { _pos = _checked ? 1f : 0f; Invalidate(); }
                else if (!_anim.Enabled) _anim.Start();
            }
        }

        public void SetCheckedSilent(bool v)
        {
            _checked = v;
            _pos = v ? 1f : 0f;
            _anim.Stop();
            Invalidate();
        }

        public void SetTokens(GlasmioConsoleTokens t, Color hostBg)
        {
            _t = t; _hostBg = hostBg; BackColor = hostBg; Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _anim.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; _pressed = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left && Enabled) { Focus(); _pressed = true; Invalidate(); } }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_pressed)
            {
                _pressed = false;
                if (Enabled && ClientRectangle.Contains(e.Location)) Toggle();
                else Invalidate();
            }
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if ((e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) && Enabled) { Toggle(); e.Handled = true; }
            base.OnKeyDown(e);
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        private void Toggle()
        {
            Checked = !_checked;
            if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(_hostBg);

            float tw = Math.Min(Width - 4f, 44f * _s);
            float th = Math.Min(Height - 4f, 24f * _s);
            float tx = (Width - tw) * 0.5f;
            float ty = (Height - th) * 0.5f;
            var trackRect = new RectangleF(tx, ty, tw, th);

            Color trackCol = Gfx.Lerp(_t.SwitchOff, _t.SwitchOn, _pos);
            if (!Enabled) trackCol = Gfx.WithAlpha(trackCol, 110);
            if (_hover && Enabled) trackCol = Gfx.Lerp(trackCol, Color.White, _t.IsDark ? 0.08f : 0.05f);

            using (var tp = Gfx.RoundRect(trackRect, th * 0.5f))
            using (var tb = new SolidBrush(trackCol))
                g.FillPath(tb, tp);

            // Soft focus ring
            if (Focused)
            {
                var fr = new RectangleF(tx - 2f, ty - 2f, tw + 4f, th + 4f);
                using (var fp = Gfx.RoundRect(fr, (th + 4f) * 0.5f))
                using (var pen = new Pen(Gfx.WithAlpha(_t.Accent, 190), 1.5f))
                    g.DrawPath(pen, fp);
            }

            // Glasmio elongated capsule thumb (26x20 scaled, stretches slightly when pressed)
            float pad = 2.0f * _s;
            float thumbH = th - pad * 2f;
            float thumbW = thumbH * (_pressed ? 1.42f : 1.24f);
            float travel = Math.Max(0f, tw - pad * 2f - thumbW);
            float thumbX = tx + pad + travel * _pos;
            float thumbY = ty + pad;
            var thumbRect = new RectangleF(thumbX, thumbY, thumbW, thumbH);

            // Soft drop shadow beneath pill thumb
            var shRect = new RectangleF(thumbX, thumbY + 1.2f * _s, thumbW, thumbH);
            using (var sp = Gfx.RoundRect(shRect, thumbH * 0.5f))
            using (var sb = new SolidBrush(Color.FromArgb(_t.IsDark ? 72 : 42, 0, 0, 0)))
                g.FillPath(sb, sp);

            using (var kp = Gfx.RoundRect(thumbRect, thumbH * 0.5f))
            using (var kb = new SolidBrush(Enabled ? Color.White : Color.FromArgb(200, 255, 255, 255)))
            using (var kpen = new Pen(Color.FromArgb(28, 0, 0, 0), 0.7f))
            {
                g.FillPath(kb, kp);
                g.DrawPath(kpen, kp);
            }
        }
    }

    // Glasmio iOS 27 continuous slider (sleek track + accent fill + white capsule thumb + live badge)
    class GlasmioSlider : Control
    {
        private int _min, _max = 100, _val = 50;
        private bool _dragging, _hover;
        private GlasmioConsoleTokens _t;
        private Color _hostBg;
        private readonly float _s;
        public string Suffix = "";
        public bool ShowValueBadge = true;
        public event EventHandler ValueChanged;
        public event EventHandler ValueCommitted;

        public GlasmioSlider(float dpiScale)
        {
            _s = dpiScale;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        public int Minimum { get { return _min; } set { _min = value; Invalidate(); } }
        public int Maximum { get { return _max; } set { _max = Math.Max(_min + 1, value); Invalidate(); } }
        public int Value
        {
            get { return _val; }
            set { _val = Math.Max(_min, Math.Min(_max, value)); Invalidate(); }
        }

        public void SetTokens(GlasmioConsoleTokens t, Color hostBg)
        {
            _t = t; _hostBg = hostBg; BackColor = hostBg; Invalidate();
        }

        private float BadgeWidth()
        {
            if (!ShowValueBadge) return 0f;
            if (Width < 185f * _s)
                return string.IsNullOrEmpty(Suffix) ? 28f * _s : 34f * _s;
            return 44f * _s;
        }

        private RectangleF TrackArea()
        {
            float badgeW = BadgeWidth();
            float thumbW = 24f * _s;
            float left = thumbW * 0.5f + 2f;
            float right = Width - badgeW - thumbW * 0.5f - (ShowValueBadge ? 5f * _s : 2f);
            float trackH = Math.Max(4f, 5.5f * _s);
            return new RectangleF(left, (Height - trackH) * 0.5f, Math.Max(20f, right - left), trackH);
        }

        private void UpdateFromX(int mx)
        {
            var ta = TrackArea();
            float p = Math.Max(0f, Math.Min(1f, (mx - ta.X) / ta.Width));
            int nv = _min + (int)Math.Round(p * (_max - _min));
            if (nv != _val)
            {
                _val = nv;
                Invalidate();
                Update(); // zero-frame thumb paint latency during fast drags
                if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
            }
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && Enabled)
            {
                Focus();
                _dragging = true;
                Capture = true;
                UpdateFromX(e.X);
                Invalidate();
            }
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging) UpdateFromX(e.X);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_dragging)
            {
                _dragging = false;
                Capture = false;
                Invalidate();
                if (ValueCommitted != null) ValueCommitted(this, EventArgs.Empty);
            }
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!Enabled) return;
            int step = Math.Max(1, (_max - _min) / 30);
            int nv = Math.Max(_min, Math.Min(_max, _val + (e.Delta > 0 ? step : -step)));
            if (nv != _val)
            {
                _val = nv;
                Invalidate();
                Update();
                if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
                if (ValueCommitted != null) ValueCommitted(this, EventArgs.Empty);
            }
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            int step = Math.Max(1, e.Shift ? (_max - _min) / 10 : 1);
            int nv = _val;
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Down) nv = Math.Max(_min, _val - step);
            else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Up) nv = Math.Min(_max, _val + step);
            else { base.OnKeyDown(e); return; }
            if (nv != _val)
            {
                _val = nv;
                Invalidate();
                Update();
                if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
                if (ValueCommitted != null) ValueCommitted(this, EventArgs.Empty);
            }
            e.Handled = true;
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(_hostBg);

            var ta = TrackArea();
            float p = _max > _min ? (float)(_val - _min) / (_max - _min) : 0f;
            float thumbX = ta.X + p * ta.Width;

            // Track background
            using (var tp = Gfx.RoundRect(ta, ta.Height * 0.5f))
            using (var tb = new SolidBrush(_t.TrackBg))
                g.FillPath(tb, tp);

            // Active fill
            float fillW = Math.Max(ta.Height, thumbX - ta.X);
            if (p > 0.005f)
            {
                var fillRect = new RectangleF(ta.X, ta.Y, Math.Min(ta.Width, fillW), ta.Height);
                using (var fp = Gfx.RoundRect(fillRect, ta.Height * 0.5f))
                using (var fb = new SolidBrush(Enabled ? _t.Accent : _t.TextTertiary))
                    g.FillPath(fb, fp);
            }

            // Capsule white thumb (Glasmio 26x17 feel, gently scales while dragging)
            float tw = (_dragging ? 27f : (_hover ? 25f : 23f)) * _s;
            float th = (_dragging ? 18.5f : (_hover ? 17f : 15.5f)) * _s;
            var thumbRect = new RectangleF(thumbX - tw * 0.5f, (Height - th) * 0.5f, tw, th);

            if (Focused)
            {
                var fr = new RectangleF(thumbRect.X - 2.5f, thumbRect.Y - 2.5f, thumbRect.Width + 5f, thumbRect.Height + 5f);
                using (var fp = Gfx.RoundRect(fr, fr.Height * 0.5f))
                using (var pen = new Pen(Gfx.WithAlpha(_t.Accent, 180), 1.4f))
                    g.DrawPath(pen, fp);
            }

            var shRect = new RectangleF(thumbRect.X, thumbRect.Y + 1.5f * _s, thumbRect.Width, thumbRect.Height);
            using (var sp = Gfx.RoundRect(shRect, th * 0.5f))
            using (var sb = new SolidBrush(Color.FromArgb(_t.IsDark ? 88 : 44, 0, 0, 0)))
                g.FillPath(sb, sp);

            using (var kp = Gfx.RoundRect(thumbRect, th * 0.5f))
            using (var kb = new SolidBrush(Color.White))
            using (var kpen = new Pen(Color.FromArgb(30, 0, 0, 0), 0.7f))
            { g.FillPath(kb, kp); g.DrawPath(kpen, kp); }

            // Right-aligned live tabular value label
            if (ShowValueBadge)
            {
                float bw = BadgeWidth();
                string txt = _val + Suffix;
                var valRect = new RectangleF(Width - bw, 0f, bw - 2f, Height);
                using (var vf = new Font("Cascadia Mono", Math.Max(10f, 11f * _s), FontStyle.Regular, GraphicsUnit.Pixel))
                using (var vb = new SolidBrush(_dragging ? _t.Accent : _t.TextSecondary))
                {
                    g.DrawString(txt, vf, vb, valRect, Gfx.FmtFarCenter);
                }
            }
        }
    }

    // Glasmio iOS 27 capsule segmented control with smooth sliding pill thumb
    class GlasmioSegmentedControl : Control
    {
        private string[] _items = new string[0];
        private int _selected;
        private float _thumbPos;
        private int _hoverIdx = -1;
        private GlasmioConsoleTokens _t;
        private Color _hostBg;
        private readonly float _s;
        private readonly System.Windows.Forms.Timer _anim;
        public event EventHandler SelectedIndexChanged;

        public GlasmioSegmentedControl(float dpiScale, string[] items)
        {
            _s = dpiScale;
            _items = items ?? new string[0];
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            TabStop = true;
            _anim = new System.Windows.Forms.Timer { Interval = 16 };
            _anim.Tick += (s, e) =>
            {
                float target = _selected;
                if (Native.PrefersReducedMotion() || Math.Abs(_thumbPos - target) < 0.01f)
                {
                    _thumbPos = target;
                    _anim.Stop();
                }
                else
                {
                    _thumbPos += (target - _thumbPos) * 0.28f;
                }
                Invalidate();
            };
        }

        public int SelectedIndex
        {
            get { return _selected; }
            set
            {
                int nv = Math.Max(0, Math.Min(Math.Max(0, _items.Length - 1), value));
                if (_selected == nv) return;
                _selected = nv;
                if (Native.PrefersReducedMotion() || !IsHandleCreated) { _thumbPos = _selected; Invalidate(); }
                else if (!_anim.Enabled) _anim.Start();
            }
        }

        public void SetSelectedSilent(int idx)
        {
            _selected = Math.Max(0, Math.Min(Math.Max(0, _items.Length - 1), idx));
            _thumbPos = _selected;
            _anim.Stop();
            Invalidate();
        }

        public void SetTokens(GlasmioConsoleTokens t, Color hostBg)
        {
            _t = t; _hostBg = hostBg; BackColor = hostBg; Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _anim.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_items.Length == 0 || Width <= 0) return;
            int idx = Math.Max(0, Math.Min(_items.Length - 1, (int)((float)e.X / Width * _items.Length)));
            if (idx != _hoverIdx) { _hoverIdx = idx; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hoverIdx = -1; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || !Enabled || _items.Length == 0) return;
            Focus();
            int idx = Math.Max(0, Math.Min(_items.Length - 1, (int)((float)e.X / Width * _items.Length)));
            if (idx != _selected)
            {
                SelectedIndex = idx;
                if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
            }
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (!Enabled || _items.Length == 0) return;
            int nv = _selected;
            if (e.KeyCode == Keys.Left) nv = Math.Max(0, _selected - 1);
            else if (e.KeyCode == Keys.Right) nv = Math.Min(_items.Length - 1, _selected + 1);
            else { base.OnKeyDown(e); return; }
            if (nv != _selected)
            {
                SelectedIndex = nv;
                if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
            }
            e.Handled = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(_hostBg);

            var rect = new RectangleF(0.5f, 0.5f, Width - 2f, Height - 2f);
            float r = rect.Height * 0.5f;
            using (var bgp = Gfx.RoundRect(rect, r))
            using (var bgb = new SolidBrush(_t.SegmentedBg))
                g.FillPath(bgb, bgp);

            if (_items.Length == 0) return;
            float pad = 2.5f * _s;
            float segW = (rect.Width - pad * 2f) / _items.Length;
            float thumbX = rect.X + pad + _thumbPos * segW;
            var thumbRect = new RectangleF(thumbX, rect.Y + pad, segW, rect.Height - pad * 2f);

            // Elevated glass thumb pill
            var shRect = new RectangleF(thumbRect.X, thumbRect.Y + 1f * _s, thumbRect.Width, thumbRect.Height);
            using (var sp = Gfx.RoundRect(shRect, thumbRect.Height * 0.5f))
            using (var sb = new SolidBrush(Color.FromArgb(_t.IsDark ? 64 : 28, 0, 0, 0)))
                g.FillPath(sb, sp);

            using (var tp = Gfx.RoundRect(thumbRect, thumbRect.Height * 0.5f))
            using (var tb = new SolidBrush(Enabled ? _t.SegmentedThumb : Gfx.WithAlpha(_t.SegmentedThumb, 120)))
            using (var tpen = new Pen(_t.SegmentedThumbBorder, 0.9f))
            { g.FillPath(tb, tp); g.DrawPath(tpen, tp); }

            // Segment labels
            float fontSize = Math.Max(10f, 11.2f * _s);
            for (int i = 0; i < _items.Length; i++)
            {
                bool sel = i == _selected;
                bool hov = i == _hoverIdx && !sel && Enabled;
                var cell = new RectangleF(rect.X + pad + i * segW, rect.Y, segW, rect.Height);
                Color col = !Enabled ? _t.TextTertiary : (sel ? _t.TextPrimary : (hov ? _t.TextPrimary : _t.TextSecondary));
                using (var f = new Font("Microsoft YaHei UI", fontSize, sel ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
                using (var b = new SolidBrush(col))
                {
                    g.DrawString(_items[i], f, b, cell, Gfx.FmtCenterEllipsisNoWrap);
                }
            }
        }
    }

    // Glasmio capsule Glass / Glass Prominent button
    class GlasmioButton : Control
    {
        public bool Prominent;
        public bool Destructive;
        public bool Capsule = true;
        public string TagData;
        private bool _hover, _pressed;
        private GlasmioConsoleTokens _t;
        private Color _hostBg;
        private readonly float _s;

        public GlasmioButton(float dpiScale, string text)
        {
            _s = dpiScale;
            Text = text;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        public void SetTokens(GlasmioConsoleTokens t, Color hostBg)
        {
            _t = t; _hostBg = hostBg; BackColor = hostBg; Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; _pressed = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left && Enabled) { Focus(); _pressed = true; Invalidate(); } }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_pressed)
            {
                _pressed = false;
                Invalidate();
            }
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if ((e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) && Enabled) { OnClick(EventArgs.Empty); e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(_hostBg);

            var rect = new RectangleF(0.5f, 0.5f, Width - 2f, Height - 2f);
            float r = Capsule ? rect.Height * 0.5f : Math.Min(10f * _s, rect.Height * 0.35f);

            Color fill, fg, border;
            if (!Enabled)
            {
                fill = Gfx.WithAlpha(_t.ButtonBg, 120);
                fg = _t.TextTertiary;
                border = Gfx.WithAlpha(_t.ButtonBorder, 70);
            }
            else if (Prominent)
            {
                fill = _pressed ? Gfx.Lerp(_t.Accent, Color.Black, 0.14f) : (_hover ? Gfx.Lerp(_t.Accent, Color.White, 0.14f) : _t.Accent);
                fg = _t.OnAccent;
                border = Color.FromArgb(65, 255, 255, 255);
            }
            else if (Destructive)
            {
                fill = _pressed ? Gfx.WithAlpha(_t.Danger, 72) : (_hover ? Gfx.WithAlpha(_t.Danger, 44) : _t.ButtonBg);
                fg = _hover ? (_t.IsDark ? Color.White : _t.Danger) : _t.Danger;
                border = _hover ? Gfx.WithAlpha(_t.Danger, 110) : _t.ButtonBorder;
            }
            else
            {
                fill = _pressed ? Gfx.Lerp(_t.ButtonHover, Color.Black, 0.08f) : (_hover ? _t.ButtonHover : _t.ButtonBg);
                fg = _t.TextPrimary;
                border = _hover ? Gfx.WithAlpha(_t.Accent, 110) : _t.ButtonBorder;
            }

            using (var p = Gfx.RoundRect(rect, r))
            using (var fb = new SolidBrush(fill))
            using (var pen = new Pen(border, 1f))
            { g.FillPath(fb, p); g.DrawPath(pen, p); }

            // Top glass sheen for Prominent buttons
            if (Prominent && Enabled)
            {
                using (var p = Gfx.RoundRect(rect, r))
                {
                    g.SetClip(p);
                    using (var sheen = new LinearGradientBrush(new RectangleF(rect.X, rect.Y, rect.Width, rect.Height * 0.5f),
                        Color.FromArgb(60, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), LinearGradientMode.Vertical))
                        g.FillRectangle(sheen, rect.X, rect.Y, rect.Width, rect.Height * 0.5f);
                    g.ResetClip();
                }
            }

            using (var f = new Font("Microsoft YaHei UI", Math.Max(10.5f, 11.2f * _s), Prominent ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
            using (var b = new SolidBrush(fg))
            {
                g.DrawString(Text, f, b, rect, Gfx.FmtCenterEllipsisNoWrap);
            }
        }
    }

    // Glasmio inset grouped ordered metric list (replaces ugly native WinForms ListBox)
    class GlasmioMetricList : Control
    {
        private readonly List<string> _ids = new List<string>();
        private int _selected = -1;
        private int _hoverIdx = -1;
        private int _scrollOffset;
        private GlasmioConsoleTokens _t;
        private Color _hostBg;
        private readonly float _s;
        public event EventHandler SelectedIndexChanged;

        public GlasmioMetricList(float dpiScale)
        {
            _s = dpiScale;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        private float RowH { get { return 30f * _s; } }

        public int SelectedIndex
        {
            get { return _selected; }
            set
            {
                int nv = _ids.Count == 0 ? -1 : Math.Max(0, Math.Min(_ids.Count - 1, value));
                _selected = nv;
                EnsureVisible(_selected);
                Invalidate();
                if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
            }
        }

        public void SetItems(IEnumerable<string> metricIds, int keepSelected)
        {
            _ids.Clear();
            if (metricIds != null) _ids.AddRange(metricIds);
            _selected = _ids.Count == 0 ? -1 : Math.Max(0, Math.Min(_ids.Count - 1, keepSelected >= 0 ? keepSelected : 0));
            ClampScroll();
            EnsureVisible(_selected);
            Invalidate();
        }

        public void SetTokens(GlasmioConsoleTokens t, Color hostBg)
        {
            _t = t; _hostBg = hostBg; BackColor = hostBg; Invalidate();
        }

        private void ClampScroll()
        {
            int maxOff = Math.Max(0, (int)Math.Ceiling(_ids.Count - (Height - 8f) / RowH));
            _scrollOffset = Math.Max(0, Math.Min(maxOff, _scrollOffset));
        }

        private void EnsureVisible(int idx)
        {
            if (idx < 0) return;
            int vis = Math.Max(1, (int)Math.Floor((Height - 8f) / RowH));
            if (idx < _scrollOffset) _scrollOffset = idx;
            else if (idx >= _scrollOffset + vis) _scrollOffset = idx - vis + 1;
            ClampScroll();
        }

        private int HitIndex(int y)
        {
            int idx = _scrollOffset + (int)Math.Floor((y - 4f) / RowH);
            if (idx < 0 || idx >= _ids.Count) return -1;
            return idx;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = HitIndex(e.Y);
            if (idx != _hoverIdx) { _hoverIdx = idx; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hoverIdx = -1; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            int idx = HitIndex(e.Y);
            if (idx >= 0) SelectedIndex = idx;
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            _scrollOffset += e.Delta > 0 ? -1 : 1;
            ClampScroll();
            Invalidate();
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (_ids.Count == 0) return;
            if (e.KeyCode == Keys.Up) { SelectedIndex = Math.Max(0, _selected - 1); e.Handled = true; }
            else if (e.KeyCode == Keys.Down) { SelectedIndex = Math.Min(_ids.Count - 1, _selected + 1); e.Handled = true; }
            else base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(_hostBg);

            var bgRect = new RectangleF(0.5f, 0.5f, Width - 2f, Height - 2f);
            float rad = 12f * _s;
            using (var bp = Gfx.RoundRect(bgRect, rad))
            using (var bb = new SolidBrush(_t.SegmentedBg))
            using (var bpen = new Pen(_t.CardBorder, 1f))
            { g.FillPath(bb, bp); g.DrawPath(bpen, bp); }

            if (_ids.Count == 0) return;
            float rh = RowH;
            int vis = Math.Max(1, (int)Math.Ceiling((Height - 8f) / rh));

            using (var bp = Gfx.RoundRect(new RectangleF(2f, 2f, Width - 5f, Height - 5f), Math.Max(4f, rad - 2f)))
            {
                g.SetClip(bp);
                for (int k = 0; k < vis; k++)
                {
                    int idx = _scrollOffset + k;
                    if (idx >= _ids.Count) break;
                    float ry = 4f + k * rh;
                    if (ry >= Height - 3f) break;
                    bool sel = idx == _selected;
                    bool hov = idx == _hoverIdx && !sel;
                    var rowRect = new RectangleF(5f * _s, ry + 1f, Width - 10f * _s, rh - 2f);

                    if (sel || hov)
                    {
                        using (var rp = Gfx.RoundRect(rowRect, 8f * _s))
                        using (var rb = new SolidBrush(sel ? _t.RowSelected : _t.RowHover))
                        using (var rpen = new Pen(sel ? Gfx.WithAlpha(_t.Accent, 140) : Color.Transparent, 1f))
                        { g.FillPath(rb, rp); if (sel) g.DrawPath(rpen, rp); }
                    }

                    // Order badge pill
                    float bsz = 18f * _s;
                    var badge = new RectangleF(rowRect.X + 8f * _s, rowRect.Y + (rowRect.Height - bsz) * 0.5f, bsz, bsz);
                    using (var np = Gfx.RoundRect(badge, bsz * 0.5f))
                    using (var nb = new SolidBrush(sel ? _t.Accent : _t.ButtonBg))
                        g.FillPath(nb, np);
                    using (var nf = new Font("Cascadia Mono", Math.Max(9f, 9.8f * _s), FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var ntb = new SolidBrush(sel ? _t.OnAccent : _t.TextSecondary))
                    {
                        g.DrawString((idx + 1).ToString(), nf, ntb, badge, Gfx.FmtCenter);
                    }

                    // Metric title
                    string title = MetricCatalog.Title(_ids[idx]);
                    var txtRect = new RectangleF(badge.Right + 10f * _s, rowRect.Y, rowRect.Right - badge.Right - 44f * _s, rowRect.Height);
                    using (var tf = new Font("Microsoft YaHei UI", Math.Max(10.5f, 11.5f * _s), sel ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
                    using (var tb = new SolidBrush(_t.TextPrimary))
                    {
                        g.DrawString(title, tf, tb, txtRect, Gfx.FmtMidEllipsisNoWrap);
                    }

                    // Subtle grab lines on right (iOS 27 Lists.webp style)
                    float gx = rowRect.Right - 22f * _s;
                    float gy = rowRect.Y + rowRect.Height * 0.5f;
                    using (var gp = new Pen(Gfx.WithAlpha(sel ? _t.Accent : _t.TextTertiary, 180), 1.3f))
                    {
                        g.DrawLine(gp, gx, gy - 3.5f * _s, gx + 12f * _s, gy - 3.5f * _s);
                        g.DrawLine(gp, gx, gy, gx + 12f * _s, gy);
                        g.DrawLine(gp, gx, gy + 3.5f * _s, gx + 12f * _s, gy + 3.5f * _s);
                    }
                }
                g.ResetClip();
            }

            // Minimal scroll indicator when overflowing
            int totalVis = Math.Max(1, (int)Math.Floor((Height - 8f) / rh));
            if (_ids.Count > totalVis)
            {
                float barAreaH = Height - 14f;
                float thumbH = Math.Max(18f, barAreaH * totalVis / _ids.Count);
                float maxOff = Math.Max(1, _ids.Count - totalVis);
                float thumbY = 7f + (barAreaH - thumbH) * (_scrollOffset / maxOff);
                using (var sp = Gfx.RoundRect(new RectangleF(Width - 6f, thumbY, 3f, thumbH), 1.5f))
                using (var sb = new SolidBrush(Gfx.WithAlpha(_t.TextSecondary, 110)))
                    g.FillPath(sb, sp);
            }
        }
    }

    // =========================================================================
    // Glasmio iOS 27 Settings Console (3-tab navigation, zero native chrome flaws)
    // =========================================================================
    class SettingsForm : Form
    {
        private readonly DeskManager _mgr;
        private readonly float _s;
        private GlasmioConsoleTokens _t;

        private Panel _header, _footer;
        private GlasmioSegmentedControl _tabs;
        private Panel[] _pages;
        private int _activeTab;
        private Label _titleLbl, _subLbl, _footerHint;
        private Panel _themeBadge;
        private GlasmioButton _doneBtn;

        // Tab 0: Appearance & Glass
        private readonly List<Panel> _themeCards = new List<Panel>();
        private GlasmioSegmentedControl _layoutSeg;
        private GlasmioSlider _opSlider, _radSlider, _fontSlider, _refractSlider, _blurSlider, _chromaSlider;
        private GlasmioSwitch _swCompact, _swBoostWhite;

        // Tab 1: Display & Interaction
        private GlasmioSegmentedControl _refreshSeg, _contrastSeg;
        private GlasmioSwitch _swTop, _swLock, _swBorderless, _swClickThrough, _swGrid, _swBadge, _swPeak, _swAuto, _swPointerFx, _swAutoContrast;

        // Tab 2: Metrics & Dock
        private GlasmioMetricList _metricList;
        private GlasmioCardPanel _addCard;
        private Label _allAddedLbl;
        private readonly List<GlasmioButton> _addChips = new List<GlasmioButton>();
        private GlasmioButton _btnUp, _btnDown, _btnRemove, _btnReset;

        private readonly List<GlasmioCardPanel> _cards = new List<GlasmioCardPanel>();
        private readonly List<Label> _sectionLabels = new List<Label>();
        private bool _loading;

        public SettingsForm(DeskManager mgr)
        {
            _mgr = mgr;
            using (var g = CreateGraphics()) _s = Math.Max(1f, g.DpiX / 96f);
            _t = GlasmioConsoleTokens.FromTheme(_mgr.Config.Theme);

            Text = "DeskPulse 控制台与设置";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;

            var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            int targetW = Math.Min(S(584), wa.Width - 32);
            int targetH = Math.Min(S(616), wa.Height - 56);
            ClientSize = new Size(Math.Max(S(520), targetW), Math.Max(S(460), targetH));
            KeyPreview = true;
            ShowInTaskbar = true;

            BuildUI();
            ApplyThemeColors();
            LoadValues();
            SwitchTab(0);
        }

        private int S(float v) { return (int)Math.Round(v * _s); }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.ApplyTitleBarMode(Handle, _t.IsDark);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { Close(); e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _mgr.FlushPendingSave();
            base.OnFormClosing(e);
        }

        private void BuildUI()
        {
            int cw = ClientSize.Width;
            int ch = ClientSize.Height;
            int padX = S(18);
            int w = cw - padX * 2;

            // ---- Fixed Header ----
            int headerH = S(96);
            _header = new Panel { Location = new Point(0, 0), Size = new Size(cw, headerH) };
            _header.Paint += (s, e) =>
            {
                using (var p = new Pen(_t.Separator, 1f))
                    e.Graphics.DrawLine(p, 0, headerH - 1, cw, headerH - 1);
            };
            Controls.Add(_header);

            _titleLbl = new Label
            {
                Text = "DeskPulse 控制台",
                Location = new Point(padX, S(12)),
                Size = new Size(w - S(120), S(28)),
                Font = new Font("Microsoft YaHei UI", S(19f), FontStyle.Bold, GraphicsUnit.Pixel),
                TextAlign = ContentAlignment.MiddleLeft
            };
            _header.Controls.Add(_titleLbl);

            _themeBadge = new Panel
            {
                Location = new Point(cw - padX - S(104), S(16)),
                Size = new Size(S(104), S(22))
            };
            _themeBadge.Paint += ThemeBadge_Paint;
            _header.Controls.Add(_themeBadge);

            _subLbl = new Label
            {
                Text = "Glasmio iOS 27 液态玻璃风格 · 实时桌面监控设置",
                Location = new Point(padX, S(38)),
                Size = new Size(w, S(16)),
                Font = new Font("Microsoft YaHei UI", S(10.5f), FontStyle.Regular, GraphicsUnit.Pixel),
                TextAlign = ContentAlignment.MiddleLeft
            };
            _header.Controls.Add(_subLbl);

            _tabs = new GlasmioSegmentedControl(_s, new[] { "外观与质感", "显示与交互", "指标与停靠" })
            {
                Location = new Point(padX, S(59)),
                Size = new Size(w, S(30)),
                AccessibleName = "控制台分页"
            };
            _tabs.SelectedIndexChanged += (s, e) => SwitchTab(_tabs.SelectedIndex);
            _header.Controls.Add(_tabs);

            // ---- Fixed Footer ----
            int footerH = S(52);
            _footer = new Panel { Location = new Point(0, ch - footerH), Size = new Size(cw, footerH) };
            _footer.Paint += (s, e) =>
            {
                using (var p = new Pen(_t.Separator, 1f))
                    e.Graphics.DrawLine(p, 0, 0, cw, 0);
            };
            Controls.Add(_footer);

            _footerHint = new Label
            {
                Text = "所有调节实时生效并自动保存 · Esc 关闭控制台",
                Location = new Point(padX, S(16)),
                Size = new Size(w - S(116), S(20)),
                Font = new Font("Microsoft YaHei UI", S(10.5f), FontStyle.Regular, GraphicsUnit.Pixel),
                TextAlign = ContentAlignment.MiddleLeft
            };
            _footer.Controls.Add(_footerHint);

            _doneBtn = new GlasmioButton(_s, "完成")
            {
                Location = new Point(cw - padX - S(96), S(10)),
                Size = new Size(S(96), S(32)),
                Prominent = true,
                AccessibleName = "完成"
            };
            _doneBtn.Click += (s, e) => Close();
            _footer.Controls.Add(_doneBtn);

            // ---- 3 Tab Pages ----
            int pageY = headerH;
            int pageH = Math.Max(S(240), ch - headerH - footerH);
            _pages = new Panel[3];
            for (int i = 0; i < 3; i++)
            {
                var pg = new Panel
                {
                    Location = new Point(0, pageY),
                    Size = new Size(cw, pageH),
                    AutoScroll = true,
                    Visible = (i == 0)
                };
                _pages[i] = pg;
                Controls.Add(pg);
            }

            BuildAppearanceTab(_pages[0], padX, w);
            BuildBehaviorTab(_pages[1], padX, w);
            BuildMetricsTab(_pages[2], padX, w);
        }

        private void SwitchTab(int idx)
        {
            _activeTab = Math.Max(0, Math.Min(2, idx));
            for (int i = 0; i < _pages.Length; i++)
                _pages[i].Visible = (i == _activeTab);
            _tabs.SetSelectedSilent(_activeTab);
        }

        private Label AddSection(Panel page, string text, int x, int y, int w)
        {
            var lbl = new Label
            {
                Text = text,
                Location = new Point(x + S(6), y),
                Size = new Size(w - S(12), S(16)),
                Font = new Font("Microsoft YaHei UI", S(10.5f), FontStyle.Bold, GraphicsUnit.Pixel),
                Tag = "muted"
            };
            _sectionLabels.Add(lbl);
            page.Controls.Add(lbl);
            return lbl;
        }

        private GlasmioCardPanel AddCard(Panel page, int x, int y, int w, int h, int[] sepYs)
        {
            var card = new GlasmioCardPanel
            {
                Location = new Point(x, y),
                Size = new Size(w, h),
                RadiusPx = S(16),
                RowSeparatorYs = sepYs,
                SeparatorInset = S(14)
            };
            _cards.Add(card);
            page.Controls.Add(card);
            return card;
        }

        private Label MakeCardLabel(string text, int x, int y, int w, int h, bool bold, bool muted)
        {
            return new Label
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(w, h),
                Font = new Font("Microsoft YaHei UI", S(muted ? 10.5f : 11.2f), bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel),
                TextAlign = ContentAlignment.MiddleLeft,
                Tag = muted ? "muted" : "text"
            };
        }

        private void BuildAppearanceTab(Panel page, int padX, int w)
        {
            int y = S(10);
            AddSection(page, "主题配色", padX, y, w);
            y += S(17);

            // 3x2 Theme card grid inside a clean card shell
            int tGap = S(7), tPad = S(8);
            int cols = 3, count = ThemePalette.Order.Length;
            int rows = (count + cols - 1) / cols;
            int tw = (w - tPad * 2 - tGap * (cols - 1)) / cols;
            int th = S(44);
            int tCardH = tPad * 2 + rows * th + (rows - 1) * tGap;
            var themeContainer = AddCard(page, padX, y, w, tCardH, null);
            for (int i = 0; i < count; i++)
            {
                string tid = ThemePalette.Order[i];
                var tk = ThemePalette.Get(tid);
                int col = i % cols, row = i / cols;
                var tc = new Panel
                {
                    Location = new Point(tPad + col * (tw + tGap), tPad + row * (th + tGap)),
                    Size = new Size(tw, th),
                    Tag = tid,
                    Cursor = Cursors.Hand,
                    AccessibleName = "主题 " + tk.Name
                };
                tc.Paint += ThemeCard_Paint;
                tc.MouseDown += (s, e) =>
                {
                    if (e.Button != MouseButtons.Left || _mgr.Config.Theme == tid) return;
                    _mgr.Config.Theme = tid;
                    _mgr.RefreshAllVisuals(false);
                };
                _themeCards.Add(tc);
                themeContainer.Controls.Add(tc);
            }
            y += tCardH + S(10);

            // Layout & Glass Sliders Card
            AddSection(page, "布局与透明质感", padX, y, w);
            y += S(17);
            int r1 = S(36), r2 = S(32), r3 = S(32), r4 = S(32), r5 = S(34);
            int layoutCardH = r1 + r2 + r3 + r4 + r5;
            var lCard = AddCard(page, padX, y, w, layoutCardH, new[] { r1, r1 + r2, r1 + r2 + r3, r1 + r2 + r3 + r4 });
            int lx = S(14), lw = S(112), cx = S(130), cw = w - cx - S(14);

            // Row 1: Layout Segmented Control
            lCard.Controls.Add(MakeCardLabel("布局模式", lx, S(6), lw, S(24), false, false));
            _layoutSeg = new GlasmioSegmentedControl(_s, new[] { "垂直面板", "双列网格", "横向状态栏" })
            {
                Location = new Point(cx, S(5)),
                Size = new Size(cw, S(26)),
                AccessibleName = "面板布局模式"
            };
            _layoutSeg.SelectedIndexChanged += (s, e) =>
            {
                if (_loading) return;
                string[] modes = new[] { "vertical", "grid", "horizontal" };
                _mgr.SetLayoutMode(modes[_layoutSeg.SelectedIndex]);
            };
            lCard.Controls.Add(_layoutSeg);

            // Row 2: Opacity Slider
            int ry = r1;
            lCard.Controls.Add(MakeCardLabel("背景不透明度", lx, ry + S(4), lw, S(24), false, false));
            _opSlider = new GlasmioSlider(_s) { Location = new Point(cx, ry + S(3)), Size = new Size(cw, S(26)), Minimum = 25, Maximum = 96, Suffix = "%", AccessibleName = "背景不透明度" };
            _opSlider.ValueChanged += (s, e) => { if (_loading) return; _mgr.Config.Opacity = _opSlider.Value / 100.0; _mgr.PreviewVisualFast(); };
            _opSlider.ValueCommitted += (s, e) => { if (_loading) return; _mgr.CommitVisualSave(false); };
            lCard.Controls.Add(_opSlider);

            // Row 3: Card Radius Slider
            ry += r2;
            lCard.Controls.Add(MakeCardLabel("圆角半径", lx, ry + S(4), lw, S(24), false, false));
            _radSlider = new GlasmioSlider(_s) { Location = new Point(cx, ry + S(3)), Size = new Size(cw, S(26)), Minimum = 4, Maximum = 26, Suffix = "px", AccessibleName = "圆角半径" };
            _radSlider.ValueChanged += (s, e) => { if (_loading) return; _mgr.Config.CardRadius = _radSlider.Value; _mgr.PreviewVisualFast(); };
            _radSlider.ValueCommitted += (s, e) => { if (_loading) return; _mgr.CommitVisualSave(false); };
            lCard.Controls.Add(_radSlider);

            // Row 4: Font Scale Slider
            ry += r3;
            lCard.Controls.Add(MakeCardLabel("文字大小", lx, ry + S(4), lw, S(24), false, false));
            _fontSlider = new GlasmioSlider(_s) { Location = new Point(cx, ry + S(3)), Size = new Size(cw, S(26)), Minimum = 80, Maximum = 160, Suffix = "%", AccessibleName = "文字大小" };
            _fontSlider.ValueChanged += (s, e) => { if (_loading) return; _mgr.Config.FontScale = _fontSlider.Value; _mgr.PreviewVisualFast(); };
            _fontSlider.ValueCommitted += (s, e) => { if (_loading) return; _mgr.CommitVisualSave(false); };
            lCard.Controls.Add(_fontSlider);

            // Row 5: Compact Row Switch (unified 46x26)
            ry += r4;
            lCard.Controls.Add(MakeCardLabel("紧凑行高模式", lx, ry + S(5), S(260), S(24), false, false));
            _swCompact = new GlasmioSwitch(_s) { Location = new Point(w - S(14) - S(46), ry + S(4)), Size = new Size(S(46), S(26)), AccessibleName = "紧凑行高" };
            _swCompact.CheckedChanged += (s, e) =>
            {
                if (_loading) return;
                _mgr.Config.CompactMode = _swCompact.Checked;
                _mgr.Config.PanelHeight = 0;
                _mgr.RefreshAllVisuals(true);
            };
            lCard.Controls.Add(_swCompact);

            y += layoutCardH + S(10);

            // Optical Refraction Parameters Card (clean 2x2 grid, generous gutter, zero overlap!)
            AddSection(page, "光学折射参数（折射玻璃主题生效）", padX, y, w);
            y += S(17);
            int grH = S(35);
            var gCard = AddCard(page, padX, y, w, grH * 2, new[] { grH });
            int colW = (w - S(28) - S(22)) / 2;
            int c1x = S(14), c2x = S(14) + colW + S(22);
            int gLblW = S(60), gSlW = colW - gLblW - S(4);

            gCard.Controls.Add(MakeCardLabel("折射强度", c1x, S(5), gLblW, S(24), false, false));
            _refractSlider = new GlasmioSlider(_s) { Location = new Point(c1x + gLblW + S(4), S(4)), Size = new Size(gSlW, S(26)), Minimum = 0, Maximum = 100, AccessibleName = "折射强度" };
            _refractSlider.ValueChanged += (s, e) => { if (_loading) return; _mgr.Config.GlassRefraction = _refractSlider.Value; _mgr.PreviewVisualFast(); };
            _refractSlider.ValueCommitted += (s, e) => { if (_loading) return; _mgr.CommitVisualSave(true); };
            gCard.Controls.Add(_refractSlider);

            gCard.Controls.Add(MakeCardLabel("模糊半径", c2x, S(5), gLblW, S(24), false, false));
            _blurSlider = new GlasmioSlider(_s) { Location = new Point(c2x + gLblW + S(4), S(4)), Size = new Size(gSlW, S(26)), Minimum = 0, Maximum = 16, Suffix = "px", AccessibleName = "模糊半径" };
            _blurSlider.ValueChanged += (s, e) => { if (_loading) return; _mgr.Config.GlassBlur = _blurSlider.Value; _mgr.PreviewVisualFast(); };
            _blurSlider.ValueCommitted += (s, e) => { if (_loading) return; _mgr.CommitVisualSave(false); };
            gCard.Controls.Add(_blurSlider);

            gCard.Controls.Add(MakeCardLabel("边缘色散", c1x, grH + S(5), gLblW, S(24), false, false));
            _chromaSlider = new GlasmioSlider(_s) { Location = new Point(c1x + gLblW + S(4), grH + S(4)), Size = new Size(gSlW, S(26)), Minimum = 0, Maximum = 12, AccessibleName = "边缘色散" };
            _chromaSlider.ValueChanged += (s, e) => { if (_loading) return; _mgr.Config.GlassChroma = _chromaSlider.Value; _mgr.PreviewVisualFast(); };
            _chromaSlider.ValueCommitted += (s, e) => { if (_loading) return; _mgr.CommitVisualSave(false); };
            gCard.Controls.Add(_chromaSlider);

            gCard.Controls.Add(MakeCardLabel("高光增强 (Boost White)", c2x, grH + S(5), colW - S(50), S(24), false, false));
            _swBoostWhite = new GlasmioSwitch(_s) { Location = new Point(c2x + colW - S(46), grH + S(4)), Size = new Size(S(46), S(26)), AccessibleName = "高光增强" };
            _swBoostWhite.CheckedChanged += (s, e) => { if (_loading) return; _mgr.Config.GlassBoostWhite = _swBoostWhite.Checked; _mgr.RefreshAllVisuals(false); };
            gCard.Controls.Add(_swBoostWhite);
        }

        private void AddTwoColSwitchRow(GlasmioCardPanel card, int rowY, int rowH, int w, string leftLabel, out GlasmioSwitch leftSw, EventHandler onLeft, string rightLabel, out GlasmioSwitch rightSw, EventHandler onRight)
        {
            int gap = S(22);
            int half = (w - S(28) - gap) / 2;
            int c1 = S(14), c2 = S(14) + half + gap;
            int swW = S(46), swH = S(26);

            card.Controls.Add(MakeCardLabel(leftLabel, c1, rowY + (rowH - S(24)) / 2, half - swW - S(6), S(24), false, false));
            leftSw = new GlasmioSwitch(_s) { Location = new Point(c1 + half - swW, rowY + (rowH - swH) / 2), Size = new Size(swW, swH), AccessibleName = leftLabel };
            leftSw.CheckedChanged += onLeft;
            card.Controls.Add(leftSw);

            rightSw = null;
            if (!string.IsNullOrEmpty(rightLabel))
            {
                card.Controls.Add(MakeCardLabel(rightLabel, c2, rowY + (rowH - S(24)) / 2, half - swW - S(6), S(24), false, false));
                rightSw = new GlasmioSwitch(_s) { Location = new Point(c2 + half - swW, rowY + (rowH - swH) / 2), Size = new Size(swW, swH), AccessibleName = rightLabel };
                rightSw.CheckedChanged += onRight;
                card.Controls.Add(rightSw);
            }
        }

        private void BuildBehaviorTab(Panel page, int padX, int w)
        {
            int y = S(14);
            AddSection(page, "刷新与视觉细节", padX, y, w);
            y += S(18);
            int rr0 = S(42), rr = S(38);
            var vCard = AddCard(page, padX, y, w, rr0 + rr * 2, new[] { rr0, rr0 + rr });

            vCard.Controls.Add(MakeCardLabel("数据刷新周期", S(14), S(9), S(112), S(24), false, false));
            _refreshSeg = new GlasmioSegmentedControl(_s, new[] { "600ms 流畅", "1000ms 均衡", "1200ms 默认", "2000ms 省电" })
            {
                Location = new Point(S(128), S(8)),
                Size = new Size(w - S(142), S(26)),
                AccessibleName = "数据刷新周期"
            };
            _refreshSeg.SelectedIndexChanged += (s, e) =>
            {
                if (_loading) return;
                int[] ms = new[] { 600, 1000, 1200, 2000 };
                _mgr.Config.RefreshMs = ms[_refreshSeg.SelectedIndex];
                _mgr.ApplyRefreshInterval();
            };
            vCard.Controls.Add(_refreshSeg);

            AddTwoColSwitchRow(vCard, rr0, rr, w,
                "显示折线参考虚线", out _swGrid, (s, e) => { if (_loading) return; _mgr.Config.ShowGrid = _swGrid.Checked; _mgr.RefreshAllVisuals(false); },
                "显示状态文字标签", out _swBadge, (s, e) => { if (_loading) return; _mgr.Config.ShowStatusBadge = _swBadge.Checked; _mgr.RefreshAllVisuals(false); });

            AddTwoColSwitchRow(vCard, rr0 + rr, rr, w,
                "显示进度条峰值刻度", out _swPeak, (s, e) => { if (_loading) return; _mgr.Config.ShowPeakMarker = _swPeak.Checked; _mgr.RefreshAllVisuals(false); },
                "指针同步动态光影", out _swPointerFx, (s, e) => { if (_loading) return; _mgr.Config.PointerEffect = _swPointerFx.Checked; _mgr.RefreshAllVisuals(false); });

            y += rr0 + rr * 2 + S(14);

            // Window behavior card
            AddSection(page, "窗口行为与启动", padX, y, w);
            y += S(18);
            var wCard = AddCard(page, padX, y, w, rr * 3, new[] { rr, rr * 2 });

            AddTwoColSwitchRow(wCard, 0, rr, w,
                "置顶显示", out _swTop, (s, e) => { if (_loading) return; _mgr.Config.TopMost = _swTop.Checked; _mgr.RefreshAllVisuals(false); },
                "锁定面板位置", out _swLock, (s, e) => { if (_loading) return; _mgr.Config.LockAll = _swLock.Checked; _mgr.RefreshAllVisuals(false); });

            AddTwoColSwitchRow(wCard, rr, rr, w,
                "无框纯文字悬浮", out _swBorderless, (s, e) => { if (_loading) return; _mgr.Config.Borderless = _swBorderless.Checked; _mgr.RefreshAllVisuals(false); },
                "鼠标穿透（托盘恢复）", out _swClickThrough, (s, e) => { if (_loading) return; _mgr.Config.ClickThrough = _swClickThrough.Checked; _mgr.RefreshAllVisuals(false); });

            GlasmioSwitch unused;
            AddTwoColSwitchRow(wCard, rr * 2, rr, w,
                "开机自动启动", out _swAuto, (s, e) => { if (_loading) return; _mgr.SetAutoStart(_swAuto.Checked); },
                null, out unused, null);

            y += rr * 3 + S(14);

            // Adaptive contrast card
            AddSection(page, "自适应文字对比度", padX, y, w);
            y += S(18);
            int c1h = S(38), c2h = S(42);
            var aCard = AddCard(page, padX, y, w, c1h + c2h, new[] { c1h });

            aCard.Controls.Add(MakeCardLabel("文字随背景明暗自适应对比", S(14), S(7), w - S(82), S(24), false, false));
            _swAutoContrast = new GlasmioSwitch(_s) { Location = new Point(w - S(14) - S(46), S(6)), Size = new Size(S(46), S(26)), AccessibleName = "文字随底色自适应对比" };
            _swAutoContrast.CheckedChanged += (s, e) =>
            {
                if (_loading) return;
                _mgr.Config.AutoContrastText = _swAutoContrast.Checked;
                _contrastSeg.Enabled = _swAutoContrast.Checked;
                _mgr.RefreshAllVisuals(false, true);
            };
            aCard.Controls.Add(_swAutoContrast);

            aCard.Controls.Add(MakeCardLabel("反色策略", S(14), c1h + S(9), S(96), S(24), false, false));
            _contrastSeg = new GlasmioSegmentedControl(_s, new[] { "智能高对比（推荐）", "色彩反转互补（AAA）" })
            {
                Location = new Point(S(112), c1h + S(8)),
                Size = new Size(w - S(126), S(26)),
                AccessibleName = "自适应对比度模式"
            };
            _contrastSeg.SelectedIndexChanged += (s, e) =>
            {
                if (_loading) return;
                _mgr.Config.ContrastMode = _contrastSeg.SelectedIndex == 1 ? "invert" : "bw";
                _mgr.RefreshAllVisuals(false);
            };
            aCard.Controls.Add(_contrastSeg);
        }

        private void BuildMetricsTab(Panel page, int padX, int w)
        {
            int y = S(14);
            AddSection(page, "当前面板指标（点击选中排序或移除）", padX, y, w);
            y += S(18);
            int listCardH = S(204);
            var mCard = AddCard(page, padX, y, w, listCardH, null);

            int btnW = S(96), btnGap = S(9);
            int listW = w - S(28) - btnW - S(12);
            _metricList = new GlasmioMetricList(_s)
            {
                Location = new Point(S(14), S(12)),
                Size = new Size(listW, listCardH - S(24)),
                AccessibleName = "面板内指标列表"
            };
            mCard.Controls.Add(_metricList);

            int bx = w - S(14) - btnW;
            int bh = S(32);
            int by = (listCardH - (bh * 4 + btnGap * 3)) / 2;
            _btnUp = new GlasmioButton(_s, "上移") { Location = new Point(bx, by), Size = new Size(btnW, bh), AccessibleName = "上移指标" };
            _btnUp.Click += (s, e) => MoveMetric(-1);
            _btnDown = new GlasmioButton(_s, "下移") { Location = new Point(bx, by + bh + btnGap), Size = new Size(btnW, bh), AccessibleName = "下移指标" };
            _btnDown.Click += (s, e) => MoveMetric(1);
            _btnRemove = new GlasmioButton(_s, "移除") { Location = new Point(bx, by + (bh + btnGap) * 2), Size = new Size(btnW, bh), Destructive = true, AccessibleName = "移除指标" };
            _btnRemove.Click += (s, e) => RemoveSelectedMetric();
            _btnReset = new GlasmioButton(_s, "恢复默认") { Location = new Point(bx, by + (bh + btnGap) * 3), Size = new Size(btnW, bh), AccessibleName = "恢复默认指标" };
            _btnReset.Click += (s, e) => { _mgr.ResetDefaultMetrics(); RefreshMetrics(); };

            mCard.Controls.Add(_btnUp);
            mCard.Controls.Add(_btnDown);
            mCard.Controls.Add(_btnRemove);
            mCard.Controls.Add(_btnReset);
            y += listCardH + S(12);

            AddSection(page, "点击快捷添加指标", padX, y, w);
            y += S(18);
            int addCardH = S(86);
            _addCard = AddCard(page, padX, y, w, addCardH, null);
            _allAddedLbl = MakeCardLabel("全部 11 项监控指标已添加至面板", S(14), (addCardH - S(28)) / 2, w - S(28), S(28), false, true);
            _allAddedLbl.TextAlign = ContentAlignment.MiddleCenter;
            _allAddedLbl.Visible = false;
            _addCard.Controls.Add(_allAddedLbl);
            y += addCardH + S(12);

            AddSection(page, "快捷停靠位置", padX, y, w);
            y += S(18);
            var dCard = AddCard(page, padX, y, w, S(50), null);
            int dqGap = S(8);
            int dw = (w - S(28) - dqGap * 3) / 4;
            string[] dockLabels = new[] { "右上角", "右下角", "左上角", "顶部居中" };
            string[] dockKeys = new[] { "top-right", "bottom-right", "top-left", "top-center" };
            for (int i = 0; i < 4; i++)
            {
                string dk = dockKeys[i];
                var db = new GlasmioButton(_s, dockLabels[i])
                {
                    Location = new Point(S(14) + i * (dw + dqGap), S(10)),
                    Size = new Size(dw, S(30)),
                    AccessibleName = "停靠" + dockLabels[i]
                };
                db.Click += (s, e) => _mgr.DockTo(dk);
                dCard.Controls.Add(db);
            }
        }

        private void MoveMetric(int delta)
        {
            int idx = _metricList.SelectedIndex;
            if (idx < 0) return;
            int target = idx + delta;
            if (target < 0 || target >= _mgr.Config.Metrics.Count) return;
            string tmp = _mgr.Config.Metrics[idx];
            _mgr.Config.Metrics[idx] = _mgr.Config.Metrics[target];
            _mgr.Config.Metrics[target] = tmp;
            _mgr.RefreshAllVisuals(true);
            RefreshMetrics(target);
        }

        private void RemoveSelectedMetric()
        {
            int idx = _metricList.SelectedIndex;
            if (idx < 0 || _mgr.Config.Metrics.Count <= 1) return;
            _mgr.Config.Metrics.RemoveAt(idx);
            _mgr.RefreshAllVisuals(true);
            RefreshMetrics(Math.Min(idx, _mgr.Config.Metrics.Count - 1));
        }

        private void LoadValues()
        {
            _loading = true;
            var c = _mgr.Config;
            _layoutSeg.SetSelectedSilent(c.LayoutMode == "grid" ? 1 : (c.LayoutMode == "horizontal" ? 2 : 0));
            _swCompact.SetCheckedSilent(c.CompactMode);
            _opSlider.Value = Math.Max(25, Math.Min(96, (int)Math.Round(c.Opacity * 100)));
            _radSlider.Value = Math.Max(4, Math.Min(26, c.CardRadius));
            _fontSlider.Value = Math.Max(80, Math.Min(160, c.FontScale));
            _refractSlider.Value = Math.Max(0, Math.Min(100, c.GlassRefraction));
            _blurSlider.Value = Math.Max(0, Math.Min(16, c.GlassBlur));
            _chromaSlider.Value = Math.Max(0, Math.Min(12, c.GlassChroma));
            _swBoostWhite.SetCheckedSilent(c.GlassBoostWhite);

            _refreshSeg.SetSelectedSilent(c.RefreshMs <= 700 ? 0 : (c.RefreshMs <= 1050 ? 1 : (c.RefreshMs <= 1500 ? 2 : 3)));
            _swGrid.SetCheckedSilent(c.ShowGrid);
            _swBadge.SetCheckedSilent(c.ShowStatusBadge);
            _swPeak.SetCheckedSilent(c.ShowPeakMarker);
            _swPointerFx.SetCheckedSilent(c.PointerEffect);
            _swTop.SetCheckedSilent(c.TopMost);
            _swLock.SetCheckedSilent(c.LockAll);
            _swBorderless.SetCheckedSilent(c.Borderless);
            _swClickThrough.SetCheckedSilent(c.ClickThrough);
            _swAuto.SetCheckedSilent(_mgr.IsAutoStart());
            _swAutoContrast.SetCheckedSilent(c.AutoContrastText);
            _contrastSeg.SetSelectedSilent(c.ContrastMode == "invert" ? 1 : 0);
            _contrastSeg.Enabled = c.AutoContrastText;
            _loading = false;
            RefreshMetrics();
        }

        public void RefreshMetrics()
        {
            RefreshMetrics(_metricList != null ? _metricList.SelectedIndex : 0);
        }

        private void RefreshMetrics(int keepSel)
        {
            if (_metricList == null || _metricList.IsDisposed) return;
            _metricList.SetItems(_mgr.Config.Metrics, keepSel);
            if (_btnRemove != null) _btnRemove.Enabled = _mgr.Config.Metrics.Count > 1;

            if (_addCard == null || _addCard.IsDisposed) return;
            foreach (var oldChip in _addChips)
            {
                _addCard.Controls.Remove(oldChip);
                oldChip.Dispose();
            }
            _addChips.Clear();

            var available = new List<Tuple<string, string>>();
            foreach (var m in MetricCatalog.All)
            {
                if (!_mgr.Config.Metrics.Contains(m.Item1))
                    available.Add(m);
            }

            if (available.Count == 0)
            {
                _allAddedLbl.Visible = true;
                return;
            }
            _allAddedLbl.Visible = false;

            int x = S(14), y = S(12), h = S(26), gap = S(7);
            int maxX = _addCard.Width - S(14);
            using (var g = _addCard.CreateGraphics())
            using (var mf = new Font("Microsoft YaHei UI", S(10.8f), FontStyle.Regular, GraphicsUnit.Pixel))
            {
                foreach (var m in available)
                {
                    string key = m.Item1;
                    string label = "+ " + m.Item2;
                    int chipW = Math.Min(maxX - S(14), (int)Math.Ceiling(g.MeasureString(label, mf).Width) + S(20));
                    if (x + chipW > maxX && x > S(14))
                    {
                        x = S(14);
                        y += h + gap;
                    }
                    if (y + h > _addCard.Height - S(8)) break;

                    var chip = new GlasmioButton(_s, label)
                    {
                        Location = new Point(x, y),
                        Size = new Size(chipW, h),
                        TagData = key,
                        AccessibleName = "添加 " + m.Item2
                    };
                    chip.SetTokens(_t, _t.CardBg);
                    chip.Click += (s, e) =>
                    {
                        _mgr.AddMetric(key);
                        RefreshMetrics(_mgr.Config.Metrics.Count - 1);
                    };
                    _addChips.Add(chip);
                    _addCard.Controls.Add(chip);
                    x += chipW + gap;
                }
            }
        }

        public void SyncTheme()
        {
            if (!IsDisposed) ApplyThemeColors();
        }

        private void ApplyThemeColors()
        {
            _t = GlasmioConsoleTokens.FromTheme(_mgr.Config.Theme);
            BackColor = _t.GroupedBg;
            if (IsHandleCreated) Native.ApplyTitleBarMode(Handle, _t.IsDark);

            _header.BackColor = _t.GroupedBg;
            _header.Invalidate();
            _footer.BackColor = _t.GroupedBg;
            _footer.Invalidate();

            _titleLbl.ForeColor = _t.TextPrimary;
            _titleLbl.BackColor = _t.GroupedBg;
            _subLbl.ForeColor = _t.TextSecondary;
            _subLbl.BackColor = _t.GroupedBg;
            _footerHint.ForeColor = _t.TextSecondary;
            _footerHint.BackColor = _t.GroupedBg;
            _themeBadge.BackColor = _t.GroupedBg;
            _themeBadge.Invalidate();

            _tabs.SetTokens(_t, _t.GroupedBg);
            _doneBtn.SetTokens(_t, _t.GroupedBg);

            foreach (var pg in _pages) pg.BackColor = _t.GroupedBg;
            foreach (var lbl in _sectionLabels) { lbl.ForeColor = _t.TextSecondary; lbl.BackColor = _t.GroupedBg; }
            foreach (var card in _cards) card.SetTokens(_t);
            foreach (var tc in _themeCards) { tc.BackColor = _t.CardBg; tc.Invalidate(); }
        }

        private void ThemeBadge_Paint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(_t.GroupedBg);

            var th = ThemePalette.Get(_mgr.Config.Theme);
            var rect = new RectangleF(0.5f, 0.5f, _themeBadge.Width - 2f, _themeBadge.Height - 2f);
            using (var p = Gfx.RoundRect(rect, rect.Height * 0.5f))
            using (var bg = new SolidBrush(_t.CardBg))
            using (var pen = new Pen(_t.CardBorder, 1f))
            { g.FillPath(bg, p); g.DrawPath(pen, p); }

            float d = S(7);
            using (var db = new SolidBrush(_t.Accent))
                g.FillEllipse(db, S(9), (rect.Height - d) * 0.5f + 0.5f, d, d);

            using (var f = new Font("Microsoft YaHei UI", S(10.2f), FontStyle.Bold, GraphicsUnit.Pixel))
            using (var b = new SolidBrush(_t.TextPrimary))
            {
                g.DrawString(th.Name, f, b, new RectangleF(S(18), 0, rect.Width - S(22), rect.Height), Gfx.FmtCenterNoWrap);
            }
        }

        private void ThemeCard_Paint(object sender, PaintEventArgs e)
        {
            var p = (Panel)sender;
            string tid = (string)p.Tag;
            var tk = ThemePalette.Get(tid);
            bool active = _mgr.Config.Theme == tid;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(_t.CardBg);

            var r = new RectangleF(1f, 1f, p.Width - 3f, p.Height - 3f);
            float rad = S(11);
            using (var path = Gfx.RoundRect(r, rad))
            using (var bg = new LinearGradientBrush(r, tk.CardBg, tk.CardBgEnd, LinearGradientMode.ForwardDiagonal))
            using (var pen = new Pen(active ? _t.Accent : (_t.IsDark ? Color.FromArgb(46, 255, 255, 255) : Color.FromArgb(34, 0, 0, 0)), active ? 2f : 1f))
            { g.FillPath(bg, path); g.DrawPath(pen, path); }

            if (tid == "liquid27")
            {
                using (var path = Gfx.RoundRect(r, rad))
                {
                    g.SetClip(path);
                    using (var sheen = new LinearGradientBrush(new RectangleF(r.X, r.Y, r.Width, r.Height * 0.55f),
                        Color.FromArgb(90, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), LinearGradientMode.Vertical))
                        g.FillRectangle(sheen, r.X, r.Y, r.Width, r.Height * 0.55f);
                    g.ResetClip();
                }
            }

            // Row 1 (zero collision!): dual swatch dots on left + badge pill on right
            float dotSz = S(8.5f);
            using (var ab = new SolidBrush(tk.Accent)) g.FillEllipse(ab, S(10), S(9), dotSz, dotSz);
            using (var ab2 = new SolidBrush(tk.Accent2)) g.FillEllipse(ab2, S(21), S(9), dotSz, dotSz);

            string badgeTxt = active ? "当前" : (tid == "refract" ? "光学" : (tid == "liquid27" ? "液态" : ""));
            if (!string.IsNullOrEmpty(badgeTxt))
            {
                Color pillBg = active ? _t.Accent : Color.FromArgb(tid == "liquid27" ? 26 : 42, tid == "liquid27" ? 0 : 255, tid == "liquid27" ? 0 : 255, tid == "liquid27" ? 0 : 255);
                Color pillFg = active ? _t.OnAccent : tk.TextSecondary;
                using (var bf = new Font("Microsoft YaHei UI", S(9f), FontStyle.Bold, GraphicsUnit.Pixel))
                {
                    var bsz = g.MeasureString(badgeTxt, bf);
                    float pw = bsz.Width + S(8), ph = S(15);
                    var pr = new RectangleF(r.Right - pw - S(7), S(6), pw, ph);
                    using (var pp = Gfx.RoundRect(pr, ph * 0.5f))
                    using (var pb = new SolidBrush(pillBg))
                        g.FillPath(pb, pp);
                    using (var ptb = new SolidBrush(pillFg))
                    {
                        g.DrawString(badgeTxt, bf, ptb, pr, Gfx.FmtCenter);
                    }
                }
            }

            // Row 2: full-width clean theme name
            using (var nf = new Font("Microsoft YaHei UI", S(11.5f), active ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
            using (var nb = new SolidBrush(tk.TextPrimary))
            {
                g.DrawString(tk.Name, nf, nb, new RectangleF(S(10), S(23), r.Width - S(18), S(18)), Gfx.FmtMidEllipsisNoWrap);
            }
        }
    }

    // =========================================================================
    // Application Manager, Tray & Shared 60fps Animation Loop
    // =========================================================================
    class DeskManager : ApplicationContext
    {
        public AppConfig Config;
        private readonly TelemetryService _telem = new TelemetryService();
        private readonly DeskPulsePanel _panel;
        private readonly System.Windows.Forms.Timer _pollTimer;
        private readonly System.Windows.Forms.Timer _animTimer;
        private readonly System.Windows.Forms.Timer _refractTimer;
        private readonly System.Windows.Forms.Timer _previewTimer;
        private readonly System.Windows.Forms.Timer _saveTimer;
        private bool _savePending;
        private readonly NotifyIcon _tray;
        private readonly Icon _trayIcon;
        private string _cfgPath;
        private readonly string _fallbackCfgPath;
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();
        private SettingsForm _settingsForm;
        private DateTime _lastAnimTick = DateTime.UtcNow;
        private string _lastMenuTheme = "";
        private string _lastConsoleTheme = "";
        private EventWaitHandle _wakeEvent;
        private volatile bool _exiting;
        private static readonly Font MenuFont = new Font("Microsoft YaHei UI", 12.5f, FontStyle.Regular, GraphicsUnit.Pixel);
        private static readonly Font MenuBoldFont = new Font("Microsoft YaHei UI", 12.5f, FontStyle.Bold, GraphicsUnit.Pixel);

        private const string RunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        private const string AppName = "DeskPulseWidget";
        internal const string WakeEventName = "DeskPulse_Wake_Event";

        public DeskManager()
        {
            _cfgPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "layout.json");
            _fallbackCfgPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskPulse", "layout.json");
            LoadConfig();

            _lastMenuTheme = Config.Theme;
            _lastConsoleTheme = Config.Theme;
            _trayIcon = CreateTrayIcon();
            _tray = new NotifyIcon
            {
                Icon = _trayIcon,
                Text = "DeskPulse 桌面监控面板",
                Visible = true,
                ContextMenuStrip = BuildContextMenu()
            };
            _tray.DoubleClick += (s, e) => BringToFrontSafe();

            _telem.SetFpsEnabled(Config.Metrics.Contains("fps"));
            _telem.Poll();
            Thread.Sleep(150);
            _telem.Poll();
            _panel = new DeskPulsePanel(this, _telem.Snapshot());
            _panel.Show();

            // Listen for second-instance wake signal so double-clicking exe again focuses existing panel
            try
            {
                bool createdNew;
                _wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeEventName, out createdNew);
                Task.Run(() =>
                {
                    while (!_exiting)
                    {
                        try
                        {
                            if (_wakeEvent.WaitOne(500) && !_exiting && _panel.IsHandleCreated)
                                _panel.BeginInvoke(new Action(BringToFrontSafe));
                        }
                        catch { break; }
                    }
                });
            }
            catch { }

            _pollTimer = new System.Windows.Forms.Timer { Interval = Config.RefreshMs };
            _pollTimer.Tick += (s, e) =>
            {
                _telem.Poll();
                _panel.ApplySnap(_telem.Snapshot());
                KickAnimation();
            };
            _pollTimer.Start();

            _animTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _animTimer.Tick += (s, e) =>
            {
                var now = DateTime.UtcNow;
                float dt = (float)Math.Max(0.008, Math.Min(0.06, (now - _lastAnimTick).TotalSeconds));
                _lastAnimTick = now;
                if (!_panel.StepAnimation(dt))
                    _animTimer.Stop();
            };

            // Dedicated ~60 FPS live backdrop timer — active ONLY in "refract" theme (0% CPU on other themes!)
            _refractTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _refractTimer.Tick += (s, e) => { _panel.RefreshRefractLive(); };
            if (Config.Theme == "refract") _refractTimer.Start();

            // Coalesced ~60 FPS slider preview timer (avoids CopyFromScreen + disk I/O + full console repaint per drag tick!)
            _previewTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _previewTimer.Tick += (s, e) =>
            {
                _previewTimer.Stop();
                _panel.RenderLivePreview(false);
            };

            // Debounced JSON save timer for continuous slider drags
            _saveTimer = new System.Windows.Forms.Timer { Interval = 220 };
            _saveTimer.Tick += (s, e) =>
            {
                _saveTimer.Stop();
                if (_savePending) { _savePending = false; SaveConfig(); }
            };
        }

        public void PreviewVisualFast()
        {
            _savePending = true;
            if (!_previewTimer.Enabled) _previewTimer.Start();
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        public void CommitVisualSave(bool recaptureRefract)
        {
            _previewTimer.Stop();
            _panel.RenderLivePreview(recaptureRefract);
            _saveTimer.Stop();
            _savePending = false;
            SaveConfig();
        }

        public void FlushPendingSave()
        {
            if (_savePending)
            {
                _saveTimer.Stop();
                _savePending = false;
                SaveConfig();
            }
        }

        public void KickAnimation()
        {
            if (!_animTimer.Enabled)
            {
                _lastAnimTick = DateTime.UtcNow;
                _animTimer.Start();
            }
        }

        public void ApplyRefreshInterval()
        {
            _pollTimer.Interval = Math.Max(500, Math.Min(5000, Config.RefreshMs));
            SaveConfig();
        }

        private void BringToFrontSafe()
        {
            if (_panel == null || _panel.IsDisposed) return;
            _panel.Show();
            _panel.BringToFront();
            _panel.RenderLayered();
        }

        private static Icon CreateTrayIcon()
        {
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (var bg = new SolidBrush(Color.FromArgb(11, 21, 36)))
                using (var pen = new Pen(Color.FromArgb(56, 189, 248), 2f))
                { g.FillEllipse(bg, 2, 2, 28, 28); g.DrawEllipse(pen, 2, 2, 28, 28); }
                using (var pp = new Pen(Color.FromArgb(125, 211, 252), 2.2f))
                {
                    pp.LineJoin = LineJoin.Round; pp.StartCap = LineCap.Round; pp.EndCap = LineCap.Round;
                    g.DrawLines(pp, new[] { new PointF(6, 17), new PointF(11, 17), new PointF(14, 9), new PointF(18, 23), new PointF(21, 17), new PointF(26, 17) });
                }
                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (var temp = Icon.FromHandle(hIcon))
                        return (Icon)temp.Clone(); // owns managed copy; safe to destroy native handle!
                }
                finally { Native.DestroyIcon(hIcon); }
            }
        }

        private void LoadConfig()
        {
            string readPath = _cfgPath;
            if (!File.Exists(readPath) && File.Exists(_fallbackCfgPath))
                readPath = _cfgPath = _fallbackCfgPath;

            if (File.Exists(readPath))
            {
                try
                {
                    string raw = File.ReadAllText(readPath);
                    var loaded = _json.Deserialize<AppConfig>(raw);
                    if (loaded != null)
                    {
                        Config = loaded;
                        Config.Normalize();
                        return;
                    }
                }
                catch { }

                // Back up corrupt config file so user settings are never silently overwritten
                try
                {
                    string bak = readPath + ".bak";
                    File.Copy(readPath, bak, true);
                }
                catch { }
            }
            Config = new AppConfig();
            Config.Normalize();
            SaveConfig();
        }

        private bool TryWriteConfigAtomic(string path, string content)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, content, System.Text.Encoding.UTF8);
            if (File.Exists(path))
                File.Replace(tmp, path, null, true);
            else
                File.Move(tmp, path);
            return true;
        }

        public void SaveConfig()
        {
            string data;
            try { data = _json.Serialize(Config); }
            catch { return; }

            try
            {
                TryWriteConfigAtomic(_cfgPath, data);
                return;
            }
            catch { }

            // Fallback to %AppData%\DeskPulse\layout.json if app directory is read-only (e.g., Program Files)
            if (!string.Equals(_cfgPath, _fallbackCfgPath, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    TryWriteConfigAtomic(_fallbackCfgPath, data);
                    _cfgPath = _fallbackCfgPath;
                }
                catch { }
            }
        }

        public void AddMetric(string metric)
        {
            if (!Config.Metrics.Contains(metric))
            {
                Config.Metrics.Add(metric);
                RefreshAllVisuals(true);
            }
        }

        public void ToggleMetric(string metric)
        {
            if (Config.Metrics.Contains(metric))
            {
                if (Config.Metrics.Count > 1) Config.Metrics.Remove(metric);
            }
            else
            {
                Config.Metrics.Add(metric);
            }
            RefreshAllVisuals(true);
            if (_settingsForm != null && !_settingsForm.IsDisposed)
                _settingsForm.RefreshMetrics();
        }

        public void ResetDefaultMetrics()
        {
            Config.Metrics = new List<string> { "cpu", "ram", "gpu_temp", "net" };
            RefreshAllVisuals(true);
        }

        public void SetLayoutMode(string mode)
        {
            if (mode != "vertical" && mode != "grid" && mode != "horizontal") return;
            if (Config.LayoutMode == mode) return;
            Config.LayoutMode = mode;
            Config.PanelWidth = 0;
            Config.PanelHeight = 0;
            RefreshAllVisuals(true);
        }

        public void CycleLayoutMode()
        {
            if (Config.LayoutMode == "vertical") SetLayoutMode("grid");
            else if (Config.LayoutMode == "grid") SetLayoutMode("horizontal");
            else SetLayoutMode("vertical");
        }

        public void DockTo(string corner)
        {
            var wa = Screen.FromPoint(_panel.Location).WorkingArea;
            int pad = 16;
            if (corner == "top-right") { Config.PanelX = wa.Right - _panel.Width - pad; Config.PanelY = wa.Top + pad; }
            else if (corner == "bottom-right") { Config.PanelX = wa.Right - _panel.Width - pad; Config.PanelY = wa.Bottom - _panel.Height - pad; }
            else if (corner == "top-left") { Config.PanelX = wa.Left + pad; Config.PanelY = wa.Top + pad; }
            else if (corner == "top-center") { Config.PanelX = wa.Left + (wa.Width - _panel.Width) / 2; Config.PanelY = wa.Top + pad; }
            _panel.Location = new Point(Config.PanelX, Config.PanelY);
            _panel.RenderLayered();
            SaveConfig();
        }

        public void RefreshAllVisuals(bool relayout)
        {
            RefreshAllVisuals(relayout, false);
        }

        public void RefreshAllVisuals(bool relayout, bool resampleBackdrop)
        {
            _telem.SetFpsEnabled(Config.Metrics.Contains("fps"));
            if (Config.Theme == "refract") { if (!_refractTimer.Enabled) _refractTimer.Start(); }
            else { if (_refractTimer.Enabled) _refractTimer.Stop(); }
            _panel.ApplyVisualSettings(relayout, resampleBackdrop);
            if (_settingsForm != null && !_settingsForm.IsDisposed && _lastConsoleTheme != Config.Theme)
            {
                _lastConsoleTheme = Config.Theme;
                _settingsForm.SyncTheme();
            }
            _saveTimer.Stop();
            _savePending = false;
            SaveConfig();

            // Defer menu rebuild safely outside the current Click event, and only when Theme actually changed
            if (_panel.IsHandleCreated && _lastMenuTheme != Config.Theme)
            {
                _lastMenuTheme = Config.Theme;
                _lastConsoleTheme = Config.Theme;
                _panel.BeginInvoke(new Action(() =>
                {
                    var oldTray = _tray.ContextMenuStrip;
                    var newTray = BuildContextMenu();
                    _tray.ContextMenuStrip = newTray;
                    DisposeMenuSafe(oldTray);

                    var oldPanelMenu = _panel.ContextMenuStrip;
                    var newPanelMenu = BuildContextMenu();
                    _panel.RefreshContextMenu(newPanelMenu);
                    if (oldPanelMenu != null && oldPanelMenu != oldTray && oldPanelMenu != newPanelMenu)
                        DisposeMenuSafe(oldPanelMenu);
                }));
            }
        }

        private static void DisposeMenuSafe(ContextMenuStrip menu)
        {
            if (menu == null || menu.IsDisposed) return;
            if (!menu.Visible) menu.Dispose();
            else menu.Closed += (s, e) => { try { menu.Dispose(); } catch { } };
        }

        private void ShutdownClean()
        {
            _exiting = true;
            SaveConfig();
            _telem.Stop();
            _pollTimer.Stop();
            _animTimer.Stop();
            _refractTimer.Stop();
            _previewTimer.Stop();
            _saveTimer.Stop();
            if (_wakeEvent != null) { try { _wakeEvent.Set(); _wakeEvent.Dispose(); } catch { } _wakeEvent = null; }
            var trayMenu = _tray.ContextMenuStrip;
            _tray.Visible = false;
            _tray.Dispose();
            if (trayMenu != null && !trayMenu.IsDisposed) trayMenu.Dispose();
            if (_trayIcon != null) _trayIcon.Dispose();
            if (_settingsForm != null && !_settingsForm.IsDisposed) _settingsForm.Close();
            _panel.Close();
            ExitThread();
        }

        public void RestartAsAdmin()
        {
            try
            {
                SaveConfig(); // flush config BEFORE launching elevated replacement
                var psi = new ProcessStartInfo(Application.ExecutablePath, "--wait")
                {
                    UseShellExecute = true,
                    Verb = "runas"
                };
                Process.Start(psi);
                ShutdownClean();
            }
            catch { }
        }

        public void OpenSettings()
        {
            if (_settingsForm != null && !_settingsForm.IsDisposed)
            {
                _settingsForm.SyncTheme();
                _settingsForm.RefreshMetrics();
                _settingsForm.Activate();
                return;
            }
            _settingsForm = new SettingsForm(this);
            _settingsForm.Show();
        }

        public bool IsAutoStart()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey, false))
                {
                    if (k == null) return false;
                    string val = k.GetValue(AppName) as string;
                    if (string.IsNullOrWhiteSpace(val)) return false;
                    string regPath = val.Trim().Trim('"');
                    return string.Equals(regPath, Application.ExecutablePath, StringComparison.OrdinalIgnoreCase);
                }
            }
            catch { return false; }
        }

        public void SetAutoStart(bool enable)
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
            {
                if (k == null) return;
                if (!enable) k.DeleteValue(AppName, false);
                else k.SetValue(AppName, "\"" + Application.ExecutablePath + "\"");
            }
        }

        public ContextMenuStrip BuildContextMenu()
        {
            var t = ThemePalette.Get(Config.Theme);
            var menu = new ContextMenuStrip
            {
                Renderer = new DarkMenuRenderer(t),
                Font = MenuFont,
                ShowImageMargin = true,
                Padding = new Padding(2, 4, 2, 4)
            };

            var settingsItem = new ToolStripMenuItem("控制台与设置...") { Font = MenuBoldFont };
            settingsItem.Click += (s, e) => OpenSettings();
            menu.Items.Add(settingsItem);

            // Metric checkboxes directly in menu
            var metricMenu = new ToolStripMenuItem("显示指标");
            metricMenu.DropDown.Renderer = new DarkMenuRenderer(t);
            var metricItems = new List<ToolStripMenuItem>();
            foreach (var m in MetricCatalog.All)
            {
                string key = m.Item1;
                var mi = new ToolStripMenuItem(m.Item2, null, (s, e) => ToggleMetric(key)) { Tag = key };
                metricItems.Add(mi);
                metricMenu.DropDownItems.Add(mi);
            }
            menu.Items.Add(metricMenu);

            // Layout mode submenu
            var layoutMenu = new ToolStripMenuItem("布局模式");
            layoutMenu.DropDown.Renderer = new DarkMenuRenderer(t);
            var layoutItems = new List<ToolStripMenuItem>();
            foreach (var l in new[] { Tuple.Create("vertical", "垂直面板"), Tuple.Create("grid", "双列网格"), Tuple.Create("horizontal", "横向状态栏") })
            {
                string lid = l.Item1;
                var li = new ToolStripMenuItem(l.Item2, null, (s, e) => SetLayoutMode(lid)) { Tag = lid };
                layoutItems.Add(li);
                layoutMenu.DropDownItems.Add(li);
            }
            menu.Items.Add(layoutMenu);

            menu.Items.Add(new ToolStripSeparator());

            var themeMenu = new ToolStripMenuItem("主题配色");
            themeMenu.DropDown.Renderer = new DarkMenuRenderer(t);
            var themeItems = new List<ToolStripMenuItem>();
            foreach (var tid in ThemePalette.Order)
            {
                string cap = tid;
                var ti = new ToolStripMenuItem(ThemePalette.Get(tid).Name, null, (s, e) => { Config.Theme = cap; RefreshAllVisuals(false); }) { Tag = tid };
                themeItems.Add(ti);
                themeMenu.DropDownItems.Add(ti);
            }
            menu.Items.Add(themeMenu);

            var opMenu = new ToolStripMenuItem("背景透明度");
            opMenu.DropDown.Renderer = new DarkMenuRenderer(t);
            var opItems = new List<ToolStripMenuItem>();
            foreach (var op in new[] { 0.94, 0.82, 0.68, 0.52, 0.34 })
            {
                double v = op;
                var oi = new ToolStripMenuItem(Math.Round(v * 100) + "%", null, (s, e) => { Config.Opacity = v; RefreshAllVisuals(false); }) { Tag = v };
                opItems.Add(oi);
                opMenu.DropDownItems.Add(oi);
            }
            menu.Items.Add(opMenu);

            var compactItem = new ToolStripMenuItem("紧凑行高模式");
            compactItem.Click += (s, e) => { Config.CompactMode = !Config.CompactMode; Config.PanelHeight = 0; RefreshAllVisuals(true); };
            var borderlessItem = new ToolStripMenuItem("无框纯文字悬浮");
            borderlessItem.Click += (s, e) => { Config.Borderless = !Config.Borderless; RefreshAllVisuals(false); };
            var autoContrastItem = new ToolStripMenuItem("文字随底色自适应对比");
            autoContrastItem.Click += (s, e) => { Config.AutoContrastText = !Config.AutoContrastText; RefreshAllVisuals(false, true); };
            var pointerFxItem = new ToolStripMenuItem("指针同步动态光影");
            pointerFxItem.Click += (s, e) => { Config.PointerEffect = !Config.PointerEffect; RefreshAllVisuals(false); };
            var clickThruItem = new ToolStripMenuItem("鼠标穿透模式");
            clickThruItem.Click += (s, e) => { Config.ClickThrough = !Config.ClickThrough; RefreshAllVisuals(false); };
            var topItem = new ToolStripMenuItem("置顶显示");
            topItem.Click += (s, e) => { Config.TopMost = !Config.TopMost; RefreshAllVisuals(false); };
            var lockItem = new ToolStripMenuItem("锁定面板位置");
            lockItem.Click += (s, e) => { Config.LockAll = !Config.LockAll; RefreshAllVisuals(false); };
            var autoItem = new ToolStripMenuItem("开机自动启动");
            autoItem.Click += (s, e) => SetAutoStart(!IsAutoStart());

            menu.Opening += (s, e) =>
            {
                foreach (var mi in metricItems) mi.Checked = Config.Metrics.Contains((string)mi.Tag);
                foreach (var li in layoutItems) li.Checked = Config.LayoutMode == (string)li.Tag;
                foreach (var ti in themeItems) ti.Checked = Config.Theme == (string)ti.Tag;
                foreach (var oi in opItems) oi.Checked = Math.Abs(Config.Opacity - (double)oi.Tag) < 0.06;
                compactItem.Checked = Config.CompactMode;
                borderlessItem.Checked = Config.Borderless;
                autoContrastItem.Checked = Config.AutoContrastText;
                pointerFxItem.Checked = Config.PointerEffect;
                clickThruItem.Checked = Config.ClickThrough;
                topItem.Checked = Config.TopMost;
                lockItem.Checked = Config.LockAll;
                autoItem.Checked = IsAutoStart();
            };

            menu.Items.Add(compactItem);
            menu.Items.Add(borderlessItem);
            menu.Items.Add(autoContrastItem);
            menu.Items.Add(pointerFxItem);
            menu.Items.Add(clickThruItem);
            menu.Items.Add(topItem);
            menu.Items.Add(lockItem);
            menu.Items.Add(autoItem);

            menu.Items.Add(new ToolStripSeparator());
            var dockMenu = new ToolStripMenuItem("快捷停靠位置");
            dockMenu.DropDown.Renderer = new DarkMenuRenderer(t);
            dockMenu.DropDownItems.Add("右上角", null, (s, e) => DockTo("top-right"));
            dockMenu.DropDownItems.Add("右下角", null, (s, e) => DockTo("bottom-right"));
            dockMenu.DropDownItems.Add("左上角", null, (s, e) => DockTo("top-left"));
            dockMenu.DropDownItems.Add("顶部居中", null, (s, e) => DockTo("top-center"));
            menu.Items.Add(dockMenu);

            if (!Native.IsAdmin())
            {
                var elevItem = new ToolStripMenuItem("以管理员重启（启用 FPS）", null, (s, e) => RestartAsAdmin());
                menu.Items.Add(elevItem);
            }

            var exitItem = new ToolStripMenuItem("退出 DeskPulse", null, (s, e) => ShutdownClean()) { Tag = "danger" };
            menu.Items.Add(exitItem);

            return menu;
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            Native.SetProcessDPIAware();
            bool waitPrev = args != null && args.Contains("--wait");
            bool isNew;
            bool ownsMutex = false;
            using (var m = new Mutex(true, "DeskPulse_SingleInstance_Mutex", out isNew))
            {
                ownsMutex = isNew;
                try
                {
                    if (!isNew)
                    {
                        if (!waitPrev)
                        {
                            // Signal existing instance to surface the panel
                            try
                            {
                                using (var ev = EventWaitHandle.OpenExisting(DeskManager.WakeEventName))
                                    ev.Set();
                            }
                            catch { }
                            return;
                        }
                        try { ownsMutex = m.WaitOne(4000); }
                        catch (AbandonedMutexException) { ownsMutex = true; }
                        if (!ownsMutex) return;
                    }
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    Application.Run(new DeskManager());
                }
                finally
                {
                    if (ownsMutex) { try { m.ReleaseMutex(); } catch { } }
                }
            }
        }
    }
}
