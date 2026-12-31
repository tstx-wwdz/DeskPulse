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
    class TelemetryService
    {
        public readonly TelemetrySnapshot Data = new TelemetrySnapshot();
        private readonly object _lock = new object();
        private readonly Stopwatch _mono = Stopwatch.StartNew();
        private const int LongHistCap = 3600; // 1h at 1s or ~1.2h at default 1.2s
        private readonly Dictionary<string, HistoryRing> _longHist = new Dictionary<string, HistoryRing>();
        private long _prevIdle, _prevKernel, _prevUser;
        private bool _hasCpuPrev;
        private long _prevBytesRecv, _prevBytesSent;
        private DateTime _prevNetTime = DateTime.UtcNow;
        private bool _hasNetPrev;
        private volatile bool _nvBusy;
        private int _tick;

        // Real per-app FPS streaming via installed PresentMon_x64.exe (requires Admin ETW rights)
        private const string PresentMonPath = @"C:\Program Files\NVIDIA Corporation\FrameViewSDK\bin\PresentMon_x64.exe";
        private readonly object _fpsLock = new object();
        private readonly Dictionary<uint, List<Tuple<DateTime, float>>> _frameSamples = new Dictionary<uint, List<Tuple<DateTime, float>>>();
        private readonly Dictionary<uint, string> _pidNames = new Dictionary<uint, string>();
        private Process _pmProc;
        private bool _fpsEnabled;
        private bool _fpsToolFound;
        private bool _fpsIsAdmin;
        private int _displayHz = 60;
        private int _selfPid;

        public TelemetryService()
        {
            _fpsToolFound = File.Exists(PresentMonPath);
            _fpsIsAdmin = Native.IsAdmin();
            _displayHz = Native.GetDisplayRefreshHz();
            _selfPid = Process.GetCurrentProcess().Id;
            Data.DisplayRefreshHz = _displayHz;
            Data.FpsToolFound = _fpsToolFound;
            Data.FpsNeedsAdmin = !_fpsIsAdmin;
        }

        public void SetFpsEnabled(bool enabled)
        {
            _fpsEnabled = enabled;
            if (enabled && _fpsToolFound && _fpsIsAdmin)
                StartPresentMon();
            else if (!enabled)
                StopPresentMon();
        }

        public void Stop()
        {
            StopPresentMon();
        }

        private void StartPresentMon()
        {
            lock (_fpsLock)
            {
                if (_pmProc != null && !_pmProc.HasExited) return;
                try
                {
                    var psi = new ProcessStartInfo(PresentMonPath,
                        "--output_stdout --no_console_stats --v1_metrics --stop_existing_session --session_name DeskPulseFPS")
                    {
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
                    // Drain stderr continuously so the pipe buffer never fills and deadlocks PresentMon
                    p.ErrorDataReceived += (s, e) => { };
                    p.Start();
                    p.BeginErrorReadLine();
                    _pmProc = p;
                    Task.Run(() => ReadPresentMonStream(p));
                }
                catch { _pmProc = null; }
            }
        }

        private void StopPresentMon()
        {
            lock (_fpsLock)
            {
                if (_pmProc != null)
                {
                    try { if (!_pmProc.HasExited) _pmProc.Kill(); } catch { }
                    try { _pmProc.Dispose(); } catch { }
                    _pmProc = null;
                }
                _frameSamples.Clear();
                _pidNames.Clear();
            }
        }

        private void ReadPresentMonStream(Process p)
        {
            try
            {
                int colApp = -1, colPid = -1, colMs = -1;
                string header = p.StandardOutput.ReadLine();
                if (string.IsNullOrWhiteSpace(header)) return;
                var hcols = header.Split(',');
                for (int i = 0; i < hcols.Length; i++)
                {
                    string h = hcols[i].Trim().ToLowerInvariant();
                    if (h == "application") colApp = i;
                    else if (h == "processid") colPid = i;
                    else if (h == "msbetweenpresents" || h == "frametime" || h == "msbetweendisplaychange")
                    {
                        if (colMs < 0 || h == "msbetweenpresents") colMs = i;
                    }
                }
                if (colApp < 0 || colPid < 0 || colMs < 0) return;

                string line;
                while ((line = p.StandardOutput.ReadLine()) != null)
                {
                    if (!_fpsEnabled || p.HasExited) break;
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    var parts = line.Split(',');
                    int maxCol = Math.Max(colApp, Math.Max(colPid, colMs));
                    if (parts.Length <= maxCol) continue;

                    uint pid;
                    if (!uint.TryParse(parts[colPid].Trim(), out pid) || pid == 0 || pid == (uint)_selfPid) continue;
                    float ms;
                    if (!float.TryParse(parts[colMs].Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out ms)) continue;
                    if (ms <= 0.1f || ms > 5000f) continue;

                    string app = parts[colApp].Trim();
                    if (string.Equals(app, "dwm.exe", StringComparison.OrdinalIgnoreCase)) continue;
                    if (app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        app = app.Substring(0, app.Length - 4);

                    var now = DateTime.UtcNow;
                    lock (_fpsLock)
                    {
                        _pidNames[pid] = app;
                        List<Tuple<DateTime, float>> list;
                        if (!_frameSamples.TryGetValue(pid, out list))
                        {
                            list = new List<Tuple<DateTime, float>>();
                            _frameSamples[pid] = list;
                        }
                        list.Add(Tuple.Create(now, ms));
                        if (list.Count > 360) list.RemoveRange(0, list.Count - 240);
                    }
                }
            }
            catch { }
        }

        private void ComputeFpsSnapshot(out float fps, out float fpsLow, out string app, out bool active)
        {
            fps = 0f; fpsLow = 0f; app = ""; active = false;
            if (!_fpsEnabled || !_fpsToolFound || !_fpsIsAdmin) return;

            var cutoff = DateTime.UtcNow.AddMilliseconds(-1500);
            uint fgPid = 0;
            try
            {
                IntPtr fg = Native.GetForegroundWindow();
                if (fg != IntPtr.Zero) Native.GetWindowThreadProcessId(fg, out fgPid);
            }
            catch { }

            lock (_fpsLock)
            {
                active = (_pmProc != null && !_pmProc.HasExited);
                var stale = new List<uint>();
                uint bestPid = 0;
                int bestCount = 0;

                foreach (var kv in _frameSamples)
                {
                    var list = kv.Value;
                    while (list.Count > 0 && list[0].Item1 < cutoff) list.RemoveAt(0);
                    if (list.Count == 0) { stale.Add(kv.Key); continue; }
                    if (kv.Key == fgPid && list.Count >= 2)
                    {
                        bestPid = kv.Key;
                        bestCount = int.MaxValue;
                    }
                    else if (bestCount != int.MaxValue && list.Count > bestCount)
                    {
                        bestPid = kv.Key;
                        bestCount = list.Count;
                    }
                }
                foreach (var k in stale) { _frameSamples.Remove(k); _pidNames.Remove(k); }

                if (bestPid != 0)
                {
                    var samples = _frameSamples[bestPid];
                    double sumMs = 0;
                    var vals = new List<float>(samples.Count);
                    for (int i = 0; i < samples.Count; i++)
                    {
                        sumMs += samples[i].Item2;
                        vals.Add(samples[i].Item2);
                    }
                    if (sumMs > 0 && samples.Count > 0)
                    {
                        fps = (float)Math.Min(999.0, 1000.0 * samples.Count / sumMs);
                        vals.Sort(); // ascending frame time -> worst 1% is near end
                        int p99 = Math.Min(vals.Count - 1, (int)Math.Floor(vals.Count * 0.99));
                        if (vals[p99] > 0.1f) fpsLow = (float)Math.Min(fps, 1000.0 / vals[p99]);
                    }
                    string nm;
                    if (_pidNames.TryGetValue(bestPid, out nm)) app = nm;
                }
            }
        }

        public TelemetrySnapshot Snapshot()
        {
            lock (_lock)
            {
                return new TelemetrySnapshot
                {
                    CpuUsage = Data.CpuUsage,
                    RamPercent = Data.RamPercent,
                    RamUsedGB = Data.RamUsedGB,
                    RamTotalGB = Data.RamTotalGB,
                    GpuTemp = Data.GpuTemp,
                    GpuUsage = Data.GpuUsage,
                    GpuPowerW = Data.GpuPowerW,
                    GpuClockMHz = Data.GpuClockMHz,
                    VramUsedMB = Data.VramUsedMB,
                    VramTotalMB = Data.VramTotalMB,
                    DiskFreeGB = Data.DiskFreeGB,
                    DiskTotalGB = Data.DiskTotalGB,
                    BatteryPercent = Data.BatteryPercent,
                    IsAC = Data.IsAC,
                    IsCharging = Data.IsCharging,
                    NetDownKBps = Data.NetDownKBps,
                    NetUpKBps = Data.NetUpKBps,
                    Fps = Data.Fps,
                    FpsLow = Data.FpsLow,
                    FpsApp = Data.FpsApp,
                    DisplayRefreshHz = Data.DisplayRefreshHz,
                    FpsActive = Data.FpsActive,
                    FpsNeedsAdmin = Data.FpsNeedsAdmin,
                    FpsToolFound = Data.FpsToolFound,
                    GpuName = Data.GpuName,
                    CpuCores = Data.CpuCores,
                    Uptime = Data.Uptime,
                    CpuHist = Data.CpuHist.ToList(),
                    RamHist = Data.RamHist.ToList(),
                    GpuTempHist = Data.GpuTempHist.ToList(),
                    GpuUsageHist = Data.GpuUsageHist.ToList(),
                    GpuPowerHist = Data.GpuPowerHist.ToList(),
                    NetDownHist = Data.NetDownHist.ToList(),
                    NetUpHist = Data.NetUpHist.ToList(),
                    FpsHist = Data.FpsHist.ToList(),
                };
            }
        }

        private static void Push(List<float> list, float val, int max = 42)
        {
            list.Add(val);
            if (list.Count > max) list.RemoveAt(0);
        }

        public void Poll()
        {
            float cpu = ReadCpu();
            float ramPct, ramUsed, ramTotal;
            ReadRam(out ramPct, out ramUsed, out ramTotal);
            float diskFree, diskTotal;
            ReadDisk(out diskFree, out diskTotal);
            int batPct; bool isAc, isCh;
            ReadBattery(out batPct, out isAc, out isCh);
            double downKB, upKB;
            ReadNet(out downKB, out upKB);
            float fps, fpsLow; string fpsApp; bool fpsActive;
            ComputeFpsSnapshot(out fps, out fpsLow, out fpsApp, out fpsActive);

            lock (_lock)
            {
                Data.CpuUsage = cpu;
                Data.RamPercent = ramPct;
                Data.RamUsedGB = ramUsed;
                Data.RamTotalGB = ramTotal;
                Data.DiskFreeGB = diskFree;
                Data.DiskTotalGB = diskTotal;
                Data.BatteryPercent = batPct;
                Data.IsAC = isAc;
                Data.IsCharging = isCh;
                Data.NetDownKBps = downKB;
                Data.NetUpKBps = upKB;
                Data.Fps = fps;
                Data.FpsLow = fpsLow;
                Data.FpsApp = fpsApp;
                Data.FpsActive = fpsActive;
                Data.DisplayRefreshHz = _displayHz;
                Data.FpsNeedsAdmin = !_fpsIsAdmin;
                Data.FpsToolFound = _fpsToolFound;
                Data.Uptime = TimeSpan.FromMilliseconds(Native.GetTickCount64());
                Push(Data.CpuHist, cpu);
                Push(Data.RamHist, ramPct);
                Push(Data.NetDownHist, (float)downKB);
                Push(Data.NetUpHist, (float)upKB);
                if (fpsActive && fps > 0) Push(Data.FpsHist, fps);

                long nowSec = (long)_mono.Elapsed.TotalSeconds;
                RecordLong("cpu", nowSec, cpu);
                RecordLong("ram", nowSec, ramPct);
                RecordLong("net_down", nowSec, (float)downKB);
                RecordLong("net_up", nowSec, (float)upKB);
                if (diskTotal > 0f) RecordLong("disk", nowSec, Math.Max(0f, Math.Min(100f, (1f - diskFree / diskTotal) * 100f)));
                if (batPct >= 0 && batPct <= 100) RecordLong("battery", nowSec, batPct);
                if (fpsActive && fps > 0f) RecordLong("fps", nowSec, fps);
            }

            _tick++;
            if (!_nvBusy && (_tick == 1 || _tick % 2 == 0))
            {
                _nvBusy = true;
                Task.Run(() =>
                {
                    try { ReadNvidia(); }
                    finally { _nvBusy = false; }
                });
            }
        }

        private float ReadCpu()
        {
            long idle, kernel, user;
            if (!Native.GetSystemTimes(out idle, out kernel, out user)) return 0f;
            if (!_hasCpuPrev)
            {
                _prevIdle = idle; _prevKernel = kernel; _prevUser = user; _hasCpuPrev = true;
                return 0f;
            }
            long dIdle = idle - _prevIdle;
            long dKern = kernel - _prevKernel;
            long dUser = user - _prevUser;
            _prevIdle = idle; _prevKernel = kernel; _prevUser = user;
            long total = dKern + dUser;
            if (total <= 0) return 0f;
            return Math.Max(0f, Math.Min(100f, (total - dIdle) * 100f / total));
        }

        private void ReadRam(out float pct, out float usedGB, out float totalGB)
        {
            var ms = new Native.MEMORYSTATUSEX();
            ms.dwLength = (uint)Marshal.SizeOf(typeof(Native.MEMORYSTATUSEX));
            if (Native.GlobalMemoryStatusEx(ref ms))
            {
                totalGB = ms.ullTotalPhys / (1024f * 1024f * 1024f);
                usedGB = (ms.ullTotalPhys - ms.ullAvailPhys) / (1024f * 1024f * 1024f);
                pct = ms.dwMemoryLoad;
                return;
            }
            pct = 0; usedGB = 0; totalGB = 16;
        }

        private void ReadDisk(out float freeGB, out float totalGB)
        {
            ulong freeAvail, total, free;
            if (Native.GetDiskFreeSpaceExW("C:\\", out freeAvail, out total, out free))
            {
                freeGB = free / (1024f * 1024f * 1024f);
                totalGB = total / (1024f * 1024f * 1024f);
                return;
            }
            freeGB = 0; totalGB = 0;
        }

        private void ReadBattery(out int pct, out bool isAc, out bool isCharging)
        {
            Native.SYSTEM_POWER_STATUS s;
            if (Native.GetSystemPowerStatus(out s))
            {
                pct = s.BatteryLifePercent <= 100 ? s.BatteryLifePercent : 100;
                isAc = s.ACLineStatus == 1;
                isCharging = (s.BatteryFlag & 8) != 0;
                return;
            }
            pct = 100; isAc = true; isCharging = false;
        }

        private void ReadNet(out double downKBps, out double upKBps)
        {
            long recv = 0, sent = 0;
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    var st = ni.GetIPv4Statistics();
                    recv += st.BytesReceived;
                    sent += st.BytesSent;
                }
            }
            catch { }

            var now = DateTime.UtcNow;
            if (!_hasNetPrev)
            {
                _prevBytesRecv = recv; _prevBytesSent = sent; _prevNetTime = now; _hasNetPrev = true;
                downKBps = 0; upKBps = 0; return;
            }
            double dt = Math.Max(0.2, (now - _prevNetTime).TotalSeconds);
            downKBps = Math.Max(0, (recv - _prevBytesRecv) / 1024.0 / dt);
            upKBps = Math.Max(0, (sent - _prevBytesSent) / 1024.0 / dt);
            _prevBytesRecv = recv; _prevBytesSent = sent; _prevNetTime = now;
        }

        private void ReadNvidia()
        {
            try
            {
                var psi = new ProcessStartInfo("nvidia-smi",
                    "--query-gpu=name,temperature.gpu,utilization.gpu,memory.used,memory.total,power.draw,clocks.gr --format=csv,noheader,nounits")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psi))
                {
                    if (p == null) return;
                    string firstLine = null;
                    var lineReady = new object();
                    p.OutputDataReceived += (s, e) =>
                    {
                        if (!string.IsNullOrWhiteSpace(e.Data))
                        {
                            lock (lineReady)
                            {
                                if (firstLine == null) firstLine = e.Data;
                            }
                        }
                    };
                    p.ErrorDataReceived += (s, e) => { };
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();

                    if (!p.WaitForExit(2000))
                    {
                        try { p.Kill(); } catch { }
                        return;
                    }
                    p.WaitForExit(); // flush async output handlers

                    string line;
                    lock (lineReady) { line = firstLine; }
                    if (string.IsNullOrWhiteSpace(line)) return;

                    var parts = line.Split(',');
                    if (parts.Length < 7) return;
                    string gName = parts[0].Trim();
                    gName = gName.Replace("NVIDIA GeForce ", "").Replace(" GPU", "").Trim();
                    float temp, usage, vUsed, vTotal, power;
                    int clk;
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    var ns = System.Globalization.NumberStyles.Float;
                    float.TryParse(parts[1].Trim(), ns, inv, out temp);
                    float.TryParse(parts[2].Trim(), ns, inv, out usage);
                    float.TryParse(parts[3].Trim(), ns, inv, out vUsed);
                    float.TryParse(parts[4].Trim(), ns, inv, out vTotal);
                    float.TryParse(parts[5].Trim(), ns, inv, out power);
                    int.TryParse(parts[6].Trim(), System.Globalization.NumberStyles.Integer, inv, out clk);
                    lock (_lock)
                    {
                        if (!string.IsNullOrEmpty(gName)) Data.GpuName = gName;
                        Data.GpuTemp = temp;
                        Data.GpuUsage = usage;
                        Data.VramUsedMB = (int)Math.Round(vUsed);
                        if (vTotal > 0) Data.VramTotalMB = (int)Math.Round(vTotal);
                        Data.GpuPowerW = power;
                        Data.GpuClockMHz = clk;
                        Push(Data.GpuTempHist, temp);
                        Push(Data.GpuUsageHist, usage);
                        Push(Data.GpuPowerHist, power);
                        long nowSec = (long)_mono.Elapsed.TotalSeconds;
                        if (temp > 0f) RecordLong("gpu_temp", nowSec, temp);
                        RecordLong("gpu_usage", nowSec, usage);
                        if (power > 0f) RecordLong("gpu_power", nowSec, power);
                        if (Data.VramTotalMB > 0) RecordLong("vram", nowSec, Math.Max(0f, Math.Min(100f, vUsed * 100f / Data.VramTotalMB)));
                    }
                }
            }
            catch { }
        }

        private void RecordLong(string key, long sec, float val)
        {
            HistoryRing ring;
            if (!_longHist.TryGetValue(key, out ring))
            {
                ring = new HistoryRing(LongHistCap);
                _longHist[key] = ring;
            }
            ring.Add(sec, val);
        }

        public MetricHistoryDump GetHistory(string metric, int windowSeconds)
        {
            var dump = new MetricHistoryDump { Metric = metric, Label = MetricCatalog.Title(metric), SecondaryLabel = "" };
            long nowSec = (long)_mono.Elapsed.TotalSeconds;
            long minSec = Math.Max(0, nowSec - Math.Max(10, windowSeconds));
            dump.NowSec = nowSec;

            switch (metric)
            {
                case "cpu": dump.Unit = "%"; dump.FixedMax = 100f; dump.Label = "CPU 占用率"; break;
                case "ram": dump.Unit = "%"; dump.FixedMax = 100f; dump.Label = "内存占用率"; break;
                case "gpu_temp": dump.Unit = "°C"; dump.FixedMax = 100f; dump.Label = "GPU 温度"; break;
                case "gpu_usage": dump.Unit = "%"; dump.FixedMax = 100f; dump.Label = "GPU 占用率"; break;
                case "gpu_power": dump.Unit = "W"; dump.FixedMax = 0f; dump.Label = "GPU 功耗"; break;
                case "vram": dump.Unit = "%"; dump.FixedMax = 100f; dump.Label = "显存 VRAM 占用率"; break;
                case "disk": dump.Unit = "%"; dump.FixedMax = 100f; dump.Label = "系统盘 C: 已用比例"; break;
                case "battery": dump.Unit = "%"; dump.FixedMax = 100f; dump.Label = "电池电量"; break;
                case "net": dump.IsDual = true; dump.Unit = "KB/s"; dump.FixedMax = 0f; dump.Label = "↓ 下载"; dump.SecondaryLabel = "↑ 上传"; break;
                case "fps": dump.Unit = "FPS"; dump.FixedMax = 0f; dump.Label = "FPS 帧率"; break;
                default: dump.Unit = ""; dump.FixedMax = 100f; break;
            }

            lock (_lock)
            {
                if (metric == "net")
                {
                    HistoryRing rDown, rUp;
                    dump.Primary = _longHist.TryGetValue("net_down", out rDown) ? rDown.DumpSince(minSec) : new HistoryPoint[0];
                    dump.Secondary = _longHist.TryGetValue("net_up", out rUp) ? rUp.DumpSince(minSec) : new HistoryPoint[0];
                }
                else
                {
                    HistoryRing r;
                    dump.Primary = _longHist.TryGetValue(metric, out r) ? r.DumpSince(minSec) : new HistoryPoint[0];
                    dump.Secondary = new HistoryPoint[0];
                }
            }
            return dump;
        }
    }

}
