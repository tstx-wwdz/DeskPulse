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
    // Graphics Helper Utilities
    // =========================================================================
    static class Gfx
    {
        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float maxR = Math.Min(r.Width, r.Height) / 2f;
            float rad = Math.Max(0.5f, Math.Min(radius, maxR));
            float d = rad * 2f;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static Color Lerp(Color a, Color b, float t)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            return Color.FromArgb(
                (int)Math.Round(a.A + (b.A - a.A) * t),
                (int)Math.Round(a.R + (b.R - a.R) * t),
                (int)Math.Round(a.G + (b.G - a.G) * t),
                (int)Math.Round(a.B + (b.B - a.B) * t));
        }

        public static Color WithAlpha(Color c, int alpha)
        {
            return Color.FromArgb(Math.Max(0, Math.Min(255, alpha)), c.R, c.G, c.B);
        }

        public static Color ShadowBaseColor = Color.Black;

        // Shared UI-thread StringFormat instances (avoids per-frame GDI handle leaks)
        public static readonly StringFormat FmtEllipsisNoWrap = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        public static readonly StringFormat FmtMidEllipsisNoWrap = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        public static readonly StringFormat FmtCenter = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        public static readonly StringFormat FmtCenterNoWrap = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        public static readonly StringFormat FmtCenterEllipsisNoWrap = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        public static readonly StringFormat FmtFarCenter = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };
        public static readonly StringFormat FmtFarCenterNoWrap = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        public static readonly StringFormat FmtFarBottomEllipsisNoWrap = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Far, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };

        public static double LinearChannel(int c)
        {
            double s = c / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        public static double RelativeLuminance(Color c)
        {
            return 0.2126 * LinearChannel(c.R) + 0.7152 * LinearChannel(c.G) + 0.0722 * LinearChannel(c.B);
        }

        public static double ContrastRatio(Color a, Color b)
        {
            double la = RelativeLuminance(a);
            double lb = RelativeLuminance(b);
            double hi = Math.Max(la, lb), lo = Math.Min(la, lb);
            return (hi + 0.05) / (lo + 0.05);
        }

        public static Color InvertWithContrast(Color bg, Color lightTarget, Color darkTarget)
        {
            var inv = Color.FromArgb(255, 255 - bg.R, 255 - bg.G, 255 - bg.B);
            if (ContrastRatio(inv, bg) >= 7.0) return inv;

            // Prioritize legibility: push inverted hue toward dark or light until WCAG AAA (7.0:1) is reached
            Color anchor = RelativeLuminance(bg) > 0.48 ? darkTarget : lightTarget;
            for (int step = 1; step <= 12; step++)
            {
                var cand = Lerp(inv, anchor, step / 12f);
                if (ContrastRatio(cand, bg) >= 7.0) return cand;
            }
            return anchor;
        }

        public static void DrawShadowString(Graphics g, string text, Font font, Brush brush, float x, float y, bool shadow, int shadowAlpha)
        {
            if (shadow)
            {
                using (var sb = new SolidBrush(Color.FromArgb(shadowAlpha, ShadowBaseColor.R, ShadowBaseColor.G, ShadowBaseColor.B)))
                    g.DrawString(text, font, sb, x, y + 1f);
            }
            g.DrawString(text, font, brush, x, y);
        }

        public static void DrawShadowString(Graphics g, string text, Font font, Brush brush, RectangleF rect, StringFormat fmt, bool shadow, int shadowAlpha)
        {
            if (shadow)
            {
                var sr = new RectangleF(rect.X, rect.Y + 1f, rect.Width, rect.Height);
                using (var sb = new SolidBrush(Color.FromArgb(shadowAlpha, ShadowBaseColor.R, ShadowBaseColor.G, ShadowBaseColor.B)))
                    g.DrawString(text, font, sb, sr, fmt);
            }
            g.DrawString(text, font, brush, rect, fmt);
        }
    }

}
