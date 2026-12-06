using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

// The screenshot overlay: a frozen picture of the desktop where the user picks an area and annotates it.
partial class Picker {
    // What the left mouse button is doing right now.
    enum Gesture { None, Select, Move, Resize, Text, Draw, Annotation }

    static readonly Color LabelBack = Color.FromArgb(232, 32, 36, 44);
    static readonly Color Veil = Color.FromArgb(100, 0, 0, 0);
    static readonly Tool[] mainTools = { Tool.Move, Tool.Rect, Tool.Ellipse, Tool.Arrow, Tool.Pen, Tool.Mosaic, Tool.Text, Tool.Number, Tool.Eraser };
    static readonly Tool[] moreTools = { Tool.Line, Tool.Cover };

    readonly Bitmap frame;
    readonly Annotator ann;
    readonly Rectangle desktop;
    readonly ToolStrip bar, palette;
    readonly Dictionary<Tool, ToolStripButton> toolButtons = new Dictionary<Tool, ToolStripButton>();
    ToolStripButton undoButton, redoButton;
    Rectangle selection, original, textDrag, hintAt, painted;
    Point anchor, pointer;
    Gesture gesture;
    Tool tool = Tool.Move;
    string hint;
    bool selected;
    int handle;

    public Picker(Bitmap b, Rectangle bounds, int captureMode) {
        frame = b;
        desktop = bounds;
        ann = new Annotator(this, b, () => ImageView.Identity);
        ann.Changed += Sync;
        // While drawing, only the selected area and its frame change.
        ann.Repaint = delegate {
            Invalidate(painted);
            Invalidate(Decor());
        };
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        Bounds = bounds;
        TopMost = true;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        KeyPreview = true;
        Cursor = Cursors.Cross;
        Font = Glyphs.UiFont(9f, FontStyle.Regular);
        ReadWindows(bounds);
        bar = Bars.Strip(Font, false);
        palette = Bars.Strip(Font, false);
        foreach (var strip in new[] { bar, palette }) {
            // Tooltips of a topmost full-screen form can be hidden behind it, so the overlay draws its own.
            strip.ShowItemToolTips = false;
            strip.Padding = new Padding(Glyphs.Px(5), Glyphs.Px(4), Glyphs.Px(5), Glyphs.Px(4));
            strip.Visible = false;
            Controls.Add(strip);
        }
        foreach (var t in mainTools) {
            var it = t;
            toolButtons[t] = Bars.Icon(bar, Glyphs.Make(Tools.Name(t), Glyphs.Ink), Tools.Tip(t), 34, delegate {
                Choose(it);
            });
        }
        var more = new ToolStripDropDownButton {
            Image = Glyphs.Make("更多", Glyphs.Ink), ToolTipText = L.T("更多工具"), ImageScaling = ToolStripItemImageScaling.None,
            DisplayStyle = ToolStripItemDisplayStyle.Image, ShowDropDownArrow = false, AutoSize = false, Size = new Size(Glyphs.Px(34), Glyphs.Px(34))
        };
        foreach (var t in moreTools) {
            var it = t;
            more.DropDownItems.Add(L.T(Tools.Name(t)), Glyphs.Make(Tools.Name(t), Glyphs.Ink), delegate {
                Choose(it);
            });
        }
        more.DropDownItems.Add(new ToolStripSeparator());
        more.DropDownItems.Add(L.T("滚动长截图"), null, delegate {
            Live(false);
        });
        more.DropDownItems.Add(L.T("横向滚动截图"), null, delegate {
            Live(false, true);
        });
        more.DropDownItems.Add(L.T("录制 GIF"), null, delegate {
            Live(true);
        });
        more.DropDownItems.Add(L.T("提取文字 OCR"), null, delegate {
            Recognize();
        });
        more.DropDownItems.Add(L.T("识别表格"), Glyphs.Make("表格", Glyphs.Ink), delegate {
            RecognizeTable();
        });
        more.DropDown.Font = Font;
        bar.Items.Add(more);
        bar.Items.Add(new ToolStripSeparator());
        undoButton = Bars.Icon(bar, Glyphs.Make("撤销", Glyphs.Ink), L.T("撤销"), 34, delegate {
            ann.Travel(false);
        });
        redoButton = Bars.Icon(bar, Glyphs.Make("重做", Glyphs.Ink), L.T("重做"), 34, delegate {
            ann.Travel(true);
        });
        bar.Items.Add(new ToolStripSeparator());
        Bars.Icon(bar, Glyphs.Make("钉在桌面", Glyphs.Ink), L.T("钉在桌面"), 34, delegate {
            Finish("pin");
        });
        Bars.Icon(bar, Glyphs.Make("保存", Glyphs.Ink), L.T("保存"), 34, delegate {
            Finish("save");
        });
        Bars.Icon(bar, Glyphs.Make("取消", Glyphs.Ink), L.T("取消"), 34, Close);
        Bars.Done(bar, "完成 · 复制", 34, delegate {
            Finish("copy");
        });
        ann.AddPalette(palette, 30);
        foreach (var strip in new[] { bar, palette })
            foreach (ToolStripItem item in strip.Items)
                Hint(item);
        Shown += delegate {
            Bounds = desktop;
            Activate();
            pointer = PointToClient(MousePosition);
            if (captureMode == 2) {
                selection = new Rectangle(Point.Empty, frame.Size);
                LockSelection();
            } else
                Hover(pointer);
        };
        FormClosed += delegate {
            ann.Dispose();
        };
    }
    // Used by OCR, scroll capture and GIF before they start.
    void CommitText() {
        ann.CommitText();
    }
    void Hint(ToolStripItem item) {
        if (string.IsNullOrEmpty(item.ToolTipText))
            return;
        item.MouseEnter += delegate {
            var old = HintBox();
            hint = item.ToolTipText;
            var r = item.Bounds;
            r.Offset(item.Owner.Location);
            hintAt = r;
            Invalidate(old);
            Invalidate(HintBox());
        };
        item.MouseLeave += delegate {
            if (hint == item.ToolTipText) {
                var old = HintBox();
                hint = null;
                Invalidate(old);
            }
        };
    }
    // Only the hint's own area is repainted; repainting the whole overlay is slow on large desktops.
    Rectangle HintBox() {
        if (hint == null || !bar.Visible)
            return Rectangle.Empty;
        var sz = TextRenderer.MeasureText(hint, Font);
        int w = sz.Width + Glyphs.Px(14), h = sz.Height + Glyphs.Px(8);
        int top = Math.Min(bar.Top, palette.Visible ? palette.Top : bar.Top);
        int bottom = Math.Max(bar.Bottom, palette.Visible ? palette.Bottom : bar.Bottom);
        int y = top - h - Glyphs.Px(6);
        if (y < 0)
            y = bottom + Glyphs.Px(6);
        var box = new Rectangle(Clamp(hintAt.Left + hintAt.Width / 2 - w / 2, 0, Math.Max(0, ClientSize.Width - w)), y, w, h);
        box.Inflate(2, 2);
        return box;
    }
    void Choose(Tool t) {
        ann.CommitText();
        tool = t;
        ShowBars();
        Focus();
        Sync();
    }
    void Sync() {
        undoButton.Enabled = ann.Layer.CanUndo;
        redoButton.Enabled = ann.Layer.CanRedo;
        foreach (var pair in toolButtons)
            pair.Value.Checked = selected && pair.Key == tool;
        if (gesture == Gesture.None && selected)
            ShowBars();
        Invalidate();
    }
    void Hover(Point p) {
        selection = windows.Find(r => r.Contains(p));
        if (selection.IsEmpty) {
            selection = Screen.FromPoint(PointToScreen(p)).Bounds;
            selection.Offset(-desktop.X, -desktop.Y);
        }
    }
    static int Clamp(int n, int lo, int hi) {
        return Math.Max(lo, Math.Min(n, hi));
    }
    Point Limit(Point p) {
        return new Point(Clamp(p.X, 0, frame.Width - 1), Clamp(p.Y, 0, frame.Height - 1));
    }
    int HitHandle(Point p) {
        var hs = Mark.BoxHandles(selection);
        int k = Glyphs.Px(6);
        for (int i = 0; i < hs.Length; i++)
            if (Math.Abs(p.X - hs[i].X) <= k && Math.Abs(p.Y - hs[i].Y) <= k)
                return i;
        return -1;
    }
    void ShowBars() {
        bool on = selected && gesture == Gesture.None;
        hint = null;
        bar.Visible = on;
        palette.Visible = on && (tool != Tool.Move || ann.Layer.Selected != null);
        if (on) {
            bar.PerformLayout();
            palette.PerformLayout();
            PositionBar();
        }
    }
    void PositionBar() {
        Rectangle screen = Screen.FromPoint(PointToScreen(new Point(selection.Right - 1, selection.Bottom - 1))).Bounds;
        screen.Offset(-desktop.X, -desktop.Y);
        int gap = Glyphs.Px(8);
        int x = Clamp(selection.Right - bar.Width, screen.Left, screen.Right - bar.Width);
        int y = selection.Bottom + gap;
        bool below = true;
        if (y + bar.Height > screen.Bottom) {
            y = selection.Top - bar.Height - gap;
            below = false;
        }
        if (y < screen.Top) {
            y = screen.Bottom - bar.Height - gap;
            below = false;
        }
        bar.Location = new Point(x, y);
        Round(bar);
        if (palette.Visible) {
            int py = below ? y + bar.Height + Glyphs.Px(6) : y - palette.Height - Glyphs.Px(6);
            if (py < screen.Top || py + palette.Height > screen.Bottom)
                py = below ? y - palette.Height - Glyphs.Px(6) : y + bar.Height + Glyphs.Px(6);
            palette.Location = new Point(Clamp(x, screen.Left, screen.Right - palette.Width), py);
            Round(palette);
        }
    }
    static void Round(ToolStrip strip) {
        var old = strip.Region;
        using (var path = Glyphs.Round(new RectangleF(0, 0, strip.Width, strip.Height), Glyphs.Px(8)))
            strip.Region = new Region(path);
        if (old != null)
            old.Dispose();
    }
    // A click that just misses the toolbars must not throw away the selection.
    bool NearBars(Point p) {
        foreach (var s in new[] { bar, palette }) {
            if (!s.Visible)
                continue;
            var r = s.Bounds;
            r.Inflate(Glyphs.Px(12), Glyphs.Px(12));
            if (r.Contains(p))
                return true;
        }
        return false;
    }
    void LockSelection() {
        selected = true;
        gesture = Gesture.None;
        Sync();
    }
    void ResetArea() {
        ann.DropText();
        ann.Layer.Clear();
        selected = false;
        gesture = Gesture.None;
        Capture = false;
        bar.Hide();
        palette.Hide();
        tool = Tool.Move;
        Hover(pointer);
        Sync();
    }

