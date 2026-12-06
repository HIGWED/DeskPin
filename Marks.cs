using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;

// The drawing tools. Move means: move the selection (screenshot), the pin (pin) or the view (editor).
enum Tool { Move, Pen, Line, Arrow, Rect, Ellipse, Text, Number, Mosaic, Cover, Eraser, Crop }

static class Tools {
    // The Chinese name is the translation key (see Lang.cs) and the icon name (see Glyphs.Make).
    public static string Name(Tool t) {
        switch (t) {
        case Tool.Move:
                    return "移动选区";
        case Tool.Pen:
            return "画笔";
        case Tool.Line:
            return "直线";
        case Tool.Arrow:
            return "箭头";
        case Tool.Rect:
            return "矩形";
        case Tool.Ellipse:
            return "椭圆";
        case Tool.Text:
            return "文字";
        case Tool.Number:
            return "编号";
        case Tool.Mosaic:
            return "马赛克";
        case Tool.Cover:
            return "遮盖";
        case Tool.Eraser:
            return "橡皮擦";
        default:
            return "裁剪";
        }
    }
    // The tooltip; the mosaic one says it is not meant for secrets.
    public static string Tip(Tool t) {
        return L.T(t == Tool.Mosaic ? "马赛克（敏感信息请用遮盖）" : Name(t));
    }
}

// One annotation, in image pixels. Annotations stay separate objects until the image is copied or saved,
// so they can be selected, moved, resized, restyled and erased.
sealed class Mark : IDisposable {
    public readonly Tool Type;
    public Color Color;
    public int Width;
    public Rectangle Clip;
    public List<Point> Points = new List<Point>();
    public int Number, Diameter;
    public string Text;
    public Rectangle Area;
    public float FontPx;
    public string Family;
    Bitmap mosaic;
    // Text height measured for Text, FontPx, Area.Width and Family; measuring is slow and Bounds is asked
    // on every mouse move.
    string measuredFor;
    int measured;

