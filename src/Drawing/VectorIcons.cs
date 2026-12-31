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
    // Vector Icon Library (consistent 1.35px stroke, zero emoji)
    // =========================================================================
    static class VectorIcons
    {
        public static void DrawMetric(Graphics g, string metric, RectangleF r, Color color, TelemetrySnapshot snap)
        {
            float cx = r.X + r.Width / 2f;
            float cy = r.Y + r.Height / 2f;
            float s = Math.Min(r.Width, r.Height);
            using (var pen = new Pen(color, Math.Max(1.2f, s * 0.11f)))
            using (var brush = new SolidBrush(color))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;

                switch (metric)
                {
                    case "cpu":
                        float cw = s * 0.56f;
                        g.DrawRectangle(pen, cx - cw / 2f, cy - cw / 2f, cw, cw);
                        float pin = s * 0.16f;
                        for (int i = -1; i <= 1; i += 2)
                        {
                            float o = i * cw * 0.24f;
                            g.DrawLine(pen, cx + o, cy - cw / 2f, cx + o, cy - cw / 2f - pin);
                            g.DrawLine(pen, cx + o, cy + cw / 2f, cx + o, cy + cw / 2f + pin);
                            g.DrawLine(pen, cx - cw / 2f, cy + o, cx - cw / 2f - pin, cy + o);
                            g.DrawLine(pen, cx + cw / 2f, cy + o, cx + cw / 2f + pin, cy + o);
                        }
                        g.FillRectangle(brush, cx - s * 0.13f, cy - s * 0.13f, s * 0.26f, s * 0.26f);
                        break;

                    case "ram":
                        g.DrawRectangle(pen, r.X + s * 0.08f, cy - s * 0.22f, s * 0.84f, s * 0.40f);
                        for (int i = 0; i < 3; i++)
                        {
                            float bx = r.X + s * (0.20f + i * 0.23f);
                            g.FillRectangle(brush, bx, cy - s * 0.12f, s * 0.13f, s * 0.20f);
                        }
                        g.DrawLine(pen, r.X + s * 0.18f, cy + s * 0.30f, r.X + s * 0.42f, cy + s * 0.30f);
                        g.DrawLine(pen, r.X + s * 0.58f, cy + s * 0.30f, r.X + s * 0.82f, cy + s * 0.30f);
                        break;

                    case "gpu_temp":
                        float bw = s * 0.24f;
                        g.DrawLine(pen, cx - bw / 2f, r.Y + s * 0.12f, cx - bw / 2f, cy + s * 0.12f);
                        g.DrawLine(pen, cx + bw / 2f, r.Y + s * 0.12f, cx + bw / 2f, cy + s * 0.12f);
                        g.DrawArc(pen, cx - bw / 2f, r.Y + s * 0.05f, bw, bw, 180, 180);
                        float br = s * 0.20f;
                        g.DrawEllipse(pen, cx - br, r.Bottom - br * 2f - s * 0.06f, br * 2f, br * 2f);
                        g.FillEllipse(brush, cx - br * 0.58f, r.Bottom - br * 1.58f - s * 0.06f, br * 1.16f, br * 1.16f);
                        g.DrawLine(pen, cx, cy - s * 0.16f, cx, r.Bottom - br - s * 0.06f);
                        break;

                    case "gpu_usage":
                        g.DrawLines(pen, new[]
                        {
                            new PointF(r.X + s * 0.06f, cy + s * 0.04f),
                            new PointF(r.X + s * 0.28f, cy + s * 0.04f),
                            new PointF(r.X + s * 0.40f, r.Y + s * 0.18f),
                            new PointF(r.X + s * 0.58f, r.Bottom - s * 0.16f),
                            new PointF(r.X + s * 0.72f, cy + s * 0.04f),
                            new PointF(r.X + s * 0.94f, cy + s * 0.04f)
                        });
                        break;

                    case "gpu_power":
                        g.DrawLines(pen, new[]
                        {
                            new PointF(cx + s * 0.08f, r.Y + s * 0.08f),
                            new PointF(cx - s * 0.22f, cy + s * 0.06f),
                            new PointF(cx + s * 0.04f, cy + s * 0.06f),
                            new PointF(cx - s * 0.08f, r.Bottom - s * 0.08f),
                            new PointF(cx + s * 0.22f, cy - s * 0.06f),
                            new PointF(cx - s * 0.04f, cy - s * 0.06f),
                            new PointF(cx + s * 0.08f, r.Y + s * 0.08f)
                        });
                        break;

                    case "vram":
                        for (int i = 0; i < 3; i++)
                        {
                            float oy = r.Y + s * (0.20f + i * 0.27f);
                            g.DrawLine(pen, r.X + s * 0.16f, oy, cx, oy - s * 0.11f);
                            g.DrawLine(pen, cx, oy - s * 0.11f, r.Right - s * 0.16f, oy);
                            g.DrawLine(pen, r.X + s * 0.16f, oy, cx, oy + s * 0.11f);
                            g.DrawLine(pen, cx, oy + s * 0.11f, r.Right - s * 0.16f, oy);
                        }
                        break;

                    case "disk":
                        g.DrawEllipse(pen, r.X + s * 0.14f, r.Y + s * 0.12f, s * 0.72f, s * 0.26f);
                        g.DrawLine(pen, r.X + s * 0.14f, r.Y + s * 0.25f, r.X + s * 0.14f, r.Bottom - s * 0.25f);
                        g.DrawLine(pen, r.Right - s * 0.14f, r.Y + s * 0.25f, r.Right - s * 0.14f, r.Bottom - s * 0.25f);
                        g.DrawArc(pen, r.X + s * 0.14f, r.Bottom - s * 0.38f, s * 0.72f, s * 0.26f, 0, 180);
                        break;

                    case "battery":
                        g.DrawRectangle(pen, r.X + s * 0.06f, cy - s * 0.24f, s * 0.76f, s * 0.48f);
                        g.FillRectangle(brush, r.X + s * 0.86f, cy - s * 0.11f, s * 0.10f, s * 0.22f);
                        float bp = snap != null ? Math.Max(0.12f, Math.Min(1f, snap.BatteryPercent / 100f)) : 0.7f;
                        g.FillRectangle(brush, r.X + s * 0.16f, cy - s * 0.14f, s * 0.56f * bp, s * 0.28f);
                        break;

                    case "net":
                        float x1 = cx - s * 0.18f, x2 = cx + s * 0.18f;
                        g.DrawLine(pen, x1, r.Y + s * 0.14f, x1, r.Bottom - s * 0.16f);
                        g.DrawLine(pen, x1 - s * 0.16f, r.Bottom - s * 0.32f, x1, r.Bottom - s * 0.16f);
                        g.DrawLine(pen, x1 + s * 0.16f, r.Bottom - s * 0.32f, x1, r.Bottom - s * 0.16f);
                        g.DrawLine(pen, x2, r.Bottom - s * 0.14f, x2, r.Y + s * 0.16f);
                        g.DrawLine(pen, x2 - s * 0.16f, r.Y + s * 0.32f, x2, r.Y + s * 0.16f);
                        g.DrawLine(pen, x2 + s * 0.16f, r.Y + s * 0.32f, x2, r.Y + s * 0.16f);
                        break;

                    case "fps":
                        g.DrawRectangle(pen, r.X + s * 0.08f, r.Y + s * 0.18f, s * 0.84f, s * 0.64f);
                        g.DrawLine(pen, r.X + s * 0.24f, cy + s * 0.14f, r.X + s * 0.38f, cy - s * 0.12f);
                        g.DrawLine(pen, r.X + s * 0.38f, cy - s * 0.12f, cx + s * 0.04f, cy + s * 0.06f);
                        g.DrawLine(pen, cx + s * 0.04f, cy + s * 0.06f, r.Right - s * 0.22f, cy - s * 0.16f);
                        break;

                    case "clock":
                        g.DrawEllipse(pen, r.X + s * 0.10f, r.Y + s * 0.10f, s * 0.80f, s * 0.80f);
                        var now = DateTime.Now;
                        double hAng = ((now.Hour % 12) + now.Minute / 60.0) * Math.PI / 6.0 - Math.PI / 2.0;
                        double mAng = now.Minute * Math.PI / 30.0 - Math.PI / 2.0;
                        g.DrawLine(pen, cx, cy, cx + (float)Math.Cos(hAng) * s * 0.20f, cy + (float)Math.Sin(hAng) * s * 0.20f);
                        g.DrawLine(pen, cx, cy, cx + (float)Math.Cos(mAng) * s * 0.28f, cy + (float)Math.Sin(mAng) * s * 0.28f);
                        break;
                }
            }
        }

        public static void DrawLayoutIcon(Graphics g, RectangleF r, string mode, Color color)
        {
            float p = r.Width * 0.22f;
            var box = new RectangleF(r.X + p, r.Y + p, r.Width - p * 2f, r.Height - p * 2f);
            using (var pen = new Pen(color, 1.3f))
            {
                pen.LineJoin = LineJoin.Round;
                g.DrawRectangle(pen, box.X, box.Y, box.Width, box.Height);
                if (mode == "vertical")
                {
                    g.DrawLine(pen, box.X, box.Y + box.Height * 0.5f, box.Right, box.Y + box.Height * 0.5f);
                }
                else if (mode == "grid")
                {
                    g.DrawLine(pen, box.X + box.Width * 0.5f, box.Y, box.X + box.Width * 0.5f, box.Bottom);
                    g.DrawLine(pen, box.X, box.Y + box.Height * 0.5f, box.Right, box.Y + box.Height * 0.5f);
                }
                else // horizontal
                {
                    g.DrawLine(pen, box.X + box.Width * 0.5f, box.Y, box.X + box.Width * 0.5f, box.Bottom);
                }
            }
        }

        public static void DrawGear(Graphics g, RectangleF r, Color color)
        {
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            float outer = r.Width * 0.30f;
            float tooth = r.Width * 0.10f;
            using (var pen = new Pen(color, 1.3f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawEllipse(pen, cx - outer * 0.62f, cy - outer * 0.62f, outer * 1.24f, outer * 1.24f);
                for (int i = 0; i < 6; i++)
                {
                    double a = i * Math.PI / 3.0;
                    float x1 = cx + (float)Math.Cos(a) * (outer * 0.68f);
                    float y1 = cy + (float)Math.Sin(a) * (outer * 0.68f);
                    float x2 = cx + (float)Math.Cos(a) * (outer + tooth * 0.35f);
                    float y2 = cy + (float)Math.Sin(a) * (outer + tooth * 0.35f);
                    g.DrawLine(pen, x1, y1, x2, y2);
                }
            }
        }

        public static void DrawLock(Graphics g, RectangleF r, bool locked, Color color)
        {
            float s = Math.Min(r.Width, r.Height) * 0.56f;
            float x = r.X + (r.Width - s) / 2f;
            float y = r.Y + (r.Height - s) / 2f;
            using (var pen = new Pen(color, 1.3f))
            {
                pen.LineJoin = LineJoin.Round;
                float shackleShift = locked ? 0f : -s * 0.10f;
                g.DrawArc(pen, x + s * 0.22f, y + s * 0.04f + shackleShift, s * 0.56f, s * 0.46f, 180, 180);
                g.DrawLine(pen, x + s * 0.22f, y + s * 0.27f + shackleShift, x + s * 0.22f, y + s * 0.46f);
                if (locked)
                    g.DrawLine(pen, x + s * 0.78f, y + s * 0.27f, x + s * 0.78f, y + s * 0.46f);
                using (var br = new SolidBrush(color))
                    g.FillRectangle(br, x + s * 0.14f, y + s * 0.44f, s * 0.72f, s * 0.50f);
            }
        }
    }

}