    protected override void OnMouseDown(MouseEventArgs e) {
        if (e.Button == MouseButtons.Right) {
            // Right click steps back: the text box, then the selected annotation, then the area.
            // Annotations are only thrown away after asking, since undo cannot bring them back.
            if (ann.Typing)
                ann.DropText();
            else if (ann.Unselect())
                ShowBars();
            else if (selected) {
                if (ann.Layer.Items.Count == 0 || Desk.Discard(this, "放弃已画的标注，重新选择区域吗？"))
                    ResetArea();
            } else
                Close();
            return;
        }
        if (e.Button != MouseButtons.Left)
            return;
        bool typing = ann.Typing;
        ann.CommitText();
        pointer = anchor = Limit(e.Location);
        original = selection;
        if (!selected)
            gesture = Gesture.Select;
        else if ((tool != Tool.Eraser || selection.Contains(pointer)) && ann.Press(pointer, tool))
            gesture = Gesture.Annotation;
        else if ((handle = HitHandle(pointer)) >= 0)
            gesture = Gesture.Resize;
        else if (!selection.Contains(pointer)) {
            if (NearBars(pointer) || ann.Layer.Items.Count > 0)
                return;
            ResetArea();
            Hover(pointer);
            original = selection;
            gesture = Gesture.Select;
        } else if (tool == Tool.Move)
            gesture = Gesture.Move;
        else if (tool == Tool.Text) {
            if (typing)
                return;
            gesture = Gesture.Text;
            textDrag = new Rectangle(pointer, new Size(1, 1));
        } else {
            gesture = Gesture.Draw;
            ann.BeginShape(tool, pointer, selection);
        }
        bar.Visible = palette.Visible = false;
        hint = null;
        Capture = true;
        Invalidate();
    }
    protected override void OnMouseMove(MouseEventArgs e) {
        pointer = Limit(e.Location);
        switch (gesture) {
        case Gesture.Select:
            if (Math.Abs(pointer.X - anchor.X) + Math.Abs(pointer.Y - anchor.Y) > 3)
                selection = Mark.Inclusive(anchor, pointer);
            break;
        case Gesture.Move:
            selection = original;
            selection.Offset(Clamp(pointer.X - anchor.X, -original.Left, frame.Width - original.Right), Clamp(pointer.Y - anchor.Y, -original.Top, frame.Height - original.Bottom));
            break;
        case Gesture.Resize: {
            var fixedPoint = Mark.BoxHandles(original)[(handle + 4) % 8];
            Point p = pointer;
            if (handle == 1 || handle == 5)
                selection = Rectangle.FromLTRB(original.Left, Math.Min(p.Y, fixedPoint.Y), original.Right, Math.Max(p.Y, fixedPoint.Y) + 1);
            else if (handle == 3 || handle == 7)
                selection = Rectangle.FromLTRB(Math.Min(p.X, fixedPoint.X), original.Top, Math.Max(p.X, fixedPoint.X) + 1, original.Bottom);
            else
                selection = Mark.Inclusive(fixedPoint, p);
            break;
        }
        case Gesture.Text:
            textDrag = Rectangle.Intersect(Mark.Inclusive(anchor, pointer), selection);
            break;
        case Gesture.Draw:
        case Gesture.Annotation:
            ann.DragTo(pointer);
            break;
        default:
            if (!selected)
                Hover(pointer);
            break;
        }
        if (selected && gesture == Gesture.None)
            Cursor = HoverCursor();
        // Repaint only what changed: where the selection and magnifier were, and where they are now.
        if (!selected || gesture != Gesture.None) {
            Invalidate(painted);
            Invalidate(Decor());
        }
    }
    Cursor HoverCursor() {
        bool inside = selection.Contains(pointer);
        if (tool == Tool.Eraser && inside)
            return Cursors.Hand;
        var c = ann.CursorAt(pointer);
        if (c != null)
            return c;
        int h = HitHandle(pointer);
        if (h >= 0)
            return Annotator.HandleCursor(h);
        if (inside && tool == Tool.Move)
            return Cursors.SizeAll;
        return inside && tool == Tool.Text ? Cursors.IBeam : Cursors.Cross;
    }
    protected override void OnMouseUp(MouseEventArgs e) {
        if (e.Button != MouseButtons.Left || gesture == Gesture.None)
            return;
        OnMouseMove(e);
        Capture = false;
        var done = gesture;
        gesture = Gesture.None;
        if (done == Gesture.Annotation)
            ann.Release();
        else if (done == Gesture.Draw)
            ann.FinishShape();
        LockSelection();
        if (done == Gesture.Text) {
            ann.StartText(textDrag, selection);
            textDrag = Rectangle.Empty;
        }
    }
    protected override void OnMouseDoubleClick(MouseEventArgs e) {
        if (!selected || e.Button != MouseButtons.Left)
            return;
        // Double-click a text annotation to change its words; elsewhere in the area (move tool) to finish.
        if (ann.ReEdit(Limit(e.Location)))
            return;
        if (tool == Tool.Move && selection.Contains(e.Location))
            Finish("copy");
    }

