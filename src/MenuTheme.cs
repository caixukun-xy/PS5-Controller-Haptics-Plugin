using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DS5Haptics
{
    /// <summary>托盘菜单的两套配色：浅色（白）/ 深色（黑）。</summary>
    public sealed class MenuPalette
    {
        public Color Back, Fore, Muted, HoverBack, HoverFore, Border, Separator, Accent;

        public static MenuPalette For(string theme)
        {
            MenuPalette p = new MenuPalette();
            if (theme == "dark")
            {
                p.Back = Color.FromArgb(30, 31, 35);         // 近黑底
                p.Fore = Color.FromArgb(240, 242, 245);      // 亮字
                p.Muted = Color.FromArgb(168, 174, 184);     // 状态行等禁用文字
                p.HoverBack = Color.FromArgb(54, 59, 68);    // 悬停底
                p.HoverFore = Color.FromArgb(255, 255, 255);
                p.Border = Color.FromArgb(64, 69, 78);
                p.Separator = Color.FromArgb(52, 56, 64);
                p.Accent = Color.FromArgb(110, 170, 255);    // 勾选 / 强调色
            }
            else
            {
                p.Back = Color.FromArgb(255, 255, 255);
                p.Fore = Color.FromArgb(28, 32, 38);
                p.Muted = Color.FromArgb(96, 104, 117);
                p.HoverBack = Color.FromArgb(232, 240, 254);
                p.HoverFore = Color.FromArgb(15, 23, 42);
                p.Border = Color.FromArgb(205, 210, 219);
                p.Separator = Color.FromArgb(228, 231, 236);
                p.Accent = Color.FromArgb(47, 107, 255);
            }
            return p;
        }
    }

    /// <summary>圆角几何小工具：拼圆角矩形路径、给下拉菜单窗口套圆角 Region。</summary>
    public static class MenuGeometry
    {
        public static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            GraphicsPath p = new GraphicsPath();
            float d = radius * 2f;
            if (radius <= 0.1f || r.Width <= d || r.Height <= d)
            {
                p.AddRectangle(r);
                return p;
            }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// <summary>把下拉菜单窗口裁成圆角矩形（在 Opened / Resize 时调用）。</summary>
        public static void ApplyRoundedRegion(ToolStripDropDown drop, float radius)
        {
            try
            {
                int w = drop.Width, h = drop.Height;
                if (w <= 0 || h <= 0) return;
                using (GraphicsPath p = RoundedRect(new RectangleF(0, 0, w, h), radius))
                {
                    Region old = drop.Region;
                    drop.Region = new Region(p);
                    if (old != null) old.Dispose();
                }
            }
            catch { }
        }
    }

    /// <summary>ProfessionalRenderer 需要的配色表（背景/图片栏/分隔线等）。</summary>
    public sealed class MenuColorTable : ProfessionalColorTable
    {
        private readonly MenuPalette p;
        public MenuColorTable(MenuPalette palette) { p = palette; UseSystemColors = false; }

        public override Color ToolStripDropDownBackground { get { return p.Back; } }
        public override Color MenuBorder { get { return p.Border; } }
        public override Color MenuItemBorder { get { return p.HoverBack; } }
        public override Color MenuItemSelected { get { return p.HoverBack; } }
        public override Color MenuItemSelectedGradientBegin { get { return p.HoverBack; } }
        public override Color MenuItemSelectedGradientEnd { get { return p.HoverBack; } }
        public override Color MenuItemPressedGradientBegin { get { return p.HoverBack; } }
        public override Color MenuItemPressedGradientMiddle { get { return p.HoverBack; } }
        public override Color MenuItemPressedGradientEnd { get { return p.HoverBack; } }
        public override Color ImageMarginGradientBegin { get { return p.Back; } }
        public override Color ImageMarginGradientMiddle { get { return p.Back; } }
        public override Color ImageMarginGradientEnd { get { return p.Back; } }
        public override Color SeparatorDark { get { return p.Separator; } }
        public override Color SeparatorLight { get { return p.Separator; } }
    }

    /// <summary>自绘托盘菜单：圆角外框、圆角悬停高亮、文字（含禁用态）、分隔线、子菜单箭头、勾选标记都用当前主题色。</summary>
    public sealed class MenuThemeRenderer : ToolStripProfessionalRenderer
    {
        public const float CornerRadius = 9f;
        public const float HoverRadius = 6f;

        public readonly MenuPalette Palette;

        public MenuThemeRenderer(MenuPalette palette) : base(new MenuColorTable(palette))
        {
            Palette = palette;
            RoundedEdges = false;
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(Palette.Back)) e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            Graphics g = e.Graphics;
            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF r = new RectangleF(e.AffectedBounds.X + 0.5f, e.AffectedBounds.Y + 0.5f,
                Math.Max(1f, e.AffectedBounds.Width - 1f), Math.Max(1f, e.AffectedBounds.Height - 1f));
            using (GraphicsPath p = MenuGeometry.RoundedRect(r, CornerRadius - 0.5f))
            using (Pen pen = new Pen(Palette.Border, 1f))
                g.DrawPath(pen, p);
            g.SmoothingMode = old;
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(Palette.Back)) e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            Graphics g = e.Graphics;
            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            RectangleF r = new RectangleF(3f, e.Item.Bounds.Top + 1f,
                Math.Max(1f, e.Item.Width - 6f), Math.Max(1f, e.Item.Height - 2f));
            using (GraphicsPath p = MenuGeometry.RoundedRect(r, HoverRadius))
            using (SolidBrush b = new SolidBrush(Palette.HoverBack))
                g.FillPath(b, p);
            g.SmoothingMode = old;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            if (!e.Item.Enabled) e.TextColor = Palette.Muted;
            else if (e.Item.Selected) e.TextColor = Palette.HoverFore;
            else e.TextColor = Palette.Fore;
            base.OnRenderItemText(e);
        }

        // 状态行是禁用项（不可点），但左侧状态圆点要保持原色（默认渲染器会把禁用项的图标洗成灰）
        protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e)
        {
            if (!e.Item.Enabled && e.Image != null && e.ImageRectangle.Width > 0 && e.ImageRectangle.Height > 0)
            {
                e.Graphics.DrawImage(e.Image, e.ImageRectangle);
                return;
            }
            base.OnRenderItemImage(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            Rectangle r = e.Item.Bounds;
            int y = r.Top + r.Height / 2;
            using (Pen pen = new Pen(Palette.Separator))
                e.Graphics.DrawLine(pen, r.Left + 12, y, r.Right - 12, y);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            if (!e.Item.Enabled) e.ArrowColor = Palette.Muted;
            else if (e.Item.Selected) e.ArrowColor = Palette.HoverFore;
            else e.ArrowColor = Palette.Fore;
            base.OnRenderArrow(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Rectangle r = e.ImageRectangle;
            if (r.Width <= 0 || r.Height <= 0)
                r = new Rectangle(e.Item.Bounds.Left + 5, e.Item.Bounds.Top + (e.Item.Height - 16) / 2, 16, 16);
            float sx = r.Width / 16f, sy = r.Height / 16f;
            PointF[] pts = new PointF[]
            {
                new PointF(r.Left + 2.6f * sx, r.Top + 8.2f * sy),
                new PointF(r.Left + 6.4f * sx, r.Top + 12.0f * sy),
                new PointF(r.Left + 13.4f * sx, r.Top + 4.2f * sy)
            };
            Graphics g = e.Graphics;
            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (Pen pen = new Pen(Palette.Accent, 2f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, pts);
            }
            g.SmoothingMode = old;
        }
    }
}