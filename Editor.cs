using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

class Surface : Panel {
    public Surface() {
        DoubleBuffered = true;
        ResizeRedraw = true;
        SetStyle(ControlStyles.Selectable, true);
    }
}

// The image editor window: opens after a scroll capture, or from a pin's menu. It can zoom, scroll and crop.
// Annotations stay editable (select, move, resize, erase) until copied, saved or pinned; cropping paints
// them in. Every bitmap the editor creates is freed when it closes.
class Editor : Form {
    static readonly Tool[] editTools = { Tool.Move, Tool.Pen, Tool.Line, Tool.Arrow, Tool.Rect, Tool.Ellipse, Tool.Text, Tool.Number, Tool.Mosaic, Tool.Cover, Tool.Eraser, Tool.Crop };
    readonly Annotator ann;
    readonly List<Bitmap> bases = new List<Bitmap>();
    Bitmap doc {
        get {
            return ann.Layer.Base;
        }
    }
    readonly Surface canvas = new Surface();
    readonly ToolStrip strip = new ToolStrip(), palette = new ToolStrip(), actions = new ToolStrip();
    readonly ToolStripStatusLabel info = new ToolStripStatusLabel();
    readonly Dictionary<Tool, ToolStripButton> toolButtons = new Dictionary<Tool, ToolStripButton>();
    ToolStripButton undoButton, redoButton, zoomLabel;
    readonly Point origin;
    // Opened from this pin: "Update pin" replaces its image. That image is already safe in the pin,
    // so closing without saving needs no question.
    readonly Pin existing;
    // The image has not been copied, saved or pinned yet, so closing asks first.
    bool dirty;
    Tool tool;
    Size shownSize;
    // View: scale is screen pixels per image pixel. fitMode 1 fits the whole image, 2 fits the short side
    // (long screenshots fill the width and scroll), 0 is a zoom the user chose.
    readonly Panel host = new Panel();
    readonly HScrollBar hbar = new HScrollBar();
    readonly VScrollBar vbar = new VScrollBar();
    double scale = 1;
    int fitMode = 1;
    bool panning, space;
    Point panFrom, panStart;

