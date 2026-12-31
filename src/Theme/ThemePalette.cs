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
    // Semantic Design Tokens (ui-ux-pro-max Glassmorphism x Telemetry HUD)
    // =========================================================================
    public struct ThemeTokens
    {
        public string Id;
        public string Name;
        public Color CardBg;
        public Color CardBgEnd;
        public Color Border;
        public Color InnerHighlight;
        public Color Divider;
        public Color TextPrimary;
        public Color TextSecondary;
        public Color Accent;
        public Color Accent2;
        public Color Track;
        public Color GridLine;
        public Color Ok;
        public Color Warn;
        public Color Danger;
        public Color MenuBg;
        public Color MenuHover;
        public Color MenuBorder;
        public Color Shadow;
    }

    static class ThemePalette
    {
        public static readonly string[] Order = new[] { "refract", "ice", "obsidian", "glass", "amber" };

        public static ThemeTokens Get(string id)
        {
            switch (id)
            {
                case "refract":
                    // Real-time optical lens refraction inspired by ktiays/GlassExplorer (_UIViewGlass + CAFilter)
                    return new ThemeTokens
                    {
                        Id = "refract",
                        Name = "折射玻璃",
                        CardBg = Color.FromArgb(14, 22, 36),
                        CardBgEnd = Color.FromArgb(24, 34, 52),
                        Border = Color.FromArgb(120, 255, 255, 255),
                        InnerHighlight = Color.FromArgb(190, 255, 255, 255),
                        Divider = Color.FromArgb(46, 255, 255, 255),
                        TextPrimary = Color.FromArgb(255, 255, 255),
                        TextSecondary = Color.FromArgb(230, 238, 248),
                        Accent = Color.FromArgb(96, 200, 255),
                        Accent2 = Color.FromArgb(224, 242, 254),
                        Track = Color.FromArgb(72, 255, 255, 255),
                        GridLine = Color.FromArgb(38, 255, 255, 255),
                        Ok = Color.FromArgb(52, 211, 153),
                        Warn = Color.FromArgb(251, 191, 36),
                        Danger = Color.FromArgb(251, 113, 133),
                        MenuBg = Color.FromArgb(18, 24, 36),
                        MenuHover = Color.FromArgb(40, 56, 80),
                        MenuBorder = Color.FromArgb(78, 108, 146),
                        Shadow = Color.FromArgb(96, 0, 0, 0)
                    };
                case "obsidian":
                    return new ThemeTokens
                    {
                        Id = "obsidian",
                        Name = "暗夜黑曜石",
                        CardBg = Color.FromArgb(11, 11, 16),
                        CardBgEnd = Color.FromArgb(19, 22, 30),
                        Border = Color.FromArgb(60, 148, 163, 184),
                        InnerHighlight = Color.FromArgb(48, 255, 255, 255),
                        Divider = Color.FromArgb(26, 255, 255, 255),
                        TextPrimary = Color.FromArgb(248, 250, 252),
                        TextSecondary = Color.FromArgb(182, 194, 210),
                        Accent = Color.FromArgb(34, 211, 238),
                        Accent2 = Color.FromArgb(59, 130, 246),
                        Track = Color.FromArgb(48, 255, 255, 255),
                        GridLine = Color.FromArgb(28, 255, 255, 255),
                        Ok = Color.FromArgb(52, 211, 153),
                        Warn = Color.FromArgb(251, 191, 36),
                        Danger = Color.FromArgb(251, 113, 133),
                        MenuBg = Color.FromArgb(16, 18, 24),
                        MenuHover = Color.FromArgb(34, 42, 56),
                        MenuBorder = Color.FromArgb(52, 60, 74),
                        Shadow = Color.FromArgb(95, 0, 0, 0)
                    };
                case "glass":
                    return new ThemeTokens
                    {
                        Id = "glass",
                        Name = "透明极简",
                        CardBg = Color.FromArgb(10, 16, 30),
                        CardBgEnd = Color.FromArgb(20, 30, 52),
                        Border = Color.FromArgb(105, 224, 242, 254),
                        InnerHighlight = Color.FromArgb(80, 255, 255, 255),
                        Divider = Color.FromArgb(34, 224, 242, 254),
                        TextPrimary = Color.FromArgb(255, 255, 255),
                        TextSecondary = Color.FromArgb(226, 236, 248),
                        Accent = Color.FromArgb(125, 211, 252),
                        Accent2 = Color.FromArgb(224, 242, 254),
                        Track = Color.FromArgb(72, 255, 255, 255),
                        GridLine = Color.FromArgb(38, 224, 242, 254),
                        Ok = Color.FromArgb(110, 231, 183),
                        Warn = Color.FromArgb(252, 211, 77),
                        Danger = Color.FromArgb(253, 164, 175),
                        MenuBg = Color.FromArgb(17, 24, 39),
                        MenuHover = Color.FromArgb(38, 52, 76),
                        MenuBorder = Color.FromArgb(68, 86, 112),
                        Shadow = Color.FromArgb(88, 0, 0, 0)
                    };
                case "amber":
                    return new ThemeTokens
                    {
                        Id = "amber",
                        Name = "琥珀电竞",
                        CardBg = Color.FromArgb(22, 16, 18),
                        CardBgEnd = Color.FromArgb(34, 24, 24),
                        Border = Color.FromArgb(78, 251, 146, 60),
                        InnerHighlight = Color.FromArgb(48, 255, 237, 213),
                        Divider = Color.FromArgb(30, 253, 186, 116),
                        TextPrimary = Color.FromArgb(255, 247, 237),
                        TextSecondary = Color.FromArgb(214, 190, 174),
                        Accent = Color.FromArgb(251, 146, 60),
                        Accent2 = Color.FromArgb(253, 186, 116),
                        Track = Color.FromArgb(48, 255, 237, 213),
                        GridLine = Color.FromArgb(28, 253, 186, 116),
                        Ok = Color.FromArgb(74, 222, 128),
                        Warn = Color.FromArgb(251, 191, 36),
                        Danger = Color.FromArgb(251, 113, 133),
                        MenuBg = Color.FromArgb(24, 18, 20),
                        MenuHover = Color.FromArgb(52, 34, 30),
                        MenuBorder = Color.FromArgb(88, 54, 42),
                        Shadow = Color.FromArgb(92, 0, 0, 0)
                    };
                default: // ice
                    return new ThemeTokens
                    {
                        Id = "ice",
                        Name = "冰蓝霜雾",
                        CardBg = Color.FromArgb(11, 21, 36),
                        CardBgEnd = Color.FromArgb(19, 34, 56),
                        Border = Color.FromArgb(88, 125, 211, 252),
                        InnerHighlight = Color.FromArgb(56, 224, 242, 254),
                        Divider = Color.FromArgb(32, 125, 211, 252),
                        TextPrimary = Color.FromArgb(240, 249, 255),
                        TextSecondary = Color.FromArgb(186, 214, 236),
                        Accent = Color.FromArgb(56, 189, 248),
                        Accent2 = Color.FromArgb(125, 211, 252),
                        Track = Color.FromArgb(52, 186, 230, 253),
                        GridLine = Color.FromArgb(30, 125, 211, 252),
                        Ok = Color.FromArgb(52, 211, 153),
                        Warn = Color.FromArgb(251, 191, 36),
                        Danger = Color.FromArgb(251, 113, 133),
                        MenuBg = Color.FromArgb(13, 24, 40),
                        MenuHover = Color.FromArgb(28, 48, 76),
                        MenuBorder = Color.FromArgb(52, 82, 116),
                        Shadow = Color.FromArgb(88, 0, 0, 0)
                    };
            }
        }
    }

}
