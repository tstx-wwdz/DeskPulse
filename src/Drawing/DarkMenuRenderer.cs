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
    // Dark Fluent Context Menu Renderer
    // =========================================================================
    class DarkMenuColorTable : ProfessionalColorTable
    {
        private readonly ThemeTokens _t;
        public DarkMenuColorTable(ThemeTokens t) { _t = t; UseSystemColors = false; }
        public override Color MenuBorder { get { return _t.MenuBorder; } }
        public override Color MenuItemBorder { get { return Color.Transparent; } }
        public override Color MenuItemSelected { get { return _t.MenuHover; } }
        public override Color MenuItemSelectedGradientBegin { get { return _t.MenuHover; } }
        public override Color MenuItemSelectedGradientEnd { get { return _t.MenuHover; } }
        public override Color ToolStripDropDownBackground { get { return _t.MenuBg; } }
        public override Color ImageMarginGradientBegin { get { return _t.MenuBg; } }
        public override Color ImageMarginGradientMiddle { get { return _t.MenuBg; } }
        public override Color ImageMarginGradientEnd { get { return _t.MenuBg; } }
        public override Color SeparatorDark { get { return Gfx.WithAlpha(_t.MenuBorder, 140); } }
        public override Color SeparatorLight { get { return Color.Transparent; } }
    }

    class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        private readonly ThemeTokens _t;
        public DarkMenuRenderer(ThemeTokens t) : base(new DarkMenuColorTable(t))
        {
            _t = t;
            RoundedEdges = true;
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (var br = new SolidBrush(_t.MenuBg))
                e.Graphics.FillRectangle(br, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using (var pen = new Pen(_t.MenuBorder, 1f))
                e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            if (e.Item.Selected && e.Item.Enabled)
            {
                var r = new RectangleF(4, 2, e.Item.Width - 8, e.Item.Height - 4);
                using (var path = Gfx.RoundRect(r, 6))
                using (var br = new SolidBrush(_t.MenuHover))
                    e.Graphics.FillPath(br, path);
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = !e.Item.Enabled ? Gfx.WithAlpha(_t.TextSecondary, 110)
                        : (e.Item.Tag as string == "danger" ? _t.Danger : _t.TextPrimary);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = e.ImageRectangle;
            using (var br = new SolidBrush(Gfx.WithAlpha(_t.Accent, 42)))
            using (var pen = new Pen(_t.Accent, 1.8f))
            {
                g.FillEllipse(br, r.X + 2, r.Y + 2, r.Width - 4, r.Height - 4);
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
                g.DrawLines(pen, new[]
                {
                    new PointF(cx - 4f, cy + 0.2f),
                    new PointF(cx - 1f, cy + 3.2f),
                    new PointF(cx + 4.5f, cy - 2.8f)
                });
            }
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = _t.TextSecondary;
            base.OnRenderArrow(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using (var pen = new Pen(Gfx.WithAlpha(_t.MenuBorder, 140), 1f))
                e.Graphics.DrawLine(pen, 10, y, e.Item.Width - 10, y);
        }
    }

}
