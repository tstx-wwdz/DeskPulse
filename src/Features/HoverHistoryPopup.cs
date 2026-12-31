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
    // Feature 2b: Non-Activating, Click-Through Frosted Hover History Popup
    // (ZERO background capture — uses frosted theme approximation + atomic ULW fade/slide!)
    // =========================================================================
    class HoverHistoryPopup : Form
    {
        private readonly DeskManager _mgr;
        private readonly TelemetryService _telem;
        private Bitmap _bmp;
        private Graphics _g;
        private IntPtr _screenDc;
        private string _metric = "";
        private Rectangle _anchorScreen;
        private string _layoutMode = "vertical";
        private ThemeTokens _theme;
        private TelemetrySnapshot _snap;
        private MetricHistoryDump _dump;
        private int _windowSec = 600;
        private int _caretSide; // 0=none, 1=left, 2=right, 3=top, 4=bottom
        private float _caretPos;
        private float _alpha;
        private float _targetAlpha;
        private PointF _curPos, _targetPos;
        private bool _hasPos;
        private bool _isShown;
        private readonly System.Windows.Forms.Timer _animTimer;
        private DateTime _lastTick = DateTime.UtcNow;

        private const int Pad = 8; // outer shadow margin inside layered bitmap
        private const int Gap = 10;

        public bool IsPopupVisible { get { return _isShown || _targetAlpha > 0f; } }

        public HoverHistoryPopup(DeskManager mgr, TelemetryService telem)
        {
            _mgr = mgr;
            _telem = telem;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, false);

            _animTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _animTimer.Tick += (s, e) => StepFadeSlide();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                // Click-through + non-activating + layered + tool window (never steals focus or triggers MouseLeave flicker!)
                cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _animTimer.Stop();
                _animTimer.Dispose();
                if (_g != null) { _g.Dispose(); _g = null; }
                if (_bmp != null) { _bmp.Dispose(); _bmp = null; }
                if (_screenDc != IntPtr.Zero) { Native.ReleaseDC(IntPtr.Zero, _screenDc); _screenDc = IntPtr.Zero; }
            }
            base.Dispose(disposing);
        }

        private Size DesiredSize()
        {
            float fs = Math.Max(0.90f, Math.Min(1.28f, 1f + (_mgr.Config.FontScale / 100f - 1f) * 0.45f));
            int w = Math.Max(310, Math.Min(420, (int)Math.Round(348 * fs)));
            int h = Math.Max(198, Math.Min(258, (int)Math.Round(218 * fs)));
            return new Size(w + Pad * 2, h + Pad * 2);
        }

        private Point ComputeAnchorPos(Size sz, Rectangle cellScreen, Rectangle panelScreen, string layoutMode, out int caretSide, out float caretPos)
        {
            var center = new Point(cellScreen.Left + cellScreen.Width / 2, cellScreen.Top + cellScreen.Height / 2);
            var wa = Screen.FromPoint(center).WorkingArea;
            int cw = sz.Width - Pad * 2;
            int ch = sz.Height - Pad * 2;
            int x, y;
            caretSide = 0;

            if (layoutMode == "horizontal")
            {
                x = cellScreen.Left + (cellScreen.Width - sz.Width) / 2;
                int belowSpace = wa.Bottom - panelScreen.Bottom;
                int aboveSpace = panelScreen.Top - wa.Top;
                if (belowSpace >= ch + Gap || belowSpace >= aboveSpace)
                {
                    y = panelScreen.Bottom + Gap - Pad;
                    caretSide = 3; // top edge pointing up to panel
                }
                else
                {
                    y = panelScreen.Top - sz.Height - Gap + Pad;
                    caretSide = 4; // bottom edge pointing down to panel
                }
                x = Math.Max(wa.Left + 4 - Pad, Math.Min(wa.Right - sz.Width - 4 + Pad, x));
                caretPos = Math.Max(22f, Math.Min(cw - 22f, center.X - (x + Pad)));
            }
            else
            {
                y = cellScreen.Top + (cellScreen.Height - sz.Height) / 2;
                int rightSpace = wa.Right - panelScreen.Right;
                int leftSpace = panelScreen.Left - wa.Left;
                if (rightSpace >= cw + Gap || rightSpace >= leftSpace)
                {
                    x = panelScreen.Right + Gap - Pad;
                    caretSide = 1; // left edge pointing left to panel
                }
                else
                {
                    x = panelScreen.Left - sz.Width - Gap + Pad;
                    caretSide = 2; // right edge pointing right to panel
                }
                y = Math.Max(wa.Top + 4 - Pad, Math.Min(wa.Bottom - sz.Height - 4 + Pad, y));
                caretPos = Math.Max(22f, Math.Min(ch - 22f, center.Y - (y + Pad)));
            }
            x = Math.Max(wa.Left - Pad + 2, Math.Min(wa.Right - sz.Width + Pad - 2, x));
            y = Math.Max(wa.Top - Pad + 2, Math.Min(wa.Bottom - sz.Height + Pad - 2, y));
            return new Point(x, y);
        }

        public Rectangle PredictBounds(Rectangle cellScreen, Rectangle panelScreen, string layoutMode)
        {
            var sz = DesiredSize();
            int cs;
            float cp;
            var pos = ComputeAnchorPos(sz, cellScreen, panelScreen, layoutMode, out cs, out cp);
            return new Rectangle(pos.X, pos.Y, sz.Width, sz.Height);
        }

        public void ShowOrMove(string metric, Rectangle cellScreen, Rectangle panelScreen, string layoutMode, ThemeTokens resolvedTheme, TelemetrySnapshot snap)
        {
            if (string.IsNullOrEmpty(metric) || metric == "clock") { HideImmediate(); return; }
            _metric = metric;
            _anchorScreen = cellScreen;
            _layoutMode = layoutMode;
            _theme = resolvedTheme;
            _snap = snap;
            _windowSec = Math.Max(60, _mgr.Config.HoverChartRangeMin * 60);
            _dump = _telem.GetHistory(metric, _windowSec);
            TopMost = _mgr.Config.TopMost;

            var sz = DesiredSize();
            var target = ComputeAnchorPos(sz, cellScreen, panelScreen, layoutMode, out _caretSide, out _caretPos);
            bool reduced = Native.PrefersReducedMotion();

            if (!_isShown || !_hasPos || reduced)
            {
                float sx = target.X, sy = target.Y;
                if (!reduced && !_isShown)
                {
                    if (_caretSide == 1) sx -= 6f;
                    else if (_caretSide == 2) sx += 6f;
                    else if (_caretSide == 3) sy -= 6f;
                    else if (_caretSide == 4) sy += 6f;
                }
                _curPos = new PointF(sx, sy);
                _hasPos = true;
            }
            _targetPos = new PointF(target.X, target.Y);
            _targetAlpha = 1f;
            if (reduced) _alpha = 1f;
            else if (!_isShown) _alpha = 0.08f;

            // Render FIRST frame completely before showing window (eliminates white/empty flash!)
            EnsureBuffer(sz.Width, sz.Height);
            RenderContent(sz.Width, sz.Height);
            if (!IsHandleCreated) { var _ = Handle; }
            PushAtomic((int)Math.Round(_curPos.X), (int)Math.Round(_curPos.Y), (byte)Math.Max(0, Math.Min(255, (int)Math.Round(_alpha * 255f))));
            if (!_isShown)
            {
                Native.ShowWindow(Handle, Native.SW_SHOWNOACTIVATE);
                _isShown = true;
            }
            if (!reduced)
            {
                _lastTick = DateTime.UtcNow;
                if (!_animTimer.Enabled) _animTimer.Start();
            }
        }

        public void RefreshData(ThemeTokens resolvedTheme, TelemetrySnapshot snap)
        {
            if (!_isShown || _targetAlpha <= 0f || string.IsNullOrEmpty(_metric)) return;
            _theme = resolvedTheme;
            _snap = snap;
            _windowSec = Math.Max(60, _mgr.Config.HoverChartRangeMin * 60);
            _dump = _telem.GetHistory(_metric, _windowSec);
            var sz = DesiredSize();
            EnsureBuffer(sz.Width, sz.Height);
            RenderContent(sz.Width, sz.Height);
            PushAtomic((int)Math.Round(_curPos.X), (int)Math.Round(_curPos.Y), (byte)Math.Max(0, Math.Min(255, (int)Math.Round(_alpha * 255f))));
        }

        public void RequestFadeOut()
        {
            if (!_isShown) return;
            if (Native.PrefersReducedMotion()) { HideImmediate(); return; }
            _targetAlpha = 0f;
            _lastTick = DateTime.UtcNow;
            if (!_animTimer.Enabled) _animTimer.Start();
        }

        public void HideImmediate()
        {
            _animTimer.Stop();
            _targetAlpha = 0f;
            _alpha = 0f;
            _hasPos = false;
            if (_isShown && IsHandleCreated)
                Hide();
            _isShown = false;
        }

        private void StepFadeSlide()
        {
            var now = DateTime.UtcNow;
            float dt = (float)Math.Max(0.008, Math.Min(0.05, (now - _lastTick).TotalSeconds));
            _lastTick = now;

            bool moving = false;
            float aRate = _targetAlpha > _alpha ? 9.5f : 11.5f;
            if (Math.Abs(_alpha - _targetAlpha) > 0.01f)
            {
                _alpha += (_targetAlpha - _alpha) * Math.Min(1f, dt * aRate);
                moving = true;
            }
            else _alpha = _targetAlpha;

            if (Math.Abs(_curPos.X - _targetPos.X) > 0.4f || Math.Abs(_curPos.Y - _targetPos.Y) > 0.4f)
            {
                float pRate = Math.Min(1f, dt * 15f);
                _curPos.X += (_targetPos.X - _curPos.X) * pRate;
                _curPos.Y += (_targetPos.Y - _curPos.Y) * pRate;
                moving = true;
            }
            else _curPos = _targetPos;

            if (_alpha <= 0.01f && _targetAlpha <= 0f)
            {
                HideImmediate();
                return;
            }

            PushAtomic((int)Math.Round(_curPos.X), (int)Math.Round(_curPos.Y), (byte)Math.Max(0, Math.Min(255, (int)Math.Round(_alpha * 255f))));
            if (!moving) _animTimer.Stop();
        }

        private void EnsureBuffer(int w, int h)
        {
            if (_bmp != null && _bmp.Width == w && _bmp.Height == h) return;
            if (_g != null) { _g.Dispose(); _g = null; }
            if (_bmp != null) { _bmp.Dispose(); _bmp = null; }
            _bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            _g = Graphics.FromImage(_bmp);
            _g.SmoothingMode = SmoothingMode.AntiAlias;
            _g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            _g.CompositingQuality = CompositingQuality.HighQuality;
            _g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        }

        private void PushAtomic(int x, int y, byte constAlpha)
        {
            if (!IsHandleCreated || _bmp == null) return;
            IntPtr hBmp = IntPtr.Zero, oldBmp = IntPtr.Zero, tmpDc = IntPtr.Zero;
            try
            {
                if (_screenDc == IntPtr.Zero) _screenDc = Native.GetDC(IntPtr.Zero);
                tmpDc = Native.CreateCompatibleDC(_screenDc);
                hBmp = _bmp.GetHbitmap(Color.FromArgb(0));
                oldBmp = Native.SelectObject(tmpDc, hBmp);
                var sz = new Native.SIZE(_bmp.Width, _bmp.Height);
                var src = new Native.POINT(0, 0);
                var dst = new Native.POINT(x, y);
                var blend = new Native.BLENDFUNCTION
                {
                    BlendOp = Native.AC_SRC_OVER,
                    SourceConstantAlpha = constAlpha,
                    AlphaFormat = Native.AC_SRC_ALPHA
                };
                Native.UpdateLayeredWindow(Handle, _screenDc, ref dst, ref sz, tmpDc, ref src, 0, ref blend, Native.ULW_ALPHA);
            }
            finally
            {
                if (oldBmp != IntPtr.Zero) Native.SelectObject(tmpDc, oldBmp);
                if (hBmp != IntPtr.Zero) Native.DeleteObject(hBmp);
                if (tmpDc != IntPtr.Zero) Native.DeleteDC(tmpDc);
            }
        }

        // Export crisp bitmap for automated visual inspection tests
        public Bitmap RenderPreviewBitmap(string metric, int width, int height, ThemeTokens th, TelemetrySnapshot snap, MetricHistoryDump dump, int winSec, int caretSide, float caretPos)
        {
            _metric = metric; _theme = th; _snap = snap; _dump = dump; _windowSec = winSec; _caretSide = caretSide; _caretPos = caretPos;
            EnsureBuffer(width, height);
            RenderContent(width, height);
            return (Bitmap)_bmp.Clone();
        }

        private void RenderContent(int w, int h)
        {
            var g = _g;
            g.CompositingMode = CompositingMode.SourceCopy;
            g.Clear(Color.Transparent);
            g.CompositingMode = CompositingMode.SourceOver;

            var card = new RectangleF(Pad, Pad, w - Pad * 2, h - Pad * 2);
            var th = _theme;
            bool isLight = Gfx.RelativeLuminance(th.CardBg) > 0.5;
            float r = Math.Min(18f, Math.Max(12f, _mgr.Config.CardRadius * 0.78f));

            // 1) Multi-pass soft outer shadow
            for (int i = 3; i >= 1; i--)
            {
                var sh = new RectangleF(card.X - i * 0.6f, card.Y + i * 1.1f, card.Width + i * 1.2f, card.Height + i * 0.9f);
                using (var sp = Gfx.RoundRect(sh, r + i * 0.6f))
                using (var sb = new SolidBrush(Color.FromArgb(isLight ? 16 : 32, 0, 0, 0)))
                    g.FillPath(sb, sp);
            }

            // 2) Frosted blur-approximated theme surface (ZERO BitBlt capture!)
            int bgA = isLight ? 240 : 238;
            Color bg1 = Color.FromArgb(bgA, th.CardBg.R, th.CardBg.G, th.CardBg.B);
            Color bg2 = Color.FromArgb(bgA, th.CardBgEnd.R, th.CardBgEnd.G, th.CardBgEnd.B);
            using (var cp = Gfx.RoundRect(card, r))
            using (var br = new LinearGradientBrush(card, bg1, bg2, LinearGradientMode.ForwardDiagonal))
                g.FillPath(br, cp);

            // Directional anchor caret pointing toward the hovered metric cell
            if (_caretSide > 0)
            {
                PointF[] tri = null;
                float cSz = 6f;
                if (_caretSide == 1)
                {
                    float cy = card.Y + _caretPos;
                    tri = new[] { new PointF(card.Left - cSz, cy), new PointF(card.Left + 0.5f, cy - cSz), new PointF(card.Left + 0.5f, cy + cSz) };
                }
                else if (_caretSide == 2)
                {
                    float cy = card.Y + _caretPos;
                    tri = new[] { new PointF(card.Right + cSz, cy), new PointF(card.Right - 0.5f, cy - cSz), new PointF(card.Right - 0.5f, cy + cSz) };
                }
                else if (_caretSide == 3)
                {
                    float cx = card.X + _caretPos;
                    tri = new[] { new PointF(cx, card.Top - cSz), new PointF(cx - cSz, card.Top + 0.5f), new PointF(cx + cSz, card.Top + 0.5f) };
                }
                else if (_caretSide == 4)
                {
                    float cx = card.X + _caretPos;
                    tri = new[] { new PointF(cx, card.Bottom + cSz), new PointF(cx - cSz, card.Bottom - 0.5f), new PointF(cx + cSz, card.Bottom - 0.5f) };
                }
                if (tri != null)
                {
                    using (var tb = new SolidBrush(bg1))
                    using (var tp = new Pen(Gfx.WithAlpha(th.Border, isLight ? 105 : 155), 1f))
                    {
                        g.FillPolygon(tb, tri);
                        g.DrawLine(tp, tri[0], tri[1]);
                        g.DrawLine(tp, tri[0], tri[2]);
                    }
                }
            }

            // 3) Subtle top specular glass sheen + crisp border
            using (var cp = Gfx.RoundRect(card, r))
            {
                var st = g.Save();
                g.SetClip(cp);
                var sheenR = new RectangleF(card.X, card.Y, card.Width, card.Height * 0.26f);
                using (var sb = new LinearGradientBrush(sheenR, Color.FromArgb(isLight ? 48 : 16, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), LinearGradientMode.Vertical))
                    g.FillRectangle(sb, sheenR);
                g.Restore(st);
                using (var bp = new Pen(Gfx.WithAlpha(th.Border, isLight ? 115 : 160), 1f))
                    g.DrawPath(bp, cp);
                using (var hp = new LinearGradientBrush(new RectangleF(card.X + 18f, card.Y, Math.Max(40f, card.Width - 36f), 1.5f),
                    Color.FromArgb(0, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), LinearGradientMode.Horizontal))
                {
                    hp.InterpolationColors = new ColorBlend(3)
                    {
                        Colors = new[] { Color.FromArgb(0, 255, 255, 255), Color.FromArgb(isLight ? 175 : 120, 255, 255, 255), Color.FromArgb(0, 255, 255, 255) },
                        Positions = new[] { 0f, 0.5f, 1f }
                    };
                    using (var hpen = new Pen(hp, 1.1f))
                        g.DrawLine(hpen, card.X + 18f, card.Y + 1.0f, card.Right - 18f, card.Y + 1.0f);
                }
            }

            // 4) Header: vector icon + metric title + range pill (wheel hint)
            float px = card.X + 14f, py = card.Y + 11f;
            var iconR = new RectangleF(px, py + 2f, 16f, 16f);
            VectorIcons.DrawMetric(g, _metric, iconR, th.Accent, _snap);
            string title = _dump != null ? (_dump.IsDual ? "网络速率" : _dump.Label) : MetricCatalog.Title(_metric);
            using (var tf = new Font("Microsoft YaHei UI", 12.5f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var tb = new SolidBrush(th.TextPrimary))
                g.DrawString(title, tf, tb, new RectangleF(px + 22f, py, card.Width - 135f, 20f), Gfx.FmtMidEllipsisNoWrap);

            string rangeTxt = (_windowSec >= 3600 ? "1 小时" : (_windowSec >= 600 ? "10 分钟" : "1 分钟")) + " · 滚轮";
            using (var rf = new Font("Microsoft YaHei UI", 10f, FontStyle.Regular, GraphicsUnit.Pixel))
            {
                var rsz = g.MeasureString(rangeTxt, rf);
                float rw = rsz.Width + 14f, rh = 19f;
                var rr = new RectangleF(card.Right - 14f - rw, py + 1f, rw, rh);
                using (var rp = Gfx.RoundRect(rr, rh * 0.5f))
                using (var rb = new SolidBrush(Gfx.WithAlpha(th.Accent, isLight ? 28 : 42)))
                using (var rtb = new SolidBrush(isLight ? th.TextPrimary : th.Accent2))
                {
                    g.FillPath(rb, rp);
                    g.DrawString(rangeTxt, rf, rtb, rr, Gfx.FmtCenterNoWrap);
                }
            }

            // 5) Current value + Peak / Avg / Min stats row
            float statY = card.Y + 35f;
            var pts = _dump != null ? _dump.Primary : null;
            string unit = _dump != null ? _dump.Unit : "";
            string curTxt = "--", statsTxt = "采样累积中...";
            if (pts != null && pts.Length > 0)
            {
                float cur = pts[pts.Length - 1].Val;
                float peak = pts[0].Val, min = pts[0].Val;
                double sum = 0;
                for (int i = 0; i < pts.Length; i++)
                {
                    float v = pts[i].Val;
                    if (v > peak) peak = v;
                    if (v < min) min = v;
                    sum += v;
                }
                curTxt = HistoryChartForm.FmtVal(cur, unit);
                statsTxt = string.Format("峰 {0}   均 {1}   低 {2}",
                    HistoryChartForm.FmtVal(peak, unit),
                    HistoryChartForm.FmtVal((float)(sum / pts.Length), unit),
                    HistoryChartForm.FmtVal(min, unit));
            }
            using (var vf = new Font("Cascadia Mono", 20f, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var vb = new SolidBrush(th.TextPrimary))
                g.DrawString(curTxt, vf, vb, new RectangleF(px, statY, 128f, 26f), Gfx.FmtMidEllipsisNoWrap);
            using (var sf = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var sb = new SolidBrush(th.TextSecondary))
                g.DrawString(statsTxt, sf, sb, new RectangleF(px + 116f, statY + 6f, card.Width - 144f, 18f), Gfx.FmtFarCenterNoWrap);

            // 6) Chart area with min/max bucket downsampling + dashed grid + time axis
            float padL = unit == "KB/s" ? 56f : 38f;
            var plot = new RectangleF(card.X + 12f + padL, card.Y + 74f, Math.Max(80f, card.Width - 28f - padL), Math.Max(50f, card.Height - 101f));
            using (var cbg = Gfx.RoundRect(new RectangleF(card.X + 12f, card.Y + 65f, card.Width - 24f, card.Height - 77f), 10f))
            using (var cb = new SolidBrush(Color.FromArgb(isLight ? 14 : 64, 0, 0, 0)))
            using (var cpen = new Pen(isLight ? Color.FromArgb(20, 0, 0, 0) : Color.FromArgb(22, 255, 255, 255), 1f))
            { g.FillPath(cb, cbg); g.DrawPath(cpen, cbg); }

            if (pts == null || pts.Length == 0)
            {
                using (var ef = new Font("Microsoft YaHei UI", 11f, FontStyle.Regular, GraphicsUnit.Pixel))
                using (var eb = new SolidBrush(th.TextSecondary))
                    g.DrawString(_metric == "fps" ? "等待活跃 3D 画面..." : "正在采集历史数据，稍候呈现曲线", ef, eb, plot, Gfx.FmtCenter);
                return;
            }

            float maxV = _dump.FixedMax;
            if (maxV <= 0f)
            {
                maxV = 10f;
                for (int i = 0; i < pts.Length; i++) if (pts[i].Val > maxV) maxV = pts[i].Val;
                if (_dump.IsDual && _dump.Secondary != null)
                    for (int i = 0; i < _dump.Secondary.Length; i++) if (_dump.Secondary[i].Val > maxV) maxV = _dump.Secondary[i].Val;
                maxV *= 1.18f;
            }

            using (var gp = new Pen(Gfx.WithAlpha(th.GridLine, isLight ? 60 : 70), 1f))
            using (var lf = new Font("Cascadia Mono", 9f, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var lb = new SolidBrush(th.TextSecondary))
            {
                gp.DashStyle = DashStyle.Dash;
                for (int i = 0; i <= 2; i++)
                {
                    float frac = i / 2f;
                    float gy = plot.Bottom - frac * plot.Height;
                    g.DrawLine(gp, plot.Left, gy, plot.Right, gy);
                    g.DrawString(HistoryChartForm.FmtVal(maxV * frac, unit), lf, lb, new RectangleF(card.X + 10f, gy - 8f, padL - 4f, 16f), Gfx.FmtFarCenterNoWrap);
                }
                string lLbl = _windowSec >= 3600 ? "-1h" : (_windowSec >= 600 ? "-10m" : "-1m");
                string mLbl = _windowSec >= 3600 ? "-30m" : (_windowSec >= 600 ? "-5m" : "-30s");
                g.DrawString(lLbl, lf, lb, new RectangleF(plot.Left, plot.Bottom + 3f, 50f, 14f), Gfx.FmtMidEllipsisNoWrap);
                g.DrawString(mLbl, lf, lb, new RectangleF(plot.Left + plot.Width * 0.5f - 25f, plot.Bottom + 3f, 50f, 14f), Gfx.FmtCenterNoWrap);
                g.DrawString("现在", lf, lb, new RectangleF(plot.Right - 42f, plot.Bottom + 3f, 42f, 14f), Gfx.FmtFarCenterNoWrap);
            }

            long startSec = _dump.NowSec - _windowSec;
            if (_dump.IsDual && _dump.Secondary != null && _dump.Secondary.Length > 0)
                HistoryChartForm.DrawTimeSeries(g, plot, _dump.Secondary, startSec, _windowSec, maxV, th.TextSecondary, true, false);
            HistoryChartForm.DrawTimeSeries(g, plot, pts, startSec, _windowSec, maxV, th.Accent, false, true);
        }
    }

}