    // The area the selection frame, its handles, its size label, the text box being dragged and the magnifier cover.
    Rectangle Decor() {
        var r = Rectangle.Empty;
        if (selection.Width > 0 && selection.Height > 0)
            r = Rectangle.FromLTRB(selection.Left - Glyphs.Px(10), selection.Top - Glyphs.Px(44), Math.Max(selection.Right, selection.Left + Glyphs.Px(240)) + Glyphs.Px(10), selection.Bottom + Glyphs.Px(10));
        if (!textDrag.IsEmpty)
            r = Union(r, Rectangle.Inflate(textDrag, 4, 4));
        if (!selected || gesture == Gesture.Resize)
            r = Union(r, Lens(Limit(pointer)));
        return r;
    }
    static Rectangle Union(Rectangle a, Rectangle b) {
        return a.IsEmpty ? b : Rectangle.Union(a, b);
    }
    Rectangle Lens(Point p) {
        int lw = Glyphs.Px(120), lh = Glyphs.Px(80), ih = Glyphs.Px(24);
        int x = Clamp(p.X + 20, 0, frame.Width - lw - 1), y = Clamp(p.Y + 22, 0, frame.Height - lh - ih - 2);
        return new Rectangle(x - 1, y - 1, lw + 2, lh + ih + 5);
    }
    // The selected area with its annotations painted in.
    Bitmap Result() {
        var b = new Bitmap(selection.Width, selection.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(b)) {
            g.TranslateTransform(-selection.X, -selection.Y);
            g.DrawImageUnscaled(frame, 0, 0);
            ann.Layer.Paint(g);
        }
        return b;
    }
    void Finish(string kind) {
        if (!selected)
            return;
        ann.CommitText();
        using (var b = Result()) {
            if (kind == "copy") {
                if (!Desk.CopyImage(b, PointToScreen(selection.Location)))
                    return;
                Desk.AutoSave(b);
            } else if (kind == "save") {
                if (!Desk.Save(b, this))
                    return;
            } else {
                Desk.AutoSave(b);
                var at = PointToScreen(selection.Location);
                Glyphs.Use(at);
                new Pin((Bitmap)b.Clone(), at).Show();
            }
        }
        Close();
    }
    protected override bool ProcessCmdKey(ref Message msg, Keys key) {
        if (ann.Typing)
            return ann.Key(key) || base.ProcessCmdKey(ref msg, key);
        if (key == Keys.Escape) {
            if (ann.Unselect())
                ShowBars();
            else if (ann.Layer.Items.Count == 0 || Desk.Discard(this, "放弃这次截图和已画的标注吗？"))
                Close();
            return true;
        }
        if (!selected || gesture != Gesture.None)
            return base.ProcessCmdKey(ref msg, key);
        if (ann.Key(key))
            return true;
        switch (key) {
        case Keys.Enter:
        case Keys.Control | Keys.C:
            Finish("copy");
            return true;
        case Keys.Control | Keys.S:
            Finish("save");
            return true;
        case Keys.Control | Keys.P:
            Finish("pin");
            return true;
        case Keys.Left:
        case Keys.Right:
        case Keys.Up:
        case Keys.Down:
            // No annotation selected: the arrow keys move the area.
            selection.Offset(Clamp(key == Keys.Left ? -1 : key == Keys.Right ? 1 : 0, -selection.Left, frame.Width - selection.Right),
                             Clamp(key == Keys.Up ? -1 : key == Keys.Down ? 1 : 0, -selection.Top, frame.Height - selection.Bottom));
            PositionBar();
            Invalidate();
            return true;
        }
        return base.ProcessCmdKey(ref msg, key);
    }