    public Editor(Bitmap b, Point pos, Pin pin = null) {
        ann = new Annotator(canvas, b, ImageViewNow);
        ann.Changed += AfterChange;
        bases.Add(b);
        origin = pos;
        existing = pin;
        dirty = pin == null;
        shownSize = b.Size;
        Icon = Home.AppIcon;
        Text = L.T("截图编辑");
        KeyPreview = true;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        var work = Screen.FromPoint(pos).WorkingArea;
        Size = new Size(Math.Min(Glyphs.Px(1040), work.Width), Math.Min(Glyphs.Px(720), work.Height));
        MinimumSize = new Size(Glyphs.Px(420), Glyphs.Px(250));
        Font = Glyphs.UiFont(9f, FontStyle.Regular);
        var status = new StatusStrip { BackColor = Color.FromArgb(246, 247, 249) };
        status.Items.Add(info);
        canvas.Dock = DockStyle.Fill;
        canvas.BackColor = Color.FromArgb(36, 40, 47);
        canvas.Cursor = Cursors.Cross;
        foreach (var s in new[] { strip, palette, actions }) {
            s.GripStyle = ToolStripGripStyle.Hidden;
            s.Renderer = new FlatRenderer();
            s.BackColor = Color.White;
            s.Padding = new Padding(Glyphs.Px(6), Glyphs.Px(3), Glyphs.Px(6), Glyphs.Px(3));
            s.ImageScalingSize = new Size(Glyphs.Px(24), Glyphs.Px(24));
        }
        foreach (var t in editTools) {
            var it = t;
            string name = t == Tool.Move ? "移动画面" : Tools.Name(t);
            var button = Add(strip, name, Tools.Name(t), delegate {
                SelectTool(it);
            });
            button.ToolTipText = t == Tool.Move ? L.T(name) : Tools.Tip(t);
            toolButtons[t] = button;
        }
        // The same colours, widths and text sizes as the screenshot toolbar and the pin.
        ann.AddPalette(palette, 28);
        undoButton = Add(actions, "撤销", "撤销", delegate {
            ann.Travel(false);
        });
        redoButton = Add(actions, "重做", "重做", delegate {
            ann.Travel(true);
        });
        actions.Items.Add(new ToolStripSeparator());
        Add(actions, "复制", "复制", Copy);
        Add(actions, "保存…", "保存", SaveAs);
        Add(actions, pin == null ? "贴到桌面" : "更新贴图", "钉在桌面", Stick);
        actions.Items.Add(new ToolStripSeparator());
        var smaller = Add(actions, "缩小", "缩小", delegate {
            ZoomAt(scale / 1.25, Middle());
        });
        smaller.DisplayStyle = ToolStripItemDisplayStyle.Image;
        smaller.ToolTipText = L.T("缩小 (Ctrl+滚轮)");
        zoomLabel = new ToolStripButton("100%") {
            AutoSize = false, Width = Glyphs.Px(56), ToolTipText = L.T("点击显示原始大小 (Ctrl+1)")
        };
        zoomLabel.Click += delegate {
            ZoomAt(1, Middle());
        };
        actions.Items.Add(zoomLabel);
        var bigger = Add(actions, "放大", "放大", delegate {
            ZoomAt(scale * 1.25, Middle());
        });
        bigger.DisplayStyle = ToolStripItemDisplayStyle.Image;
        bigger.ToolTipText = L.T("放大 (Ctrl+滚轮)");
        Add(actions, "适应窗口", "适应窗口", delegate {
            Refit(1);
        }).ToolTipText = L.T("显示整张图片 (Ctrl+0)");
        hbar.Dock = DockStyle.Bottom;
        vbar.Dock = DockStyle.Right;
        host.Dock = DockStyle.Fill;
        host.Controls.Add(canvas);
        host.Controls.Add(vbar);
        host.Controls.Add(hbar);
        hbar.ValueChanged += delegate {
            AfterView();
        };
        vbar.ValueChanged += delegate {
            AfterView();
        };
        Controls.Add(host);
        Controls.Add(status);
        Controls.Add(palette);
        Controls.Add(strip);
        Controls.Add(actions);
        // Long screenshots open filling the width (or height, if horizontal) so they can be read and scrolled.
        fitMode = Math.Max(doc.Width, doc.Height) > 2.5 * Math.Min(doc.Width, doc.Height) ? 2 : 1;
        canvas.MouseWheel += Wheel;
        Shown += delegate {
            Reframe();
        };
        canvas.MouseEnter += delegate {
            if (!ann.Typing && ActiveForm == this)
                canvas.Focus();
        };
        KeyDown += (s, e) => {
            if (e.KeyCode == Keys.Space && !ann.Typing && !(ActiveControl is TextBox)) {
                if (!space) {
                    space = true;
                    canvas.Cursor = Cursors.SizeAll;
                }
                e.Handled = e.SuppressKeyPress = true;
            }
        };
        KeyUp += (s, e) => {
            if (e.KeyCode == Keys.Space && space) {
                space = false;
                canvas.Cursor = ToolCursor();
            }
        };
        canvas.MouseDoubleClick += (s, e) => {
            if (e.Button == MouseButtons.Left)
                ann.ReEdit(Pixel(e.Location));
        };
        canvas.Paint += PaintCanvas;
        canvas.MouseDown += Begin;
        canvas.MouseMove += MovePen;
        canvas.MouseUp += End;
        canvas.Resize += delegate {
            if (fitMode != 0)
                scale = FitScale(fitMode);
            UpdateBars();
            AfterView();
        };
        // The mouse was taken away mid-gesture (another window, Alt+Tab): end it cleanly.
        canvas.MouseCaptureChanged += delegate {
            if (!canvas.Capture) {
                panning = false;
                if (ann.Busy)
                    ann.Cancel();
            }
        };
        SelectTool(Tool.Arrow);
        FormClosing += (s, e) => {
            if (dirty && e.CloseReason == CloseReason.UserClosing && !Desk.Discard(this, "这张图片还没有复制、保存或贴到桌面。确定关闭吗？"))
                e.Cancel = true;
        };
        FormClosed += delegate {
            ann.Dispose();
            foreach (var x in bases)
                x.Dispose();
        };
    }
    // A toolbar button with icon and text; glyph is the icon name.
    static ToolStripButton Add(ToolStrip bar, string name, string glyph, Action act) {
        var b = new ToolStripButton(L.T(name)) {
            Image = Glyphs.Make(glyph, Glyphs.Ink), ImageScaling = ToolStripItemImageScaling.None, DisplayStyle = ToolStripItemDisplayStyle.ImageAndText,
            Padding = new Padding(Glyphs.Px(2), Glyphs.Px(2), Glyphs.Px(4), Glyphs.Px(2))
        };
        b.Click += delegate {
            act();
        };
        bar.Items.Add(b);
        return b;
    }
    // A message in the status bar that stays until the next tool change, e.g. the long screenshot summary.
    public void Note(string text) {
        info.Text = text;
    }
    public bool Dirty {
        get {
            return dirty;
        }
    }
    // Annotations, undo state or the image changed. After crop or undo the image size changes: refit.
    void AfterChange() {
        undoButton.Enabled = ann.Layer.CanUndo;
        redoButton.Enabled = ann.Layer.CanRedo;
        if (doc.Size != shownSize) {
            shownSize = doc.Size;
            RefreshInfo();
            Reframe();
        }
        canvas.Invalidate();
    }
    Rectangle Whole() {
        return new Rectangle(Point.Empty, doc.Size);
    }
    void SelectTool(Tool t) {
        ann.CommitText();
        tool = t;
        foreach (var pair in toolButtons)
            pair.Value.Checked = pair.Key == t;
        canvas.Cursor = ToolCursor();
        RefreshInfo();
    }
    Cursor ToolCursor() {
        switch (tool) {
        case Tool.Move:
            return Cursors.SizeAll;
        case Tool.Eraser:
            return Cursors.Hand;
        case Tool.Text:
            return Cursors.IBeam;
        default:
            return Cursors.Cross;
        }
    }
    Cursor HoverCursor(Point ip) {
        if (tool == Tool.Move || tool == Tool.Eraser || tool == Tool.Crop)
            return ToolCursor();
        return ann.CursorAt(ip) ?? ToolCursor();
    }
    void RefreshInfo() {
        string name = tool == Tool.Move ? "移动画面" : Tools.Name(tool);
        string how = tool == Tool.Text ? "拖出文字框后输入，Enter 写入，Shift+Enter 换行" : tool == Tool.Move ? "拖动画面查看" : "按住左键拖动";
        info.Text = doc.Width + " × " + doc.Height + " px     " + L.T(name) + "  ·  " + L.T(how) + "     " + L.T("Ctrl+滚轮 缩放 · 滚轮 / 空格+拖动 移动画面") + "     Ctrl+Z " + L.T("撤销");
    }

