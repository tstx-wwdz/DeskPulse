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
    // Long-Term Timestamped Ring Buffer (1h+ history WITHOUT bloating Snapshot!)
    // =========================================================================
    public struct HistoryPoint
    {
        public long Sec;   // UTC seconds since Unix epoch (monotonic clock offset)
        public float Val;
        public HistoryPoint(long sec, float val) { Sec = sec; Val = val; }
    }

    public class MetricHistoryDump
    {
        public string Metric;
        public bool IsDual;
        public string Unit;
        public string Label;
        public string SecondaryLabel;
        public float FixedMax; // >0 for %/fixed charts, 0 for auto-scale
        public long NowSec;
        public HistoryPoint[] Primary;
        public HistoryPoint[] Secondary;
    }

    class HistoryRing
    {
        private readonly long[] _ts;
        private readonly float[] _vals;
        private readonly int _cap;
        private int _head;
        private int _count;

        public HistoryRing(int capacity)
        {
            _cap = capacity;
            _ts = new long[capacity];
            _vals = new float[capacity];
        }

        public void Add(long sec, float val)
        {
            _ts[_head] = sec;
            _vals[_head] = val;
            _head = (_head + 1) % _cap;
            if (_count < _cap) _count++;
        }

        public HistoryPoint[] DumpSince(long minSec)
        {
            if (_count == 0) return new HistoryPoint[0];
            int start = (_count < _cap) ? 0 : _head;
            int found = 0;
            for (int i = 0; i < _count; i++)
            {
                int idx = (start + i) % _cap;
                if (_ts[idx] >= minSec) { found = _count - i; start = idx; break; }
            }
            if (found == 0) return new HistoryPoint[0];
            var res = new HistoryPoint[found];
            for (int i = 0; i < found; i++)
            {
                int idx = (start + i) % _cap;
                res[i] = new HistoryPoint(_ts[idx], _vals[idx]);
            }
            return res;
        }
    }

}
