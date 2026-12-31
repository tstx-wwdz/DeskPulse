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
    // Telemetry Snapshot & Service
    // =========================================================================
    public class TelemetrySnapshot
    {
        public float CpuUsage;
        public float RamPercent;
        public float RamUsedGB;
        public float RamTotalGB = 16f;
        public float GpuTemp;
        public float GpuUsage;
        public float GpuPowerW;
        public int GpuClockMHz;
        public int VramUsedMB;
        public int VramTotalMB = 8151;
        public float DiskFreeGB;
        public float DiskTotalGB;
        public int BatteryPercent = 100;
        public bool IsAC = true;
        public bool IsCharging;
        public double NetDownKBps;
        public double NetUpKBps;
        public float Fps;
        public float FpsLow;
        public string FpsApp = "";
        public int DisplayRefreshHz = 60;
        public bool FpsActive;
        public bool FpsNeedsAdmin;
        public bool FpsToolFound;
        public string GpuName = "NVIDIA GPU";
        public int CpuCores = Environment.ProcessorCount;
        public TimeSpan Uptime;

        public List<float> CpuHist = new List<float>();
        public List<float> RamHist = new List<float>();
        public List<float> GpuTempHist = new List<float>();
        public List<float> GpuUsageHist = new List<float>();
        public List<float> GpuPowerHist = new List<float>();
        public List<float> NetDownHist = new List<float>();
        public List<float> NetUpHist = new List<float>();
        public List<float> FpsHist = new List<float>();
    }

}
