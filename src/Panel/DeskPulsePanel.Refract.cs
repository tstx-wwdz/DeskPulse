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
        private static int ComputeRefractPad(AppConfig cfg)
        {
            int blurReach = 0;
            if (cfg.GlassBlur > 0)
            {
                int r = Math.Max(1, (cfg.GlassBlur + 1) / 2);
                int passes = r >= 3 ? 2 : 1;
                blurReach = r * 2 * passes;
            }
            float refractStrength = cfg.GlassRefraction * 0.42f;
            float chromaSpread = cfg.GlassChroma * 0.09f;
            int chromaOut = chromaSpread > 1f ? (int)Math.Ceiling((chromaSpread - 1f) * refractStrength) : 0;
            return Math.Max(8, Math.Min(28, blurReach + chromaOut + 4));
        }

        // Perimeter-weighted dense fingerprint hash read DIRECTLY from a top-down DIBSection!
        // Covers a 20x20 body grid PLUS explicit top/bottom/left/right border & pad strips so bottom-entering windows never stall!
        private static long ComputePerimeterHash(IntPtr dibBits, int cw, int ch, int stride, int padX, int padY,
            ref int[] prevSamples, ref int[] curSamples, out int changedCount, out int sampleCount)
        {
            const int maxSamples = 1024;
            if (curSamples == null || curSamples.Length < maxSamples) curSamples = new int[maxSamples];
            if (prevSamples == null || prevSamples.Length < maxSamples) prevSamples = new int[maxSamples];

            long hash = 17;
            int idx = 0;
            int chg = 0;

            // 1) Body 20x20 grid (spanning full 0..cw-1 / 0..ch-1)
            int stepX = Math.Max(4, cw / 20);
            int stepY = Math.Max(4, ch / 20);
            for (int y = 0; y < ch && idx < maxSamples; y += stepY)
            {
                int row = y * stride;
                for (int x = 0; x < cw && idx < maxSamples; x += stepX)
                {
                    int px = Marshal.ReadInt32(dibBits, row + x * 4) & 0x00FFFFFF;
                    curSamples[idx] = px;
                    if (px != prevSamples[idx]) chg++;
                    hash = hash * 31 + px;
                    idx++;
                }
            }

            // 2) Explicit horizontal edge strips (top pad, top panel, bottom panel, bottom pad)
            int yTopPad = Math.Max(0, Math.Min(ch - 1, 2));
            int yTopCard = Math.Max(0, Math.Min(ch - 1, padY + 2));
            int yBotCard = Math.Max(0, Math.Min(ch - 1, ch - padY - 3));
            int yBotPad = Math.Max(0, Math.Min(ch - 1, ch - 3));
            int eStepX = Math.Max(4, cw / 32);
            int[] hRows = new[] { yTopPad, yTopCard, yBotCard, yBotPad };
            for (int ri = 0; ri < hRows.Length && idx < maxSamples; ri++)
            {
                int ry = hRows[ri];
                if (ri > 0 && ry == hRows[ri - 1]) continue;
                int row = ry * stride;
                for (int x = 2; x < cw - 2 && idx < maxSamples; x += eStepX)
                {
                    int px = Marshal.ReadInt32(dibBits, row + x * 4) & 0x00FFFFFF;
                    curSamples[idx] = px;
                    if (px != prevSamples[idx]) chg++;
                    hash = hash * 31 + px;
                    idx++;
                }
            }

            // 3) Explicit vertical edge strips (left pad, left panel, right panel, right pad)
            int xLPad = Math.Max(0, Math.Min(cw - 1, 2));
            int xLCard = Math.Max(0, Math.Min(cw - 1, padX + 2));
            int xRCard = Math.Max(0, Math.Min(cw - 1, cw - padX - 3));
            int xRPad = Math.Max(0, Math.Min(cw - 1, cw - 3));
            int eStepY = Math.Max(4, ch / 24);
            int[] vCols = new[] { xLPad, xLCard, xRCard, xRPad };
            for (int ci = 0; ci < vCols.Length && idx < maxSamples; ci++)
            {
                int cx = vCols[ci];
                if (ci > 0 && cx == vCols[ci - 1]) continue;
                int colOff = cx * 4;
                for (int y = 2; y < ch - 2 && idx < maxSamples; y += eStepY)
                {
                    int px = Marshal.ReadInt32(dibBits, y * stride + colOff) & 0x00FFFFFF;
                    curSamples[idx] = px;
                    if (px != prevSamples[idx]) chg++;
                    hash = hash * 31 + px;
                    idx++;
                }
            }

            changedCount = chg;
            sampleCount = idx;
            return hash;
        }

        public void SyncWorkerParams()
        {
            if (!IsHandleCreated) return;
            var cfg = _mgr.Config;
            var card = CardRect;
            float r = Math.Min(Math.Max(cfg.CardRadius, 22f), Math.Min(card.Width, card.Height) / 3.0f);
            var vs = SystemInformation.VirtualScreen;
            bool active = Visible && cfg.Theme == "refract" && !cfg.Borderless && _wdaActive && !_dragging && !_resizing && _colState == CollapseState.Expanded;
            lock (_paramLock)
            {
                _pLeft = Left; _pTop = Top; _pWidth = Width; _pHeight = Height;
                _pPad = ComputeRefractPad(cfg);
                _pBlur = cfg.GlassBlur; _pRefract = cfg.GlassRefraction; _pChroma = cfg.GlassChroma;
                _pBoostWhite = cfg.GlassBoostWhite; _pOpacity = cfg.Opacity;
                _pAutoContrast = cfg.AutoContrastText; _pIsLight = _bgIsLight; _pLightBlend = _bgLightBlend;
                _pCardX = card.X; _pCardY = card.Y; _pCardW = card.Width; _pCardH = card.Height; _pCardRad = r;
                _pVsLeft = vs.Left; _pVsTop = vs.Top; _pVsRight = vs.Right; _pVsBottom = vs.Bottom;
                _vsyncActive = active;
            }
            if (active && !_vsyncFailed) StartVsyncWorker();
        }

        public bool IsVsyncWorkerRunning { get { return _vsyncThread != null && _vsyncThread.IsAlive && _vsyncActive && !_vsyncFailed; } }

        private void StartVsyncWorker()
        {
            if (_vsyncThread != null && _vsyncThread.IsAlive) return;
            _vsyncStop = false;
            _vsyncThread = new Thread(VsyncWorkerLoop)
            {
                IsBackground = true,
                Priority = ThreadPriority.AboveNormal,
                Name = "DeskPulse-Vsync"
            };
            _vsyncThread.Start();
        }

        public void StopVsyncWorker()
        {
            _vsyncStop = true;
            _vsyncActive = false;
            var t = _vsyncThread;
            _vsyncThread = null;
            if (t != null && t.IsAlive && Thread.CurrentThread != t)
            {
                try { t.Join(250); } catch { }
            }
        }

        private void VsyncWorkerLoop()
        {
            IntPtr wScreenDc = IntPtr.Zero, wCapDc = IntPtr.Zero, wCapDib = IntPtr.Zero, wCapOld = IntPtr.Zero, wCapBits = IntPtr.Zero;
            int wCapW = 0, wCapH = 0;
            byte[] wBgA = null, wBgB = null, wHalfSrc = null, wHalfTmp = null, wHalfDst = null;
            bool wUseA = true;
            int[] wPrev = null, wCur = null;
            long lastHash = 0;
            bool hasHash = false;
            DateTime lastChange = DateTime.MinValue;
            DateTime lastFlip = DateTime.MinValue;
            int flushFailCount = 0;
            var cycleSw = Stopwatch.StartNew();

            try
            {
                wScreenDc = Native.GetDC(IntPtr.Zero);
                if (wScreenDc == IntPtr.Zero) { _vsyncFailed = true; return; }

                while (!_vsyncStop)
                {
                    if (!_vsyncActive)
                    {
                        Thread.Sleep(24);
                        continue;
                    }

                    // Steady vsync-locked cadence measured from previous capture start:
                    // ~60Hz during motion (10ms DWM breathing room -> kills 6.2↔13.7ms judder & 11ms BitBlt spikes!),
                    // stepping gently down to ~30Hz / ~20Hz when idle.
                    double idleMs = (DateTime.UtcNow - lastChange).TotalMilliseconds;
                    double minCycleMs = idleMs > 1500 ? 46.0 : (idleMs > 400 ? 31.0 : 15.0);
                    while (!_vsyncStop && _vsyncActive)
                    {
                        int hr = 0;
                        try { hr = Native.DwmFlush(); } catch { hr = -1; }
                        if (hr != 0)
                        {
                            flushFailCount++;
                            if (flushFailCount > 5) { _vsyncFailed = true; return; }
                            Thread.Sleep(16);
                            break;
                        }
                        flushFailCount = 0;
                        if (cycleSw.Elapsed.TotalMilliseconds >= minCycleMs) break;
                    }
                    if (_vsyncStop || !_vsyncActive) continue;
                    cycleSw.Restart();

                    // Snapshot panel bounds & config atomically
                    int pL, pT, pW, pH, pad, blur, refr, chroma, vsL, vsT, vsR, vsB;
                    bool boost, autoC, isLight;
                    float lightBlend;
                    double opacity;
                    RectangleF card; float rad;
                    lock (_paramLock)
                    {
                        if (!_vsyncActive || _pWidth < 16 || _pHeight < 16) continue;
                        pL = _pLeft; pT = _pTop; pW = _pWidth; pH = _pHeight; pad = _pPad;
                        blur = _pBlur; refr = _pRefract; chroma = _pChroma;
                        boost = _pBoostWhite; opacity = _pOpacity; autoC = _pAutoContrast;
                        isLight = _pIsLight; lightBlend = _pLightBlend;
                        card = new RectangleF(_pCardX, _pCardY, _pCardW, _pCardH); rad = _pCardRad;
                        vsL = _pVsLeft; vsT = _pVsTop; vsR = _pVsRight; vsB = _pVsBottom;
                    }

                    int sx = Math.Max(vsL, pL - pad);
                    int sy = Math.Max(vsT, pT - pad);
                    int ex = Math.Min(vsR, pL + pW + pad);
                    int ey = Math.Min(vsB, pT + pH + pad);
                    int cw = ex - sx, ch = ey - sy;
                    if (cw < 16 || ch < 16) continue;

                    // Ensure worker-private top-down DIBSection
                    if (wCapDc == IntPtr.Zero || wCapW != cw || wCapH != ch)
                    {
                        if (wCapDc != IntPtr.Zero)
                        {
                            if (wCapOld != IntPtr.Zero) { Native.SelectObject(wCapDc, wCapOld); wCapOld = IntPtr.Zero; }
                            if (wCapDib != IntPtr.Zero) { Native.DeleteObject(wCapDib); wCapDib = IntPtr.Zero; }
                            Native.DeleteDC(wCapDc); wCapDc = IntPtr.Zero;
                        }
                        wCapDc = Native.CreateCompatibleDC(wScreenDc);
                        if (wCapDc == IntPtr.Zero) continue;
                        var bi = new Native.BITMAPINFO();
                        bi.bmiHeader.biSize = (uint)Marshal.SizeOf(typeof(Native.BITMAPINFOHEADER));
                        bi.bmiHeader.biWidth = cw; bi.bmiHeader.biHeight = -ch;
                        bi.bmiHeader.biPlanes = 1; bi.bmiHeader.biBitCount = 32; bi.bmiHeader.biCompression = Native.BI_RGB;
                        wCapDib = Native.CreateDIBSection(wCapDc, ref bi, Native.DIB_RGB_COLORS, out wCapBits, IntPtr.Zero, 0);
                        if (wCapDib == IntPtr.Zero || wCapBits == IntPtr.Zero)
                        {
                            Native.DeleteDC(wCapDc); wCapDc = IntPtr.Zero; continue;
                        }
                        wCapOld = Native.SelectObject(wCapDc, wCapDib);
                        wCapW = cw; wCapH = ch;
                        hasHash = false;
                    }

                    // Vsync-aligned screen readback directly into worker DIB
                    if (!Native.BitBlt(wCapDc, 0, 0, cw, ch, wScreenDc, sx, sy, Native.SRCCOPY)) continue;

                    int stride = cw * 4;
                    int padX = pL - sx, padY = pT - sy;
                    int chgCnt, sampCnt;
                    long hash = ComputePerimeterHash(wCapBits, cw, ch, stride, padX, padY, ref wPrev, ref wCur, out chgCnt, out sampCnt);

                    bool changed = (!hasHash || hash != lastHash || chgCnt > 0);
                    if (!changed) continue;

                    hasHash = true;
                    lastHash = hash;
                    lastChange = DateTime.UtcNow;
                    int[] tmp = wPrev; wPrev = wCur; wCur = tmp;
                    int len = stride * ch;
                    // Double-buffered capture arrays so UI thread can safely read _latestBg while worker captures next frame!
                    byte[] wBg;
                    if (wUseA) { if (wBgA == null || wBgA.Length != len) wBgA = new byte[len]; wBg = wBgA; }
                    else { if (wBgB == null || wBgB.Length != len) wBgB = new byte[len]; wBg = wBgB; }
                    wUseA = !wUseA;
                    Marshal.Copy(wCapBits, wBg, 0, len);

                    // Detect luminance polarity with wide hysteresis + 350ms debounce; NEVER snap veil RGB directly!
                    // UI thread smoothly eases _bgLightBlend -> _pLightBlend so veil and text cross-fade in lockstep!
                    bool flipContrast = false;
                    Color avgBg = Color.Empty;
                    bool newIsLight = isLight;
                    if (autoC && (DateTime.UtcNow - lastFlip).TotalMilliseconds >= 350)
                    {
                        double sr = 0, sg = 0, sb = 0; int cnt = 0;
                        int lxStep = Math.Max(8, cw / 8), lyStep = Math.Max(8, ch / 8);
                        for (int y = lyStep; y < ch - lyStep; y += lyStep)
                        {
                            int row = y * stride;
                            for (int x = lxStep; x < cw - lxStep; x += lxStep)
                            {
                                int ii = row + x * 4;
                                sb += wBg[ii]; sg += wBg[ii + 1]; sr += wBg[ii + 2]; cnt++;
                            }
                        }
                        if (cnt > 0)
                        {
                            avgBg = Color.FromArgb(255, (int)(sr / cnt), (int)(sg / cnt), (int)(sb / cnt));
                            double lum = Gfx.RelativeLuminance(avgBg);
                            if (lum > 0.60) newIsLight = true;
                            else if (lum < 0.34) newIsLight = false;
                            if (newIsLight != isLight)
                            {
                                flipContrast = true;
                                lastFlip = DateTime.UtcNow;
                                lock (_paramLock) { _pIsLight = newIsLight; }
                            }
                        }
                    }

                    // Compose completely off the UI thread into double-buffered _backOutBuf using smooth lightBlend!
                    int outLen = pW * pH * 4;
                    if (_backOutBuf == null || _backOutBuf.Length != outLen) _backOutBuf = new byte[outLen];
                    lock (_composeLock)
                    {
                        _latestBg = wBg; _latestBgW = cw; _latestBgH = ch; _latestPadX = padX; _latestPadY = padY;
                        if (pW != Width || pH != Height) continue;
                        ComposeRefractCore(wBg, cw, ch, padX, padY, pW, pH, card, rad,
                            blur, refr, chroma, boost, opacity, autoC, lightBlend, false,
                            _backOutBuf, ref wHalfSrc, ref wHalfTmp, ref wHalfDst);
                        // Atomic swap latest-wins front/back buffer
                        byte[] swap = _frontOutBuf;
                        _frontOutBuf = _backOutBuf;
                        _backOutBuf = swap;
                        _frontW = pW; _frontH = pH;
                        if (flipContrast)
                        {
                            _pendingAvgBg = avgBg;
                            _pendingBgIsLight = newIsLight;
                            _hasPendingBgFlip = true;
                        }
                    }

                    if (Interlocked.Exchange(ref _presentPending, 1) == 0 && IsHandleCreated && !_vsyncStop)
                    {
                        try { BeginInvoke(_presentAction); }
                        catch { Interlocked.Exchange(ref _presentPending, 0); }
                    }
                }
            }
            catch { _vsyncFailed = true; }
            finally
            {
                if (wCapDc != IntPtr.Zero)
                {
                    if (wCapOld != IntPtr.Zero) Native.SelectObject(wCapDc, wCapOld);
                    if (wCapDib != IntPtr.Zero) Native.DeleteObject(wCapDib);
                    Native.DeleteDC(wCapDc);
                }
                if (wScreenDc != IntPtr.Zero) Native.ReleaseDC(IntPtr.Zero, wScreenDc);
            }
        }

        private void PresentLatestFrame()
        {
            Interlocked.Exchange(ref _presentPending, 0);
            if (IsDisposed || !IsHandleCreated || !Visible || _dragging || _resizing) return;
            if (_mgr.Config.Theme != "refract" || _mgr.Config.Borderless) return;

            bool needOverlay = false;
            if (_hasPendingBgFlip)
            {
                _hasPendingBgFlip = false;
                _hasSampledBg = true;
                _sampledBg = _pendingAvgBg;
                _bgIsLight = _pendingBgIsLight;
                lock (_paramLock) { _pIsLight = _bgIsLight; }
                _mgr.KickAnimation(); // Smoothly cross-fade BOTH glass veil & text polarity together!
                needOverlay = true;
            }
            if (needOverlay || _overlayDirty)
            {
                EnsureOverlayBuffer(Width, Height);
                // Perform GDI+ overlay redraw OUTSIDE _composeLock so the vsync worker never stalls!
                _overlayG.CompositingMode = CompositingMode.SourceCopy;
                _overlayG.Clear(Color.Transparent);
                _overlayG.CompositingMode = CompositingMode.SourceOver;
                DrawPanel(_overlayG, true);
                int ovLen = Width * Height * 4;
                var obd = _overlayBmp.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                lock (_composeLock)
                {
                    if (_overlayBuf == null || _overlayBuf.Length != ovLen) _overlayBuf = new byte[ovLen];
                    Marshal.Copy(obd.Scan0, _overlayBuf, 0, ovLen);
                    RebuildOverlaySparse(Width * Height);
                    _overlayDirty = false;
                }
                _overlayBmp.UnlockBits(obd);
            }

            byte[] frame = null;
            int fw = 0, fh = 0;
            if (needOverlay)
            {
                // Re-compose with the fresh overlay + _latestBg so updated text/veil ALWAYS appear on the exact same frame!
                RenderLayered(false);
                return;
            }
            lock (_composeLock)
            {
                if (_frontOutBuf != null && _frontW == Width && _frontH == Height && _frontOutBuf.Length == Width * Height * 4)
                {
                    frame = _frontOutBuf; fw = _frontW; fh = _frontH;
                }
            }
            if (frame != null && EnsureFrameDib(fw, fh))
            {
                Marshal.Copy(frame, 0, _frameDibBits, fw * fh * 4);
                PushFrameDib(fw, fh);
            }
        }

        // Captures live backdrop for the unified frame scheduler (fallback when vsync worker is inactive)
        public bool CaptureRefractLiveFrame(out bool needOverlay)
        {
            needOverlay = false;
            if (_refractBusy) return false;
            if (!IsHandleCreated || !Visible || _mgr.Config.Theme != "refract" || _mgr.Config.Borderless) return false;
            if (!_wdaActive) SyncCaptureAffinity();
            if (!_wdaActive) return false;
            if (_dragging || _resizing) return false;

            _refractBusy = true;
            try
            {
                bool prevLight = _bgIsLight;
                if (!CaptureRefractBackdrop(false)) return false;
                needOverlay = (_mgr.Config.AutoContrastText && prevLight != _bgIsLight) || _overlayDirty;
                return true;
            }
            finally { _refractBusy = false; }
        }

        // Returns true if backdrop pixels actually changed (skips redundant render on static desktop!)
        // Uses cached foreground _overlayBmp so live background frames skip ALL GDI+ text/icon/sparkline redraws!
        public bool RefreshRefractLive()
        {
            bool needOverlay;
            if (!CaptureRefractLiveFrame(out needOverlay)) return false;
            RenderLayered(needOverlay);
            return true;
        }

        private void SnapshotSlideBackdrop(bool captureDestination)
        {
            if (_mgr.Config.Theme != "refract" || _mgr.Config.Borderless) return;
            if (captureDestination)
            {
                if (!_wdaActive) SyncCaptureAffinity();
                if (_wdaActive)
                    CaptureRefractBackdropAt(_expandedX, _expandedY, true);
            }
            lock (_composeLock)
            {
                byte[] src = null;
                int sw = 0, sh = 0, spx = 0, spy = 0;
                if (!captureDestination && _latestBg != null && _latestBgW >= 16 && _latestBgH >= 16)
                {
                    src = _latestBg; sw = _latestBgW; sh = _latestBgH; spx = _latestPadX; spy = _latestPadY;
                }
                else if (_refractBg != null && _refractBgW >= 16 && _refractBgH >= 16)
                {
                    src = _refractBg; sw = _refractBgW; sh = _refractBgH; spx = _refractPadX; spy = _refractPadY;
                }
                if (src != null)
                {
                    if (_slideBg == null || _slideBg.Length != src.Length) _slideBg = new byte[src.Length];
                    Buffer.BlockCopy(src, 0, _slideBg, 0, src.Length);
                    _slideBgW = sw; _slideBgH = sh; _slidePadX = spx; _slidePadY = spy;
                }
                // Clear stale worker backdrop so wake-up never flashes a pre-collapse frame
                _latestBg = null;
            }
        }

        private bool CaptureRefractBackdrop(bool force)
        {
            return CaptureRefractBackdropAt(Left, Top, force);
        }

        private bool CaptureRefractBackdropAt(int posX, int posY, bool force)
        {
            if (!IsHandleCreated || !Visible) return false;
            if (!_wdaActive) return false;
            var now = DateTime.UtcNow;
            // Tight 4ms safety guard against mousemove burst spam (no longer drops 16ms timer ticks!)
            if (!force && (now - _lastRefractCap).TotalMilliseconds < 4) return false;
            _lastRefractCap = now;

            try
            {
                int pad = ComputeRefractPad(_mgr.Config);
                var vs = SystemInformation.VirtualScreen;
                int sx = Math.Max(vs.Left, posX - pad);
                int sy = Math.Max(vs.Top, posY - pad);
                int ex = Math.Min(vs.Right, posX + Width + pad);
                int ey = Math.Min(vs.Bottom, posY + Height + pad);
                int cw = ex - sx, ch = ey - sy;
                if (cw < 16 || ch < 16) return false;

                if (!EnsureCaptureDib(cw, ch)) return false;
                // Direct native GDI BitBlt into persistent top-down DIBSection (zero LockBits / Graphics wrapper!)
                if (!Native.BitBlt(_capDc, 0, 0, cw, ch, _screenDc, sx, sy, Native.SRCCOPY)) return false;

                int stride = cw * 4;
                int padX = posX - sx;
                int padY = posY - sy;
                bool sizeChanged = (cw != _refractBgW || ch != _refractBgH);

                // Perimeter-weighted dense hash read DIRECTLY from _capDibBits BEFORE Marshal.Copy!
                int chgCnt, sampCnt;
                long hash = ComputePerimeterHash(_capDibBits, cw, ch, stride, padX, padY, ref _uiPrevSamples, ref _uiCurSamples, out chgCnt, out sampCnt);
                if (!force && !sizeChanged && hash == _lastBgHash && chgCnt == 0)
                {
                    if (_uiMotionFrames > 0) _uiMotionFrames--;
                    return false;
                }
                _lastBgHash = hash;
                int[] swap = _uiPrevSamples; _uiPrevSamples = _uiCurSamples; _uiCurSamples = swap;
                if (!force && chgCnt >= Math.Max(4, sampCnt / 16)) _uiMotionFrames = 4;

                int len = stride * ch;
                if (_refractBg == null || _refractBg.Length != len) _refractBg = new byte[len];
                Marshal.Copy(_capDibBits, _refractBg, 0, len);

                _refractBgW = cw;
                _refractBgH = ch;
                _refractPadX = padX;
                _refractPadY = padY;

                // Compute real behind-panel center luminance FREE from this buffer (debounced 240ms for AutoContrastText!)
                if (_mgr.Config.AutoContrastText && (force || !_hasSampledBg || (now - _lastContrastFlip).TotalMilliseconds >= 240))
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
                        bool prev = _bgIsLight;
                        if (!_hasSampledBg) { _bgIsLight = lum > 0.48; _smoothBg = avg; _bgLightBlend = _bgIsLight ? 1f : 0f; _hasSampledBg = true; }
                        else if (lum > 0.56) _bgIsLight = true;
                        else if (lum < 0.38) _bgIsLight = false;
                        if (_bgIsLight != prev) _lastContrastFlip = now;
                        if (force) { _smoothBg = avg; _bgLightBlend = _bgIsLight ? 1f : 0f; }
                    }
                }
                return true;
            }
            catch { return false; }
        }

        private void EnsureToneLut(bool boostWhite, int veilA, int veilR, int veilG, int veilB)
        {
            if (_toneInit && _toneBoost == boostWhite && _toneVeilA == veilA &&
                _toneVeilR == veilR && _toneVeilG == veilG && _toneVeilB == veilB)
                return;
            if (_toneLutR == null)
            {
                _toneLutR = new byte[256];
                _toneLutG = new byte[256];
                _toneLutB = new byte[256];
            }
            int invVeilA = 256 - veilA;
            for (int v = 0; v < 256; v++)
            {
                int r = boostWhite ? ((v * 286 >> 8) + 16) : v;
                int g = boostWhite ? ((v * 286 >> 8) + 16) : v;
                int b = boostWhite ? ((v * 288 >> 8) + 18) : v;
                r = (r * invVeilA + veilR * veilA) >> 8;
                g = (g * invVeilA + veilG * veilA) >> 8;
                b = (b * invVeilA + veilB * veilA) >> 8;
                _toneLutR[v] = (byte)(r < 0 ? 0 : (r > 255 ? 255 : r));
                _toneLutG[v] = (byte)(g < 0 ? 0 : (g > 255 ? 255 : g));
                _toneLutB[v] = (byte)(b < 0 ? 0 : (b > 255 ? 255 : b));
            }
            _toneInit = true;
            _toneBoost = boostWhite;
            _toneVeilA = veilA;
            _toneVeilR = veilR;
            _toneVeilG = veilG;
            _toneVeilB = veilB;
        }

        private void EnsureRefractLut(int outW, int outH, RectangleF card, float rad, int refractAmt, int chromaAmt)
        {
            if (_lutW == outW && _lutH == outH && Math.Abs(_lutRad - rad) < 0.1f && _lutRefract == refractAmt && _lutChroma == chromaAmt && _lutFlags != null)
                return;

            _lutW = outW; _lutH = outH; _lutRad = rad; _lutRefract = refractAmt; _lutChroma = chromaAmt;
            int total = outW * outH;
            if (_lutFlags == null || total > _lutCap || (_lutCap > total * 4 && _lutCap > 65536))
            {
                _lutCap = total;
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
            }
            else
            {
                Array.Clear(_lutFlags, 0, total);
            }
            if (_rowIntStart == null || _rowIntStart.Length < outH)
            {
                _rowIntStart = new int[outH];
                _rowIntEnd = new int[outH];
            }

            float cx = card.X + card.Width * 0.5f;
            float cy = card.Y + card.Height * 0.5f;
            float hw = card.Width * 0.5f;
            float hh = card.Height * 0.5f;
            float r = Math.Max(2f, Math.Min(rad, Math.Min(hw, hh)));
            float bezel = Math.Max(10f, Math.Min(Math.Min(hw, hh) * 0.65f, 18f + refractAmt * 0.36f));
            float refractStrength = refractAmt * 0.42f;
            float chromaSpread = chromaAmt * 0.09f;
            const float lx = -0.58f, ly = -0.81f;

            var lutFlags = _lutFlags;
            var lutAlpha = _lutAlpha;
            var lutOx = _lutOx; var lutOy = _lutOy;
            var lutRdx = _lutRdx; var lutRdy = _lutRdy;
            var lutBdx = _lutBdx; var lutBdy = _lutBdy;
            var lutSpec = _lutSpec; var lutEdgeDark = _lutEdgeDark;
            var rowIntStart = _rowIntStart; var rowIntEnd = _rowIntEnd;

            for (int y = 0; y < outH; y++)
            {
                float py = y + 0.5f - cy;
                float ay = Math.Abs(py) - (hh - r);
                int row = y * outW;
                int intStart = outW, intEnd = 0;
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
                    byte ab = (byte)(alphaF * 255f);
                    lutAlpha[idx] = ab;
                    float distIn = -sd;

                    if (distIn >= bezel && ab == 255)
                    {
                        lutFlags[idx] = 1; // Flat interior fast-path!
                        if (intStart == outW) intStart = x;
                        intEnd = x + 1;
                        continue;
                    }

                    float nx = 0f, ny = 0f;
                    if (extLen > 0.001f) { nx = (px < 0f ? -qx : qx) / extLen; ny = (py < 0f ? -qy : qy) / extLen; }
                    else if (ax > ay) nx = px < 0f ? -1f : 1f;
                    else ny = py < 0f ? -1f : 1f;

                    float u = 1f - Math.Max(0f, distIn) / bezel;
                    float smooth = u * u * (3f - 2f * u);
                    float disp = -smooth * u * refractStrength;
                    lutOx[idx] = nx * disp;
                    lutOy[idx] = ny * disp;

                    float ndl = nx * lx + ny * ly;
                    float edgeBand = (float)Math.Exp(-Math.Max(0f, distIn) * 0.42f);
                    float spec = Math.Max(0f, ndl) * edgeBand * 0.72f + Math.Max(0f, -ndl) * edgeBand * 0.28f;
                    lutSpec[idx] = (byte)Math.Min(255f, spec * 195f);

                    if (distIn >= 0f && distIn < 1.6f)
                        lutEdgeDark[idx] = (byte)Math.Min(255f, (1f - distIn / 1.6f) * 62f);
                    else
                        lutEdgeDark[idx] = 0;

                    if (chromaSpread > 0.01f && Math.Abs(disp) > 0.1f)
                    {
                        lutFlags[idx] = 3;
                        lutRdx[idx] = nx * disp * (1f - chromaSpread);
                        lutRdy[idx] = ny * disp * (1f - chromaSpread);
                        lutBdx[idx] = nx * disp * (1f + chromaSpread);
                        lutBdy[idx] = ny * disp * (1f + chromaSpread);
                    }
                    else
                    {
                        lutFlags[idx] = 2;
                    }
                }
                rowIntStart[y] = intStart;
                rowIntEnd[y] = intEnd;
            }
        }

        // Fast 2-pass sliding BoxBlur on reusable half-resolution buffers (~8x faster than full-res!)
        private byte[] BoxBlurHalf(byte[] src, int srcW, int srcH, int radius, out int hw, out int hh)
        {
            return BoxBlurHalfCore(src, srcW, srcH, radius, false, ref _halfSrc, ref _halfTmp, ref _halfDst, out hw, out hh);
        }

        private static byte[] BoxBlurHalfCore(byte[] src, int srcW, int srcH, int radius, bool singlePass,
            ref byte[] halfSrc, ref byte[] halfTmp, ref byte[] halfDst, out int hw, out int hh)
        {
            hw = Math.Max(4, srcW / 2);
            hh = Math.Max(4, srcH / 2);
            int halfLen = hw * hh * 4;
            if (halfSrc == null || halfSrc.Length != halfLen)
            {
                halfSrc = new byte[halfLen];
                halfTmp = new byte[halfLen];
                halfDst = new byte[halfLen];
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
                    halfSrc[o] = (byte)((src[i00] + src[i10] + src[i01] + src[i11]) >> 2);
                    halfSrc[o + 1] = (byte)((src[i00 + 1] + src[i10 + 1] + src[i01 + 1] + src[i11 + 1]) >> 2);
                    halfSrc[o + 2] = (byte)((src[i00 + 2] + src[i10 + 2] + src[i01 + 2] + src[i11 + 2]) >> 2);
                    halfSrc[o + 3] = 255;
                }
            }

            int r = Math.Max(1, radius);
            int div = r * 2 + 1;
            int invDiv = (65536 + div / 2) / div; // fixed-point reciprocal (avoids integer division inside inner loop!)
            int passes = (!singlePass && radius >= 3) ? 2 : 1;
            byte[] input = halfSrc;
            int xEndFast = hw - r - 1;
            int yEndFast = hh - r - 1;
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
                    for (int x = 0; x < hw; x++)
                    {
                        int o = row + x * 4;
                        halfTmp[o] = (byte)((sumB * invDiv) >> 16);
                        halfTmp[o + 1] = (byte)((sumG * invDiv) >> 16);
                        halfTmp[o + 2] = (byte)((sumR * invDiv) >> 16);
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
                        sumB += halfTmp[idx]; sumG += halfTmp[idx + 1]; sumR += halfTmp[idx + 2];
                    }
                    for (int y = 0; y < hh; y++)
                    {
                        int o = y * dstStride + col;
                        halfDst[o] = (byte)((sumB * invDiv) >> 16);
                        halfDst[o + 1] = (byte)((sumG * invDiv) >> 16);
                        halfDst[o + 2] = (byte)((sumR * invDiv) >> 16);
                        int ay = (y >= r && y < yEndFast) ? (y + r + 1) : Math.Min(hh - 1, y + r + 1);
                        int sy = (y >= r && y < yEndFast) ? (y - r) : Math.Max(0, y - r);
                        int iAdd = ay * dstStride + col;
                        int iSub = sy * dstStride + col;
                        sumB += halfTmp[iAdd] - halfTmp[iSub];
                        sumG += halfTmp[iAdd + 1] - halfTmp[iSub + 1];
                        sumR += halfTmp[iAdd + 2] - halfTmp[iSub + 2];
                    }
                }
                input = halfDst;
            }
            return halfDst;
        }

        private static int SampleChannelBilinear(byte[] buf, int stride, int w, int h, float fx, float fy, int ch)
        {
            float maxX = w - 1.001f;
            float maxY = h - 1.001f;
            if (fx < 0f) fx = 0f; else if (fx > maxX) fx = maxX;
            if (fy < 0f) fy = 0f; else if (fy > maxY) fy = maxY;
            int x0 = (int)fx, y0 = (int)fy;
            int tx = (int)((fx - x0) * 256f);
            int ty = (int)((fy - y0) * 256f);
            int itx = 256 - tx, ity = 256 - ty;
            int i00 = y0 * stride + x0 * 4 + ch;
            int i10 = i00 + 4;
            int i01 = i00 + stride;
            int i11 = i01 + 4;
            return (buf[i00] * (itx * ity) + buf[i10] * (tx * ity) + buf[i01] * (itx * ty) + buf[i11] * (tx * ty)) >> 16;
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
            float lb = cfg.AutoContrastText ? Math.Max(0f, Math.Min(1f, _bgLightBlend)) : 0f;
            int veilR = (int)Math.Round(12f + (248f - 12f) * lb);
            int veilG = (int)Math.Round(18f + (250f - 18f) * lb);
            int veilB = (int)Math.Round(32f + (255f - 32f) * lb);
            EnsureToneLut(boostWhite, veilA, veilR, veilG, veilB);
            byte[] toneR = _toneLutR, toneG = _toneLutG, toneB = _toneLutB;
            byte[] lutFlags = _lutFlags, lutAlpha = _lutAlpha, lutSpec = _lutSpec, lutEdgeDark = _lutEdgeDark;
            float[] lutOx = _lutOx, lutOy = _lutOy, lutRdx = _lutRdx, lutRdy = _lutRdy, lutBdx = _lutBdx, lutBdy = _lutBdy;
            byte[] outBuf = _outBuf;
            int offX = Math.Max(0, Math.Min(_refractBgW - outW, _refractPadX));
            int offY = Math.Max(0, Math.Min(_refractBgH - outH, _refractPadY));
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
                    byte flag = lutFlags[li];
                    if (flag == 0) continue;

                    int rr, gg, bb;
                    if (flag == 1)
                    {
                        // Flat center ultra-fast integer path!
                        int sxI = Math.Min(srcW - 1, (int)((x + offX) * scale));
                        int si = srcRowBase + sxI * 4;
                        bb = toneB[src[si]];
                        gg = toneG[src[si + 1]];
                        rr = toneR[src[si + 2]];
                    }
                    else
                    {
                        float sxBase = (x + offX) * scale;
                        if (flag == 3)
                        {
                            rr = SampleChannelBilinear(src, srcStride, srcW, srcH, sxBase + lutRdx[li] * scale, syBase + lutRdy[li] * scale, 2);
                            gg = SampleChannelBilinear(src, srcStride, srcW, srcH, sxBase + lutOx[li] * scale, syBase + lutOy[li] * scale, 1);
                            bb = SampleChannelBilinear(src, srcStride, srcW, srcH, sxBase + lutBdx[li] * scale, syBase + lutBdy[li] * scale, 0);
                        }
                        else
                        {
                            SampleBilinearFast(src, srcW, srcH, sxBase + lutOx[li] * scale, syBase + lutOy[li] * scale, out rr, out gg, out bb);
                        }

                        rr = toneR[rr];
                        gg = toneG[gg];
                        bb = toneB[bb];

                        int spAdd = lutSpec[li];
                        if (spAdd > 0) { rr += spAdd; gg += spAdd; bb += spAdd; }
                        int ed = lutEdgeDark[li];
                        if (ed > 0)
                        {
                            int keep = 256 - ed;
                            rr = (rr * keep) >> 8;
                            gg = (gg * keep) >> 8;
                            bb = (bb * keep) >> 8;
                        }
                        if (rr > 255) rr = 255; else if (rr < 0) rr = 0;
                        if (gg > 255) gg = 255; else if (gg < 0) gg = 0;
                        if (bb > 255) bb = 255; else if (bb < 0) bb = 0;
                    }

                    int a = lutAlpha[li];
                    int o = rowOut + x * 4;
                    if (a == 255)
                    {
                        outBuf[o] = (byte)bb;
                        outBuf[o + 1] = (byte)gg;
                        outBuf[o + 2] = (byte)rr;
                        outBuf[o + 3] = 255;
                    }
                    else
                    {
                        outBuf[o] = (byte)((bb * a) / 255);
                        outBuf[o + 1] = (byte)((gg * a) / 255);
                        outBuf[o + 2] = (byte)((rr * a) / 255);
                        outBuf[o + 3] = (byte)a;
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

        private void ComposeRefractToBuf(int outW, int outH, RectangleF card, float rad, AppConfig cfg)
        {
            if (_refractBg == null || _refractBgW < 16 || _refractBgH < 16) return;
            int outLen = outW * outH * 4;
            if (_outBuf == null || _outBuf.Length != outLen) _outBuf = new byte[outLen];
            ComposeRefractCore(_refractBg, _refractBgW, _refractBgH, _refractPadX, _refractPadY,
                outW, outH, card, rad, cfg.GlassBlur, cfg.GlassRefraction, cfg.GlassChroma,
                cfg.GlassBoostWhite, cfg.Opacity, cfg.AutoContrastText, _bgLightBlend, false,
                _outBuf, ref _halfSrc, ref _halfTmp, ref _halfDst);
        }

        private void ComposeRefractCore(byte[] bgBuf, int bgW, int bgH, int padX, int padY,
            int outW, int outH, RectangleF card, float rad,
            int glassBlur, int glassRefraction, int glassChroma, bool boostWhite, double opacity,
            bool autoContrast, float lightBlend, bool fastMotion,
            byte[] outBuf, ref byte[] halfSrc, ref byte[] halfTmp, ref byte[] halfDst)
        {
            if (bgBuf == null || bgW < 16 || bgH < 16 || outBuf == null) return;
            EnsureRefractLut(outW, outH, card, rad, glassRefraction, glassChroma);

            byte[] src; int srcW, srcH; float scale;
            if (glassBlur > 0)
            {
                int blurHalfR = Math.Max(1, (glassBlur + 1) / 2);
                src = BoxBlurHalfCore(bgBuf, bgW, bgH, blurHalfR, fastMotion, ref halfSrc, ref halfTmp, ref halfDst, out srcW, out srcH);
                scale = 0.5f;
            }
            else
            {
                src = bgBuf; srcW = bgW; srcH = bgH; scale = 1f;
            }

            int outLen = outW * outH * 4;
            if (outBuf.Length != outLen) return;

            int veilA = (int)Math.Max(0, Math.Min(140, Math.Round(opacity * 92)));
            float lb = autoContrast ? Math.Max(0f, Math.Min(1f, lightBlend)) : 0f;
            int veilR = (int)Math.Round(12f + (248f - 12f) * lb);
            int veilG = (int)Math.Round(18f + (250f - 18f) * lb);
            int veilB = (int)Math.Round(32f + (255f - 32f) * lb);
            EnsureToneLut(boostWhite, veilA, veilR, veilG, veilB);

            // Hoist all instance array fields into locals to aid JIT bounds-check elimination
            byte[] toneR = _toneLutR, toneG = _toneLutG, toneB = _toneLutB;
            byte[] lutFlags = _lutFlags, lutAlpha = _lutAlpha, lutSpec = _lutSpec, lutEdgeDark = _lutEdgeDark;
            float[] lutOx = _lutOx, lutOy = _lutOy, lutRdx = _lutRdx, lutRdy = _lutRdy, lutBdx = _lutBdx, lutBdy = _lutBdy;
            int[] rowIntStart = _rowIntStart, rowIntEnd = _rowIntEnd;
            byte[] shadowBuf = _shadowBuf;
            bool hasSh = (shadowBuf != null && shadowBuf.Length == outLen);

            int offX = Math.Max(0, Math.Min(bgW - outW, padX));
            int offY = Math.Max(0, Math.Min(bgH - outH, padY));
            int srcStride = srcW * 4;
            bool isHalf = (scale == 0.5f);

            for (int y = 0; y < outH; y++)
            {
                int rowLut = y * outW;
                int rowOut = rowLut * 4;
                int syI = (y + offY);
                if (isHalf) syI >>= 1;
                else syI = (int)(syI * scale);
                if (syI >= srcH) syI = srcH - 1;
                int srcRowBase = syI * srcStride;
                float syBase = (y + offY) * scale;

                int iStart = rowIntStart[y];
                int iEnd = rowIntEnd[y];
                if (iEnd > outW) iEnd = outW;
                if (iStart > iEnd) { iStart = outW; iEnd = outW; }

                // Pass A1: left bevel / outer margin [0 .. iStart)
                for (int x = 0; x < iStart; x++)
                {
                    int li = rowLut + x;
                    int o = rowOut + x * 4;
                    byte flag = lutFlags[li];
                    if (flag == 0)
                    {
                        if (hasSh) { outBuf[o] = shadowBuf[o]; outBuf[o + 1] = shadowBuf[o + 1]; outBuf[o + 2] = shadowBuf[o + 2]; outBuf[o + 3] = shadowBuf[o + 3]; }
                        else { outBuf[o] = 0; outBuf[o + 1] = 0; outBuf[o + 2] = 0; outBuf[o + 3] = 0; }
                        continue;
                    }
                    int rr, gg, bb;
                    if (flag == 1)
                    {
                        int sxI = isHalf ? ((x + offX) >> 1) : (int)((x + offX) * scale);
                        if (sxI >= srcW) sxI = srcW - 1;
                        int si = srcRowBase + sxI * 4;
                        bb = toneB[src[si]]; gg = toneG[src[si + 1]]; rr = toneR[src[si + 2]];
                    }
                    else
                    {
                        float sxBase = (x + offX) * scale;
                        if (flag == 3 && !fastMotion)
                        {
                            rr = SampleChannelBilinear(src, srcStride, srcW, srcH, sxBase + lutRdx[li] * scale, syBase + lutRdy[li] * scale, 2);
                            gg = SampleChannelBilinear(src, srcStride, srcW, srcH, sxBase + lutOx[li] * scale, syBase + lutOy[li] * scale, 1);
                            bb = SampleChannelBilinear(src, srcStride, srcW, srcH, sxBase + lutBdx[li] * scale, syBase + lutBdy[li] * scale, 0);
                        }
                        else
                        {
                            SampleBilinearFast(src, srcW, srcH, sxBase + lutOx[li] * scale, syBase + lutOy[li] * scale, out rr, out gg, out bb);
                        }
                        rr = toneR[rr]; gg = toneG[gg]; bb = toneB[bb];
                        int spAdd = lutSpec[li];
                        if (spAdd > 0) { rr += spAdd; gg += spAdd; bb += spAdd; }
                        int ed = lutEdgeDark[li];
                        if (ed > 0) { int keep = 256 - ed; rr = (rr * keep) >> 8; gg = (gg * keep) >> 8; bb = (bb * keep) >> 8; }
                        if (rr > 255) rr = 255; else if (rr < 0) rr = 0;
                        if (gg > 255) gg = 255; else if (gg < 0) gg = 0;
                        if (bb > 255) bb = 255; else if (bb < 0) bb = 0;
                    }
                    int a = lutAlpha[li];
                    if (a == 255)
                    {
                        outBuf[o] = (byte)bb; outBuf[o + 1] = (byte)gg; outBuf[o + 2] = (byte)rr; outBuf[o + 3] = 255;
                    }
                    else
                    {
                        int pm = a + 1;
                        int db = (bb * pm) >> 8, dg = (gg * pm) >> 8, dr = (rr * pm) >> 8, da = a;
                        if (hasSh)
                        {
                            int sa = shadowBuf[o + 3];
                            if (sa > 0)
                            {
                                int invA = 256 - a;
                                db += (shadowBuf[o] * invA) >> 8;
                                dg += (shadowBuf[o + 1] * invA) >> 8;
                                dr += (shadowBuf[o + 2] * invA) >> 8;
                                da += (sa * invA) >> 8;
                            }
                        }
                        outBuf[o] = (byte)db; outBuf[o + 1] = (byte)dg; outBuf[o + 2] = (byte)dr; outBuf[o + 3] = (byte)da;
                    }
                }

                // Pass A2: branchless flat interior span [iStart .. iEnd) — pure Tone LUT lookup!
                if (isHalf)
                {
                    int x = iStart;
                    int o = rowOut + x * 4;
                    for (; x < iEnd; x++, o += 4)
                    {
                        int sxI = (x + offX) >> 1;
                        if (sxI >= srcW) sxI = srcW - 1;
                        int si = srcRowBase + sxI * 4;
                        outBuf[o] = toneB[src[si]];
                        outBuf[o + 1] = toneG[src[si + 1]];
                        outBuf[o + 2] = toneR[src[si + 2]];
                        outBuf[o + 3] = 255;
                    }
                }
                else
                {
                    int x = iStart;
                    int o = rowOut + x * 4;
                    for (; x < iEnd; x++, o += 4)
                    {
                        int sxI = x + offX;
                        if (sxI >= srcW) sxI = srcW - 1;
                        int si = srcRowBase + sxI * 4;
                        outBuf[o] = toneB[src[si]];
                        outBuf[o + 1] = toneG[src[si + 1]];
                        outBuf[o + 2] = toneR[src[si + 2]];
                        outBuf[o + 3] = 255;
                    }
                }

                // Pass A3: right bevel / outer margin [iEnd .. outW)
                for (int x = iEnd; x < outW; x++)
                {
                    int li = rowLut + x;
                    int o = rowOut + x * 4;
                    byte flag = lutFlags[li];
                    if (flag == 0)
                    {
                        if (hasSh) { outBuf[o] = shadowBuf[o]; outBuf[o + 1] = shadowBuf[o + 1]; outBuf[o + 2] = shadowBuf[o + 2]; outBuf[o + 3] = shadowBuf[o + 3]; }
                        else { outBuf[o] = 0; outBuf[o + 1] = 0; outBuf[o + 2] = 0; outBuf[o + 3] = 0; }
                        continue;
                    }
                    int rr, gg, bb;
                    if (flag == 1)
                    {
                        int sxI = isHalf ? ((x + offX) >> 1) : (int)((x + offX) * scale);
                        if (sxI >= srcW) sxI = srcW - 1;
                        int si = srcRowBase + sxI * 4;
                        bb = toneB[src[si]]; gg = toneG[src[si + 1]]; rr = toneR[src[si + 2]];
                    }
                    else
                    {
                        float sxBase = (x + offX) * scale;
                        if (flag == 3 && !fastMotion)
                        {
                            rr = SampleChannelBilinear(src, srcStride, srcW, srcH, sxBase + lutRdx[li] * scale, syBase + lutRdy[li] * scale, 2);
                            gg = SampleChannelBilinear(src, srcStride, srcW, srcH, sxBase + lutOx[li] * scale, syBase + lutOy[li] * scale, 1);
                            bb = SampleChannelBilinear(src, srcStride, srcW, srcH, sxBase + lutBdx[li] * scale, syBase + lutBdy[li] * scale, 0);
                        }
                        else
                        {
                            SampleBilinearFast(src, srcW, srcH, sxBase + lutOx[li] * scale, syBase + lutOy[li] * scale, out rr, out gg, out bb);
                        }
                        rr = toneR[rr]; gg = toneG[gg]; bb = toneB[bb];
                        int spAdd = lutSpec[li];
                        if (spAdd > 0) { rr += spAdd; gg += spAdd; bb += spAdd; }
                        int ed = lutEdgeDark[li];
                        if (ed > 0) { int keep = 256 - ed; rr = (rr * keep) >> 8; gg = (gg * keep) >> 8; bb = (bb * keep) >> 8; }
                        if (rr > 255) rr = 255; else if (rr < 0) rr = 0;
                        if (gg > 255) gg = 255; else if (gg < 0) gg = 0;
                        if (bb > 255) bb = 255; else if (bb < 0) bb = 0;
                    }
                    int a = lutAlpha[li];
                    if (a == 255)
                    {
                        outBuf[o] = (byte)bb; outBuf[o + 1] = (byte)gg; outBuf[o + 2] = (byte)rr; outBuf[o + 3] = 255;
                    }
                    else
                    {
                        int pm = a + 1;
                        int db = (bb * pm) >> 8, dg = (gg * pm) >> 8, dr = (rr * pm) >> 8, da = a;
                        if (hasSh)
                        {
                            int sa = shadowBuf[o + 3];
                            if (sa > 0)
                            {
                                int invA = 256 - a;
                                db += (shadowBuf[o] * invA) >> 8;
                                dg += (shadowBuf[o + 1] * invA) >> 8;
                                dr += (shadowBuf[o + 2] * invA) >> 8;
                                da += (sa * invA) >> 8;
                            }
                        }
                        outBuf[o] = (byte)db; outBuf[o + 1] = (byte)dg; outBuf[o + 2] = (byte)dr; outBuf[o + 3] = (byte)da;
                    }
                }
            }

            // Pass B: Porter-Duff SrcOver blend cached foreground overlay (sparse scatter when <55% opaque, linear when dense!)
            if (_ovUseSparse)
            {
                int count = _ovCount;
                int[] ovIdx = _ovIdx;
                byte[] ovB = _ovB, ovG = _ovG, ovR = _ovR, ovA = _ovA;
                for (int i = 0; i < count; i++)
                {
                    int o = ovIdx[i];
                    int oa = ovA[i];
                    if (oa == 255)
                    {
                        outBuf[o] = ovB[i]; outBuf[o + 1] = ovG[i]; outBuf[o + 2] = ovR[i]; outBuf[o + 3] = 255;
                    }
                    else
                    {
                        int invOa = 256 - oa;
                        int db = ovB[i] + ((outBuf[o] * invOa) >> 8);
                        int dg = ovG[i] + ((outBuf[o + 1] * invOa) >> 8);
                        int dr = ovR[i] + ((outBuf[o + 2] * invOa) >> 8);
                        int da = oa + ((outBuf[o + 3] * invOa) >> 8);
                        outBuf[o] = db > 255 ? (byte)255 : (byte)db;
                        outBuf[o + 1] = dg > 255 ? (byte)255 : (byte)dg;
                        outBuf[o + 2] = dr > 255 ? (byte)255 : (byte)dr;
                        outBuf[o + 3] = da > 255 ? (byte)255 : (byte)da;
                    }
                }
            }
            else if (_overlayBuf != null && _overlayBuf.Length == outLen)
            {
                byte[] ovBuf = _overlayBuf;
                for (int o = 0; o < outLen; o += 4)
                {
                    int oa = ovBuf[o + 3];
                    if (oa == 0) continue;
                    if (oa == 255)
                    {
                        outBuf[o] = ovBuf[o]; outBuf[o + 1] = ovBuf[o + 1]; outBuf[o + 2] = ovBuf[o + 2]; outBuf[o + 3] = 255;
                    }
                    else
                    {
                        int invOa = 256 - oa;
                        int db = ovBuf[o] + ((outBuf[o] * invOa) >> 8);
                        int dg = ovBuf[o + 1] + ((outBuf[o + 1] * invOa) >> 8);
                        int dr = ovBuf[o + 2] + ((outBuf[o + 2] * invOa) >> 8);
                        int da = oa + ((outBuf[o + 3] * invOa) >> 8);
                        outBuf[o] = db > 255 ? (byte)255 : (byte)db;
                        outBuf[o + 1] = dg > 255 ? (byte)255 : (byte)dg;
                        outBuf[o + 2] = dr > 255 ? (byte)255 : (byte)dr;
                        outBuf[o + 3] = da > 255 ? (byte)255 : (byte)da;
                    }
                }
            }
        }

        private void RebuildOverlaySparse(int totalPx)
        {
            byte[] ovBuf = _overlayBuf;
            int len = totalPx * 4;
            int threshold = (int)(totalPx * 0.55f);
            int nz = 0;
            for (int o = 3; o < len; o += 4)
            {
                if (ovBuf[o] > 0)
                {
                    nz++;
                    if (nz > threshold)
                    {
                        _ovUseSparse = false;
                        _ovCount = nz;
                        return;
                    }
                }
            }

            _ovUseSparse = true;
            _ovCount = nz;
            if (_ovIdx == null || _ovIdx.Length < nz)
            {
                int cap = Math.Max(nz, 1024);
                _ovIdx = new int[cap];
                _ovB = new byte[cap];
                _ovG = new byte[cap];
                _ovR = new byte[cap];
                _ovA = new byte[cap];
            }
            int k = 0;
            int[] ovIdx = _ovIdx;
            byte[] ovB = _ovB, ovG = _ovG, ovR = _ovR, ovA = _ovA;
            for (int o = 0; o < len; o += 4)
            {
                byte oa = ovBuf[o + 3];
                if (oa == 0) continue;
                ovIdx[k] = o;
                ovB[k] = ovBuf[o];
                ovG[k] = ovBuf[o + 1];
                ovR[k] = ovBuf[o + 2];
                ovA[k] = oa;
                k++;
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

    }
}
