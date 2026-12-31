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
    partial class DeskPulsePanel : Form
    {
        private readonly DeskManager _mgr;
        private TelemetrySnapshot _snap;
        private readonly Dictionary<string, MetricAnimState> _anims = new Dictionary<string, MetricAnimState>();

        // Interaction state
        private bool _hover, _focused, _focusViaKeyboard, _hoverGrip, _dragCandidate, _dragging, _resizing;
        private int _hoverBtn = -1; // 0=layout, 1=settings, 2=lock
        private Point _dragStartMouse, _dragStartForm;
        private Size _resizeStartSize;
        private bool _snapX, _snapY;
        private float _hoverAnim;
        private bool _dirty = true;
        private float _lightX = 0.28f, _lightY = 0.12f;
        private float _lightVx, _lightVy;
        private float _targetLightX = 0.28f, _targetLightY = 0.12f;
        private float _spotX = 0.28f, _spotY = 0.12f; // 1:1 zero-lag cursor spotlight position
        private DateTime _lastPointerRender = DateTime.MinValue;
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
        private int[] _ovIdx;
        private byte[] _ovB, _ovG, _ovR, _ovA;
        private int _ovCount;
        private bool _ovUseSparse;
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
        private int _refractPadX, _refractPadY;
        private byte[] _halfSrc, _halfTmp, _halfDst;
        private byte[] _outBuf;
        private DateTime _lastRefractCap = DateTime.MinValue;
        private DateTime _lastContrastFlip = DateTime.MinValue;
        private bool _wdaActive;
        private long _lastBgHash;
        private int[] _uiPrevSamples, _uiCurSamples;
        private int _uiMotionFrames;

        // Vsync-aligned (DwmFlush) background capture/compose worker + double buffer (eliminates tear & UI stall!)
        private readonly object _composeLock = new object();
        private readonly object _paramLock = new object();
        private Thread _vsyncThread;
        private volatile bool _vsyncStop;
        private volatile bool _vsyncActive;
        private volatile bool _vsyncFailed;
        private int _presentPending;
        private Action _presentAction;
        private byte[] _frontOutBuf, _backOutBuf;
        private int _frontW, _frontH;
        // Latest live backdrop published by vsync worker so RenderLayered() NEVER composes stale _refractBg!
        private byte[] _latestBg;
        private int _latestBgW, _latestBgH, _latestPadX, _latestPadY;
        private int _pLeft, _pTop, _pWidth, _pHeight, _pPad, _pBlur, _pRefract, _pChroma;
        private bool _pBoostWhite, _pAutoContrast, _pIsLight;
        private float _pLightBlend;
        private double _pOpacity;
        private float _pCardX, _pCardY, _pCardW, _pCardH, _pCardRad;
        private int _pVsLeft, _pVsTop, _pVsRight, _pVsBottom;
        private int _displayHz = 60;
        private volatile bool _hasPendingBgFlip;
        private Color _pendingAvgBg;
        private bool _pendingBgIsLight;

        // Precomputed 256-entry tone LUT (boostWhite + veil + clamp)
        private byte[] _toneLutR, _toneLutG, _toneLutB;
        private bool _toneInit;
        private bool _toneBoost;
        private int _toneVeilA, _toneVeilR, _toneVeilG, _toneVeilB;

        // Precomputed SDF bevel lookup table (capacity-reused; rebuilt ONLY on resize/radius/refraction/chroma change)
        private int _lutW, _lutH, _lutCap, _lutRefract = -1, _lutChroma = -1;
        private float _lutRad = -1f;
        private int[] _rowIntStart, _rowIntEnd;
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

        // Feature 1: Threshold alert border pulse (3 crisp sine pulses then auto-stops)
        private float _alertPulseTime; // seconds remaining (>0 means flashing)
        private const float AlertPulseDuration = 1.8f;

        // Feature 2: Click-to-open history chart candidate cell
        private int _clickCandidateCell = -1;

        // Feature 2b: Hover dwell / warm transition timer for non-activating HoverHistoryPopup
        private System.Windows.Forms.Timer _hoverChartTimer;
        private int _pendingHoverCell = -1;
        private bool _hoverLeaving;
        private DateTime _hoverTimerStart = DateTime.MinValue;
        private int _hoverWaitMs = 400;

        // Feature 9: Global hotkeys (Ctrl+Alt+D toggle visibility, Ctrl+Alt+T toggle click-through)
        private const int HK_TOGGLE_VIS = 1;
        private const int HK_TOGGLE_CLICK = 2;
        private bool _hkVisOk, _hkClickOk, _hkWarned;

        // Feature 8: Edge auto-collapse state machine (Config.PanelX/Y ALWAYS keeps expanded coords!)
        private enum CollapseState { Expanded, WaitCollapse, Collapsing, Collapsed, WaitExpand, Expanding }
        private enum CollapseEdge { None, Left, Right, Top, Bottom }
        private CollapseState _colState = CollapseState.Expanded;
        private CollapseEdge _colEdge = CollapseEdge.None;
        private float _colProg; // 0 = expanded, 1 = collapsed
        private int _expandedX, _expandedY;
        private DateTime _colTimerStart = DateTime.MinValue;
        private byte[] _slideBg;
        private int _slideBgW, _slideBgH, _slidePadX, _slidePadY;
        private bool _slideOverridePos;
        private int _slideX, _slideY;
        private const int CollapseStripPx = ShadowMargin + 8; // 4px shadow margin + 8px solid hoverable grab strip!
        private const float CollapseAnimSec = 0.20f;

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
            _expandedX = mgr.Config.PanelX;
            _expandedY = mgr.Config.PanelY;
            Location = new Point(_expandedX, _expandedY);
            TopMost = mgr.Config.TopMost;
            ContextMenuStrip = mgr.BuildContextMenu();
            _displayHz = Math.Max(30, Native.GetDisplayRefreshHz());
            _presentAction = new Action(PresentLatestFrame);
            _hoverChartTimer = new System.Windows.Forms.Timer { Interval = 25 };
            _hoverChartTimer.Tick += (s, e) => TickHoverChartDwell();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            SyncHotKeys();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            UnregisterHotKeys();
            base.OnHandleDestroyed(e);
        }

        public void SyncHotKeys()
        {
            if (!IsHandleCreated) return;
            UnregisterHotKeys();
            if (!_mgr.Config.HotkeyEnabled) return;
            uint mods = Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT;
            _hkVisOk = Native.RegisterHotKey(Handle, HK_TOGGLE_VIS, mods, (uint)Keys.D);
            _hkClickOk = Native.RegisterHotKey(Handle, HK_TOGGLE_CLICK, mods, (uint)Keys.T);
            if ((!_hkVisOk || !_hkClickOk) && !_hkWarned)
            {
                _hkWarned = true;
                var failed = new List<string>();
                if (!_hkVisOk) failed.Add("Ctrl+Alt+D（显隐）");
                if (!_hkClickOk) failed.Add("Ctrl+Alt+T（穿透）");
                _mgr.NotifyBalloon("DeskPulse 热键冲突", "以下全局热键已被其他程序占用：" + string.Join("、", failed.ToArray()), ToolTipIcon.Warning, null);
            }
        }

        public void UnregisterHotKeys()
        {
            if (!IsHandleCreated) return;
            try
            {
                if (_hkVisOk) { Native.UnregisterHotKey(Handle, HK_TOGGLE_VIS); _hkVisOk = false; }
                if (_hkClickOk) { Native.UnregisterHotKey(Handle, HK_TOGGLE_CLICK); _hkClickOk = false; }
            }
            catch { }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id == HK_TOGGLE_VIS) { _mgr.TogglePanelVisibility(); return; }
                if (id == HK_TOGGLE_CLICK) { _mgr.ToggleClickThroughHotkey(); return; }
            }
            base.WndProc(ref m);
        }

        // Feature 1: Trigger 3-pulse danger border flash
        public void TriggerAlertFlash()
        {
            if (!_mgr.Config.AlertFlash || Native.PrefersReducedMotion()) return;
            _alertPulseTime = AlertPulseDuration;
            _dirty = true;
            _mgr.KickAnimation();
        }

        // Feature 8: Edge auto-collapse helpers (only outer edges of WorkingArea, never across dual-monitor seams!)
        private bool CanAutoCollapse()
        {
            var cfg = _mgr.Config;
            return cfg.EdgeCollapse && !cfg.ClickThrough && !cfg.LockAll && !cfg.Borderless && !_dragging && !_resizing;
        }

        private CollapseEdge DetectOuterEdge()
        {
            if (!CanAutoCollapse()) return CollapseEdge.None;
            var rect = new Rectangle(_expandedX, _expandedY, Width, Height);
            var scr = Screen.FromRectangle(rect);
            var wa = scr.WorkingArea;
            var all = Screen.AllScreens;
            bool horiz = _mgr.Config.LayoutMode == "horizontal";

            const int snapTol = 24;
            // Signed comparison: triggers BOTH near the edge (<= snapTol) AND when pushed PAST the screen edge!
            // If multiple edges match (corner / overshoot), pick the deepest/closest outer edge.
            CollapseEdge bestEdge = CollapseEdge.None;
            int bestScore = int.MinValue; // higher = further past edge / closer to edge

            if (rect.Top <= wa.Top + snapTol && !HasNeighbor(scr, all, 0, -1))
            {
                int score = wa.Top - rect.Top; // >0 means overflowing past Top
                if (score > bestScore) { bestScore = score; bestEdge = CollapseEdge.Top; }
            }
            if (rect.Bottom >= wa.Bottom - snapTol && !HasNeighbor(scr, all, 0, 1))
            {
                int score = rect.Bottom - wa.Bottom; // >0 means overflowing past Bottom
                if (score > bestScore) { bestScore = score; bestEdge = CollapseEdge.Bottom; }
            }
            if (!horiz)
            {
                if (rect.Left <= wa.Left + snapTol && !HasNeighbor(scr, all, -1, 0))
                {
                    int score = wa.Left - rect.Left;
                    if (score > bestScore) { bestScore = score; bestEdge = CollapseEdge.Left; }
                }
                if (rect.Right >= wa.Right - snapTol && !HasNeighbor(scr, all, 1, 0))
                {
                    int score = rect.Right - wa.Right;
                    if (score > bestScore) { bestScore = score; bestEdge = CollapseEdge.Right; }
                }
            }
            return bestEdge;
        }

        // If user dragged the panel past or right next to a screen edge to trigger collapse,
        // snap the saved expanded anchor flush inside WorkingArea (0px outer gap) so the
        // entire collapsed grab strip remains inside the expanded panel and NEVER triggers OnMouseLeave double-wake!
        private bool ClampExpandedInsideWorkingArea()
        {
            var wa = Screen.FromRectangle(new Rectangle(_expandedX, _expandedY, Width, Height)).WorkingArea;
            int cx = _expandedX, cy = _expandedY;
            if (cx < wa.Left || (_colEdge == CollapseEdge.Left && cx <= wa.Left + 24)) cx = wa.Left;
            else if (cx + Width > wa.Right || (_colEdge == CollapseEdge.Right && cx + Width >= wa.Right - 24)) cx = wa.Right - Width;
            if (cy < wa.Top || (_colEdge == CollapseEdge.Top && cy <= wa.Top + 24)) cy = wa.Top;
            else if (cy + Height > wa.Bottom || (_colEdge == CollapseEdge.Bottom && cy + Height >= wa.Bottom - 24)) cy = wa.Bottom - Height;
            if (cx != _expandedX || cy != _expandedY)
            {
                _expandedX = cx;
                _expandedY = cy;
                _mgr.Config.PanelX = cx;
                _mgr.Config.PanelY = cy;
                return true;
            }
            return false;
        }

        private static bool HasNeighbor(Screen cur, Screen[] all, int dx, int dy)
        {
            var b = cur.Bounds;
            var probe = new Point(
                dx < 0 ? b.Left - 8 : (dx > 0 ? b.Right + 8 : b.Left + b.Width / 2),
                dy < 0 ? b.Top - 8 : (dy > 0 ? b.Bottom + 8 : b.Top + b.Height / 2));
            foreach (var s in all)
            {
                if (s.DeviceName == cur.DeviceName) continue;
                if (s.Bounds.Contains(probe)) return true;
            }
            return false;
        }

        private Point GetCollapsedLocation(CollapseEdge edge)
        {
            var wa = Screen.FromRectangle(new Rectangle(_expandedX, _expandedY, Width, Height)).WorkingArea;
            switch (edge)
            {
                case CollapseEdge.Left: return new Point(wa.Left - Width + CollapseStripPx, _expandedY);
                case CollapseEdge.Right: return new Point(wa.Right - CollapseStripPx, _expandedY);
                case CollapseEdge.Top: return new Point(_expandedX, wa.Top - Height + CollapseStripPx);
                case CollapseEdge.Bottom: return new Point(_expandedX, wa.Bottom - CollapseStripPx);
                default: return new Point(_expandedX, _expandedY);
            }
        }

        public void ForceExpand()
        {
            bool wasMoved = (_colState != CollapseState.Expanded || _colProg > 0f);
            _colState = CollapseState.Expanded;
            _colEdge = CollapseEdge.None;
            _colProg = 0f;
            _slideOverridePos = false;
            _slideBg = null;
            if (wasMoved && IsHandleCreated)
            {
                ClampExpandedInsideWorkingArea();
                Location = new Point(_expandedX, _expandedY);
                if (_mgr.Config.Theme == "refract")
                {
                    CaptureRefractBackdrop(true);
                    lock (_composeLock) { _latestBg = null; }
                }
                _dirty = true;
                RenderLayered(true);
                SyncWorkerParams();
            }
        }

        public void SyncCollapseAfterPosChange()
        {
            _expandedX = _mgr.Config.PanelX;
            _expandedY = _mgr.Config.PanelY;
            _colState = CollapseState.Expanded;
            _colProg = 0f;
            _colEdge = DetectOuterEdge();
            if (_colEdge != CollapseEdge.None && !_hover && CanAutoCollapse())
            {
                _colState = CollapseState.WaitCollapse;
                _colTimerStart = DateTime.UtcNow;
                _mgr.KickAnimation();
            }
        }

        // Feature 15: Export clean panel bitmap (hides hover/glow, un-premultiplies refract alpha!)
        public Bitmap CapturePanelBitmap()
        {
            if (!IsHandleCreated || Width <= 0 || Height <= 0) return null;
            if (_colState != CollapseState.Expanded) ForceExpand();

            bool sHover = _hover, sGrip = _hoverGrip, sFocusKb = _focusViaKeyboard;
            int sBtn = _hoverBtn, sCell = _hoverCellIndex, sLastCell = _lastDrawnHoverCell;
            float sHoverAnim = _hoverAnim, sLens = _lensPresence, sCellFade = _hoverCellFade, sAlert = _alertPulseTime;

            _hover = false; _hoverGrip = false; _focusViaKeyboard = false; _hoverBtn = -1; _hoverCellIndex = -1; _lastDrawnHoverCell = -1;
            _hoverAnim = 0f; _lensPresence = 0f; _hoverCellFade = 0f; _alertPulseTime = 0f;

            try
            {
                var cfg = _mgr.Config;
                var card = CardRect;
                int cx = Math.Max(0, (int)Math.Floor(card.X));
                int cy = Math.Max(0, (int)Math.Floor(card.Y));
                int cw = Math.Max(1, Math.Min(Width - cx, (int)Math.Ceiling(card.Width) + 1));
                int ch = Math.Max(1, Math.Min(Height - cy, (int)Math.Ceiling(card.Height) + 1));

                if (cfg.Theme == "refract" && !cfg.Borderless)
                {
                    if (_refractBg == null || _refractBgW < 16) CaptureRefractBackdrop(true);
                    RenderLayered(true);
                    if (_outBuf != null && _outBuf.Length == Width * Height * 4)
                    {
                        var bmp = new Bitmap(cw, ch, PixelFormat.Format32bppArgb);
                        var bd = bmp.LockBits(new Rectangle(0, 0, cw, ch), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                        int dstStride = bd.Stride;
                        var dst = new byte[Math.Abs(dstStride) * ch];
                        int srcStride = Width * 4;
                        for (int y = 0; y < ch; y++)
                        {
                            int sr = (cy + y) * srcStride + cx * 4;
                            int dr = y * dstStride;
                            for (int x = 0; x < cw; x++)
                            {
                                int si = sr + x * 4;
                                int di = dr + x * 4;
                                int a = _outBuf[si + 3];
                                if (a == 255)
                                {
                                    dst[di] = _outBuf[si];
                                    dst[di + 1] = _outBuf[si + 1];
                                    dst[di + 2] = _outBuf[si + 2];
                                    dst[di + 3] = 255;
                                }
                                else if (a > 0)
                                {
                                    // Un-premultiply BGRA so PNG rounded edges stay crisp instead of dark!
                                    int b = (_outBuf[si] * 255 + a / 2) / a;
                                    int g = (_outBuf[si + 1] * 255 + a / 2) / a;
                                    int r = (_outBuf[si + 2] * 255 + a / 2) / a;
                                    dst[di] = (byte)(b > 255 ? 255 : b);
                                    dst[di + 1] = (byte)(g > 255 ? 255 : g);
                                    dst[di + 2] = (byte)(r > 255 ? 255 : r);
                                    dst[di + 3] = (byte)a;
                                }
                            }
                        }
                        Marshal.Copy(dst, 0, bd.Scan0, dst.Length);
                        bmp.UnlockBits(bd);
                        return bmp;
                    }
                }

                // Non-refract or fallback: render directly onto clean transparent Bitmap cropped to card
                var outBmp = new Bitmap(cw, ch, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(outBmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    g.Clear(Color.Transparent);
                    g.TranslateTransform(-cx, -cy);
                    DrawPanel(g, false);
                }
                return outBmp;
            }
            finally
            {
                _hover = sHover; _hoverGrip = sGrip; _focusViaKeyboard = sFocusKb; _hoverBtn = sBtn; _hoverCellIndex = sCell; _lastDrawnHoverCell = sLastCell;
                _hoverAnim = sHoverAnim; _lensPresence = sLens; _hoverCellFade = sCellFade; _alertPulseTime = sAlert;
                _overlayDirty = true;
                RenderLayered(true);
            }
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
            if (_mgr.Config.Theme == "refract" && !_mgr.Config.Borderless) CaptureRefractBackdrop(true);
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
                StopVsyncWorker();
                if (_hoverChartTimer != null) { _hoverChartTimer.Stop(); _hoverChartTimer.Dispose(); _hoverChartTimer = null; }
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

        public bool IsCollapsed { get { return _colState == CollapseState.Collapsed; } }
        public void PollBackdropFast()
        {
            if (!_mgr.Config.AutoContrastText || !Visible || _colState == CollapseState.Collapsed || _dragging || _resizing) return;
            if (_mgr.Config.Theme == "refract" && !_mgr.Config.Borderless) return;
            SampleBackdropColor(false);
        }
        public bool IsInteracting { get { return _dragging || _resizing || _colState == CollapseState.Collapsing || _colState == CollapseState.Expanding || _colState == CollapseState.Collapsed; } }

        public bool ConsumeDirty()
        {
            if (!_dirty) return false;
            _dirty = false;
            return true;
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
                _expandedX = nx;
                _expandedY = ny;
                if (_colState == CollapseState.Expanded)
                    Location = new Point(nx, ny);
            }
            _dirty = true;
        }

        public void ApplySnap(TelemetrySnapshot snap)
        {
            _snap = snap;
            if (_colState == CollapseState.Collapsed)
            {
                // Keep values fresh without running 62 FPS off-screen animations or clipped edge captures!
                SyncTargets(snap, true);
                return;
            }
            if (_mgr.Config.Theme == "refract" && !_mgr.Config.Borderless) CaptureRefractBackdrop(false);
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
            if (_mgr.Config.Theme == "refract" && !_mgr.Config.Borderless) CaptureRefractBackdrop(true);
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

    }
}