    void Shadow(Graphics g, Control c) {
        if (!c.Visible)
            return;
        for (int i = 1; i <= 4; i++) {
            var r = c.Bounds;
            r.Inflate(i, i);
            r.Offset(0, 1);
            Glyphs.FillRound(g, r, Glyphs.Px(8) + i, Color.FromArgb(16, 0, 0, 0));
        }
    }
    void Badge(Graphics g, string text, Rectangle box) {
        Glyphs.FillRound(g, box, Glyphs.Px(4), LabelBack);
        TextRenderer.DrawText(g, text, Font, box, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics;
        // Only the part being repainted is drawn, and the dark veil only over that part.
        var clip = Rectangle.Intersect(e.ClipRectangle, new Rectangle(Point.Empty, frame.Size));
        g.CompositingMode = CompositingMode.SourceCopy;
        g.DrawImage(frame, clip, clip, GraphicsUnit.Pixel);
        g.CompositingMode = CompositingMode.SourceOver;
        using (var veil = new SolidBrush(Veil))
            using (var outside = new Region(clip)) {
                outside.Exclude(selection);
                g.FillRegion(veil, outside);
            }
        if (selection.Width > 0 && selection.Height > 0) {
            var state = g.Save();
            g.SetClip(selection);
            ann.Paint(g, false);
            g.Restore(state);
            using (var pen = new Pen(Glyphs.Accent, 2))
                g.DrawRectangle(pen, selection.X, selection.Y, selection.Width - 1, selection.Height - 1);
            if (selected) {
                int k = Glyphs.Px(4);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                foreach (var p in Mark.BoxHandles(selection))
                    Glyphs.Handle(g, new RectangleF(p.X - k, p.Y - k, k * 2, k * 2));
                g.SmoothingMode = SmoothingMode.None;
                if (gesture != Gesture.Draw)
                    ann.Layer.PaintSelection(g, 1, 1, 0, 0);
            }
            string size = selection.Width + " × " + selection.Height;
            var sz = TextRenderer.MeasureText(size, Font);
            int th = sz.Height + Glyphs.Px(6);
            int ty = selection.Top - th - Glyphs.Px(4) < 0 ? selection.Top + Glyphs.Px(4) : selection.Top - th - Glyphs.Px(4);
            Badge(g, size, new Rectangle(selection.Left, ty, sz.Width + Glyphs.Px(12), th));
        }
        if (!textDrag.IsEmpty)
            using (var pen = new Pen(Glyphs.Accent, 1.5f) {
            DashStyle = DashStyle.Dash
        })
        g.DrawRectangle(pen, textDrag.X, textDrag.Y, textDrag.Width - 1, textDrag.Height - 1);
        Shadow(g, bar);
        Shadow(g, palette);
        if (hint != null && bar.Visible) {
            var box = HintBox();
            box.Inflate(-2, -2);
            Badge(g, hint, box);
        }
        if (!selected || gesture == Gesture.Resize)
            PaintLens(g);
        // What is on screen now; the next mouse move repaints this area and the new one.
        painted = Decor();
    }
    // The magnifier with the colour and position under the mouse.
    void PaintLens(Graphics g) {
        var p = Limit(pointer);
        int lw = Glyphs.Px(120), lh = Glyphs.Px(80), ih = Glyphs.Px(24);
        var lr = Lens(p);
        int x = lr.X + 1, y = lr.Y + 1;
        var lens = new Rectangle(x, y, lw, lh);
        g.FillRectangle(Brushes.Black, lens);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(frame, lens, new Rectangle(p.X - 9, p.Y - 6, 19, 13), GraphicsUnit.Pixel);
        g.PixelOffsetMode = PixelOffsetMode.Default;
        using (var cross = new Pen(Color.FromArgb(160, Glyphs.Accent))) {
            g.DrawLine(cross, x + lw / 2, y, x + lw / 2, y + lh - 1);
            g.DrawLine(cross, x, y + lh / 2, x + lw - 1, y + lh / 2);
        }
        g.DrawRectangle(Pens.White, x, y, lw - 1, lh - 1);
        var c = frame.GetPixel(p.X, p.Y);
        Badge(g, string.Format("#{0:X2}{1:X2}{2:X2}   {3}, {4}", c.R, c.G, c.B, p.X, p.Y), new Rectangle(x, y + lh + 2, lw, ih));
    }
}
