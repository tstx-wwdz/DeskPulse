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
    // Feature 1: Threshold Alert Engine (hysteresis + per-metric cooldown + quiet hours)
    // =========================================================================
    class AlertEngine
    {
        private class RuleState
        {
            public bool Active;
            public DateTime LastSent = DateTime.MinValue;
        }
        private readonly Dictionary<string, RuleState> _states = new Dictionary<string, RuleState>();

        private RuleState State(string key)
        {
            RuleState s;
            if (!_states.TryGetValue(key, out s)) { s = new RuleState(); _states[key] = s; }
            return s;
        }

        private static bool IsQuietHour(AppConfig cfg)
        {
            if (cfg.QuietStart == cfg.QuietEnd) return false;
            int h = DateTime.Now.Hour;
            if (cfg.QuietStart > cfg.QuietEnd) return h >= cfg.QuietStart || h < cfg.QuietEnd;
            return h >= cfg.QuietStart && h < cfg.QuietEnd;
        }

        public List<string> Evaluate(TelemetrySnapshot snap, AppConfig cfg, out bool anyFlash)
        {
            anyFlash = false;
            var alerts = new List<string>();
            if (!cfg.AlertEnabled || snap == null) return alerts;

            bool quiet = IsQuietHour(cfg);
            DateTime now = DateTime.UtcNow;
            double cdMin = Math.Max(1, cfg.AlertCooldownMin);

            CheckHigh("cpu", "CPU 占用", snap.CpuUsage, cfg.AlertCpu, cfg.AlertCpu - 5, "%", now, cdMin, quiet, alerts, ref anyFlash);
            CheckHigh("ram", "内存占用", snap.RamPercent, cfg.AlertRam, cfg.AlertRam - 5, "%", now, cdMin, quiet, alerts, ref anyFlash);
            if (snap.GpuTemp > 0f)
                CheckHigh("gpu_temp", "GPU 温度", snap.GpuTemp, cfg.AlertGpuTemp, cfg.AlertGpuTemp - 5, "°C", now, cdMin, quiet, alerts, ref anyFlash);
            if (snap.DiskTotalGB > 0f)
            {
                float usedPct = Math.Max(0f, Math.Min(100f, (1f - snap.DiskFreeGB / snap.DiskTotalGB) * 100f));
                CheckHigh("disk", "系统盘 C: 已用", usedPct, cfg.AlertDisk, cfg.AlertDisk - 5, "%", now, cdMin, quiet, alerts, ref anyFlash);
            }
            // Only alert low battery when genuinely running on battery (guard against desktops reporting 255/AC)
            if (!snap.IsAC && snap.BatteryPercent > 0 && snap.BatteryPercent <= 100)
                CheckLow("battery", "电池电量", snap.BatteryPercent, cfg.AlertBattery, cfg.AlertBattery + 5, "%", now, cdMin, quiet, alerts, ref anyFlash);

            return alerts;
        }

        private void CheckHigh(string key, string label, float val, float trigger, float reset, string unit,
            DateTime now, double cdMin, bool quiet, List<string> alerts, ref bool anyFlash)
        {
            var st = State(key);
            if (st.Active)
            {
                if (val < reset) st.Active = false;
                return;
            }
            if (val >= trigger)
            {
                st.Active = true;
                if ((now - st.LastSent).TotalMinutes >= cdMin)
                {
                    st.LastSent = now;
                    anyFlash = true;
                    if (!quiet) alerts.Add(string.Format("{0} 达到 {1:0}{2}（阈值 {3:0}{2}）", label, val, unit, trigger));
                }
            }
        }

        private void CheckLow(string key, string label, float val, float trigger, float reset, string unit,
            DateTime now, double cdMin, bool quiet, List<string> alerts, ref bool anyFlash)
        {
            var st = State(key);
            if (st.Active)
            {
                if (val >= reset) st.Active = false;
                return;
            }
            if (val <= trigger)
            {
                st.Active = true;
                if ((now - st.LastSent).TotalMinutes >= cdMin)
                {
                    st.LastSent = now;
                    anyFlash = true;
                    if (!quiet) alerts.Add(string.Format("{0} 仅剩 {1:0}{2}（阈值 {3:0}{2}）", label, val, unit, trigger));
                }
            }
        }
    }

}
