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

        // Tab 3: Alerts, Edge Collapse, Hotkeys & Updates
        private GlasmioSwitch _swAlertEn, _swAlertFlash, _swQuiet, _swCollapse, _swHotkey, _swHoverChart, _swAutoUpdate;
        private GlasmioSlider _slAlertCpu, _slAlertRam, _slAlertGpu, _slAlertDisk, _slAlertBat, _slAlertCd, _slCollapseDelay;
        private GlasmioButton _btnTestAlert, _btnCheckUpdate;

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

            _tabs = new GlasmioSegmentedControl(_s, new[] { "外观与质感", "显示与交互", "指标与停靠", "告警与更多" })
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

            // ---- 4 Tab Pages ----
            int pageY = headerH;
            int pageH = Math.Max(S(240), ch - headerH - footerH);
            _pages = new Panel[4];
            for (int i = 0; i < 4; i++)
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
            BuildMoreTab(_pages[3], padX, w);
        }

        private void SwitchTab(int idx)
        {
            _activeTab = Math.Max(0, Math.Min(3, idx));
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

            // Balanced theme card grid (3 on row 1, remaining cards evenly stretched on last row)
            int tGap = S(7), tPad = S(8);
            int cols = 3, count = ThemePalette.Order.Length;
            int rows = (count + cols - 1) / cols;
            int availW = w - tPad * 2;
            int th = S(44);
            int tCardH = tPad * 2 + rows * th + (rows - 1) * tGap;
            var themeContainer = AddCard(page, padX, y, w, tCardH, null);
            for (int i = 0; i < count; i++)
            {
                string tid = ThemePalette.Order[i];
                var tk = ThemePalette.Get(tid);
                int row = i / cols;
                int col = i % cols;
                int rowCols = (row == rows - 1) ? (count - row * cols) : cols;
                int rtw = (availW - tGap * (rowCols - 1)) / rowCols;
                var tc = new Panel
                {
                    Location = new Point(tPad + col * (rtw + tGap), tPad + row * (th + tGap)),
                    Size = new Size(rtw, th),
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
                "无框纯文字悬浮", out _swBorderless, (s, e) => { if (_loading) return; _mgr.Config.Borderless = _swBorderless.Checked; _mgr.RefreshAllVisuals(false, true); },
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

        private void AddMiniSliderCell(GlasmioCardPanel card, int colX, int rowY, int cellW, int rowH,
            string title, int min, int max, string suffix, out GlasmioSlider slider, Action<int> onVal)
        {
            int lblW = S(66);
            card.Controls.Add(MakeCardLabel(title, colX, rowY + (rowH - S(22)) / 2, lblW, S(22), false, false));
            slider = new GlasmioSlider(_s)
            {
                Location = new Point(colX + lblW, rowY + (rowH - S(24)) / 2),
                Size = new Size(cellW - lblW, S(24)),
                Minimum = min,
                Maximum = max,
                Suffix = suffix,
                AccessibleName = title
            };
            var cap = slider;
            slider.ValueChanged += (s, e) => { if (_loading) return; onVal(cap.Value); _mgr.PreviewVisualFast(); };
            slider.ValueCommitted += (s, e) => { if (_loading) return; onVal(cap.Value); _mgr.SaveConfig(); };
            card.Controls.Add(slider);
        }

        private void BuildMoreTab(Panel page, int padX, int w)
        {
            int y = S(10);
            AddSection(page, "阈值告警（气泡通知与边框红闪）", padX, y, w);
            y += S(17);
            int r0 = S(36), rs = S(38), rf = S(40);
            int alertH = r0 + rs * 3 + rf;
            var aCard = AddCard(page, padX, y, w, alertH, new[] { r0, r0 + rs, r0 + rs * 2, r0 + rs * 3 });

            AddTwoColSwitchRow(aCard, 0, r0, w,
                "启用阈值告警", out _swAlertEn, (s, e) => { if (_loading) return; _mgr.Config.AlertEnabled = _swAlertEn.Checked; _mgr.SaveConfig(); },
                "超限边框红闪（3次）", out _swAlertFlash, (s, e) => { if (_loading) return; _mgr.Config.AlertFlash = _swAlertFlash.Checked; _mgr.SaveConfig(); });

            int gap = S(18);
            int half = (w - S(28) - gap) / 2;
            int lx = S(14), rx = S(14) + half + gap;

            AddMiniSliderCell(aCard, lx, r0, half, rs, "CPU ≥", 50, 100, "%", out _slAlertCpu, v => _mgr.Config.AlertCpu = v);
            AddMiniSliderCell(aCard, rx, r0, half, rs, "内存 ≥", 50, 100, "%", out _slAlertRam, v => _mgr.Config.AlertRam = v);
            AddMiniSliderCell(aCard, lx, r0 + rs, half, rs, "GPU ≥", 50, 105, "°C", out _slAlertGpu, v => _mgr.Config.AlertGpuTemp = v);
            AddMiniSliderCell(aCard, rx, r0 + rs, half, rs, "系统盘 ≥", 60, 99, "%", out _slAlertDisk, v => _mgr.Config.AlertDisk = v);
            AddMiniSliderCell(aCard, lx, r0 + rs * 2, half, rs, "低电 ≤", 5, 50, "%", out _slAlertBat, v => _mgr.Config.AlertBattery = v);
            AddMiniSliderCell(aCard, rx, r0 + rs * 2, half, rs, "冷却", 1, 60, "m", out _slAlertCd, v => _mgr.Config.AlertCooldownMin = v);

            int fY = r0 + rs * 3;
            aCard.Controls.Add(MakeCardLabel("夜间静默（23:00–08:00 不弹气泡）", lx, fY + (rf - S(22)) / 2, w - S(204), S(22), false, false));
            _swQuiet = new GlasmioSwitch(_s) { Location = new Point(w - S(14) - S(112) - S(10) - S(46), fY + (rf - S(26)) / 2), Size = new Size(S(46), S(26)), AccessibleName = "夜间静默时段" };
            _swQuiet.CheckedChanged += (s, e) =>
            {
                if (_loading) return;
                if (_swQuiet.Checked) { _mgr.Config.QuietStart = 23; _mgr.Config.QuietEnd = 8; }
                else { _mgr.Config.QuietStart = 0; _mgr.Config.QuietEnd = 0; }
                _mgr.SaveConfig();
            };
            aCard.Controls.Add(_swQuiet);

            _btnTestAlert = new GlasmioButton(_s, "测试告警") { Location = new Point(w - S(14) - S(104), fY + (rf - S(26)) / 2), Size = new Size(S(104), S(26)), AccessibleName = "发送测试告警" };
            _btnTestAlert.Click += (s, e) => _mgr.SendTestAlert();
            aCard.Controls.Add(_btnTestAlert);

            y += alertH + S(11);

            AddSection(page, "贴边自动收起与全局热键", padX, y, w);
            y += S(17);
            int ch1 = S(38), ch2 = S(36), ch3 = S(30);
            var hCard = AddCard(page, padX, y, w, ch1 + ch2 + ch3, new[] { ch1, ch1 + ch2 });

            hCard.Controls.Add(MakeCardLabel("贴边自动收起（悬停展开）", lx, (ch1 - S(22)) / 2, half - S(52), S(22), false, false));
            _swCollapse = new GlasmioSwitch(_s) { Location = new Point(lx + half - S(46), (ch1 - S(26)) / 2), Size = new Size(S(46), S(26)), AccessibleName = "贴边自动收起" };
            _swCollapse.CheckedChanged += (s, e) =>
            {
                if (_loading) return;
                _mgr.Config.EdgeCollapse = _swCollapse.Checked;
                _mgr.RefreshCollapseState();
            };
            hCard.Controls.Add(_swCollapse);
            AddMiniSliderCell(hCard, rx, 0, half, ch1, "延时(ms)", 200, 2000, "", out _slCollapseDelay, v => _mgr.Config.CollapseDelayMs = v);

            hCard.Controls.Add(MakeCardLabel("启用全局热键", lx, ch1 + (ch2 - S(22)) / 2, half - S(52), S(22), false, false));
            _swHotkey = new GlasmioSwitch(_s) { Location = new Point(lx + half - S(46), ch1 + (ch2 - S(26)) / 2), Size = new Size(S(46), S(26)), AccessibleName = "启用全局热键" };
            _swHotkey.CheckedChanged += (s, e) =>
            {
                if (_loading) return;
                _mgr.Config.HotkeyEnabled = _swHotkey.Checked;
                _mgr.SyncHotKeys();
                _mgr.SaveConfig();
            };
            hCard.Controls.Add(_swHotkey);
            hCard.Controls.Add(MakeCardLabel("Ctrl+Alt+D 显隐 · Ctrl+Alt+T 穿透", rx, ch1 + (ch2 - S(22)) / 2, half, S(22), false, true));

            hCard.Controls.Add(MakeCardLabel("悬停显示历史曲线", lx, ch1 + ch2 + (ch3 - S(22)) / 2, half - S(52), S(22), false, false));
            _swHoverChart = new GlasmioSwitch(_s) { Location = new Point(lx + half - S(46), ch1 + ch2 + (ch3 - S(26)) / 2), Size = new Size(S(46), S(26)), AccessibleName = "悬停显示历史曲线" };
            _swHoverChart.CheckedChanged += (s, e) =>
            {
                if (_loading) return;
                _mgr.Config.HoverChartEnabled = _swHoverChart.Checked;
                if (!_mgr.Config.HoverChartEnabled) _mgr.HideHoverChart(true);
                _mgr.SaveConfig();
            };
            hCard.Controls.Add(_swHoverChart);
            hCard.Controls.Add(MakeCardLabel("滚轮切 1m/10m/1h · 单击固定窗口", rx, ch1 + ch2 + (ch3 - S(22)) / 2, half, S(22), false, true));

            y += ch1 + ch2 + ch3 + S(11);

            AddSection(page, "版本与更新", padX, y, w);
            y += S(17);
            int uh = S(46);
            var uCard = AddCard(page, padX, y, w, uh, null);
            uCard.Controls.Add(MakeCardLabel("自动检查更新（每日一次） · 当前 v" + DeskManager.AppVersion, lx, (uh - S(22)) / 2, w - S(204), S(22), false, false));
            _swAutoUpdate = new GlasmioSwitch(_s) { Location = new Point(w - S(14) - S(112) - S(10) - S(46), (uh - S(26)) / 2), Size = new Size(S(46), S(26)), AccessibleName = "自动检查更新" };
            _swAutoUpdate.CheckedChanged += (s, e) => { if (_loading) return; _mgr.Config.AutoCheckUpdate = _swAutoUpdate.Checked; _mgr.SaveConfig(); };
            uCard.Controls.Add(_swAutoUpdate);

            _btnCheckUpdate = new GlasmioButton(_s, "立即检查") { Location = new Point(w - S(14) - S(104), (uh - S(28)) / 2), Size = new Size(S(104), S(28)), AccessibleName = "立即检查更新" };
            _btnCheckUpdate.Click += (s, e) => _mgr.CheckForUpdates(true);
            uCard.Controls.Add(_btnCheckUpdate);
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

            if (_swAlertEn != null)
            {
                _swAlertEn.SetCheckedSilent(c.AlertEnabled);
                _swAlertFlash.SetCheckedSilent(c.AlertFlash);
                _swQuiet.SetCheckedSilent(c.QuietStart != c.QuietEnd);
                _slAlertCpu.Value = Math.Max(50, Math.Min(100, c.AlertCpu));
                _slAlertRam.Value = Math.Max(50, Math.Min(100, c.AlertRam));
                _slAlertGpu.Value = Math.Max(50, Math.Min(105, c.AlertGpuTemp));
                _slAlertDisk.Value = Math.Max(60, Math.Min(99, c.AlertDisk));
                _slAlertBat.Value = Math.Max(5, Math.Min(50, c.AlertBattery));
                _slAlertCd.Value = Math.Max(1, Math.Min(60, c.AlertCooldownMin));
                _swCollapse.SetCheckedSilent(c.EdgeCollapse);
                _slCollapseDelay.Value = Math.Max(200, Math.Min(2000, c.CollapseDelayMs));
                _swHotkey.SetCheckedSilent(c.HotkeyEnabled);
                _swHoverChart.SetCheckedSilent(c.HoverChartEnabled);
                _swAutoUpdate.SetCheckedSilent(c.AutoCheckUpdate);
            }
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

            // Row 1 (zero collision!): dual swatch dots on left + badge pill on right
            float dotSz = S(8.5f);
            using (var ab = new SolidBrush(tk.Accent)) g.FillEllipse(ab, S(10), S(9), dotSz, dotSz);
            using (var ab2 = new SolidBrush(tk.Accent2)) g.FillEllipse(ab2, S(21), S(9), dotSz, dotSz);

            string badgeTxt = active ? "当前" : (tid == "refract" ? "光学" : "");
            if (!string.IsNullOrEmpty(badgeTxt))
            {
                Color pillBg = active ? _t.Accent : Color.FromArgb(42, 255, 255, 255);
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

}
