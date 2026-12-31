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
    // Application Manager, Tray & Shared 60fps Animation Loop
    // =========================================================================
    class DeskManager : ApplicationContext
    {
        public const string AppVersion = "3.2.0";
        private const string LatestReleaseApi = "https://api.github.com/repos/tstx-wwdz/DeskPulse/releases/latest";

        public AppConfig Config;
        private readonly TelemetryService _telem = new TelemetryService();
        private readonly AlertEngine _alerts = new AlertEngine();
        private readonly DeskPulsePanel _panel;
        private readonly HoverHistoryPopup _hoverPopup;
        private HistoryChartForm _historyForm;
        private string _pendingBalloonUrl;
        private readonly System.Windows.Forms.Timer _pollTimer;
        private readonly System.Windows.Forms.Timer _frameTimer;
        private readonly System.Windows.Forms.Timer _contrastTimer;
        private bool _animActive;
        private int _staticFrames;
        private readonly System.Windows.Forms.Timer _previewTimer;
        private readonly System.Windows.Forms.Timer _saveTimer;
        private bool _savePending;
        private readonly NotifyIcon _tray;
        private readonly Icon _trayIcon;
        private string _cfgPath;
        private readonly string _fallbackCfgPath;
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();
        private SettingsForm _settingsForm;
        private DateTime _lastAnimTick = DateTime.UtcNow;
        private string _lastMenuTheme = "";
        private string _lastConsoleTheme = "";
        private EventWaitHandle _wakeEvent;
        private volatile bool _exiting;
        private static readonly Font MenuFont = new Font("Microsoft YaHei UI", 12.5f, FontStyle.Regular, GraphicsUnit.Pixel);
        private static readonly Font MenuBoldFont = new Font("Microsoft YaHei UI", 12.5f, FontStyle.Bold, GraphicsUnit.Pixel);

        private const string RunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        private const string AppName = "DeskPulseWidget";
        internal const string WakeEventName = "DeskPulse_Wake_Event";

        public DeskManager()
        {
            _cfgPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "layout.json");
            _fallbackCfgPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskPulse", "layout.json");
            LoadConfig();

            _lastMenuTheme = Config.Theme;
            _lastConsoleTheme = Config.Theme;
            _trayIcon = CreateTrayIcon();
            _tray = new NotifyIcon
            {
                Icon = _trayIcon,
                Text = "DeskPulse 桌面监控面板",
                Visible = true,
                ContextMenuStrip = BuildContextMenu()
            };
            _tray.DoubleClick += (s, e) => BringToFrontSafe();
            _tray.BalloonTipClicked += (s, e) =>
            {
                string url = _pendingBalloonUrl;
                _pendingBalloonUrl = null;
                if (!string.IsNullOrEmpty(url))
                {
                    try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
                }
            };

            _telem.SetFpsEnabled(Config.Metrics.Contains("fps"));
            _telem.Poll();
            Thread.Sleep(150);
            _telem.Poll();
            _panel = new DeskPulsePanel(this, _telem.Snapshot());
            _hoverPopup = new HoverHistoryPopup(this, _telem);
            _panel.Show();

            // Feature 16: Silent daily update check on startup
            if (Config.AutoCheckUpdate) CheckForUpdates(false);

            // Listen for second-instance wake signal so double-clicking exe again focuses existing panel
            try
            {
                bool createdNew;
                _wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeEventName, out createdNew);
                Task.Run(() =>
                {
                    while (!_exiting)
                    {
                        try
                        {
                            if (_wakeEvent.WaitOne(500) && !_exiting && _panel.IsHandleCreated)
                                _panel.BeginInvoke(new Action(BringToFrontSafe));
                        }
                        catch { break; }
                    }
                });
            }
            catch { }

            _pollTimer = new System.Windows.Forms.Timer { Interval = Config.RefreshMs };
            _pollTimer.Tick += (s, e) =>
            {
                _telem.Poll();
                var snap = _telem.Snapshot();
                _panel.ApplySnap(snap);
                _panel.RefreshHoverChartIfVisible();
                bool anyFlash;
                var msgs = _alerts.Evaluate(snap, Config, out anyFlash);
                if (anyFlash) _panel.TriggerAlertFlash();
                if (msgs.Count > 0)
                    NotifyBalloon("DeskPulse 阈值告警", string.Join("；", msgs.ToArray()), ToolTipIcon.Warning, null);
                if (!_panel.IsCollapsed) KickAnimation();
            };
            _pollTimer.Start();

            // Fast backdrop polarity poller for Borderless / non-refract themes when AutoContrastText is enabled
            _contrastTimer = new System.Windows.Forms.Timer { Interval = 200 };
            _contrastTimer.Tick += (s, e) => _panel.PollBackdropFast();
            SyncContrastTimer();

            // Unified frame scheduler: drives animations (hover/glow/collapse/alert/metrics) and falls back
            // to UI-thread refract capture only when the DwmFlush vsync worker isn't running.
            _frameTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _frameTimer.Tick += (s, e) =>
            {
                if (!_panel.Visible) { _frameTimer.Stop(); return; }
                bool isRefract = (Config.Theme == "refract" && !Config.Borderless);
                bool workerLive = isRefract && _panel.IsVsyncWorkerRunning;
                bool needOverlay = false;
                bool bgChanged = false;
                if (isRefract && !workerLive && !_panel.IsInteracting)
                    bgChanged = _panel.CaptureRefractLiveFrame(out needOverlay);

                bool animDirty = false;
                if (_animActive)
                {
                    var now = DateTime.UtcNow;
                    float dt = (float)Math.Max(0.008, Math.Min(0.06, (now - _lastAnimTick).TotalSeconds));
                    _lastAnimTick = now;
                    _animActive = _panel.StepAnimation(dt, false, out animDirty);
                }

                bool panelDirty = _panel.ConsumeDirty();
                if (bgChanged || animDirty || panelDirty)
                {
                    _panel.RenderLayered(needOverlay || animDirty || panelDirty);
                    _staticFrames = 0;
                    if (_frameTimer.Interval != 16) _frameTimer.Interval = 16;
                }
                else if (isRefract && !workerLive && !_animActive)
                {
                    _staticFrames++;
                    int targetInt = _staticFrames >= 35 ? 32 : (_staticFrames >= 15 ? 24 : 16);
                    if (_frameTimer.Interval != targetInt) _frameTimer.Interval = targetInt;
                }

                if (!_animActive && (!isRefract || workerLive || _panel.IsCollapsed))
                    _frameTimer.Stop();
            };
            if (Config.Theme == "refract" && !Config.Borderless) _frameTimer.Start();

            // Coalesced ~60 FPS slider preview timer (avoids CopyFromScreen + disk I/O + full console repaint per drag tick!)
            _previewTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _previewTimer.Tick += (s, e) =>
            {
                _previewTimer.Stop();
                _panel.RenderLivePreview(false);
            };

            // Debounced JSON save timer for continuous slider drags
            _saveTimer = new System.Windows.Forms.Timer { Interval = 220 };
            _saveTimer.Tick += (s, e) =>
            {
                _saveTimer.Stop();
                if (_savePending) { _savePending = false; SaveConfig(); }
            };

            // Run edge-collapse check AFTER all timers (_frameTimer, _saveTimer) are initialized!
            _panel.SyncCollapseAfterPosChange();
        }

        public void PreviewVisualFast()
        {
            _savePending = true;
            if (!_previewTimer.Enabled) _previewTimer.Start();
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        public void CommitVisualSave(bool recaptureRefract)
        {
            _previewTimer.Stop();
            _panel.RenderLivePreview(recaptureRefract);
            _saveTimer.Stop();
            _savePending = false;
            SaveConfig();
        }

        public void FlushPendingSave()
        {
            if (_savePending)
            {
                _saveTimer.Stop();
                _savePending = false;
                SaveConfig();
            }
        }

        public void KickAnimation()
        {
            _animActive = true;
            _staticFrames = 0;
            _lastAnimTick = DateTime.UtcNow;
            if (_frameTimer == null) return;
            if (_frameTimer.Interval != 16) _frameTimer.Interval = 16;
            if (!_frameTimer.Enabled)
                _frameTimer.Start();
        }

        public void ApplyRefreshInterval()
        {
            _pollTimer.Interval = Math.Max(500, Math.Min(5000, Config.RefreshMs));
            SaveConfig();
        }

        public void NotifyBalloon(string title, string text, ToolTipIcon icon, string clickUrl)
        {
            _pendingBalloonUrl = clickUrl;
            try
            {
                if (_tray != null && _tray.Visible)
                    _tray.ShowBalloonTip(5000, title, text, icon);
            }
            catch { }
        }

        public void SendTestAlert()
        {
            _panel.TriggerAlertFlash();
            NotifyBalloon("DeskPulse 测试告警", "如果你能看到这条通知且面板边框红闪，说明告警通道工作正常。", ToolTipIcon.Info, null);
        }

        public void SyncHotKeys()
        {
            if (_panel != null && !_panel.IsDisposed) _panel.SyncHotKeys();
        }

        public void RefreshCollapseState()
        {
            if (_panel == null || _panel.IsDisposed) return;
            if (!Config.EdgeCollapse || Config.ClickThrough || Config.LockAll || Config.Borderless)
                _panel.ForceExpand();
            else
                _panel.SyncCollapseAfterPosChange();
            SaveConfig();
        }

        public void TogglePanelVisibility()
        {
            if (_panel == null || _panel.IsDisposed) return;
            if (_panel.Visible)
            {
                HideHoverChart(true);
                _panel.Hide();
                _panel.SyncWorkerParams();
                _frameTimer.Stop();
                SyncContrastTimer();
            }
            else
            {
                BringToFrontSafe();
                _panel.SyncWorkerParams();
                if (Config.Theme == "refract" && !Config.Borderless && !_frameTimer.Enabled)
                    _frameTimer.Start();
                SyncContrastTimer();
            }
        }

        public void ToggleClickThroughHotkey()
        {
            Config.ClickThrough = !Config.ClickThrough;
            if (Config.ClickThrough) _panel.ForceExpand();
            RefreshAllVisuals(false);
            NotifyBalloon("DeskPulse", Config.ClickThrough ? "已开启鼠标穿透（Ctrl+Alt+T 或托盘恢复）" : "已关闭鼠标穿透", ToolTipIcon.Info, null);
        }

        public void CopyPanelImage()
        {
            try
            {
                using (var bmp = _panel.CapturePanelBitmap())
                {
                    if (bmp == null) return;
                    Clipboard.SetImage(bmp);
                    NotifyBalloon("DeskPulse 截图", "面板图片已复制到剪贴板。", ToolTipIcon.Info, null);
                }
            }
            catch
            {
                NotifyBalloon("DeskPulse 截图失败", "无法写入剪贴板，请重试。", ToolTipIcon.Warning, null);
            }
        }

        public void SavePanelPng()
        {
            try
            {
                using (var bmp = _panel.CapturePanelBitmap())
                {
                    if (bmp == null) return;
                    using (var dlg = new SaveFileDialog())
                    {
                        dlg.Title = "保存 DeskPulse 面板截图（保留透明通道）";
                        dlg.Filter = "PNG 图片 (*.png)|*.png";
                        dlg.DefaultExt = "png";
                        dlg.FileName = "DeskPulse_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png";
                        if (dlg.ShowDialog() == DialogResult.OK)
                        {
                            bmp.Save(dlg.FileName, ImageFormat.Png);
                            NotifyBalloon("DeskPulse 截图已保存", Path.GetFileName(dlg.FileName), ToolTipIcon.Info, null);
                        }
                    }
                }
            }
            catch
            {
                NotifyBalloon("DeskPulse 保存失败", "无法写入 PNG 文件，请检查路径权限。", ToolTipIcon.Warning, null);
            }
        }

        public bool IsHoverChartVisible { get { return _hoverPopup != null && !_hoverPopup.IsDisposed && _hoverPopup.IsPopupVisible; } }

        public bool ShowHoverChart(string metric, Rectangle cellScreen, Rectangle panelScreen, string layoutMode, ThemeTokens th, TelemetrySnapshot snap)
        {
            if (_hoverPopup == null || _hoverPopup.IsDisposed || !Config.HoverChartEnabled) return false;
            if (_settingsForm != null && !_settingsForm.IsDisposed && _settingsForm.Visible)
            {
                var targetBounds = _hoverPopup.PredictBounds(cellScreen, panelScreen, layoutMode);
                if (_settingsForm.Bounds.IntersectsWith(targetBounds)) return false;
            }
            _hoverPopup.ShowOrMove(metric, cellScreen, panelScreen, layoutMode, th, snap);
            return true;
        }

        public void RefreshHoverChart(ThemeTokens th, TelemetrySnapshot snap)
        {
            if (_hoverPopup == null || _hoverPopup.IsDisposed || !_hoverPopup.IsPopupVisible) return;
            _hoverPopup.RefreshData(th, snap);
        }

        public void HideHoverChart(bool immediate)
        {
            if (_hoverPopup == null || _hoverPopup.IsDisposed) return;
            if (immediate) _hoverPopup.HideImmediate();
            else _hoverPopup.RequestFadeOut();
        }

        public void OpenHistoryChart(string metric)
        {
            HideHoverChart(true);
            if (string.IsNullOrEmpty(metric) || metric == "clock") return;
            if (_historyForm == null || _historyForm.IsDisposed)
            {
                _historyForm = new HistoryChartForm(this, _telem, metric);
                _historyForm.Show();
            }
            else
            {
                _historyForm.SetMetric(metric);
                if (_historyForm.WindowState == FormWindowState.Minimized)
                    _historyForm.WindowState = FormWindowState.Normal;
                _historyForm.BringToFront();
                _historyForm.Activate();
            }
        }

        public void CheckForUpdates(bool manual)
        {
            string today = DateTime.Now.ToString("yyyy-MM-dd");
            if (!manual && Config.LastUpdateCheck == today) return;
            Config.LastUpdateCheck = today;
            SaveConfig();

            Task.Run(() =>
            {
                try
                {
                    // Enable TLS 1.2 (3072) without requiring .NET 4.5 enum at compile time
                    ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                    var req = (HttpWebRequest)WebRequest.Create(LatestReleaseApi);
                    req.UserAgent = "DeskPulse/" + AppVersion;
                    req.Accept = "application/vnd.github+json";
                    req.Timeout = 5000;
                    req.ReadWriteTimeout = 5000;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream(), System.Text.Encoding.UTF8))
                    {
                        string body = sr.ReadToEnd();
                        var json = new JavaScriptSerializer();
                        var dict = json.Deserialize<Dictionary<string, object>>(body);
                        if (dict == null || !dict.ContainsKey("tag_name")) return;
                        string tag = Convert.ToString(dict["tag_name"]).Trim();
                        string url = dict.ContainsKey("html_url") ? Convert.ToString(dict["html_url"]) : "https://github.com/tstx-wwdz/DeskPulse/releases";
                        string verStr = tag.TrimStart('v', 'V');
                        Version latest, cur;
                        if (!Version.TryParse(verStr, out latest) || !Version.TryParse(AppVersion, out cur)) return;

                        if (latest > cur && (manual || Config.SkipVersion != tag))
                        {
                            _panel.BeginInvoke(new Action(() =>
                            {
                                NotifyBalloon("发现 DeskPulse 新版本 " + tag, "当前 v" + AppVersion + "，点击此通知前往 GitHub Release 下载。", ToolTipIcon.Info, url);
                            }));
                        }
                        else if (manual)
                        {
                            _panel.BeginInvoke(new Action(() =>
                            {
                                NotifyBalloon("DeskPulse 已是最新版本", "当前版本 v" + AppVersion + "（最新 " + tag + "）。", ToolTipIcon.Info, null);
                            }));
                        }
                    }
                }
                catch
                {
                    if (manual && _panel.IsHandleCreated)
                    {
                        _panel.BeginInvoke(new Action(() =>
                        {
                            NotifyBalloon("检查更新失败", "暂时无法连接 GitHub，请稍后再试。", ToolTipIcon.Warning, null);
                        }));
                    }
                }
            });
        }

        private void BringToFrontSafe()
        {
            if (_panel == null || _panel.IsDisposed) return;
            _panel.ForceExpand();
            _panel.Show();
            _panel.BringToFront();
            _panel.RenderLayered();
        }

        private static Icon CreateTrayIcon()
        {
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (var bg = new SolidBrush(Color.FromArgb(11, 21, 36)))
                using (var pen = new Pen(Color.FromArgb(56, 189, 248), 2f))
                { g.FillEllipse(bg, 2, 2, 28, 28); g.DrawEllipse(pen, 2, 2, 28, 28); }
                using (var pp = new Pen(Color.FromArgb(125, 211, 252), 2.2f))
                {
                    pp.LineJoin = LineJoin.Round; pp.StartCap = LineCap.Round; pp.EndCap = LineCap.Round;
                    g.DrawLines(pp, new[] { new PointF(6, 17), new PointF(11, 17), new PointF(14, 9), new PointF(18, 23), new PointF(21, 17), new PointF(26, 17) });
                }
                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (var temp = Icon.FromHandle(hIcon))
                        return (Icon)temp.Clone(); // owns managed copy; safe to destroy native handle!
                }
                finally { Native.DestroyIcon(hIcon); }
            }
        }

        private void LoadConfig()
        {
            string readPath = _cfgPath;
            if (!File.Exists(readPath) && File.Exists(_fallbackCfgPath))
                readPath = _cfgPath = _fallbackCfgPath;

            if (File.Exists(readPath))
            {
                try
                {
                    string raw = File.ReadAllText(readPath);
                    var loaded = _json.Deserialize<AppConfig>(raw);
                    if (loaded != null)
                    {
                        Config = loaded;
                        Config.Normalize();
                        return;
                    }
                }
                catch { }

                // Back up corrupt config file so user settings are never silently overwritten
                try
                {
                    string bak = readPath + ".bak";
                    File.Copy(readPath, bak, true);
                }
                catch { }
            }
            Config = new AppConfig();
            Config.Normalize();
            SaveConfig();
        }

        private bool TryWriteConfigAtomic(string path, string content)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, content, System.Text.Encoding.UTF8);
            if (File.Exists(path))
                File.Replace(tmp, path, null, true);
            else
                File.Move(tmp, path);
            return true;
        }

        public void SaveConfig()
        {
            string data;
            try { data = _json.Serialize(Config); }
            catch { return; }

            try
            {
                TryWriteConfigAtomic(_cfgPath, data);
                return;
            }
            catch { }

            // Fallback to %AppData%\DeskPulse\layout.json if app directory is read-only (e.g., Program Files)
            if (!string.Equals(_cfgPath, _fallbackCfgPath, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    TryWriteConfigAtomic(_fallbackCfgPath, data);
                    _cfgPath = _fallbackCfgPath;
                }
                catch { }
            }
        }

        public void AddMetric(string metric)
        {
            if (!Config.Metrics.Contains(metric))
            {
                Config.Metrics.Add(metric);
                RefreshAllVisuals(true);
            }
        }

        public void ToggleMetric(string metric)
        {
            if (Config.Metrics.Contains(metric))
            {
                if (Config.Metrics.Count > 1) Config.Metrics.Remove(metric);
            }
            else
            {
                Config.Metrics.Add(metric);
            }
            RefreshAllVisuals(true);
            if (_settingsForm != null && !_settingsForm.IsDisposed)
                _settingsForm.RefreshMetrics();
        }

        public void ResetDefaultMetrics()
        {
            Config.Metrics = new List<string> { "cpu", "ram", "gpu_temp", "net" };
            RefreshAllVisuals(true);
        }

        public void SetLayoutMode(string mode)
        {
            if (mode != "vertical" && mode != "grid" && mode != "horizontal") return;
            if (Config.LayoutMode == mode) return;
            Config.LayoutMode = mode;
            Config.PanelWidth = 0;
            Config.PanelHeight = 0;
            RefreshAllVisuals(true);
        }

        public void CycleLayoutMode()
        {
            if (Config.LayoutMode == "vertical") SetLayoutMode("grid");
            else if (Config.LayoutMode == "grid") SetLayoutMode("horizontal");
            else SetLayoutMode("vertical");
        }

        public void DockTo(string corner)
        {
            var wa = Screen.FromPoint(_panel.Location).WorkingArea;
            int pad = 16;
            if (corner == "top-right") { Config.PanelX = wa.Right - _panel.Width - pad; Config.PanelY = wa.Top + pad; }
            else if (corner == "bottom-right") { Config.PanelX = wa.Right - _panel.Width - pad; Config.PanelY = wa.Bottom - _panel.Height - pad; }
            else if (corner == "top-left") { Config.PanelX = wa.Left + pad; Config.PanelY = wa.Top + pad; }
            else if (corner == "top-center") { Config.PanelX = wa.Left + (wa.Width - _panel.Width) / 2; Config.PanelY = wa.Top + pad; }
            _panel.Location = new Point(Config.PanelX, Config.PanelY);
            _panel.SyncCollapseAfterPosChange();
            _panel.RenderLayered();
            SaveConfig();
        }

        public void RefreshAllVisuals(bool relayout)
        {
            RefreshAllVisuals(relayout, false);
        }

        public void RefreshAllVisuals(bool relayout, bool resampleBackdrop)
        {
            _telem.SetFpsEnabled(Config.Metrics.Contains("fps"));
            _staticFrames = 0;
            if (_frameTimer.Interval != 16) _frameTimer.Interval = 16;
            if (Config.Theme == "refract" && !Config.Borderless) { if (!_frameTimer.Enabled) _frameTimer.Start(); }
            else if (!_animActive) { if (_frameTimer.Enabled) _frameTimer.Stop(); }
            _panel.ApplyVisualSettings(relayout, resampleBackdrop);
            SyncContrastTimer();
            if (_settingsForm != null && !_settingsForm.IsDisposed && _lastConsoleTheme != Config.Theme)
            {
                _lastConsoleTheme = Config.Theme;
                _settingsForm.SyncTheme();
            }
            if (_historyForm != null && !_historyForm.IsDisposed)
                _historyForm.SyncTheme();
            if (Config.ClickThrough || Config.LockAll || Config.Borderless || !Config.EdgeCollapse)
                _panel.ForceExpand();
            _saveTimer.Stop();
            _savePending = false;
            SaveConfig();

            // Defer menu rebuild safely outside the current Click event, and only when Theme actually changed
            if (_panel.IsHandleCreated && _lastMenuTheme != Config.Theme)
            {
                _lastMenuTheme = Config.Theme;
                _lastConsoleTheme = Config.Theme;
                _panel.BeginInvoke(new Action(() =>
                {
                    var oldTray = _tray.ContextMenuStrip;
                    var newTray = BuildContextMenu();
                    _tray.ContextMenuStrip = newTray;
                    DisposeMenuSafe(oldTray);

                    var oldPanelMenu = _panel.ContextMenuStrip;
                    var newPanelMenu = BuildContextMenu();
                    _panel.RefreshContextMenu(newPanelMenu);
                    if (oldPanelMenu != null && oldPanelMenu != oldTray && oldPanelMenu != newPanelMenu)
                        DisposeMenuSafe(oldPanelMenu);
                }));
            }
        }

        private static void DisposeMenuSafe(ContextMenuStrip menu)
        {
            if (menu == null || menu.IsDisposed) return;
            if (!menu.Visible) menu.Dispose();
            else menu.Closed += (s, e) => { try { menu.Dispose(); } catch { } };
        }

        private void SyncContrastTimer()
        {
            if (_contrastTimer == null) return;
            bool need = Config.AutoContrastText && !(Config.Theme == "refract" && !Config.Borderless) && _panel != null && _panel.Visible;
            if (need && !_contrastTimer.Enabled) _contrastTimer.Start();
            else if (!need && _contrastTimer.Enabled) _contrastTimer.Stop();
        }

        private void ShutdownClean()
        {
            _exiting = true;
            SaveConfig();
            _telem.Stop();
            _pollTimer.Stop();
            _frameTimer.Stop();
            _contrastTimer.Stop();
            _previewTimer.Stop();
            _saveTimer.Stop();
            if (_wakeEvent != null) { try { _wakeEvent.Set(); _wakeEvent.Dispose(); } catch { } _wakeEvent = null; }
            var trayMenu = _tray.ContextMenuStrip;
            _tray.Visible = false;
            _tray.Dispose();
            if (trayMenu != null && !trayMenu.IsDisposed) trayMenu.Dispose();
            if (_trayIcon != null) _trayIcon.Dispose();
            if (_hoverPopup != null && !_hoverPopup.IsDisposed) { _hoverPopup.HideImmediate(); _hoverPopup.Dispose(); }
            if (_historyForm != null && !_historyForm.IsDisposed) _historyForm.Close();
            if (_settingsForm != null && !_settingsForm.IsDisposed) _settingsForm.Close();
            _panel.UnregisterHotKeys();
            _panel.StopVsyncWorker();
            _panel.Close();
            ExitThread();
        }

        public void RestartAsAdmin()
        {
            try
            {
                SaveConfig(); // flush config BEFORE launching elevated replacement
                var psi = new ProcessStartInfo(Application.ExecutablePath, "--wait")
                {
                    UseShellExecute = true,
                    Verb = "runas"
                };
                Process.Start(psi);
                ShutdownClean();
            }
            catch { }
        }

        public void OpenSettings()
        {
            HideHoverChart(true);
            if (_settingsForm != null && !_settingsForm.IsDisposed)
            {
                _settingsForm.SyncTheme();
                _settingsForm.RefreshMetrics();
                _settingsForm.Activate();
                return;
            }
            _settingsForm = new SettingsForm(this);
            _settingsForm.Show();
        }

        public bool IsAutoStart()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey, false))
                {
                    if (k == null) return false;
                    string val = k.GetValue(AppName) as string;
                    if (string.IsNullOrWhiteSpace(val)) return false;
                    string regPath = val.Trim().Trim('"');
                    return string.Equals(regPath, Application.ExecutablePath, StringComparison.OrdinalIgnoreCase);
                }
            }
            catch { return false; }
        }

        public void SetAutoStart(bool enable)
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
            {
                if (k == null) return;
                if (!enable) k.DeleteValue(AppName, false);
                else k.SetValue(AppName, "\"" + Application.ExecutablePath + "\"");
            }
        }

        public ContextMenuStrip BuildContextMenu()
        {
            var t = ThemePalette.Get(Config.Theme);
            var menu = new ContextMenuStrip
            {
                Renderer = new DarkMenuRenderer(t),
                Font = MenuFont,
                ShowImageMargin = true,
                Padding = new Padding(2, 4, 2, 4)
            };

            var settingsItem = new ToolStripMenuItem("控制台与设置...") { Font = MenuBoldFont };
            settingsItem.Click += (s, e) => OpenSettings();
            menu.Items.Add(settingsItem);

            // Metric checkboxes directly in menu
            var metricMenu = new ToolStripMenuItem("显示指标");
            metricMenu.DropDown.Renderer = new DarkMenuRenderer(t);
            var metricItems = new List<ToolStripMenuItem>();
            foreach (var m in MetricCatalog.All)
            {
                string key = m.Item1;
                var mi = new ToolStripMenuItem(m.Item2, null, (s, e) => ToggleMetric(key)) { Tag = key };
                metricItems.Add(mi);
                metricMenu.DropDownItems.Add(mi);
            }
            menu.Items.Add(metricMenu);

            // Layout mode submenu
            var layoutMenu = new ToolStripMenuItem("布局模式");
            layoutMenu.DropDown.Renderer = new DarkMenuRenderer(t);
            var layoutItems = new List<ToolStripMenuItem>();
            foreach (var l in new[] { Tuple.Create("vertical", "垂直面板"), Tuple.Create("grid", "双列网格"), Tuple.Create("horizontal", "横向状态栏") })
            {
                string lid = l.Item1;
                var li = new ToolStripMenuItem(l.Item2, null, (s, e) => SetLayoutMode(lid)) { Tag = lid };
                layoutItems.Add(li);
                layoutMenu.DropDownItems.Add(li);
            }
            menu.Items.Add(layoutMenu);

            menu.Items.Add(new ToolStripSeparator());

            var themeMenu = new ToolStripMenuItem("主题配色");
            themeMenu.DropDown.Renderer = new DarkMenuRenderer(t);
            var themeItems = new List<ToolStripMenuItem>();
            foreach (var tid in ThemePalette.Order)
            {
                string cap = tid;
                var ti = new ToolStripMenuItem(ThemePalette.Get(tid).Name, null, (s, e) => { Config.Theme = cap; RefreshAllVisuals(false); }) { Tag = tid };
                themeItems.Add(ti);
                themeMenu.DropDownItems.Add(ti);
            }
            menu.Items.Add(themeMenu);

            var opMenu = new ToolStripMenuItem("背景透明度");
            opMenu.DropDown.Renderer = new DarkMenuRenderer(t);
            var opItems = new List<ToolStripMenuItem>();
            foreach (var op in new[] { 0.94, 0.82, 0.68, 0.52, 0.34 })
            {
                double v = op;
                var oi = new ToolStripMenuItem(Math.Round(v * 100) + "%", null, (s, e) => { Config.Opacity = v; RefreshAllVisuals(false); }) { Tag = v };
                opItems.Add(oi);
                opMenu.DropDownItems.Add(oi);
            }
            menu.Items.Add(opMenu);

            var compactItem = new ToolStripMenuItem("紧凑行高模式");
            compactItem.Click += (s, e) => { Config.CompactMode = !Config.CompactMode; Config.PanelHeight = 0; RefreshAllVisuals(true); };
            var borderlessItem = new ToolStripMenuItem("无框纯文字悬浮");
            borderlessItem.Click += (s, e) => { Config.Borderless = !Config.Borderless; RefreshAllVisuals(false, true); };
            var autoContrastItem = new ToolStripMenuItem("文字随底色自适应对比");
            autoContrastItem.Click += (s, e) => { Config.AutoContrastText = !Config.AutoContrastText; RefreshAllVisuals(false, true); };
            var pointerFxItem = new ToolStripMenuItem("指针同步动态光影");
            pointerFxItem.Click += (s, e) => { Config.PointerEffect = !Config.PointerEffect; RefreshAllVisuals(false); };
            var collapseItem = new ToolStripMenuItem("贴边自动收起");
            collapseItem.Click += (s, e) => { Config.EdgeCollapse = !Config.EdgeCollapse; RefreshCollapseState(); };
            var clickThruItem = new ToolStripMenuItem("鼠标穿透模式");
            clickThruItem.Click += (s, e) => { Config.ClickThrough = !Config.ClickThrough; RefreshAllVisuals(false); };
            var topItem = new ToolStripMenuItem("置顶显示");
            topItem.Click += (s, e) => { Config.TopMost = !Config.TopMost; RefreshAllVisuals(false); };
            var lockItem = new ToolStripMenuItem("锁定面板位置");
            lockItem.Click += (s, e) => { Config.LockAll = !Config.LockAll; RefreshAllVisuals(false); };
            var autoItem = new ToolStripMenuItem("开机自动启动");
            autoItem.Click += (s, e) => SetAutoStart(!IsAutoStart());

            menu.Opening += (s, e) =>
            {
                HideHoverChart(true);
                foreach (var mi in metricItems) mi.Checked = Config.Metrics.Contains((string)mi.Tag);
                foreach (var li in layoutItems) li.Checked = Config.LayoutMode == (string)li.Tag;
                foreach (var ti in themeItems) ti.Checked = Config.Theme == (string)ti.Tag;
                foreach (var oi in opItems) oi.Checked = Math.Abs(Config.Opacity - (double)oi.Tag) < 0.06;
                compactItem.Checked = Config.CompactMode;
                borderlessItem.Checked = Config.Borderless;
                autoContrastItem.Checked = Config.AutoContrastText;
                pointerFxItem.Checked = Config.PointerEffect;
                collapseItem.Checked = Config.EdgeCollapse;
                clickThruItem.Checked = Config.ClickThrough;
                topItem.Checked = Config.TopMost;
                lockItem.Checked = Config.LockAll;
                autoItem.Checked = IsAutoStart();
            };

            menu.Items.Add(compactItem);
            menu.Items.Add(borderlessItem);
            menu.Items.Add(autoContrastItem);
            menu.Items.Add(pointerFxItem);
            menu.Items.Add(collapseItem);
            menu.Items.Add(clickThruItem);
            menu.Items.Add(topItem);
            menu.Items.Add(lockItem);
            menu.Items.Add(autoItem);

            menu.Items.Add(new ToolStripSeparator());
            var histMenu = new ToolStripMenuItem("查看历史曲线");
            histMenu.DropDown.Renderer = new DarkMenuRenderer(t);
            foreach (var m in MetricCatalog.All)
            {
                if (m.Item1 == "clock") continue;
                string mKey = m.Item1;
                histMenu.DropDownItems.Add(m.Item2, null, (s, e) => OpenHistoryChart(mKey));
            }
            menu.Items.Add(histMenu);

            var copyImgItem = new ToolStripMenuItem("复制面板图片", null, (s, e) => CopyPanelImage());
            var savePngItem = new ToolStripMenuItem("保存为 PNG（含透明通道）...", null, (s, e) => SavePanelPng());
            menu.Items.Add(copyImgItem);
            menu.Items.Add(savePngItem);

            var dockMenu = new ToolStripMenuItem("快捷停靠位置");
            dockMenu.DropDown.Renderer = new DarkMenuRenderer(t);
            dockMenu.DropDownItems.Add("右上角", null, (s, e) => DockTo("top-right"));
            dockMenu.DropDownItems.Add("右下角", null, (s, e) => DockTo("bottom-right"));
            dockMenu.DropDownItems.Add("左上角", null, (s, e) => DockTo("top-left"));
            dockMenu.DropDownItems.Add("顶部居中", null, (s, e) => DockTo("top-center"));
            menu.Items.Add(dockMenu);

            menu.Items.Add(new ToolStripMenuItem("检查更新...", null, (s, e) => CheckForUpdates(true)));

            if (!Native.IsAdmin())
            {
                var elevItem = new ToolStripMenuItem("以管理员重启（启用 FPS）", null, (s, e) => RestartAsAdmin());
                menu.Items.Add(elevItem);
            }

            var exitItem = new ToolStripMenuItem("退出 DeskPulse", null, (s, e) => ShutdownClean()) { Tag = "danger" };
            menu.Items.Add(exitItem);

            return menu;
        }
    }

}
