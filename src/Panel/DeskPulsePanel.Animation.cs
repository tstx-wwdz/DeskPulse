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


    partial class DeskPulsePanel
    {
        private void SampleBackdropColor(bool immediate)
        {
            if (!IsHandleCreated || !Visible) return;
            var now = DateTime.UtcNow;
            double minGap = _dragging ? 80.0 : 180.0;
            if (!immediate && (now - _lastBgSample).TotalMilliseconds < minGap) return;
            _lastBgSample = now;

            try
            {
                var sc = Screen.FromHandle(Handle).Bounds;
                var samples = new List<Color>(64);
                int pad = 5;

                int spanX1 = Math.Max(sc.Left, Left), spanX2 = Math.Min(sc.Right, Right);
                int spanY1 = Math.Max(sc.Top, Top), spanY2 = Math.Min(sc.Bottom, Bottom);
                int w = spanX2 - spanX1;
                int h = spanY2 - spanY1;

                // In Borderless mode, sample pure transparent pixels DIRECTLY behind the text via _frameBmp alpha mask
                // (1 single screen read, works flush at screen edges & over small dialogs, keeps WDA_NONE for screenshots!)
                if (_mgr.Config.Borderless && w >= 12 && h >= 12 && _frameBmp != null && _frameBmp.Width == Width && _frameBmp.Height == Height)
                {
                    int offX = spanX1 - Left;
                    int offY = spanY1 - Top;
                    using (var snap = new Bitmap(w, h, PixelFormat.Format32bppArgb))
                    using (var g = Graphics.FromImage(snap))
                    {
                        g.CopyFromScreen(spanX1, spanY1, 0, 0, new Size(w, h));
                        var sbd = snap.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                        var fbd = _frameBmp.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                        try
                        {
                            int sStride = sbd.Stride, fStride = fbd.Stride;
                            var sBuf = new byte[Math.Abs(sStride) * h];
                            var fBuf = new byte[Math.Abs(fStride) * Height];
                            Marshal.Copy(sbd.Scan0, sBuf, 0, sBuf.Length);
                            Marshal.Copy(fbd.Scan0, fBuf, 0, fBuf.Length);
                            int cols = 10, rows = 8;
                            for (int r = 0; r < rows; r++)
                            {
                                int py = (int)((r + 0.5) * h / rows);
                                int fy = py + offY;
                                if (py < 0 || py >= h || fy < 0 || fy >= Height) continue;
                                for (int c = 0; c < cols; c++)
                                {
                                    int px = (int)((c + 0.5) * w / cols);
                                    int fx = px + offX;
                                    if (px < 0 || px >= w || fx < 0 || fx >= Width) continue;
                                    byte fa = fBuf[fy * fStride + fx * 4 + 3];
                                    if (fa > 20) continue; // skip our own text / icon / shadow pixels!
                                    int si = py * sStride + px * 4;
                                    samples.Add(Color.FromArgb(255, sBuf[si + 2], sBuf[si + 1], sBuf[si]));
                                }
                            }
                        }
                        finally
                        {
                            snap.UnlockBits(sbd);
                            _frameBmp.UnlockBits(fbd);
                        }
                    }
                }

                // Fallback (card themes or if mask had too few open pixels): 4 thin strips outside panel edges
                if (samples.Count < 4)
                {
                    samples.Clear();
                    int topY = Math.Max(sc.Top, Top - pad);
                    int botY = Math.Min(sc.Bottom - 1, Bottom + pad);
                    int leftX = Math.Max(sc.Left, Left - pad);
                    int rightX = Math.Min(sc.Right - 1, Right + pad);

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
                bool hadPrev = _hasSampledBg;
                bool prevLight = _bgIsLight;
                Color prevAvg = _sampledBg;
                _sampledBg = avg;

                // Hysteresis avoids flicker on borderline mid-gray backgrounds
                double lum = Gfx.RelativeLuminance(avg);
                if (!hadPrev) _bgIsLight = lum > 0.48;
                else if (lum > 0.52) _bgIsLight = true;
                else if (lum < 0.42) _bgIsLight = false;

                bool colorChanged = !hadPrev || prevLight != _bgIsLight ||
                    Math.Abs(prevAvg.R - avg.R) > 3 || Math.Abs(prevAvg.G - avg.G) > 3 || Math.Abs(prevAvg.B - avg.B) > 3;

                if (immediate || !hadPrev || Native.PrefersReducedMotion())
                {
                    _smoothBg = avg;
                    _bgLightBlend = _bgIsLight ? 1f : 0f;
                    _hasSampledBg = true;
                }
                if (immediate || colorChanged)
                {
                    _dirty = true;
                    _mgr.KickAnimation();
                }
            }
            catch { }
        }

        private ThemeTokens ResolveTheme(ThemeTokens baseTh, AppConfig cfg)
        {
            if (!cfg.AutoContrastText || !_hasSampledBg)
            {
                Gfx.ShadowBaseColor = Color.Black;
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
                t.Accent = Gfx.Lerp(baseTh.Accent, Gfx.Lerp(baseTh.Accent, darkInk, 0.44f), lightT);
                t.Accent2 = Gfx.Lerp(baseTh.Accent2, Gfx.Lerp(baseTh.Accent2, darkInk, 0.52f), lightT);
                t.Ok = Gfx.Lerp(baseTh.Ok, Color.FromArgb(4, 120, 87), lightT);
                t.Warn = Gfx.Lerp(baseTh.Warn, Color.FromArgb(146, 64, 14), lightT);
                t.Danger = Gfx.Lerp(baseTh.Danger, Color.FromArgb(159, 18, 57), lightT);
            }

            // Flip subtle text shadow polarity smoothly
            Gfx.ShadowBaseColor = Gfx.Lerp(Color.Black, Color.White, lightT);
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
            bool animDirty;
            return StepAnimation(dt, true, out animDirty);
        }

        public bool StepAnimation(float dt, bool renderNow, out bool animDirty)
        {
            animDirty = false;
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
                lock (_paramLock) { _pLightBlend = _bgLightBlend; }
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

                if (_mgr.Config.AutoContrastText && _hasSampledBg && _colState != CollapseState.Collapsed)
                {
                    float targetLight = _bgIsLight ? 1f : 0f;
                    if (Math.Abs(_bgLightBlend - targetLight) > 0.008f)
                    {
                        _bgLightBlend += (targetLight - _bgLightBlend) * Math.Min(1f, dt * 15f);
                        _dirty = true; animating = true;
                    }
                    else _bgLightBlend = targetLight;
                    lock (_paramLock) { _pLightBlend = _bgLightBlend; }

                    if (Math.Abs(_smoothBg.R - _sampledBg.R) > 1 || Math.Abs(_smoothBg.G - _sampledBg.G) > 1 || Math.Abs(_smoothBg.B - _sampledBg.B) > 1)
                    {
                        var nextBg = Gfx.Lerp(_smoothBg, _sampledBg, Math.Min(1f, dt * 15f));
                        if (nextBg == _smoothBg) _smoothBg = _sampledBg;
                        else { _smoothBg = nextBg; _dirty = true; animating = true; }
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
                    // Snappy critically-damped rim-light spring (substepped for stability);
                    // cursor spotlight (_spotX/_spotY) tracks the pointer 1:1 with zero lag!
                    const float omega = 32f;
                    const float zeta = 0.92f;
                    float rem = Math.Min(0.033f, dt);
                    float dx = _targetLightX - _lightX;
                    float dy = _targetLightY - _lightY;
                    while (rem > 0f)
                    {
                        float sdt = rem > 0.012f ? 0.012f : rem;
                        rem -= sdt;
                        dx = _targetLightX - _lightX;
                        dy = _targetLightY - _lightY;
                        float ax = omega * omega * dx - 2f * zeta * omega * _lightVx;
                        float ay = omega * omega * dy - 2f * zeta * omega * _lightVy;
                        _lightVx += ax * sdt;
                        _lightVy += ay * sdt;
                        _lightX += _lightVx * sdt;
                        _lightY += _lightVy * sdt;
                    }
                    if (_lightX < 0f) { _lightX = 0f; _lightVx = 0f; } else if (_lightX > 1f) { _lightX = 1f; _lightVx = 0f; }
                    if (_lightY < 0f) { _lightY = 0f; _lightVy = 0f; } else if (_lightY > 1f) { _lightY = 1f; _lightVy = 0f; }
                    dx = _targetLightX - _lightX;
                    dy = _targetLightY - _lightY;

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

            // Feature 1: 3-pulse danger border flash countdown
            if (_alertPulseTime > 0f)
            {
                _alertPulseTime = Math.Max(0f, _alertPulseTime - dt);
                _dirty = true;
                if (_alertPulseTime > 0f) animating = true;
            }

            // Feature 8: Edge auto-collapse state machine
            if (!CanAutoCollapse())
            {
                if (_colState != CollapseState.Expanded || _colProg > 0f)
                {
                    _colState = CollapseState.Expanded;
                    _colEdge = CollapseEdge.None;
                    _colProg = 0f;
                    _slideOverridePos = false;
                    _slideBg = null;
                    Location = new Point(_expandedX, _expandedY);
                    if (_mgr.Config.Theme == "refract")
                    {
                        CaptureRefractBackdrop(true);
                        lock (_composeLock) { _latestBg = null; }
                    }
                    SyncWorkerParams();
                    _dirty = true;
                }
            }
            else if (_colState == CollapseState.WaitCollapse)
            {
                if (_hover) { _colState = CollapseState.Expanded; }
                else if ((DateTime.UtcNow - _colTimerStart).TotalMilliseconds >= _mgr.Config.CollapseDelayMs)
                {
                    _colEdge = DetectOuterEdge();
                    if (_colEdge != CollapseEdge.None)
                    {
                        CancelHoverChart(true);
                        if (ClampExpandedInsideWorkingArea()) _mgr.SaveConfig();
                        if (_mgr.Config.Theme == "refract") SnapshotSlideBackdrop(false);
                        _colState = reduced ? CollapseState.Collapsed : CollapseState.Collapsing;
                        _colProg = reduced ? 1f : 0f;
                        _slideOverridePos = false;
                        if (reduced)
                        {
                            Location = GetCollapsedLocation(_colEdge);
                        }
                        SyncWorkerParams();
                        _dirty = true;
                        animating = !reduced;
                    }
                    else _colState = CollapseState.Expanded;
                }
                else animating = true;
            }
            else if (_colState == CollapseState.WaitExpand)
            {
                if (!_hover) { _colState = CollapseState.Collapsed; }
                else if ((DateTime.UtcNow - _colTimerStart).TotalMilliseconds >= 150)
                {
                    if (ClampExpandedInsideWorkingArea()) _mgr.SaveConfig();
                    _colState = reduced ? CollapseState.Expanded : CollapseState.Expanding;
                    _colProg = reduced ? 0f : _colProg;
                    _slideOverridePos = false;
                    if (reduced)
                    {
                        _slideBg = null;
                        Location = new Point(_expandedX, _expandedY);
                        if (_mgr.Config.Theme == "refract")
                        {
                            CaptureRefractBackdrop(true);
                            lock (_composeLock) { _latestBg = null; }
                        }
                        SyncWorkerParams();
                        int hc = HitMetricCell(PointToClient(Cursor.Position));
                        _hoverCellIndex = hc;
                        if (hc >= 0) ScheduleHoverChart(hc);
                    }
                    else if (_mgr.Config.Theme == "refract")
                    {
                        // Single clean BitBlt at destination (_expandedX, _expandedY) before sliding out:
                        // eliminates per-frame BitBlt stalls, edge clipping distortion & polarity flicker!
                        SnapshotSlideBackdrop(true);
                    }
                    _dirty = true;
                    animating = !reduced;
                }
                else animating = true;
            }
            else if (_colState == CollapseState.Collapsing || _colState == CollapseState.Expanding)
            {
                float step = dt / CollapseAnimSec;
                bool finished = false;
                if (_colState == CollapseState.Collapsing)
                {
                    _colProg += step;
                    if (_colProg >= 1f)
                    {
                        _colProg = 1f;
                        _colState = CollapseState.Collapsed;
                        finished = true;
                    }
                    else animating = true;
                }
                else
                {
                    _colProg -= step;
                    if (_colProg <= 0f)
                    {
                        _colProg = 0f;
                        _colState = CollapseState.Expanded;
                        finished = true;
                    }
                    else animating = true;
                }
                // Ease-out cubic interpolation
                float t = 1f - (float)Math.Pow(1f - _colProg, 3.0);
                var cp = GetCollapsedLocation(_colEdge);
                int ix = (int)Math.Round(_expandedX + (cp.X - _expandedX) * t);
                int iy = (int)Math.Round(_expandedY + (cp.Y - _expandedY) * t);

                if (finished)
                {
                    Location = new Point(ix, iy);
                    // Always pass explicit final (ix, iy) into UpdateLayeredWindow on the settle frame
                    // so WinForms can never yank the HWND back if Location matched the pre-moved ULW rect.
                    _slideOverridePos = true;
                    _slideX = ix;
                    _slideY = iy;
                    if (_colState == CollapseState.Expanded)
                    {
                        // Destination snapshot is already in _refractBg; drop _slideBg & stale _latestBg before waking worker!
                        _slideBg = null;
                        lock (_composeLock) { _latestBg = null; }
                        SyncWorkerParams();
                        if (!_hover)
                        {
                            _colEdge = DetectOuterEdge();
                            if (_colEdge != CollapseEdge.None) { _colState = CollapseState.WaitCollapse; _colTimerStart = DateTime.UtcNow; animating = true; }
                        }
                        else
                        {
                            int hc = HitMetricCell(PointToClient(Cursor.Position));
                            _hoverCellIndex = hc;
                            if (hc >= 0) ScheduleHoverChart(hc);
                        }
                    }
                    else
                    {
                        SyncWorkerParams();
                    }
                }
                else
                {
                    // Keep intermediate slide frames >=1px away from the final target so WinForms Location setter
                    // on the settle frame ALWAYS triggers WM_MOVE and updates Left/Top/Bounds cleanly!
                    int destX = (_colState == CollapseState.Collapsing) ? cp.X : _expandedX;
                    int destY = (_colState == CollapseState.Collapsing) ? cp.Y : _expandedY;
                    if (ix == destX && iy == destY)
                    {
                        if (cp.X != _expandedX) ix += (cp.X > _expandedX ? -1 : 1) * (_colState == CollapseState.Collapsing ? 1 : -1);
                        else if (cp.Y != _expandedY) iy += (cp.Y > _expandedY ? -1 : 1) * (_colState == CollapseState.Collapsing ? 1 : -1);
                    }
                    _slideOverridePos = true;
                    _slideX = ix;
                    _slideY = iy;
                }
                _dirty = true;
            }

            if (_dirty)
            {
                animDirty = true;
                if (renderNow) { _dirty = false; RenderLayered(); }
            }
            return animating;
        }

    }
}