    public Mark(Tool type, Color ink, int w, Point p, Rectangle clip) {
        Type = type;
        Color = ink;
        Width = w;
        Clip = clip;
        Points.Add(p);
        Points.Add(p);
        FontPx = 12 + w * 2;
        Diameter = 22 + w * 2;
        Family = Glyphs.TextFamily;
    }
    Mark(Mark m) {
        Type = m.Type;
        Color = m.Color;
        Width = m.Width;
        Clip = m.Clip;
        Points = new List<Point>(m.Points);
        Number = m.Number;
        Diameter = m.Diameter;
        Text = m.Text;
        Area = m.Area;
        FontPx = m.FontPx;
        Family = m.Family;
        measuredFor = m.measuredFor;
        measured = m.measured;
        if (m.mosaic != null)
            mosaic = (Bitmap)m.mosaic.Clone();
    }
    public Mark Clone() {
        return new Mark(this);
    }
    public bool IsLine {
        get {
            return Type == Tool.Line || Type == Tool.Arrow;
        }
    }
    static int Clamp(int n, int lo, int hi) {
        return Math.Max(lo, Math.Min(n, hi));
    }
    // The box between two points, both included.
    public static Rectangle Inclusive(Point a, Point b) {
        return Rectangle.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X) + 1, Math.Max(a.Y, b.Y) + 1);
    }
    public void Update(Point p) {
        p = new Point(Clamp(p.X, Clip.Left, Clip.Right - 1), Clamp(p.Y, Clip.Top, Clip.Bottom - 1));
        if (Type == Tool.Pen)
            Points.Add(p);
        else
            Points[1] = p;
    }
    // A press without a drag: draws nothing, except a number.
    public bool IsClick {
        get {
            return Type != Tool.Number && Points.Count <= 2 && Points[0] == Points[Points.Count - 1];
        }
    }

    // Each block is the average of its pixels. Blocks are large enough that text under them cannot be read;
    // for passwords and other secrets the solid cover is still the safer choice.
    public static int BlockSize(int width) {
        return Math.Max(12, width * 5);
    }
    public void Pixelate(Bitmap src) {
        if (Type != Tool.Mosaic)
            return;
        if (mosaic != null) {
            mosaic.Dispose();
            mosaic = null;
        }
        var r = Rectangle.Intersect(Inclusive(Points[0], Points[1]), new Rectangle(Point.Empty, src.Size));
        if (r.Width < 1 || r.Height < 1)
            return;
        int block = BlockSize(Width);
        int bw = (r.Width + block - 1) / block, bh = (r.Height + block - 1) / block;
        var data = src.LockBits(r, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        int stride = data.Stride / 4;
        var px = new int[stride * r.Height];
        Marshal.Copy(data.Scan0, px, 0, px.Length);
        src.UnlockBits(data);
        mosaic = new Bitmap(bw, bh, PixelFormat.Format32bppArgb);
        for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++) {
                long sr = 0, sg = 0, sb = 0;
                int n = 0;
                for (int y = by * block; y < Math.Min(r.Height, (by + 1) * block); y++)
                    for (int x = bx * block; x < Math.Min(r.Width, (bx + 1) * block); x++) {
                        int c = px[y * stride + x];
                        sr += (c >> 16) & 255;
                        sg += (c >> 8) & 255;
                        sb += c & 255;
                        n++;
                    }
                mosaic.SetPixel(bx, by, Color.FromArgb((int)(sr / n), (int)(sg / n), (int)(sb / n)));
            }
    }
    public Font MakeFont() {
        return Glyphs.TextFont(Family, FontPx);
    }
    static readonly Bitmap measureBitmap = new Bitmap(1, 1);
    int TextHeight() {
        string key = (Text ?? "") + "\0" + FontPx + "\0" + Area.Width + "\0" + Family;
        if (key != measuredFor) {
            using (var g = Graphics.FromImage(measureBitmap))
                using (var f = MakeFont()) {
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    measured = (int)Math.Ceiling(g.MeasureString(Text ?? "", f, Area.Width + 2).Height);
                }
            measuredFor = key;
        }
        return measured;
    }

    // What the annotation covers, used for selecting and for the resize handles.
    public Rectangle Bounds {
        get {
            var a = Points[0];
            var end = Points[Points.Count - 1];
            switch (Type) {
            case Tool.Pen: {
                int l = Points.Min(p => p.X), t = Points.Min(p => p.Y), r = Points.Max(p => p.X), b = Points.Max(p => p.Y);
                var box = Rectangle.FromLTRB(l, t, r + 1, b + 1);
                box.Inflate(Width / 2, Width / 2);
                return box;
            }
            case Tool.Number:
                return new Rectangle(a.X - Diameter / 2, a.Y - Diameter / 2, Diameter, Diameter);
            case Tool.Text:
                return new Rectangle(Area.X, Area.Y, Area.Width, Math.Max(Area.Height, TextHeight()));
            default:
                return Inclusive(a, end);
            }
        }
    }
    static double SegmentDistance(Point p, Point a, Point b) {
        double dx = b.X - a.X, dy = b.Y - a.Y, len = dx * dx + dy * dy;
        double t = len == 0 ? 0 : Math.Max(0, Math.Min(1, ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len));
        double x = a.X + t * dx - p.X, y = a.Y + t * dy - p.Y;
        return Math.Sqrt(x * x + y * y);
    }
    // Lines and outlines are picked near the stroke, so a new shape can still be drawn inside an old one.
    public bool Hit(Point p, int tol) {
        int reach = tol + Width / 2;
        switch (Type) {
        case Tool.Line:
        case Tool.Arrow:
            return SegmentDistance(p, Points[0], Points[1]) <= reach;
        case Tool.Pen:
            for (int i = 1; i < Points.Count; i++)
                if (SegmentDistance(p, Points[i - 1], Points[i]) <= reach)
                    return true;
            return SegmentDistance(p, Points[0], Points[0]) <= reach;
        case Tool.Rect: {
            var r = Bounds;
            var outer = Rectangle.Inflate(r, reach, reach);
            var inner = Rectangle.Inflate(r, -reach, -reach);
            return outer.Contains(p) && !(inner.Width > 0 && inner.Height > 0 && inner.Contains(p));
        }
        case Tool.Ellipse: {
            var r = Bounds;
            double rx = r.Width / 2.0, ry = r.Height / 2.0;
            if (rx < 1 || ry < 1)
                return Rectangle.Inflate(r, reach, reach).Contains(p);
            double nx = (p.X - r.X - rx) / rx, ny = (p.Y - r.Y - ry) / ry;
            return Math.Abs(Math.Sqrt(nx * nx + ny * ny) - 1) * Math.Min(rx, ry) <= reach;
        }
        default:
            return Rectangle.Inflate(Bounds, tol, tol).Contains(p);
        }
    }
    // Lines have a handle at each end; everything else (numbers too) has eight box handles.
    public Point[] Handles() {
        if (IsLine)
            return new[] { Points[0], Points[1] };
        return BoxHandles(Bounds);
    }
    // Corners and side middles of a box, clockwise from the top left.
    public static Point[] BoxHandles(Rectangle b) {
        int l = b.Left, r = b.Right - 1, t = b.Top, bt = b.Bottom - 1, x = (l + r) / 2, y = (t + bt) / 2;
        return new[] { new Point(l, t), new Point(x, t), new Point(r, t), new Point(r, y), new Point(r, bt), new Point(x, bt), new Point(l, bt), new Point(l, y) };
    }
    public void MoveFrom(Mark origin, int dx, int dy, Bitmap src) {
        for (int i = 0; i < Points.Count; i++)
            Points[i] = new Point(origin.Points[i].X + dx, origin.Points[i].Y + dy);
        Area = origin.Area;
        Area.Offset(dx, dy);
        Clip = Rectangle.Union(Clip, Rectangle.Inflate(Bounds, Width, Width));
        Pixelate(src);
    }
    // Drag handle h of the original annotation to p.
    public void ResizeFrom(Mark origin, int h, Point p, Bitmap src) {
        if (origin.IsLine) {
            Points[h == 0 ? 0 : 1] = p;
            Clip = Rectangle.Union(Clip, Rectangle.Inflate(Bounds, Width, Width));
            return;
        }
        var b = origin.Bounds;
        int l = b.Left, t = b.Top, r = b.Right, bt = b.Bottom;
        if (h == 0 || h == 6 || h == 7)
            l = Math.Min(p.X, r - 4);
        if (h == 2 || h == 3 || h == 4)
            r = Math.Max(p.X + 1, l + 4);
        if (h == 0 || h == 1 || h == 2)
            t = Math.Min(p.Y, bt - 4);
        if (h == 4 || h == 5 || h == 6)
            bt = Math.Max(p.Y + 1, t + 4);
        var nb = Rectangle.FromLTRB(l, t, r, bt);
        if (Type == Tool.Number) {
            // A number stays a circle: its size follows the dragged side, or the larger side at a corner.
            Diameter = Math.Max(12, h == 1 || h == 5 ? nb.Height : h == 3 || h == 7 ? nb.Width : Math.Max(nb.Width, nb.Height));
            Points[0] = Points[1] = new Point(nb.Left + nb.Width / 2, nb.Top + nb.Height / 2);
            Clip = Rectangle.Union(Clip, Rectangle.Inflate(Bounds, 2, 2));
            return;
        }
        Func<Point, Point> map = q => new Point(
            nb.Left + (b.Width <= 1 ? 0 : (int)Math.Round((q.X - b.Left) * (double)nb.Width / b.Width)),
            nb.Top + (b.Height <= 1 ? 0 : (int)Math.Round((q.Y - b.Top) * (double)nb.Height / b.Height)));
        for (int i = 0; i < Points.Count; i++)
            Points[i] = map(origin.Points[i]);
        if (Type == Tool.Text) {
            // The text box gets the new width (text re-wraps) and at least the new height; the font stays.
            var a = map(origin.Area.Location);
            Area = new Rectangle(a.X, a.Y, Math.Max(8, nb.Right - a.X), Math.Max(8, nb.Bottom - a.Y));
        }
        Clip = Rectangle.Union(Clip, Rectangle.Inflate(Bounds, Width, Width));
        Pixelate(src);
    }
    public void Paint(Graphics g) {
        var state = g.Save();
        g.SetClip(Clip, CombineMode.Intersect);
        var a = Points[0];
        var end = Points[Points.Count - 1];
        var r = Inclusive(a, end);
        using (var pen = new Pen(Color, Width))
            using (var brush = new SolidBrush(Color)) {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                switch (Type) {
                case Tool.Pen:
                    pen.LineJoin = LineJoin.Round;
                    if (Points.Count > 1)
                        g.DrawLines(pen, Points.ToArray());
                    g.FillEllipse(brush, a.X - Width / 2, a.Y - Width / 2, Width, Width);
                    break;
                case Tool.Rect:
                    g.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
                    break;
                case Tool.Ellipse:
                    g.DrawEllipse(pen, r);
                    break;
                case Tool.Arrow:
                    using (var cap = new AdjustableArrowCap(4, 5)) {
                        pen.CustomEndCap = cap;
                        g.DrawLine(pen, a, end);
                    }
                    break;
                case Tool.Line:
                    g.DrawLine(pen, a, end);
                    break;
                case Tool.Cover:
                    g.FillRectangle(brush, r);
                    break;
                case Tool.Text:
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    using (var f = MakeFont())
                        g.DrawString(Text, f, brush, new RectangleF(Area.X, Area.Y, Area.Width + 2, Math.Max(Area.Height, Clip.Bottom - Area.Y)));
                    break;
                case Tool.Number: {
                    var circle = new Rectangle(a.X - Diameter / 2, a.Y - Diameter / 2, Diameter, Diameter);
                    g.FillEllipse(brush, circle);
                    using (var f = new Font("Segoe UI", Diameter * 0.55f, FontStyle.Bold, GraphicsUnit.Pixel))
                        using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                            g.DrawString(Number.ToString(), f, Color.GetBrightness() > 0.7f ? Brushes.Black : Brushes.White, circle, sf);
                    break;
                }
                case Tool.Mosaic:
                    if (mosaic == null) {
                        pen.DashStyle = DashStyle.Dot;
                        g.DrawRectangle(pen, r);
                    } else {
                        g.InterpolationMode = InterpolationMode.NearestNeighbor;
                        g.PixelOffsetMode = PixelOffsetMode.Half;
                        g.DrawImage(mosaic, r, new Rectangle(Point.Empty, mosaic.Size), GraphicsUnit.Pixel);
                    }
                    break;
                }
            }
        g.Restore(state);
    }
    public void Dispose() {
        if (mosaic != null) {
            mosaic.Dispose();
            mosaic = null;
        }
    }
}