    // ---- View: zoom and scroll ----
    Rectangle View() {
        int w = Math.Max(1, (int)Math.Round(doc.Width * scale)), h = Math.Max(1, (int)Math.Round(doc.Height * scale));
        int x = w <= canvas.Width ? (canvas.Width - w) / 2 : -hbar.Value;
        int y = h <= canvas.Height ? (canvas.Height - h) / 2 : -vbar.Value;
        return new Rectangle(x, y, w, h);
    }
    ImageView ImageViewNow() {
        var v = View();
        return new ImageView { X = v.X, Y = v.Y, Kx = (double)v.Width / doc.Width, Ky = (double)v.Height / doc.Height };
    }
    double FitScale(int how) {
        double fw = (double)Math.Max(1, canvas.Width - 16) / doc.Width, fh = (double)Math.Max(1, canvas.Height - 16) / doc.Height;
        double k = how == 1 ? Math.Min(fw, fh) : doc.Height >= doc.Width ? fw : fh;
        return Math.Max(0.02, Math.Min(1, k));
    }
    void Refit(int how) {
        fitMode = how;
        scale = FitScale(how);
        UpdateBars();
        Pan(hbar, 0);
        Pan(vbar, 0);
        AfterView();
    }
    // After crop or undo the image size changes; keep the fit mode, or keep the zoom.
    void Reframe() {
        if (fitMode != 0)
            scale = FitScale(fitMode);
        UpdateBars();
        AfterView();
    }
    void UpdateBars() {
        SetBar(hbar, (int)Math.Round(doc.Width * scale), canvas.Width);
        SetBar(vbar, (int)Math.Round(doc.Height * scale), canvas.Height);
    }
    static void SetBar(ScrollBar b, int content, int view) {
        if (content <= view || view <= 0) {
            b.Value = 0;
            b.Enabled = false;
            return;
        }
        b.Minimum = 0;
        b.Maximum = content - 1;
        b.LargeChange = view;
        b.SmallChange = Math.Max(1, view / 10);
        b.Enabled = true;
        b.Value = Math.Max(0, Math.Min(b.Value, content - view));
    }
    static void Pan(ScrollBar b, int value) {
        if (b.Enabled)
            b.Value = Math.Max(0, Math.Min(value, b.Maximum - b.LargeChange + 1));
    }
    void AfterView() {
        if (zoomLabel != null)
            zoomLabel.Text = (int)Math.Round(scale * 100) + "%";
        ann.PlaceText();
        canvas.Invalidate();
    }
    Point Middle() {
        return new Point(canvas.Width / 2, canvas.Height / 2);
    }
    // Zoom keeping the image point under p (the mouse, or the centre) where it is.
    void ZoomAt(double next, Point p) {
        next = Math.Max(0.05, Math.Min(8, next));
        var v = View();
        double dx = (p.X - v.X) / scale, dy = (p.Y - v.Y) / scale;
        scale = next;
        fitMode = 0;
        UpdateBars();
        Pan(hbar, (int)Math.Round(dx * scale - p.X));
        Pan(vbar, (int)Math.Round(dy * scale - p.Y));
        AfterView();
    }
    void Wheel(object sender, MouseEventArgs e) {
        if ((ModifierKeys & Keys.Control) != 0) {
            ZoomAt(e.Delta > 0 ? scale * 1.25 : scale / 1.25, e.Location);
            return;
        }
        bool sideways = (ModifierKeys & Keys.Shift) != 0 || !vbar.Enabled;
        var b = sideways ? (ScrollBar)hbar : vbar;
        Pan(b, b.Value - e.Delta * Glyphs.Px(100) / 120);
    }
    // A point on the canvas as an image pixel.
    Point Pixel(Point p) {
        var r = View();
        return new Point(Math.Max(0, Math.Min(doc.Width - 1, (int)((p.X - r.X) * (double)doc.Width / r.Width))),
                         Math.Max(0, Math.Min(doc.Height - 1, (int)((p.Y - r.Y) * (double)doc.Height / r.Height))));
    }
    void PaintCanvas(object sender, PaintEventArgs e) {
        var r = View();
        var g = e.Graphics;
        float kx = (float)r.Width / doc.Width, ky = (float)r.Height / doc.Height;
        var state = g.Save();
        g.TranslateTransform(r.X, r.Y);
        g.ScaleTransform(kx, ky);
        // Draw only the part of the image that is on screen; zoomed in, pixels stay sharp.
        if (scale >= 1) {
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
        }
        var seen = Rectangle.Intersect(Whole(), new Rectangle((int)Math.Floor(-r.X / kx) - 1, (int)Math.Floor(-r.Y / ky) - 1, (int)(canvas.Width / kx) + 3, (int)(canvas.Height / ky) + 3));
        if (seen.Width > 0 && seen.Height > 0)
            g.DrawImage(doc, seen, seen, GraphicsUnit.Pixel);
        g.Restore(state);
        g.SetClip(r);
        ann.Paint(g, true);
    }

