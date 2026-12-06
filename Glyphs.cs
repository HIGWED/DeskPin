using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Runtime.InteropServices;

static class Glyphs {
    public static readonly Color Ink = Color.FromArgb(55, 62, 72);
    // The one accent colour for buttons, selections, handles and frames.
    public static readonly Color Accent = Color.FromArgb(0, 120, 212);
    // Sizes are written for 100% and multiplied by the scale of the monitor the window opens on.
    // Use() picks that monitor before a window is built, so a window on a 150% screen gets 150% sizes
    // even when the main screen is 100%.
    [DllImport("user32")]static extern IntPtr MonitorFromPoint(POINT p, uint flags);
    [DllImport("shcore")]static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
    [StructLayout(LayoutKind.Sequential)]struct POINT {
        public int X, Y;
    }
    static float system = -1, scale = -1;
    static float SystemScale {
        get {
            if (system < 0) {
                using (var g = Graphics.FromHwnd(IntPtr.Zero))
                    system = Math.Max(1f, g.DpiX / 96f);
            }
            return system;
        }
    }
    public static float ScaleAt(Point screen) {
        try {
            uint x, y;
            var m = MonitorFromPoint(new POINT {X = screen.X, Y = screen.Y}, 2);
            if (GetDpiForMonitor(m, 0, out x, out y) == 0 && x > 0)
                return Math.Max(1f, x / 96f);
        } catch (Exception) {} // Windows 8.1 and later only
        return SystemScale;
    }
    public static void Use(Point screen) {
        scale = ScaleAt(screen);
    }
    public static float Scale {
        get {
            return scale < 0 ? SystemScale : scale;
        }
    }
    public static int Px(float n) {
        return (int)Math.Round(n * Scale);
    }
    // Japanese text in a Chinese font shows Chinese glyph shapes (and the reverse), so the font follows the language.
    static readonly Dictionary<string, bool> installed = new Dictionary<string, bool>();
    static bool Has(string family) {
        bool ok;
        if (installed.TryGetValue(family, out ok))
            return ok;
        using (var f = new Font(family, 10f))
            ok = string.Equals(f.Name, family, StringComparison.OrdinalIgnoreCase);
        installed[family] = ok;
        return ok;
    }
    public static string TextFamily {
        get {
            foreach (string f in L.Ja ? new[] {"Yu Gothic UI", "Meiryo UI", "Meiryo"}: new[] {"Microsoft YaHei UI", "Microsoft YaHei"})
                if (Has(f))
                    return f;
            return SystemFonts.MessageBoxFont.Name;
        }
    }
    public static Font UiFont(float size, FontStyle style) {
        return new Font(TextFamily, size, style);
    }
    public static Font TextFont(string family, float px) {
        return new Font(family ?? TextFamily, Math.Max(6, px), GraphicsUnit.Pixel);
    }
    // Icons, colour dots and width dots are drawn once per size and shared by every toolbar, so opening a
    // toolbar again creates nothing new and closing one has nothing to free. Never dispose these.
    static readonly Dictionary<string, Bitmap> icons = new Dictionary<string, Bitmap>();
    static Bitmap Cached(string key, Func<Bitmap> draw) {
        key += "@" + Px(24);
        Bitmap b;
        if (!icons.TryGetValue(key, out b)) {
            b = draw();
            icons[key] = b;
        }
        return b;
    }
    public static Bitmap Make(string name, Color color) {
        return Cached("icon:" + name + ":" + color.ToArgb(), () => DrawIcon(name, color));
    }
    public static Bitmap Swatch(Color color) {
        return Cached("swatch:" + color.ToArgb(), () => DrawSwatch(color));
    }
    public static Bitmap Dot(int width) {
        return Cached("dot:" + width, () => DrawDot(width));
    }
    static readonly Dictionary<string, Font> bold = new Dictionary<string, Font>();
    // A bold version of a font, shared like the icons.
    public static Font Bold(Font f) {
        string key = f.Name + ":" + f.SizeInPoints;
        Font b;
        if (!bold.TryGetValue(key, out b)) {
            b = new Font(f, FontStyle.Bold);
            bold[key] = b;
        }
        return b;
    }
    // A round handle: white with an accent border.
    public static void Handle(Graphics g, RectangleF r) {
        g.FillEllipse(Brushes.White, r);
        using (var pen = new Pen(Accent, 1.5f))
            g.DrawEllipse(pen, r);
    }
    public static GraphicsPath Round(RectangleF r, float radius) {
        var path = new GraphicsPath();
        float d = Math.Max(1f, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
    public static void FillRound(Graphics g, Rectangle r, float radius, Color color) {
        var mode = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Round(r, radius))
            using (var b = new SolidBrush(color))
                g.FillPath(b, path);
        g.SmoothingMode = mode;
    }
    static Bitmap DrawSwatch(Color color) {
        int n = Px(24);
        var image = new Bitmap(n, n);
        using (var g = Graphics.FromImage(image))
            using (var fill = new SolidBrush(color))
                using (var edge = new Pen(Color.FromArgb(70, 0, 0, 0), 1f)) {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.ScaleTransform(n / 24f, n / 24f);
                    g.FillEllipse(fill, 5, 5, 14, 14);
                    g.DrawEllipse(edge, 5, 5, 14, 14);
                }
        return image;
    }
    static Bitmap DrawDot(int width) {
        int n = Px(24);
        var image = new Bitmap(n, n);
        using (var g = Graphics.FromImage(image))
            using (var fill = new SolidBrush(Ink)) {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.ScaleTransform(n / 24f, n / 24f);
                float d = Math.Min(16f, 3f + width * 1.3f);
                g.FillEllipse(fill, 12 - d / 2, 12 - d / 2, d, d);
            }
        return image;
    }
    static Bitmap DrawIcon(string name, Color color) {
        int n = Px(24);
        var image = new Bitmap(n, n);
        using (var g = Graphics.FromImage(image))
            using (var p = new Pen(color, 1.7f))
                using (var fill = new SolidBrush(color)) {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.ScaleTransform(n / 24f, n / 24f);
                    p.StartCap = p.EndCap = LineCap.Round;
                    p.LineJoin = LineJoin.Round;
                    Action<int, int, int, int> line = (x, y, a, b) => g.DrawLine(p, x, y, a, b);
                    switch (name) {
                    case "移动选区":
                        line(4, 12, 20, 12);
                        line(12, 4, 12, 20);
                        line(4, 12, 7, 9);
                        line(4, 12, 7, 15);
                        line(20, 12, 17, 9);
                        line(20, 12, 17, 15);
                        line(12, 4, 9, 7);
                        line(12, 4, 15, 7);
                        line(12, 20, 9, 17);
                        line(12, 20, 15, 17);
                        break;
                    case "矩形":
                        g.DrawRectangle(p, 3, 5, 18, 14);
                        break;
                    case "椭圆":
                        g.DrawEllipse(p, 3, 5, 18, 14);
                        break;
                    case "箭头":
                        line(4, 19, 19, 5);
                        line(12, 5, 19, 5);
                        line(19, 5, 19, 12);
                        break;
                    case "直线":
                        line(5, 19, 19, 5);
                        break;
                    case "画笔":
                        g.DrawPolygon(p, new[] {new Point(4, 20), new Point(5, 15), new Point(16, 4), new Point(20, 8), new Point(9, 19)});
                        line(14, 6, 18, 10);
                        break;
                    case "马赛克":
                        for (int y = 0; y < 3; y++)
                            for (int x = 0; x < 3; x++) {
                                var r = new Rectangle(4 + 5 * x, 4 + 5 * y, 5, 5);
                                if ((x + y) % 2 == 0)
                                    g.FillRectangle(fill, r);
                                else
                                    g.DrawRectangle(p, r);
                            }
                        break;
                    case "遮盖":
                        g.FillRectangle(fill, 4, 6, 16, 12);
                        break;
                    case "裁剪":
                        line(7, 3, 7, 17);
                        line(7, 17, 21, 17);
                        line(3, 7, 17, 7);
                        line(17, 7, 17, 21);
                        break;
                    case "文字":
                        line(5, 5, 19, 5);
                        line(12, 5, 12, 19);
                        line(9, 19, 15, 19);
                        break;
                    case "编号":
                        g.DrawEllipse(p, 3, 3, 18, 18);
                        line(10, 10, 13, 8);
                        line(13, 8, 13, 16);
                        break;
                    case "更多":
                        g.FillEllipse(fill, 4, 10.5f, 3.4f, 3.4f);
                        g.FillEllipse(fill, 10.3f, 10.5f, 3.4f, 3.4f);
                        g.FillEllipse(fill, 16.6f, 10.5f, 3.4f, 3.4f);
                        break;
                    case "重做":
                    case "撤销":
                        if (name == "重做") {
                            g.TranslateTransform(24, 0);
                            g.ScaleTransform(-1, 1);
                        }
                        g.DrawBezier(p, 4, 10, 18, 5, 21, 12, 19, 18);
                        line(4, 10, 8, 5);
                        line(4, 10, 10, 13);
                        break;
                    case "钉在桌面":
                        g.DrawPolygon(p, new[] {new Point(10, 4), new Point(19, 9), new Point(16, 10), new Point(14, 15), new Point(15, 18), new Point(5, 12), new Point(9, 12), new Point(12, 7)});
                        line(10, 16, 6, 21);
                        break;
                    case "保存":
                        line(12, 3, 12, 15);
                        line(8, 11, 12, 15);
                        line(12, 15, 16, 11);
                        line(4, 16, 4, 20);
                        line(4, 20, 20, 20);
                        line(20, 20, 20, 16);
                        break;
                    case "复制":
                        g.DrawRectangle(p, 8, 8, 12, 12);
                        line(4, 15, 4, 4);
                        line(4, 4, 15, 4);
                        break;
                    case "放大":
                    case "缩小":
                        g.DrawEllipse(p, 4, 4, 12, 12);
                        line(15, 15, 20, 20);
                        line(7, 10, 13, 10);
                        if (name == "放大")
                            line(10, 7, 10, 13);
                        break;
                    case "适应窗口":
                        line(4, 9, 4, 4);
                        line(4, 4, 9, 4);
                        line(15, 4, 20, 4);
                        line(20, 4, 20, 9);
                        line(20, 15, 20, 20);
                        line(20, 20, 15, 20);
                        line(9, 20, 4, 20);
                        line(4, 20, 4, 15);
                        g.DrawRectangle(p, 8, 8, 8, 8);
                        break;
                    case "橡皮擦":
                        g.DrawPolygon(p, new[] {new Point(9, 20), new Point(3, 14), new Point(13, 4), new Point(21, 12), new Point(13, 20)});
                        line(8, 9, 16, 17);
                        line(9, 20, 20, 20);
                        break;
                    case "字号小":
                    case "字号大":
                        using (var f = new Font("Segoe UI", name == "字号大" ? 15f : 10f, FontStyle.Bold, GraphicsUnit.Pixel))
                            using (var sf = new StringFormat {Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center})
                                g.DrawString("A", f, fill, new RectangleF(0, 1, name == "字号大" ? 17 : 15, 24), sf);
                        if (name == "字号大") {
                            line(17, 8, 23, 8);
                            line(20, 5, 20, 11);
                        } else
                            line(15, 12, 21, 12);
                        break;
                    case "表格":
                        g.DrawRectangle(p, 3, 5, 18, 14);
                        line(3, 10, 21, 10);
                        line(3, 15, 21, 15);
                        line(9, 5, 9, 19);
                        line(15, 5, 15, 19);
                        break;
                    case "取消":
                        line(6, 6, 18, 18);
                        line(18, 6, 6, 18);
                        break;
                    case "完成":
                        line(5, 12, 10, 17);
                        line(10, 17, 19, 7);
                        break;
                    case "窗口":
                        g.DrawRectangle(p, 3, 5, 18, 14);
                        line(3, 9, 21, 9);
                        break;
                    case "桌面":
                        g.DrawRectangle(p, 3, 4, 18, 12);
                        line(12, 16, 12, 20);
                        line(8, 20, 16, 20);
                        break;
                    }
                }
        return image;
    }
}

// Flat toolbar look: white background, rounded hover and checked highlights.
class FlatRenderer: ToolStripProfessionalRenderer {
    public FlatRenderer() {
        RoundedEdges = false;
    }
    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) {
        if (e.ToolStrip is ToolStripDropDown) {
            base.OnRenderToolStripBackground(e);
            return;
        }
        using (var b = new SolidBrush(e.ToolStrip.BackColor))
            e.Graphics.FillRectangle(b, e.AffectedBounds);
    }
    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) {
        if (e.ToolStrip is ToolStripDropDown) {
            base.OnRenderToolStripBorder(e);
            return;
        }
        if (e.ToolStrip.Dock == DockStyle.Top)
            using (var p = new Pen(Color.FromArgb(228, 231, 235)))
                e.Graphics.DrawLine(p, 0, e.ToolStrip.Height - 1, e.ToolStrip.Width, e.ToolStrip.Height - 1);
    }
    static void Back(Graphics g, ToolStripItem item, bool on) {
        Color c;
        if (item.Pressed)
            c = Color.FromArgb(208, 224, 242);
        else if (on)
            c = Color.FromArgb(220, 235, 252);
        else if (item.Selected && item.Enabled)
            c = Color.FromArgb(236, 239, 243);
        else
            return;
        Glyphs.FillRound(g, new Rectangle(1, 1, item.Width - 2, item.Height - 2), Glyphs.Px(5), c);
    }
    protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e) {
        var b = e.Item as ToolStripButton;
        Back(e.Graphics, e.Item, b != null && b.Checked);
    }
    protected override void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e) {
        Back(e.Graphics, e.Item, false);
    }
    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e) {
        if (e.ToolStrip is ToolStripDropDown) {
            base.OnRenderSeparator(e);
            return;
        }
        var it = e.Item;
        using (var p = new Pen(Color.FromArgb(222, 226, 231))) {
            if (e.Vertical) {
                int x = it.Width / 2;
                e.Graphics.DrawLine(p, x, Glyphs.Px(7), x, it.Height - Glyphs.Px(7));
            } else {
                int y = it.Height / 2;
                e.Graphics.DrawLine(p, Glyphs.Px(4), y, it.Width - Glyphs.Px(4), y);
            }
        }
    }
}

// WinForms ToolStrip swallows the first click when its window is not active (MA_ACTIVATEANDEAT),
// so a tool needed several clicks. Let the click through; NoActivate also keeps focus where it was.
class ClickStrip: ToolStrip {
    public bool NoActivate;
    protected override void WndProc(ref Message m) {
        base.WndProc(ref m);
        if (m.Msg == 0x21)
            m.Result = (IntPtr)(NoActivate ? 3 : 1);
    }
}
