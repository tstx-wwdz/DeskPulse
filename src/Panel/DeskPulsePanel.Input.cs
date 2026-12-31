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
        private void ScheduleHoverChart(int cellIdx)
        {
            if (!_mgr.Config.HoverChartEnabled || _dragging || _resizing || _colState != CollapseState.Expanded || !Visible)
            {
                CancelHoverChart(true);
                return;
            }
            if (cellIdx < 0 || cellIdx >= _mgr.Config.Metrics.Count || _mgr.Config.Metrics[cellIdx] == "clock")
            {
                if (_mgr.IsHoverChartVisible)
                {
                    _hoverLeaving = true;
                    _pendingHoverCell = -1;
                    _hoverTimerStart = DateTime.UtcNow;
                    _hoverWaitMs = 200;
                    if (!_hoverChartTimer.Enabled) _hoverChartTimer.Start();
                }
                else
                {
                    CancelHoverChart(false);
                }
                return;
            }
            if (!_hoverLeaving && _pendingHoverCell == cellIdx && (_mgr.IsHoverChartVisible || _hoverChartTimer.Enabled)) return;
            _hoverLeaving = false;
            _pendingHoverCell = cellIdx;
            _hoverTimerStart = DateTime.UtcNow;
            // Warm transition (100ms) when popup is already visible so switching adjacent cells slides smoothly without flicker!
            _hoverWaitMs = _mgr.IsHoverChartVisible ? 100 : Math.Max(150, _mgr.Config.HoverChartDelayMs);
            if (!_hoverChartTimer.Enabled) _hoverChartTimer.Start();
        }

        private void CancelHoverChart(bool hideImmediate)
        {
            if (_hoverChartTimer != null) _hoverChartTimer.Stop();
            _pendingHoverCell = -1;
            _hoverLeaving = false;
            if (hideImmediate) _mgr.HideHoverChart(true);
        }

        private void TickHoverChartDwell()
        {
            if (!_mgr.Config.HoverChartEnabled || _dragging || _resizing || !Visible || _colState != CollapseState.Expanded)
            {
                CancelHoverChart(true);
                return;
            }
            if ((DateTime.UtcNow - _hoverTimerStart).TotalMilliseconds < _hoverWaitMs) return;
            _hoverChartTimer.Stop();

            if (_hoverLeaving || _pendingHoverCell < 0 || _pendingHoverCell >= _mgr.Config.Metrics.Count)
            {
                _hoverLeaving = false;
                _pendingHoverCell = -1;
                _mgr.HideHoverChart(false);
                return;
            }

            int idx = _pendingHoverCell;
            string metric = _mgr.Config.Metrics[idx];
            var cellLocal = GetMetricCellRect(idx);
            if (cellLocal.IsEmpty || metric == "clock") { _mgr.HideHoverChart(false); return; }
            var cellScreen = new Rectangle(Left + (int)Math.Round(cellLocal.X), Top + (int)Math.Round(cellLocal.Y),
                (int)Math.Round(cellLocal.Width), (int)Math.Round(cellLocal.Height));
            var panelScreen = new Rectangle(Left + ShadowMargin, Top + ShadowMargin, Width - ShadowMargin * 2, Height - ShadowMargin * 2);
            var th = ResolveTheme(ThemePalette.Get(_mgr.Config.Theme), _mgr.Config);
            if (!_mgr.ShowHoverChart(metric, cellScreen, panelScreen, _mgr.Config.LayoutMode, th, _snap))
                _pendingHoverCell = -1;
        }

        public void RefreshHoverChartIfVisible()
        {
            if (!_mgr.IsHoverChartVisible) return;
            var th = ResolveTheme(ThemePalette.Get(_mgr.Config.Theme), _mgr.Config);
            _mgr.RefreshHoverChart(th, _snap);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!_mgr.Config.HoverChartEnabled || _hoverCellIndex < 0) return;
            int[] ranges = new[] { 1, 10, 60 };
            int cur = Array.IndexOf(ranges, _mgr.Config.HoverChartRangeMin);
            if (cur < 0) cur = 1;
            int next = e.Delta > 0 ? Math.Max(0, cur - 1) : Math.Min(ranges.Length - 1, cur + 1);
            if (next != cur)
            {
                _mgr.Config.HoverChartRangeMin = ranges[next];
                _mgr.SaveConfig();
                if (_mgr.IsHoverChartVisible)
                    RefreshHoverChartIfVisible();
                else
                    ScheduleHoverChart(_hoverCellIndex);
            }
        }

        // ---- Interaction ----
        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hover = true;
            if (_colState == CollapseState.Collapsed)
            {
                _colState = CollapseState.WaitExpand;
                _colTimerStart = DateTime.UtcNow;
            }
            else if (_colState == CollapseState.WaitCollapse)
            {
                _colState = CollapseState.Expanded;
            }
            // Decouple cell hit-testing from PointerEffect so HoverHistoryPopup works even when pointer glow is disabled!
            var enterPt = PointToClient(Cursor.Position);
            int enterCell = HitMetricCell(enterPt);
            _hoverCellIndex = enterCell;
            if (_mgr.Config.PointerEffect && Width > 0 && Height > 0)
            {
                var c = CardRect;
                float nx = c.Width > 0 ? Math.Max(0.02f, Math.Min(0.98f, (enterPt.X - c.X) / c.Width)) : 0.5f;
                float ny = c.Height > 0 ? Math.Max(0.02f, Math.Min(0.98f, (enterPt.Y - c.Y) / c.Height)) : 0.5f;
                if (_lensPresence < 0.05f) { _lightX = nx; _lightY = ny; _lightVx = 0f; _lightVy = 0f; }
                _spotX = nx; _spotY = ny;
                _targetLightX = nx; _targetLightY = ny;
            }
            if (enterCell >= 0) ScheduleHoverChart(enterCell);
            _dirty = true;
            _mgr.KickAnimation();
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false; _hoverBtn = -1; _hoverGrip = false; _hoverCellIndex = -1;
            _targetLightX = 0.28f; _targetLightY = 0.12f;
            ScheduleHoverChart(-1);
            if (_colState == CollapseState.Expanded && CanAutoCollapse())
            {
                var edge = DetectOuterEdge();
                if (edge != CollapseEdge.None)
                {
                    _colEdge = edge;
                    _colState = CollapseState.WaitCollapse;
                    _colTimerStart = DateTime.UtcNow;
                }
            }
            else if (_colState == CollapseState.WaitExpand)
            {
                _colState = CollapseState.Collapsed;
            }
            Cursor = Cursors.Default;
            _dirty = true;
            _mgr.KickAnimation();
        }

        private RectangleF GetMetricCellRect(int index)
        {
            var cfg = _mgr.Config;
            var card = CardRect;
            int count = cfg.Metrics.Count;
            if (count == 0 || index < 0 || index >= count) return RectangleF.Empty;
            float contentTop = cfg.LayoutMode == "horizontal" ? card.Y : card.Y + 36f;
            if (cfg.LayoutMode == "grid")
            {
                int cols = count == 1 ? 1 : 2;
                int rows = (count + cols - 1) / cols;
                float cw = card.Width / cols;
                float ch = (card.Bottom - contentTop) / rows;
                int col = index % cols, row = index / cols;
                return new RectangleF(card.X + col * cw, contentTop + row * ch, cw, ch);
            }
            if (cfg.LayoutMode == "horizontal")
            {
                float cw = card.Width / count;
                return new RectangleF(card.X + index * cw, card.Y, cw, card.Height);
            }
            float rh = (card.Bottom - contentTop - 4f) / count;
            return new RectangleF(card.X, contentTop + index * rh, card.Width, rh);
        }

        private int HitMetricCell(Point p)
        {
            var cfg = _mgr.Config;
            int count = cfg.Metrics.Count;
            for (int i = 0; i < count; i++)
                if (GetMetricCellRect(i).Contains(p)) return i;
            return -1;
        }
        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            _focused = true;
            if (_focusViaKeyboard) RenderLayered();
        }
        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            bool hadRing = _focusViaKeyboard;
            _focused = false;
            _focusViaKeyboard = false;
            if (hadRing) { _overlayDirty = true; RenderLayered(); }
        }

        private int HitHeaderButton(Point p)
        {
            if (!_hover) return -1;
            for (int i = 0; i < 3; i++)
                if (HeaderBtnRect(i).Contains(p)) return i;
            return -1;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            CancelHoverChart(true);
            if (_focusViaKeyboard) { _focusViaKeyboard = false; _overlayDirty = true; RenderLayered(); }
            if (e.Button != MouseButtons.Left) return;
            Focus();

            int btn = HitHeaderButton(e.Location);
            if (btn >= 0)
            {
                if (btn == 0) _mgr.CycleLayoutMode();
                else if (btn == 1) _mgr.OpenSettings();
                else if (btn == 2) { _mgr.Config.LockAll = !_mgr.Config.LockAll; _mgr.RefreshAllVisuals(false); }
                return;
            }
            if (_colState == CollapseState.Collapsed) { ForceExpand(); return; }

            // Record click-to-open-history candidate EVEN when LockAll == true!
            _clickCandidateCell = (!GripRect.Contains(e.Location)) ? HitMetricCell(e.Location) : -1;
            if (_mgr.Config.LockAll) return;

            if (GripRect.Contains(e.Location))
            {
                if (e.Clicks == 2)
                {
                    // Double-click corner grip resets height to auto-fit!
                    _mgr.Config.PanelHeight = 0;
                    RecalcLayoutSize(false);
                    if (_mgr.Config.Theme == "refract" && !_mgr.Config.Borderless) CaptureRefractBackdrop(true);
                    else if (_mgr.Config.AutoContrastText) SampleBackdropColor(true);
                    RenderLayered();
                    _mgr.SaveConfig();
                    return;
                }
                _resizing = true;
                _dragStartMouse = Cursor.Position;
                _resizeStartSize = Size;
                Capture = true;
                SyncWorkerParams();
            }
            else
            {
                _dragCandidate = true;
                _dragStartMouse = Cursor.Position;
                _dragStartForm = Location;
                Capture = true;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_resizing)
            {
                var cur = Cursor.Position;
                int count = Math.Max(1, _mgr.Config.Metrics.Count);
                float userFsR = Math.Max(0.85f, Math.Min(1.50f, _mgr.Config.FontScale / 100f));
                float fontWR = Math.Max(1.0f, 1.0f + (userFsR - 1.0f) * 0.55f);
                int minW = _mgr.Config.LayoutMode == "grid"
                    ? ((count == 1 ? 1 : 2) * (int)Math.Round(216 * fontWR))
                    : (_mgr.Config.LayoutMode == "horizontal"
                        ? (count * (int)Math.Round((_mgr.Config.CompactMode ? 176 : 196) * fontWR) + 16)
                        : 212);
                var waR = Screen.FromPoint(cur).WorkingArea;
                minW = Math.Min(waR.Width - 24, minW);
                int maxW = _mgr.Config.LayoutMode == "grid" ? 920 : (_mgr.Config.LayoutMode == "horizontal" ? (waR.Width - 24) : 560);
                int rows = _mgr.Config.LayoutMode == "grid" ? (count + (count == 1 ? 1 : 2) - 1) / (count == 1 ? 1 : 2) : count;
                int minH = _mgr.Config.LayoutMode == "horizontal"
                    ? ((_mgr.Config.CompactMode ? 56 : 88) + ShadowMargin * 2)
                    : (36 + rows * (_mgr.Config.CompactMode ? 50 : 78) + ShadowMargin * 2);
                int maxH = _mgr.Config.LayoutMode == "horizontal" ? (_mgr.Config.CompactMode ? 132 : 210) : 960;
                int nw = Math.Max(minW, Math.Min(maxW, _resizeStartSize.Width + (cur.X - _dragStartMouse.X)));
                int nh = Math.Max(minH, Math.Min(maxH, _resizeStartSize.Height + (cur.Y - _dragStartMouse.Y)));
                if (nw != Width || nh != Height)
                {
                    _mgr.Config.PanelWidth = nw;
                    _mgr.Config.PanelHeight = nh;
                    RecalcLayoutSize(false);
                    if (_mgr.Config.Theme == "refract" && !_mgr.Config.Borderless) CaptureRefractBackdrop(false);
                    else if (_mgr.Config.AutoContrastText) SampleBackdropColor(false);
                    RenderLayered();
                }
                return;
            }

            if (_dragCandidate && !_dragging)
            {
                var cur = Cursor.Position;
                if (Math.Abs(cur.X - _dragStartMouse.X) >= DragThreshold || Math.Abs(cur.Y - _dragStartMouse.Y) >= DragThreshold)
                {
                    _dragging = true;
                    SyncWorkerParams();
                }
            }

            if (_dragging)
            {
                var cur = Cursor.Position;
                int nx = _dragStartForm.X + (cur.X - _dragStartMouse.X);
                int ny = _dragStartForm.Y + (cur.Y - _dragStartMouse.Y);
                var wa = Screen.FromPoint(cur).WorkingArea;
                bool sx = false, sy = false;
                if (Math.Abs(nx - wa.Left) < 14) { nx = wa.Left + 6; sx = true; }
                else if (Math.Abs((nx + Width) - wa.Right) < 14) { nx = wa.Right - Width - 6; sx = true; }
                else if (Math.Abs((nx + Width / 2) - (wa.Left + wa.Width / 2)) < 12) { nx = wa.Left + (wa.Width - Width) / 2; sx = true; }

                if (Math.Abs(ny - wa.Top) < 14) { ny = wa.Top + 6; sy = true; }
                else if (Math.Abs((ny + Height) - wa.Bottom) < 14) { ny = wa.Bottom - Height - 6; sy = true; }

                bool changed = (sx != _snapX || sy != _snapY);
                _snapX = sx; _snapY = sy;
                Location = new Point(nx, ny);
                _expandedX = nx;
                _expandedY = ny;
                _colState = CollapseState.Expanded;
                _colProg = 0f;
                _mgr.Config.PanelX = nx;
                _mgr.Config.PanelY = ny;
                _mgr.Config.HasPanelPos = true;
                if (_mgr.Config.Theme == "refract" && !_mgr.Config.Borderless)
                {
                    bool capChanged = CaptureRefractBackdrop(false);
                    if (capChanged || changed)
                        RenderLayered(changed);
                    else
                        PushFrameDib(Width, Height); // move layered window directly without re-compositing!
                }
                else if (_mgr.Config.AutoContrastText) SampleBackdropColor(false);
                if (changed && !(_mgr.Config.Theme == "refract" && !_mgr.Config.Borderless)) RenderLayered();
                return;
            }

            int hb = HitHeaderButton(e.Location);
            bool hg = _hover && !_mgr.Config.LockAll && GripRect.Contains(e.Location);
            // Always update _hoverCellIndex regardless of PointerEffect so HoverHistoryPopup always tracks the cursor!
            int hc = (hb >= 0 || hg) ? -1 : HitMetricCell(e.Location);
            if (hc != _hoverCellIndex)
            {
                _hoverCellIndex = hc;
                ScheduleHoverChart(hc);
                if (_mgr.Config.PointerEffect) _dirty = true;
            }
            bool pushedSpot = false;
            if (_mgr.Config.PointerEffect && Width > 0 && Height > 0)
            {
                _hover = true;
                var c = CardRect;
                float nx = c.Width > 0 ? Math.Max(0.02f, Math.Min(0.98f, (e.X - c.X) / c.Width)) : 0.5f;
                float ny = c.Height > 0 ? Math.Max(0.02f, Math.Min(0.98f, (e.Y - c.Y) / c.Height)) : 0.5f;
                if (_lensPresence < 0.04f) { _lightX = nx; _lightY = ny; _lightVx = 0f; _lightVy = 0f; }
                bool spotMoved = Math.Abs(nx - _spotX) > 0.001f || Math.Abs(ny - _spotY) > 0.001f;
                _spotX = nx; _spotY = ny;
                _targetLightX = nx;
                _targetLightY = ny;
                _mgr.KickAnimation();
                // Push immediate low-latency frame (capped ~120Hz) so the cursor spotlight stays locked to the pointer
                if (spotMoved && _colState == CollapseState.Expanded && !_dragging && !_resizing)
                {
                    var now = DateTime.UtcNow;
                    if ((now - _lastPointerRender).TotalMilliseconds >= 8.0)
                    {
                        _lastPointerRender = now;
                        if (_lensPresence < 0.35f) _lensPresence = 0.35f;
                        _overlayDirty = true;
                        RenderLayered(true);
                        pushedSpot = true;
                    }
                }
            }
            if (hb != _hoverBtn || hg != _hoverGrip)
            {
                _hoverBtn = hb;
                _hoverGrip = hg;
                _dirty = true;
                if (!pushedSpot) RenderLayered();
            }

            if (hb >= 0) Cursor = Cursors.Hand;
            else if (hg) Cursor = Cursors.SizeNWSE;
            else if (!_mgr.Config.LockAll) Cursor = Cursors.SizeAll;
            else Cursor = Cursors.Default;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            bool wasClick = (!_dragging && !_resizing && _clickCandidateCell >= 0 && e.Button == MouseButtons.Left);
            int clickCell = _clickCandidateCell;
            _clickCandidateCell = -1;

            if (_dragging || _resizing || _dragCandidate)
            {
                bool changed = _dragging || _resizing;
                _dragCandidate = false; _dragging = false; _resizing = false;
                _snapX = false; _snapY = false;
                Capture = false;
                if (changed)
                {
                    _expandedX = Left;
                    _expandedY = Top;
                    _mgr.Config.PanelX = Left;
                    _mgr.Config.PanelY = Top;
                    if (_mgr.Config.Theme == "refract" && !_mgr.Config.Borderless) CaptureRefractBackdrop(true);
                    else if (_mgr.Config.AutoContrastText) SampleBackdropColor(true);
                    RenderLayered();
                    _mgr.SaveConfig();
                }
                SyncWorkerParams();
            }

            if (wasClick && clickCell >= 0 && clickCell < _mgr.Config.Metrics.Count)
            {
                string m = _mgr.Config.Metrics[clickCell];
                if (m != "clock")
                    _mgr.OpenHistoryChart(m);
            }
            else if (_hover && _colState == CollapseState.Expanded && !_dragging && !_resizing)
            {
                int hc = HitMetricCell(PointToClient(Cursor.Position));
                _hoverCellIndex = hc;
                if (hc >= 0) ScheduleHoverChart(hc);
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.L) { _focusViaKeyboard = true; _mgr.Config.LockAll = !_mgr.Config.LockAll; _mgr.RefreshAllVisuals(false); e.Handled = true; return; }
            if (e.KeyCode == Keys.M) { _focusViaKeyboard = true; _mgr.CycleLayoutMode(); e.Handled = true; return; }
            if (e.KeyCode == Keys.C) { _focusViaKeyboard = true; _mgr.Config.CompactMode = !_mgr.Config.CompactMode; _mgr.RefreshAllVisuals(true); e.Handled = true; return; }
            if (e.KeyCode == Keys.S) { _mgr.OpenSettings(); e.Handled = true; return; }
            if (_mgr.Config.LockAll) return;

            int step = e.Shift ? 10 : 2;
            if (e.Control)
            {
                int nw = Width, nh = Height;
                if (e.KeyCode == Keys.Left) nw -= step * 2;
                else if (e.KeyCode == Keys.Right) nw += step * 2;
                else if (e.KeyCode == Keys.Up) nh -= step * 2;
                else if (e.KeyCode == Keys.Down) nh += step * 2;
                else return;
                _focusViaKeyboard = true;
                _mgr.Config.PanelWidth = Math.Max(212, Math.Min(1200, nw));
                _mgr.Config.PanelHeight = Math.Max(48, Math.Min(960, nh));
                RecalcLayoutSize(false);
                if (_mgr.Config.Theme == "refract") CaptureRefractBackdrop(true);
                RenderLayered(); _mgr.SaveConfig(); e.Handled = true;
            }
            else
            {
                int nx = Left, ny = Top;
                if (e.KeyCode == Keys.Left) nx -= step;
                else if (e.KeyCode == Keys.Right) nx += step;
                else if (e.KeyCode == Keys.Up) ny -= step;
                else if (e.KeyCode == Keys.Down) ny += step;
                else return;
                _focusViaKeyboard = true;
                Location = new Point(nx, ny);
                _expandedX = nx; _expandedY = ny;
                _colState = CollapseState.Expanded; _colProg = 0f;
                _mgr.Config.PanelX = nx; _mgr.Config.PanelY = ny;
                _overlayDirty = true;
                RenderLayered(); _mgr.SaveConfig(); e.Handled = true;
            }
        }

    }
}