    // ---- Mouse ----
    void Begin(object sender, MouseEventArgs e) {
        if (!ann.Typing)
            canvas.Focus();
        // Middle button, Space + left button, or the move tool drag the view.
        if (e.Button == MouseButtons.Middle || (e.Button == MouseButtons.Left && (space || tool == Tool.Move))) {
            panning = true;
            panFrom = e.Location;
            panStart = new Point(hbar.Value, vbar.Value);
            canvas.Capture = true;
            return;
        }
        if (e.Button != MouseButtons.Left)
            return;
        Point p = Pixel(e.Location);
        if (ann.Typing) {
            ann.CommitText();
            if (tool == Tool.Text)
                return;
        }
        // Erase, or move / resize the annotation (or the selected one's handle) under the mouse.
        if (ann.Press(p, tool)) {
            canvas.Capture = true;
            return;
        }
        if (!View().Contains(e.Location)) {
            canvas.Invalidate();
            return;
        }
        // Text and crop show a blue box while dragging; the others show the annotation itself.
        if (tool == Tool.Text || tool == Tool.Crop)
            ann.BeginShape(Tool.Rect, Glyphs.Accent, 2, p, Whole());
        else
            ann.BeginShape(tool, p, Whole());
        canvas.Capture = true;
    }
    void MovePen(object sender, MouseEventArgs e) {
        if (panning) {
            Pan(hbar, panStart.X - (e.X - panFrom.X));
            Pan(vbar, panStart.Y - (e.Y - panFrom.Y));
            return;
        }
        var p = Pixel(e.Location);
        if (!ann.DragTo(p) && e.Button == MouseButtons.None && !space)
            canvas.Cursor = HoverCursor(p);
    }
    void End(object sender, MouseEventArgs e) {
        if (panning) {
            panning = false;
            canvas.Capture = false;
            return;
        }
        if (ann.Release()) {
            canvas.Capture = false;
            return;
        }
        if (ann.Pending == null || e.Button != MouseButtons.Left)
            return;
        ann.DragTo(Pixel(e.Location));
        if (tool == Tool.Text || tool == Tool.Crop) {
            var box = ann.TakeShape();
            var r = box.Bounds;
            box.Dispose();
            canvas.Capture = false;
            if (tool == Tool.Text)
                ann.StartText(r, Whole());
            else if (r.Width > 1 && r.Height > 1)
                Crop(r);
            return;
        }
        ann.FinishShape();
        canvas.Capture = false;
    }
    // Cropping paints the annotations into the image first; undo brings the uncropped image and annotations back.
    void Crop(Rectangle r) {
        r = Rectangle.Intersect(r, Whole());
        if (r.Width < 2 || r.Height < 2)
            return;
        var layer = ann.Layer;
        Bitmap cut;
        using (var flat = layer.Flatten())
            cut = flat.Clone(r, PixelFormat.Format32bppArgb);
        layer.Save();
        foreach (var x in layer.Items)
            x.Dispose();
        layer.Items.Clear();
        layer.Selected = null;
        layer.Base = cut;
        bases.Add(cut);
        AfterChange();
    }

