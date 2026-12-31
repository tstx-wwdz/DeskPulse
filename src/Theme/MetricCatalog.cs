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
    static class MetricCatalog
    {
        public static readonly Tuple<string, string>[] All = new[]
        {
            Tuple.Create("cpu", "CPU 使用率"),
            Tuple.Create("ram", "内存使用率"),
            Tuple.Create("gpu_temp", "GPU 温度"),
            Tuple.Create("gpu_usage", "GPU 使用率"),
            Tuple.Create("gpu_power", "GPU 功耗"),
            Tuple.Create("vram", "显存占用 (VRAM)"),
            Tuple.Create("disk", "系统盘空间 (C:)"),
            Tuple.Create("battery", "电池电量"),
            Tuple.Create("net", "网络实时速率"),
            Tuple.Create("fps", "FPS 帧率"),
            Tuple.Create("clock", "系统时钟"),
        };

        public static string Title(string metric)
        {
            if (string.IsNullOrEmpty(metric)) return "";
            foreach (var t in All)
                if (t.Item1 == metric) return t.Item2;
            return metric.ToUpperInvariant();
        }
    }

}
