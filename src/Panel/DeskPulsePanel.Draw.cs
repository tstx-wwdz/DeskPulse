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
    partial class DeskPulsePanel
    {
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
        // Uses precomputed tone LUT, interior row spans, single-channel chroma sampling, and sparse overlay scatter!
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
                    // Draw GDI+ overlay outside _composeLock so the vsync worker never blocks on text rendering
                    _overlayG.CompositingMode = CompositingMode.SourceCopy;
                    _overlayG.Clear(Color.Transparent);
                    _overlayG.CompositingMode = CompositingMode.SourceOver;
                    DrawPanel(_overlayG, true);
                    int ovLen = w * h * 4;
                    var obd = _overlayBmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                    lock (_composeLock)
                    {
                        if (_overlayBuf == null || _overlayBuf.Length != ovLen) _overlayBuf = new byte[ovLen];
                        Marshal.Copy(obd.Scan0, _overlayBuf, 0, ovLen);
                        RebuildOverlaySparse(w * h);
                        _overlayDirty = false;
                    }
                    _overlayBmp.UnlockBits(obd);
                }

                // Ultra-fast zero-GDI+ path: single fused buffer pass -> direct DIBSection -> UpdateLayeredWindow!
                // During edge collapse/expand slides, use the frozen full-size _slideBg with soft frosted blur
                // and atomic dstX/dstY ULW positioning to eliminate BitBlt flicker, edge clipping & 1-frame ghosting.
                if (EnsureFrameDib(w, h))
                {
                    bool composed = false;
                    bool isSliding = (_colState == CollapseState.Collapsing || _colState == CollapseState.Expanding || _colState == CollapseState.Collapsed);
                    lock (_composeLock)
                    {
                        byte[] useBg;
                        int useW, useH, usePX, usePY, useBlur;
                        if (isSliding && _slideBg != null && _slideBgW >= 16 && _slideBgH >= 16)
                        {
                            useBg = _slideBg; useW = _slideBgW; useH = _slideBgH; usePX = _slidePadX; usePY = _slidePadY;
                            // Focus-pull: gently frosted during slide, smoothly resolving to cfg.GlassBlur as _colProg -> 0
                            int targetSlideBlur = Math.Max(cfg.GlassBlur, (int)Math.Round(6f * Math.Min(1f, _colProg * 2.2f)));
                            useBlur = _colState == CollapseState.Collapsed ? Math.Max(cfg.GlassBlur, 6) : targetSlideBlur;
                        }
                        else
                        {
                            useBg = (_latestBg != null && _latestBgW >= 16 && _latestBgH >= 16 && IsVsyncWorkerRunning) ? _latestBg : _refractBg;
                            useW = (useBg == _latestBg) ? _latestBgW : _refractBgW;
                            useH = (useBg == _latestBg) ? _latestBgH : _refractBgH;
                            usePX = (useBg == _latestBg) ? _latestPadX : _refractPadX;
                            usePY = (useBg == _latestBg) ? _latestPadY : _refractPadY;
                            useBlur = cfg.GlassBlur;
                        }
                        if (useBg != null && useW >= 16 && useH >= 16)
                        {
                            int outLen = w * h * 4;
                            if (_outBuf == null || _outBuf.Length != outLen) _outBuf = new byte[outLen];
                            ComposeRefractCore(useBg, useW, useH, usePX, usePY, w, h, card, r,
                                useBlur, cfg.GlassRefraction, cfg.GlassChroma, cfg.GlassBoostWhite,
                                cfg.Opacity, cfg.AutoContrastText, _bgLightBlend, false,
                                _outBuf, ref _halfSrc, ref _halfTmp, ref _halfDst);
                            Marshal.Copy(_outBuf, 0, _frameDibBits, outLen);
                            composed = true;
                        }
                    }
                    if (composed)
                    {
                        if (_slideOverridePos)
                        {
                            PushFrameDib(w, h, _slideX, _slideY);
                            if (!isSliding) _slideOverridePos = false;
                        }
                        else PushFrameDib(w, h);
                        if (!isSliding) SyncWorkerParams();
                        return;
                    }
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
            PushFrameDib(w, h, Left, Top);
        }

        private void PushFrameDib(int w, int h, int dstX, int dstY)
        {
            if (_screenDc == IntPtr.Zero || _ulwDc == IntPtr.Zero) return;
            var size = new Native.SIZE(w, h);
            var src = new Native.POINT(0, 0);
            var dst = new Native.POINT(dstX, dstY);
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
                var dst = new Native.POINT(_slideOverridePos ? _slideX : Left, _slideOverridePos ? _slideY : Top);
                if (_colState == CollapseState.Expanded && _slideOverridePos) _slideOverridePos = false;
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
            bool isRefract = cfg.Theme == "refract";
            var th = ResolveTheme(ThemePalette.Get(cfg.Theme), cfg);
            var card = CardRect;
            float baseR = isRefract ? Math.Max(cfg.CardRadius, 22f) : cfg.CardRadius;
            float r = Math.Min(baseR, Math.Min(card.Width, card.Height) / 3.0f);
            bool borderless = cfg.Borderless;
            double effOpacity = Math.Max(0.28, Math.Min(0.96, cfg.Opacity * 0.90 + 0.14));
            int bgAlpha = borderless ? (int)(_hoverAnim * 56) : (int)Math.Round(effOpacity * 255);
            bool shadow = borderless || cfg.Opacity < 0.72 || isRefract;
            int shAlpha = borderless ? (_bgIsLight && cfg.AutoContrastText ? 125 : 150) : (_bgIsLight && cfg.AutoContrastText ? 90 : (isRefract ? 140 : 112));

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
            else if (!borderless)
            {
                // Standard glass card rendering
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

            // Only show the outer focus ring during active keyboard operation,
            // never after mouse clicks or closing the settings console.
            if (_focused && _focusViaKeyboard)
            {
                var fr = new RectangleF(card.X - 1.5f, card.Y - 1.5f, card.Width + 3f, card.Height + 3f);
                using (var fp = Gfx.RoundRect(fr, r + 1.5f))
                using (var pen = new Pen(Gfx.WithAlpha(th.Accent, 220), 2f))
                    g.DrawPath(pen, fp);
            }

            // ---- Pointer-Synced Dynamic Glass Effects (GlassExplorer) ----
            if (cfg.PointerEffect && !borderless && !Native.PrefersReducedMotion() && _lensPresence > 0.01f)
            {
                DrawPointerOverlay(g, card, r, th, cfg, isRefract);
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

            // ---- Feature 1: 3-pulse alert danger border flash ----
            if (_alertPulseTime > 0f)
            {
                float progress = 1f - (_alertPulseTime / AlertPulseDuration); // 0..1
                float wave = (float)Math.Abs(Math.Sin(progress * Math.PI * 3.0));
                int pa = Math.Max(0, Math.Min(235, (int)Math.Round(wave * 225f)));
                if (pa > 6)
                {
                    using (var ap = Gfx.RoundRect(card, r))
                    using (var ab = new Pen(Gfx.WithAlpha(th.Danger, pa), 2.4f))
                        g.DrawPath(ab, ap);
                }
            }

            // ---- Feature 8: Accent grab handle centered inside the solid exposed 8px card strip ----
            if (_colState == CollapseState.Collapsed && _colEdge != CollapseEdge.None)
            {
                float inset = ShadowMargin + 3.5f;
                using (var hp = new Pen(Gfx.WithAlpha(th.Accent, 240), 3.2f))
                {
                    hp.StartCap = LineCap.Round;
                    hp.EndCap = LineCap.Round;
                    if (_colEdge == CollapseEdge.Top)
                        g.DrawLine(hp, Width * 0.28f, Height - inset, Width * 0.72f, Height - inset);
                    else if (_colEdge == CollapseEdge.Bottom)
                        g.DrawLine(hp, Width * 0.28f, inset, Width * 0.72f, inset);
                    else if (_colEdge == CollapseEdge.Left)
                        g.DrawLine(hp, Width - inset, Height * 0.28f, Width - inset, Height * 0.72f);
                    else if (_colEdge == CollapseEdge.Right)
                        g.DrawLine(hp, inset, Height * 0.28f, inset, Height * 0.72f);
                }
            }
        }

        private void DrawPointerOverlay(Graphics g, RectangleF card, float r, ThemeTokens th, AppConfig cfg, bool isRefract)
        {
            float lp = _lensPresence;
            // Cursor spotlight tracks pointer 1:1 (_spotX/_spotY); rim specular & depth shadow use damped (_lightX/_lightY)
            float spx = card.X + _spotX * card.Width;
            float spy = card.Y + _spotY * card.Height;
            float px = card.X + _lightX * card.Width;
            float py = card.Y + _lightY * card.Height;
            float cx = card.X + card.Width * 0.5f;
            float cy = card.Y + card.Height * 0.5f;
            float dx = px - cx;
            float dy = py - cy;
            float nx = card.Width > 0 ? Math.Max(-1f, Math.Min(1f, dx / (card.Width * 0.5f))) : 0f;
            float ny = card.Height > 0 ? Math.Max(-1f, Math.Min(1f, dy / (card.Height * 0.5f))) : 0f;
            float snx = card.Width > 0 ? Math.Max(-1f, Math.Min(1f, (spx - cx) / (card.Width * 0.5f))) : 0f;
            float sny = card.Height > 0 ? Math.Max(-1f, Math.Min(1f, (spy - cy) / (card.Height * 0.5f))) : 0f;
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
                        Color cellTint = Gfx.WithAlpha(isRefract ? Color.White : th.Accent, (int)((isRefract ? 18 : 20) * _hoverCellFade));
                        using (var pp = Gfx.RoundRect(pill, pillR))
                        using (var pb = new SolidBrush(cellTint))
                            g.FillPath(pb, pp);

                        Color barCol = Gfx.WithAlpha(th.Accent, (int)(165 * _hoverCellFade));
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

                // 2) Cursor-synced radial caustic spotlight (1:1 locked to pointer via _spotX/_spotY!)
                float spotR = Math.Max(82f, Math.Min(156f, Math.Min(card.Width, card.Height) * 0.52f));
                using (var spotPath = new GraphicsPath())
                {
                    spotPath.AddEllipse(spx - spotR, spy - spotR, spotR * 2f, spotR * 2f);
                    using (var pgb = new PathGradientBrush(spotPath))
                    {
                        Color coreCol;
                        if (isRefract)
                            coreCol = Color.FromArgb((int)(26 * lp), 255, 255, 255);
                        else
                            coreCol = Gfx.WithAlpha(Gfx.Lerp(th.Accent, Color.White, 0.55f), (int)(36 * lp));
                        pgb.CenterColor = coreCol;
                        pgb.SurroundColors = new[] { Color.FromArgb(0, coreCol.R, coreCol.G, coreCol.B) };
                        g.FillPath(pgb, spotPath);
                    }
                }

                // 3) Dual offset specular glints (gives depth across non-refract themes)
                if (!isRefract)
                {
                    float g1R = Math.Max(14f, Math.Min(26f, spotR * 0.16f));
                    float g1x = spx - snx * 6f - g1R * 0.85f;
                    float g1y = spy - sny * 6f - g1R * 0.85f;
                    using (var gp = new GraphicsPath())
                    {
                        gp.AddEllipse(g1x, g1y, g1R * 1.4f, g1R * 1.0f);
                        using (var pgb = new PathGradientBrush(gp))
                        {
                            int ga = (int)(34 * lp);
                            pgb.CenterColor = Color.FromArgb(ga, 255, 255, 255);
                            pgb.SurroundColors = new[] { Color.FromArgb(0, 255, 255, 255) };
                            g.FillPath(pgb, gp);
                        }
                    }

                    // Directional inset bevel shifts toward pointer side
                    var shA = new RectangleF(card.X + nx * 2.8f, card.Y + ny * 2.8f, card.Width, card.Height);
                    var shB = new RectangleF(card.X - nx * 2.8f, card.Y - ny * 2.8f, card.Width, card.Height);
                    using (var pA = Gfx.RoundRect(shA, r))
                    using (var pB = Gfx.RoundRect(shB, r))
                    using (var penHi = new Pen(Color.FromArgb((int)(42 * lp), 255, 255, 255), 1.8f))
                    using (var penLo = new Pen(Color.FromArgb((int)(32 * lp), 0, 0, 0), 1.6f))
                    {
                        g.DrawPath(penLo, pA);
                        g.DrawPath(penHi, pB);
                    }
                }

                // 4) GlassExplorer rotating dual opposing rim specular
                using (var rimGrad = new LinearGradientBrush(card, Color.Transparent, Color.Transparent, angleDeg))
                {
                    int aNear = (int)((isRefract ? 195 : 165) * lp);
                    int aFar = (int)((isRefract ? 115 : 85) * lp);
                    Color cNear = isRefract ? Color.FromArgb(aNear, 255, 255, 255) : Gfx.WithAlpha(Gfx.Lerp(th.Accent, Color.White, 0.72f), aNear);
                    Color cFar = isRefract ? Color.FromArgb(aFar, 255, 255, 255) : Gfx.WithAlpha(th.Accent2, aFar);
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

                // 5) Subtle directional edge shadow inside opposite corner
                float oppX = card.X + card.Width * (0.5f - nx * 0.45f);
                float oppY = card.Y + card.Height * (0.5f - ny * 0.45f);
                float shadR = Math.Max(card.Width, card.Height) * 0.55f;
                using (var sp = new GraphicsPath())
                {
                    sp.AddEllipse(oppX - shadR, oppY - shadR, shadR * 2f, shadR * 2f);
                    using (var pgb = new PathGradientBrush(sp))
                    {
                        int sa = (int)(26 * lp);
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
}