    // ---- Results ----
    void SaveAs() {
        ann.CommitText();
        using (var f = ann.Layer.Flatten())
            if (Desk.Save(f, this))
                dirty = false;
    }
    void Copy() {
        ann.CommitText();
        using (var f = ann.Layer.Flatten()) {
            if (!Desk.CopyImage(f, PointToScreen(Point.Empty)))
                return;
            Desk.AutoSave(f);
        }
        info.Text = L.T("已复制图片");
        dirty = false;
    }
    void Stick() {
        ann.CommitText();
        var b = ann.Layer.Flatten();
        Desk.AutoSave(b);
        if (existing != null && !existing.IsDisposed)
            existing.Replace(b);
        else {
            Glyphs.Use(origin);
            new Pin(b, origin).Show();
        }
        dirty = false;
        Close();
    }
    protected override bool ProcessCmdKey(ref Message msg, Keys key) {
        if (ann.Typing)
            return ann.Key(key) || base.ProcessCmdKey(ref msg, key);
        if (ann.Key(key))
            return true;
        switch (key) {
        case Keys.Control | Keys.C:
            Copy();
            return true;
        case Keys.Control | Keys.S:
            SaveAs();
            return true;
        case Keys.Control | Keys.P:
            Stick();
            return true;
        case Keys.Control | Keys.D0:
        case Keys.Control | Keys.NumPad0:
            Refit(1);
            return true;
        case Keys.Control | Keys.D1:
        case Keys.Control | Keys.NumPad1:
            ZoomAt(1, Middle());
            return true;
        case Keys.Control | Keys.Oemplus:
        case Keys.Control | Keys.Add:
            ZoomAt(scale * 1.25, Middle());
            return true;
        case Keys.Control | Keys.OemMinus:
        case Keys.Control | Keys.Subtract:
            ZoomAt(scale / 1.25, Middle());
            return true;
        case Keys.Escape:
            if (ann.Busy) {
                canvas.Capture = false;
                ann.Cancel();
            } else if (!ann.Unselect())
                Close();
            return true;
        }
        return base.ProcessCmdKey(ref msg, key);
    }
}
