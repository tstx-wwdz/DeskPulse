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
    // Feature 2: Glasmio-Styled Long-Term History Chart Popup (1m / 10m / 1h)
    // =========================================================================
    class HistoryChartForm : Form
    {
        private readonly TelemetryService _telem;
        private readonly DeskManager _mgr;
        private readonly float _s;
        private GlasmioConsoleTokens _t;
        private string _metric;
        private int _windowSec = 600; // default 10 min
        private GlasmioSegmentedControl _rangeSeg;
        private Label _titleLbl, _subLbl;
        private GlasmioCardPanel _kpiCard, _chartCard;
        private Panel _plotPanel;
        private Label _lblCur, _lblPeak, _lblAvg, _lblSamples;
        private readonly System.Windows.Forms.Timer _refreshTimer;
        private MetricHistoryDump _dump;

        public HistoryChartForm(DeskManager mgr, TelemetryService telem, string metric)
        {
            _mgr = mgr;
            _telem = telem;
            _metric = metric;
            using (var g = CreateGraphics()) _s = Math.Max(1f, g.DpiX / 96f);
            _t = GlasmioConsoleTokens.FromTheme(_mgr.Config.Theme);

            Text = "DeskPulse 历史曲线";
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimumSize = new Size(S(460), S(320));
            Size = new Size(S(660), S(410));
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            KeyPreview = true;

            BuildUI();
            ApplyTheme();
            ReloadData();

            _refreshTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _refreshTimer.Tick += (s, e) => ReloadData();
            _refreshTimer.Start();
        }

        private int S(float v) { return (int)Math.Round(v * _s); }

        public void SetMetric(string metric)
        {
            _metric = metric;
            ReloadData();
        }

        public void SyncTheme()
        {
            if (IsDisposed) return;
            _t = GlasmioConsoleTokens.FromTheme(_mgr.Config.Theme);
            ApplyTheme();
        }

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
            _refreshTimer.Stop();
            _refreshTimer.Dispose();
            base.OnFormClosing(e);
        }

        private void BuildUI()
        {
            int pad = S(16);
            int cw = ClientSize.Width;
            int w = cw - pad * 2;

            _titleLbl = new Label
            {
                Location = new Point(pad, S(12)),
                Size = new Size(w - S(230), S(26)),
                Font = new Font("Microsoft YaHei UI", S(16.5f), FontStyle.Bold, GraphicsUnit.Pixel),
                TextAlign = ContentAlignment.MiddleLeft
            };
            Controls.Add(_titleLbl);

            _subLbl = new Label
            {
                Location = new Point(pad, S(38)),
                Size = new Size(w - S(230), S(16)),
                Font = new Font("Microsoft YaHei UI", S(10f), FontStyle.Regular, GraphicsUnit.Pixel),
                TextAlign = ContentAlignment.MiddleLeft
            };
            Controls.Add(_subLbl);

            _rangeSeg = new GlasmioSegmentedControl(_s, new[] { "1 分钟", "10 分钟", "1 小时" })
            {
                Location = new Point(cw - pad - S(220), S(16)),
                Size = new Size(S(220), S(28)),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                AccessibleName = "时间范围"
            };
            _rangeSeg.SetSelectedSilent(1);
            _rangeSeg.SelectedIndexChanged += (s, e) =>
            {
                int[] secs = new[] { 60, 600, 3600 };
                _windowSec = secs[_rangeSeg.SelectedIndex];
                ReloadData();
            };
            Controls.Add(_rangeSeg);

            _kpiCard = new GlasmioCardPanel
            {
                Location = new Point(pad, S(62)),
                Size = new Size(w, S(48)),
                RadiusPx = S(14),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            var mf = new Font("Cascadia Mono", S(12f), FontStyle.Bold, GraphicsUnit.Pixel);
            var sf = new Font("Microsoft YaHei UI", S(10f), FontStyle.Regular, GraphicsUnit.Pixel);
            _lblCur = new Label { Location = new Point(S(14), S(12)), Size = new Size(S(150), S(24)), Font = mf, TextAlign = ContentAlignment.MiddleLeft };
            _lblPeak = new Label { Location = new Point(S(172), S(12)), Size = new Size(S(150), S(24)), Font = mf, TextAlign = ContentAlignment.MiddleLeft };
            _lblAvg = new Label { Location = new Point(S(330), S(12)), Size = new Size(S(150), S(24)), Font = mf, TextAlign = ContentAlignment.MiddleLeft };
            _lblSamples = new Label { Location = new Point(w - S(130), S(14)), Size = new Size(S(116), S(20)), Font = sf, TextAlign = ContentAlignment.MiddleRight, Anchor = AnchorStyles.Top | AnchorStyles.Right };
            _kpiCard.Controls.Add(_lblCur);
            _kpiCard.Controls.Add(_lblPeak);
            _kpiCard.Controls.Add(_lblAvg);
            _kpiCard.Controls.Add(_lblSamples);
            Controls.Add(_kpiCard);

            int chartY = S(120);
            int chartH = Math.Max(S(140), ClientSize.Height - chartY - pad);
            _chartCard = new GlasmioCardPanel
            {
                Location = new Point(pad, chartY),
                Size = new Size(w, chartH),
                RadiusPx = S(16),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };
            _plotPanel = new DoubleBufferedPanel
            {
                Location = new Point(S(12), S(12)),
                Size = new Size(w - S(24), chartH - S(24)),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };
            _plotPanel.Paint += PlotPanel_Paint;
            _chartCard.Controls.Add(_plotPanel);
            Controls.Add(_chartCard);
        }

        private class DoubleBufferedPanel : Panel
        {
            public DoubleBufferedPanel()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            }
        }

        private void ApplyTheme()
        {
            BackColor = _t.GroupedBg;
            if (IsHandleCreated) Native.ApplyTitleBarMode(Handle, _t.IsDark);
            _titleLbl.ForeColor = _t.TextPrimary; _titleLbl.BackColor = _t.GroupedBg;
            _subLbl.ForeColor = _t.TextSecondary; _subLbl.BackColor = _t.GroupedBg;
            _rangeSeg.SetTokens(_t, _t.GroupedBg);
            _kpiCard.SetTokens(_t);
            _chartCard.SetTokens(_t);
            _lblCur.ForeColor = _t.Accent; _lblCur.BackColor = _t.CardBg;
            _lblPeak.ForeColor = _t.TextPrimary; _lblPeak.BackColor = _t.CardBg;
            _lblAvg.ForeColor = _t.TextSecondary; _lblAvg.BackColor = _t.CardBg;
            _lblSamples.ForeColor = _t.TextSecondary; _lblSamples.BackColor = _t.CardBg;
            _plotPanel.BackColor = _t.CardBg;
            _plotPanel.Invalidate();
        }

        private void ReloadData()
        {
            _dump = _telem.GetHistory(_metric, _windowSec);
            string title = _dump.IsDual ? "网络速率" : _dump.Label;
            Text = "DeskPulse 历史曲线 · " + title;
            _titleLbl.Text = title;
            _subLbl.Text = _dump.IsDual ? "↓ 下载（实线） / ↑ 上传（虚线） · 按真实时间戳绘制" : "按真实时间戳绘制 · 峰值分桶保真降采样（Esc 关闭）";

            var p = _dump.Primary;
            if (p != null && p.Length > 0)
            {
                float cur = p[p.Length - 1].Val;
                float peak = p[0].Val;
                double sum = 0;
                for (int i = 0; i < p.Length; i++) { if (p[i].Val > peak) peak = p[i].Val; sum += p[i].Val; }
                float avg = (float)(sum / p.Length);
                string u = _dump.Unit;
                _lblCur.Text = "当前 " + FmtVal(cur, u);
                _lblPeak.Text = "峰值 " + FmtVal(peak, u);
                _lblAvg.Text = "均值 " + FmtVal(avg, u);
                _lblSamples.Text = p.Length + " 个采样点";
            }
            else
            {
                _lblCur.Text = "当前 --";
                _lblPeak.Text = "峰值 --";
                _lblAvg.Text = "均值 --";
                _lblSamples.Text = _metric == "fps" ? "等待 3D 画面" : "采样累积中...";
            }
            _plotPanel.Invalidate();
        }

        internal static string FmtVal(float v, string unit)
        {
            if (unit == "KB/s")
            {
                if (v >= 1024f) return (v / 1024f).ToString("0.0") + " MB/s";
                return v.ToString("0") + " KB/s";
            }
            if (unit == "W") return v.ToString("0.0") + " W";
            return Math.Round(v).ToString("0") + unit;
        }

        private void PlotPanel_Paint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(_t.CardBg);

            int pw = _plotPanel.Width, ph = _plotPanel.Height;
            int padL = _dump != null && _dump.Unit == "KB/s" ? S(72) : S(52);
            int padR = S(14), padT = S(14), padB = S(24);
            var area = new RectangleF(padL, padT, Math.Max(40, pw - padL - padR), Math.Max(40, ph - padT - padB));

            if (_dump == null || _dump.Primary == null || _dump.Primary.Length == 0)
            {
                using (var f = new Font("Microsoft YaHei UI", S(12f), FontStyle.Regular, GraphicsUnit.Pixel))
                using (var b = new SolidBrush(_t.TextSecondary))
                    g.DrawString(_metric == "fps" ? "当前无活跃 3D 画面或未以管理员运行 PresentMon" : "正在采集历史数据，稍候片刻即可呈现曲线...", f, b, area, Gfx.FmtCenter);
                return;
            }

            float maxV = _dump.FixedMax;
            if (maxV <= 0f)
            {
                maxV = 10f;
                for (int i = 0; i < _dump.Primary.Length; i++) if (_dump.Primary[i].Val > maxV) maxV = _dump.Primary[i].Val;
                if (_dump.IsDual && _dump.Secondary != null)
                    for (int i = 0; i < _dump.Secondary.Length; i++) if (_dump.Secondary[i].Val > maxV) maxV = _dump.Secondary[i].Val;
                maxV *= 1.18f;
            }

            // Grid lines + Y-axis labels
            using (var gp = new Pen(_t.IsDark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(22, 0, 0, 0), 1f))
            using (var lf = new Font("Cascadia Mono", S(9.5f), FontStyle.Regular, GraphicsUnit.Pixel))
            using (var lb = new SolidBrush(_t.TextSecondary))
            {
                gp.DashStyle = DashStyle.Dash;
                for (int i = 0; i <= 4; i++)
                {
                    float frac = i / 4f;
                    float y = area.Bottom - frac * area.Height;
                    g.DrawLine(gp, area.Left, y, area.Right, y);
                    string txt = FmtVal(maxV * frac, _dump.Unit);
                    g.DrawString(txt, lf, lb, new RectangleF(0, y - S(9), padL - S(7), S(18)), Gfx.FmtFarCenterNoWrap);
                }

                // X-axis time labels
                string leftLbl = _windowSec >= 3600 ? "-1 小时" : (_windowSec >= 600 ? "-10 分钟" : "-1 分钟");
                string midLbl = _windowSec >= 3600 ? "-30 分钟" : (_windowSec >= 600 ? "-5 分钟" : "-30 秒");
                g.DrawString(leftLbl, lf, lb, new RectangleF(area.Left, area.Bottom + S(5), S(80), S(16)), Gfx.FmtMidEllipsisNoWrap);
                g.DrawString(midLbl, lf, lb, new RectangleF(area.Left + area.Width * 0.5f - S(40), area.Bottom + S(5), S(80), S(16)), Gfx.FmtCenterNoWrap);
                g.DrawString("现在", lf, lb, new RectangleF(area.Right - S(60), area.Bottom + S(5), S(60), S(16)), Gfx.FmtFarCenterNoWrap);
            }

            long startSec = _dump.NowSec - _windowSec;
            if (_dump.IsDual && _dump.Secondary != null && _dump.Secondary.Length > 0)
                DrawTimeSeries(g, area, _dump.Secondary, startSec, _windowSec, maxV, _t.TextSecondary, true, false);
            DrawTimeSeries(g, area, _dump.Primary, startSec, _windowSec, maxV, _t.Accent, false, true);
        }

        internal static void DrawTimeSeries(Graphics g, RectangleF area, HistoryPoint[] pts, long startSec, int winSec,
            float maxV, Color color, bool dashed, bool fillArea)
        {
            if (pts == null || pts.Length == 0 || winSec <= 0) return;

            // Min/max pixel-column bucket downsampling to preserve spikes!
            int cols = Math.Max(4, Math.Min(1000, (int)Math.Ceiling(area.Width)));
            var has = new bool[cols];
            var minY = new float[cols];
            var maxY = new float[cols];
            var lastY = new float[cols];
            var colX = new float[cols];

            for (int i = 0; i < pts.Length; i++)
            {
                float t = (float)(pts[i].Sec - startSec) / winSec;
                if (t < 0f || t > 1f) continue;
                int c = Math.Max(0, Math.Min(cols - 1, (int)(t * (cols - 1))));
                float ny = Math.Max(0f, Math.Min(1f, pts[i].Val / maxV));
                float py = area.Bottom - ny * area.Height;
                if (!has[c])
                {
                    has[c] = true; minY[c] = py; maxY[c] = py; lastY[c] = py; colX[c] = area.Left + t * area.Width;
                }
                else
                {
                    if (py < minY[c]) minY[c] = py;
                    if (py > maxY[c]) maxY[c] = py;
                    lastY[c] = py;
                }
            }

            var linePts = new List<PointF>();
            for (int c = 0; c < cols; c++)
            {
                if (!has[c]) continue;
                float x = colX[c];
                if (Math.Abs(maxY[c] - minY[c]) > 1.2f)
                {
                    linePts.Add(new PointF(x, maxY[c]));
                    linePts.Add(new PointF(x, minY[c]));
                }
                else
                {
                    linePts.Add(new PointF(x, lastY[c]));
                }
            }
            if (linePts.Count == 1)
            {
                using (var br = new SolidBrush(color))
                    g.FillEllipse(br, linePts[0].X - 3f, linePts[0].Y - 3f, 6f, 6f);
                return;
            }
            if (linePts.Count < 2) return;

            if (fillArea && !dashed)
            {
                var poly = new List<PointF>(linePts.Count + 2);
                poly.Add(new PointF(linePts[0].X, area.Bottom));
                poly.AddRange(linePts);
                poly.Add(new PointF(linePts[linePts.Count - 1].X, area.Bottom));
                using (var fill = new LinearGradientBrush(new PointF(0, area.Top), new PointF(0, area.Bottom),
                    Gfx.WithAlpha(color, 72), Gfx.WithAlpha(color, 4)))
                    g.FillPolygon(fill, poly.ToArray());
            }

            using (var pen = new Pen(dashed ? Gfx.WithAlpha(color, 185) : color, dashed ? 1.5f : 2.0f))
            {
                pen.LineJoin = LineJoin.Round;
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                if (dashed) pen.DashStyle = DashStyle.Dash;
                g.DrawLines(pen, linePts.ToArray());
            }

            var last = linePts[linePts.Count - 1];
            using (var halo = new SolidBrush(Gfx.WithAlpha(color, 70)))
            using (var dot = new SolidBrush(color))
            {
                g.FillEllipse(halo, last.X - 6f, last.Y - 6f, 12f, 12f);
                g.FillEllipse(dot, last.X - 3f, last.Y - 3f, 6f, 6f);
            }
        }
    }

}