// All annotations of one image, with undo and redo of every change (draw, move, resize, restyle, erase, crop).
sealed class MarkLayer : IDisposable {
    sealed class Snapshot {
        public List<Mark> Items;
        public Bitmap Base;
    }
    public readonly List<Mark> Items = new List<Mark>();
    readonly List<Snapshot> undo = new List<Snapshot>(), redo = new List<Snapshot>();
    public Mark Selected;
    // A text annotation being re-typed is hidden while its text box is open.
    public Mark Hidden;
    // The image under the annotations. Only the editor replaces it (crop); the caller owns the bitmaps.
    public Bitmap Base;
    public MarkLayer(Bitmap image) {
        Base = image;
    }
    public bool CanUndo {
        get {
            return undo.Count > 0;
        }
    }
    public bool CanRedo {
        get {
            return redo.Count > 0;
        }
    }
    Snapshot Snap() {
        return new Snapshot { Items = Items.Select(m => m.Clone()).ToList(), Base = Base };
    }
    static void Drop(List<Snapshot> list, int index) {
        foreach (var m in list[index].Items)
            m.Dispose();
        list.RemoveAt(index);
    }
    // Call before every change.
    public void Save() {
        undo.Add(Snap());
        while (redo.Count > 0)
            Drop(redo, 0);
        while (undo.Count > 60)
            Drop(undo, 0);
    }
    void Restore(Snapshot s) {
        foreach (var m in Items)
            m.Dispose();
        Items.Clear();
        Items.AddRange(s.Items);
        Base = s.Base;
        Selected = null;
        Hidden = null;
    }
    public bool Undo() {
        if (undo.Count == 0)
            return false;
        redo.Add(Snap());
        var s = undo[undo.Count - 1];
        undo.RemoveAt(undo.Count - 1);
        Restore(s);
        return true;
    }
    public bool Redo() {
        if (redo.Count == 0)
            return false;
        undo.Add(Snap());
        var s = redo[redo.Count - 1];
        redo.RemoveAt(redo.Count - 1);
        Restore(s);
        return true;
    }
    public void Add(Mark m) {
        Save();
        Items.Add(m);
        Selected = m;
        Renumber();
    }
    public void Remove(Mark m) {
        Items.Remove(m);
        if (Selected == m)
            Selected = null;
        m.Dispose();
        Renumber();
    }
    public void Clear() {
        foreach (var m in Items)
            m.Dispose();
        Items.Clear();
        Selected = null;
        Hidden = null;
        while (undo.Count > 0)
            Drop(undo, 0);
        while (redo.Count > 0)
            Drop(redo, 0);
    }
    public int NextNumber() {
        return 1 + Items.Count(m => m.Type == Tool.Number);
    }
    void Renumber() {
        int n = 1;
        foreach (var m in Items)
            if (m.Type == Tool.Number)
                m.Number = n++;
    }
    public Mark HitTest(Point p, int tol) {
        for (int i = Items.Count - 1; i >= 0; i--)
            if (Items[i] != Hidden && Items[i].Hit(p, tol))
                return Items[i];
        return null;
    }
    // Arrow keys move the selected annotation by one pixel.
    public bool Nudge(int dx, int dy) {
        if (Selected == null)
            return false;
        Save();
        var o = Selected.Clone();
        Selected.MoveFrom(o, dx, dy, Base);
        o.Dispose();
        return true;
    }
    // Ends re-typing a text annotation: new text, or removal when the text was cleared.
    public void FinishText(string text, Rectangle area, float px, Color color) {
        var m = Hidden;
        Hidden = null;
        if (m == null)
            return;
        Save();
        if (text.Trim().Length == 0) {
            Remove(m);
            return;
        }
        m.Text = text;
        m.Area = area;
        m.FontPx = px;
        m.Color = color;
        Selected = m;
    }
    public int HandleAt(Point p, int tol) {
        if (Selected == null)
            return -1;
        var hs = Selected.Handles();
        int best = -1;
        double near = double.MaxValue;
        for (int i = 0; i < hs.Length; i++) {
            if (Math.Abs(p.X - hs[i].X) > tol || Math.Abs(p.Y - hs[i].Y) > tol)
                continue;
            double dx = p.X - hs[i].X, dy = p.Y - hs[i].Y, dd = dx * dx + dy * dy;
            if (dd < near) {
                near = dd;
                best = i;
            }
        }
        // On a small annotation (a small number circle) the handles crowd the middle: a press nearer the
        // middle than any handle moves the annotation instead of resizing it.
        if (best >= 0 && !Selected.IsLine) {
            var b = Selected.Bounds;
            double cx = p.X - (b.Left + (b.Width - 1) / 2.0), cy = p.Y - (b.Top + (b.Height - 1) / 2.0);
            if (cx * cx + cy * cy < near)
                return -1;
        }
        return best;
    }
    public void Paint(Graphics g) {
        foreach (var m in Items)
            if (m != Hidden)
                m.Paint(g);
    }
    // The base image with every annotation painted in, as it will be copied or saved.
    public Bitmap Flatten() {
        var b = new Bitmap(Base.Width, Base.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(b)) {
            g.DrawImage(Base, new Rectangle(Point.Empty, Base.Size));
            Paint(g);
        }
        return b;
    }
    // Dashed box and handles around the selected annotation, drawn in screen space: screen = offset + image * scale.
    public void PaintSelection(Graphics g, float sx, float sy, float ox, float oy) {
        if (Selected == null)
            return;
        var state = g.Save();
        g.ResetTransform();
        g.ResetClip();
        Func<Point, PointF> s = p => new PointF(ox + p.X * sx, oy + p.Y * sy);
        if (!Selected.IsLine) {
            var b = Selected.Bounds;
            var a = s(b.Location);
            var z = s(new Point(b.Right, b.Bottom));
            using (var pen = new Pen(Glyphs.Accent, 1) {
            DashStyle = DashStyle.Dash
        })
            g.DrawRectangle(pen, a.X - 2, a.Y - 2, z.X - a.X + 3, z.Y - a.Y + 3);
        }
        int k = Glyphs.Px(4);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        foreach (var h in Selected.Handles()) {
            var c = s(h);
            Glyphs.Handle(g, new RectangleF(c.X - k, c.Y - k, k * 2, k * 2));
        }
        g.Restore(state);
    }
    public void Dispose() {
        Clear();
    }
}

