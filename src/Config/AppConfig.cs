using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Net;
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

        // Feature 1: Threshold Alerts
        public bool AlertEnabled { get; set; }
        public int AlertCpu { get; set; }
        public int AlertRam { get; set; }
        public int AlertGpuTemp { get; set; }
        public int AlertDisk { get; set; }
        public int AlertBattery { get; set; }
        public int AlertCooldownMin { get; set; }
        public int QuietStart { get; set; } // hour 0..23
        public int QuietEnd { get; set; }   // hour 0..23 (QuietStart == QuietEnd means disabled)
        public bool AlertFlash { get; set; }

        // Feature 8: Edge Auto-Collapse
        public bool EdgeCollapse { get; set; }
        public int CollapseDelayMs { get; set; }

        // Feature 2b: Hover History Chart Popup
        public bool HoverChartEnabled { get; set; }
        public int HoverChartDelayMs { get; set; }
        public int HoverChartRangeMin { get; set; } // 1, 10, 60

        // Feature 9: Global Hotkeys
        public bool HotkeyEnabled { get; set; }

        // Feature 16: Update Check
        public bool AutoCheckUpdate { get; set; }
        public string LastUpdateCheck { get; set; } // yyyy-MM-dd
        public string SkipVersion { get; set; }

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

            AlertEnabled = false;
            AlertCpu = 90;
            AlertRam = 90;
            AlertGpuTemp = 84;
            AlertDisk = 92;
            AlertBattery = 20;
            AlertCooldownMin = 10;
            QuietStart = 23;
            QuietEnd = 8;
            AlertFlash = true;

            EdgeCollapse = false;
            CollapseDelayMs = 600;

            HoverChartEnabled = true;
            HoverChartDelayMs = 400;
            HoverChartRangeMin = 10;

            HotkeyEnabled = true;

            AutoCheckUpdate = true;
            LastUpdateCheck = "";
            SkipVersion = "";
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

            // Normalize new feature settings safely for older layout.json files
            if (AlertCpu <= 0) AlertCpu = 90;
            AlertCpu = Math.Max(50, Math.Min(100, AlertCpu));
            if (AlertRam <= 0) AlertRam = 90;
            AlertRam = Math.Max(50, Math.Min(100, AlertRam));
            if (AlertGpuTemp <= 0) AlertGpuTemp = 84;
            AlertGpuTemp = Math.Max(50, Math.Min(105, AlertGpuTemp));
            if (AlertDisk <= 0) AlertDisk = 92;
            AlertDisk = Math.Max(60, Math.Min(99, AlertDisk));
            if (AlertBattery <= 0) AlertBattery = 20;
            AlertBattery = Math.Max(5, Math.Min(50, AlertBattery));
            if (AlertCooldownMin <= 0) AlertCooldownMin = 10;
            AlertCooldownMin = Math.Max(1, Math.Min(120, AlertCooldownMin));
            QuietStart = Math.Max(0, Math.Min(23, QuietStart));
            QuietEnd = Math.Max(0, Math.Min(23, QuietEnd));
            if (CollapseDelayMs <= 0) CollapseDelayMs = 600;
            CollapseDelayMs = Math.Max(200, Math.Min(3000, CollapseDelayMs));
            if (HoverChartDelayMs <= 0) HoverChartDelayMs = 400;
            HoverChartDelayMs = Math.Max(150, Math.Min(1200, HoverChartDelayMs));
            if (HoverChartRangeMin != 1 && HoverChartRangeMin != 10 && HoverChartRangeMin != 60)
                HoverChartRangeMin = 10;
            if (LastUpdateCheck == null) LastUpdateCheck = "";
            if (SkipVersion == null) SkipVersion = "";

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

}
