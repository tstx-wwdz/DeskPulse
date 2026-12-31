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
            bool isDark = true;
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

}