// Mouse handling shared by the overlay, the pin and the editor: grab a handle to resize, grab an annotation
// to move it, or wipe annotations away with the eraser. Points are in image pixels.
sealed class MarkDrag {
    readonly MarkLayer layer;
    Mark origin;
    Point start;
    int handle;
    bool saved, active, erasing;
    public MarkDrag(MarkLayer l) {
        layer = l;
    }
    // Returns true when the press landed on the selected annotation's handle or on any annotation.
    public bool Begin(Point p, int tol) {
        int h = layer.HandleAt(p, tol);
        if (h < 0) {
            var hit = layer.HitTest(p, tol);
            if (hit == null) {
                layer.Selected = null;
                return false;
            }
            layer.Selected = hit;
        }
        handle = h;
        start = p;
        origin = layer.Selected.Clone();
        saved = false;
        active = true;
        return true;
    }
    public void Move(Point p) {
        if (!active || layer.Selected == null)
            return;
        // The undo step is taken at the first real movement, so a plain click (select only) adds none.
        if (!saved) {
            if (p == start)
                return;
            layer.Save();
            saved = true;
        }
        if (handle < 0)
            layer.Selected.MoveFrom(origin, p.X - start.X, p.Y - start.Y, layer.Base);
        else
            layer.Selected.ResizeFrom(origin, handle, p, layer.Base);
    }
    public void End() {
        active = false;
        if (origin != null) {
            origin.Dispose();
            origin = null;
        }
    }
    public void BeginErase(Point p, int tol) {
        erasing = true;
        saved = false;
        Erase(p, tol);
    }
    // Removes every annotation the eraser touches; one drag is one undo step.
    public bool Erase(Point p, int tol) {
        if (!erasing)
            return false;
        var hit = layer.HitTest(p, tol);
        if (hit == null)
            return false;
        if (!saved) {
            layer.Save();
            saved = true;
        }
        layer.Remove(hit);
        return true;
    }
    public void EndErase() {
        erasing = false;
    }
}
