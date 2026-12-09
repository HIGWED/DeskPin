using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// A floating tool window that never takes focus, so typing stays on the pin.
class ToolWindow : Form {
    public ToolWindow() {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.White;
        DoubleBuffered = true;
    }
    protected override void OnPaint(PaintEventArgs e) {
        using (var p = new Pen(Color.FromArgb(214, 219, 226)))
            e.Graphics.DrawRectangle(p, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }
    protected override bool ShowWithoutActivation {
        get {
            return true;
        }
    }
    protected override CreateParams CreateParams {
        get {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 | 0x80;
            return cp;
        }
    }
    protected override void WndProc(ref Message m) {
        base.WndProc(ref m);
        if (m.Msg == 0x21)
            m.Result = (IntPtr)3;
    }
}

// Desktop pin. A single click opens the toolbar and the image is edited in place.
class Pin : Form {
    static readonly Tool[] editTools = { Tool.Move, Tool.Rect, Tool.Ellipse, Tool.Arrow, Tool.Line, Tool.Pen, Tool.Mosaic, Tool.Cover, Tool.Text, Tool.Number, Tool.Eraser };
    // Every open pin, for the tray menu (show / hide all and the question when quitting).
    public static readonly List<Pin> Open = new List<Pin>();

    Bitmap doc;
    // Annotations stay for the pin's whole life, so they can be changed or undone after editing ends
    // and the pin is opened again. Copy and save paint them into the image.
    readonly Annotator ann;
    double zx, zy;
    // Moving the pin, or resizing it from an edge (edge: 1 left, 2 right, 4 top, 8 bottom).
    Point grab, initial, press;
    bool dragging, moved, clickThrough, holdTools;
    int edge;
    Rectangle startBounds, textDrag;
    Point textAnchor;
    bool sizingText;
    // The toolbar while editing.
    ToolWindow tools;
    ToolStripLabel percent;
    ToolStripButton undoButton, redoButton;
    readonly Dictionary<Tool, ToolStripButton> toolButtons = new Dictionary<Tool, ToolStripButton>();
    Tool tool = Tool.Move;
    // Window layer: 0 always on top (default), 1 like a normal window, 2 behind normal windows, just above the desktop.
    static readonly string[] LevelNames = { "始终置顶", "普通层级", "置于底层" };
    int level;
    bool ordering;
    readonly ToolStripMenuItem[] levels = new ToolStripMenuItem[3];

    bool Editing {
        get {
            return tools != null;
        }
    }
    ImageView View() {
        return new ImageView { Kx = zx, Ky = zy };
    }
    // The image as it would be copied or saved, annotations included.
    public Bitmap Flat() {
        return ann.Layer.Items.Count > 0 ? ann.Layer.Flatten() : (Bitmap)doc.Clone();
    }
    Rectangle Whole {
        get {
            return new Rectangle(Point.Empty, doc.Size);
        }
    }

    public Pin(Bitmap b, Point pos) {
        doc = b;
        ann = new Annotator(this, doc, View);
        ann.Changed += Sync;
        Icon = Home.AppIcon;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        Text = L.T("桌面贴图");
        TopMost = true;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        ResizeRedraw = true;
        KeyPreview = true;
        Cursor = Cursors.SizeAll;
        Font = Glyphs.UiFont(9f, FontStyle.Regular);
        var area = Screen.FromPoint(pos).WorkingArea;
        zx = zy = Math.Min(1, Math.Min((double)area.Width / b.Width, (double)area.Height / b.Height));
        ResizePin();
        Location = new Point(Math.Max(area.Left, Math.Min(pos.X, area.Right - Width)), Math.Max(area.Top, Math.Min(pos.Y, area.Bottom - Height)));
        var menu = new ContextMenuStrip { Font = Font };
        // Size is changed by dragging the edges or with the wheel, so the menu keeps only the essentials.
        menu.Items.Add(L.T("编辑贴图"), null, delegate {
            BeginEdit();
        });
        // The full editor (scrolling, zoom, crop), as after a scroll capture. "Update pin" there puts the result back here.
        menu.Items.Add(L.T("在编辑窗口打开"), null, delegate {
            OpenEditor();
        });
        menu.Items.Add(L.T("复制"), null, delegate {
            Copy();
        });
        menu.Items.Add(L.T("另存为…"), null, delegate {
            Save();
        });
        menu.Items.Add(new ToolStripSeparator());
        // One submenu replaces the old "置顶" item, so the menu does not get longer.
        var order = new ToolStripMenuItem(L.T("层级"));
        for (int i = 0; i < LevelNames.Length; i++) {
            int n = i;
            levels[i] = new ToolStripMenuItem(L.T(LevelNames[i]), null, delegate {
                SetLevel(n, true);
            }) { Checked = i == level };
            order.DropDownItems.Add(levels[i]);
        }
        levels[0].ShortcutKeyDisplayString = "Ctrl+T";
        menu.Items.Add(order);
        var fade = new ToolStripMenuItem(L.T("不透明度"));
        foreach (int pct in new[] { 100, 80, 60, 40 }) {
            int n = pct;
            fade.DropDownItems.Add(new ToolStripMenuItem(n + "%", null, delegate {
                SetOpacity(n / 100.0);
            }));
        }
        fade.DropDownOpening += delegate {
            foreach (ToolStripMenuItem it in fade.DropDownItems)
                it.Checked = it.Text == Math.Round(Opacity * 100) + "%";
        };
        menu.Items.Add(fade);
        menu.Items.Add(L.T("鼠标穿透（从托盘菜单取消）"), null, delegate {
            SetClickThrough(true);
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(L.T("关闭贴图"), null, delegate {
            Close();
        });
        ContextMenuStrip = menu;
        Move += delegate {
            Place();
        };
        Resize += delegate {
            Place();
        };
        Open.Add(this);
        FormClosed += delegate {
            Open.Remove(this);
            EndEdit();
            // A closed pin can be brought back from the tray menu, so closing by accident loses nothing.
            if (!PinStore.Exiting) {
                using (var flat = Flat())
                    PinStore.RememberClosed(flat);
                Toast.Pop(L.T("贴图已关闭。可在托盘菜单「贴图 → 恢复关闭的贴图」找回。"), Location, Toast.Busy, 2600);
            }
            ann.Dispose();
            doc.Dispose();
            menu.Dispose();
            Font.Dispose();
        };
    }
    void OpenEditor() {
        ann.CommitText();
        EndEdit();
        Desk.Edit(Flat(), Location, null, this);
    }
    // The image comes back from the editor: same place and zoom, annotations already painted in.
    public void Replace(Bitmap b) {
        EndEdit();
        var old = doc;
        doc = b;
        ann.Reset(doc);
        old.Dispose();
        zx = ClampX(zx);
        zy = ClampY(zy);
        ResizePin();
        Invalidate();
        if (!Visible)
            Show();
        Activate();
    }
    public static void ShowAll(bool show) {
        foreach (var p in Open.ToArray()) {
            if (!show)
                p.EndEdit();
            p.Visible = show;
            if (show && p.clickThrough)
                p.SetClickThrough(false);
        }
    }
    void SetOpacity(double o) {
        Opacity = clickThrough ? Math.Min(o, 0.99) : o;
    }
    // Mouse clicks pass through the pin to the window behind it. "Show all pins" in the tray turns it off.
    void SetClickThrough(bool on) {
        EndEdit();
        clickThrough = on;
        if (on && Opacity > 0.9)
            Opacity = 0.9;
        else if (!on && Opacity >= 0.9)
            Opacity = 1;
        UpdateStyles();
        if (on)
            Toast.Pop(L.T("贴图已设为鼠标穿透。在托盘菜单「贴图 → 显示全部贴图」可取消。"), Location, Toast.Busy, 3200);
    }

    // ---- Size ----
    void ResizePin() {
        Size = new Size(Math.Max(1, (int)Math.Round(doc.Width * zx)), Math.Max(1, (int)Math.Round(doc.Height * zy)));
    }
    Point Middle() {
        return new Point(ClientSize.Width / 2, ClientSize.Height / 2);
    }
    // Width and height scale separately: the wheel scales both, Shift+wheel or the left/right edges change
    // only the width, Alt+wheel or the top/bottom edges change only the height.
    void Zoom(double factor, Point at) {
        Stretch(zx * factor, zy * factor, at);
    }
    // Scale around a point of the pin so the pixel under it stays still.
    void Stretch(double nx, double ny, Point at) {
        ann.CommitText();
        nx = ClampX(nx);
        ny = ClampY(ny);
        if (Math.Abs(nx - zx) < 1e-6 && Math.Abs(ny - zy) < 1e-6)
            return;
        double ix = at.X / zx, iy = at.Y / zy;
        var screen = PointToScreen(at);
        zx = nx;
        zy = ny;
        ResizePin();
        Location = new Point(screen.X - (int)Math.Round(ix * zx), screen.Y - (int)Math.Round(iy * zy));
        ShowPercent();
        Invalidate();
    }
    void ShowPercent() {
        if (percent != null)
            percent.Text = Math.Abs(zx - zy) < 0.005 ? Math.Round(zx * 100) + "%" : Math.Round(zx * 100) + "×" + Math.Round(zy * 100) + "%";
    }
    // Windows will not make a window larger than its max track size. Scaling past that would stretch the
    // image to a smaller window than expected and put marks in the wrong place, so each axis stops there.
    static double ClampZoom(double z, int windowMax, int imageSize) {
        double max = (double)windowMax / imageSize;
        return Math.Max(Math.Min(0.1, max), Math.Min(Math.Min(8, max), z));
    }
    double ClampX(double z) {
        return ClampZoom(z, SystemInformation.MaxWindowTrackSize.Width, doc.Width);
    }
    double ClampY(double z) {
        return ClampZoom(z, SystemInformation.MaxWindowTrackSize.Height, doc.Height);
    }
    int EdgeAt(Point p) {
        int k = Glyphs.Px(6), e = 0;
        if (Width < k * 4 || Height < k * 4)
            return 0;
        if (p.X < k)
            e |= 1;
        else if (p.X >= Width - k)
            e |= 2;
        if (p.Y < k)
            e |= 4;
        else if (p.Y >= Height - k)
            e |= 8;
        return e;
    }
    static Cursor EdgeCursor(int e) {
        if (e == 5 || e == 10)
            return Cursors.SizeNWSE;
        if (e == 6 || e == 9)
            return Cursors.SizeNESW;
        return (e & 3) != 0 ? Cursors.SizeWE : Cursors.SizeNS;
    }
    // Drag an edge to stretch one direction; drag a corner to change both freely.
    void ResizeFromEdge() {
        Point m = MousePosition;
        int dx = m.X - grab.X, dy = m.Y - grab.Y;
        var r = startBounds;
        if ((edge & 3) != 0) {
            int w = (edge & 1) != 0 ? r.Width - dx : r.Width + dx;
            zx = ClampX(Math.Max(16, w) / (double)doc.Width);
            int nw = Math.Max(1, (int)Math.Round(doc.Width * zx));
            r.X = (edge & 1) != 0 ? startBounds.Right - nw : r.X;
            r.Width = nw;
        }
        if ((edge & 12) != 0) {
            int h = (edge & 4) != 0 ? r.Height - dy : r.Height + dy;
            zy = ClampY(Math.Max(16, h) / (double)doc.Height);
            int nh = Math.Max(1, (int)Math.Round(doc.Height * zy));
            r.Y = (edge & 4) != 0 ? startBounds.Bottom - nh : r.Y;
            r.Height = nh;
        }
        Bounds = r;
        ShowPercent();
        Invalidate();
    }
    // A point on the pin as an image pixel.
    Point Image(Point c) {
        return new Point(Math.Max(0, Math.Min(doc.Width - 1, (int)(c.X / zx))), Math.Max(0, Math.Min(doc.Height - 1, (int)(c.Y / zy))));
    }
    Cursor ToolCursor() {
        if (!Editing || tool == Tool.Move)
            return Cursors.SizeAll;
        return tool == Tool.Text ? Cursors.IBeam : tool == Tool.Eraser ? Cursors.Hand : Cursors.Cross;
    }
    Cursor HoverCursor(Point c) {
        if (Editing && tool != Tool.Eraser) {
            var over = ann.CursorAt(Image(c));
            if (over != null)
                return over;
        }
        return ToolCursor();
    }

    // ---- Editing toolbar ----
    void BeginEdit() {
        if (Editing)
            return;
        Glyphs.Use(PointToScreen(Middle()));
        tools = new ToolWindow { TopMost = level == 0, Font = Font };
        var bar = Bars.Strip(Font, true);
        var palette = Bars.Strip(Font, true);
        foreach (var t in editTools) {
            var it = t;
            toolButtons[t] = Bars.Icon(bar, Glyphs.Make(Tools.Name(t), Glyphs.Ink), t == Tool.Move ? L.T("移动") : Tools.Tip(t), 32, delegate {
                Choose(it);
            });
        }
        bar.Items.Add(new ToolStripSeparator());
        undoButton = Bars.Icon(bar, Glyphs.Make("撤销", Glyphs.Ink), L.T("撤销"), 32, delegate {
            ann.Travel(false);
        });
        redoButton = Bars.Icon(bar, Glyphs.Make("重做", Glyphs.Ink), L.T("重做"), 32, delegate {
            ann.Travel(true);
        });
        bar.Items.Add(new ToolStripSeparator());
        Bars.Icon(bar, Glyphs.Make("复制", Glyphs.Ink), L.T("复制"), 32, Copy);
        Bars.Icon(bar, Glyphs.Make("保存", Glyphs.Ink), L.T("保存"), 32, Save);
        Bars.Done(bar, "完成", 32, EndEdit).ToolTipText = L.T("完成编辑");
        ann.AddPalette(palette, 28);
        palette.Items.Add(new ToolStripSeparator());
        Bars.Icon(palette, Glyphs.Make("缩小", Glyphs.Ink), L.T("缩小"), 28, delegate {
            BarZoom(1 / 1.25);
        });
        percent = new ToolStripLabel("") {
            AutoSize = false, Width = Glyphs.Px(76), ToolTipText = L.T("点击恢复原始大小")
        };
        percent.Click += delegate {
            holdTools = true;
            try {
                Stretch(1, 1, Middle());
            } finally {
                holdTools = false;
            }
        };
        palette.Items.Add(percent);
        Bars.Icon(palette, Glyphs.Make("放大", Glyphs.Ink), L.T("放大"), 28, delegate {
            BarZoom(1.25);
        });
        tools.Controls.Add(bar);
        tools.Controls.Add(palette);
        bar.PerformLayout();
        palette.PerformLayout();
        EventHandler relayout = delegate {
            Arrange(bar, palette);
        };
        bar.SizeChanged += relayout;
        palette.SizeChanged += relayout;
        Arrange(bar, palette);
        Choose(Tool.Rect);
        ShowPercent();
        Place();
        tools.Show(this);
        Arrange(bar, palette);
        Activate();
        StackTools();
        Invalidate();
    }
    // Stack the two rows and size the window from their real sizes, which can change after the window is shown.
    void Arrange(ToolStrip bar, ToolStrip palette) {
        if (tools == null)
            return;
        bar.Location = new Point(1, 1);
        palette.Location = new Point(1, bar.Bottom);
        var size = new Size(Math.Max(bar.Width, palette.Width) + 2, bar.Height + palette.Height + 2);
        if (tools.ClientSize != size) {
            tools.ClientSize = size;
            Place();
        }
        tools.Invalidate();
    }
    void Choose(Tool t) {
        ann.CommitText();
        tool = t;
        Cursor = ToolCursor();
        Sync();
    }
    void Sync() {
        if (undoButton != null) {
            undoButton.Enabled = ann.Layer.CanUndo;
            redoButton.Enabled = ann.Layer.CanRedo;
        }
        foreach (var pair in toolButtons)
            pair.Value.Checked = pair.Key == tool;
        Invalidate();
    }
    // Zooming from the toolbar keeps the toolbar still, so repeated clicks land on the same button.
    void BarZoom(double factor) {
        holdTools = true;
        try {
            Zoom(factor, Middle());
        } finally {
            holdTools = false;
        }
    }
    void Place() {
        if (tools == null || holdTools)
            return;
        var area = Screen.FromControl(this).WorkingArea;
        int gap = Glyphs.Px(6);
        int x = Math.Max(area.Left, Math.Min(Right - tools.Width, area.Right - tools.Width));
        int y = Bottom + gap;
        if (y + tools.Height > area.Bottom)
            y = Top - tools.Height - gap;
        if (y < area.Top)
            y = Math.Max(area.Top, Math.Min(Bottom, area.Bottom) - tools.Height - gap);
        tools.Location = new Point(x, y);
    }
    void EndEdit() {
        if (!Editing)
            return;
        ann.CommitText();
        ann.Cancel();
        ann.Layer.Selected = null;
        ann.RemovePalette();
        var t = tools;
        tools = null;
        percent = null;
        undoButton = redoButton = null;
        toolButtons.Clear();
        t.Close();
        t.Dispose();
        tool = Tool.Move;
        Cursor = Cursors.SizeAll;
        Invalidate();
    }
    // ---- Layer ----
    [DllImport("user32")]
    static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32")]
    static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32")]
    static extern int GetWindowLong(IntPtr h, int index);
    static readonly IntPtr HWND_TOP = IntPtr.Zero, HWND_BOTTOM = (IntPtr)1, HWND_TOPMOST = (IntPtr)(-1);
    const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, GW_HWNDFIRST = 0, GW_HWNDNEXT = 2, GW_HWNDPREV = 3;
    static bool IsTopMost(IntPtr h) {
        return (GetWindowLong(h, -20) & 0x8) != 0;
    }
    // Our own z-order changes pass through WndProc untouched.
    void Order(IntPtr after) {
        ordering = true;
        try {
            SetWindowPos(Handle, after, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        } finally {
            ordering = false;
        }
    }
    void SetLevel(int n, bool announce) {
        level = n;
        for (int i = 0; i < levels.Length; i++)
            levels[i].Checked = i == n;
        ordering = true;
        try {
            TopMost = n == 0;
        } finally {
            ordering = false;
        }
        if (n == 1) {
            Order(HWND_TOP);
            Activate();
        } else if (n == 2)
            Order(HWND_BOTTOM);
        StackTools();
        if (announce)
            Note(n == 0 ? "已设为始终置顶" : n == 1 ? "已设为普通层级" : "已置于底层");
    }
    // Ctrl+Up: in front of everything in its layer. A pin behind other windows comes back as a normal window.
    void ToFront() {
        if (level == 2)
            SetLevel(1, false);
        else {
            Order(level == 0 ? HWND_TOPMOST : HWND_TOP);
            Activate();
            StackTools();
        }
        Note("已提到最前");
    }
    // Ctrl+Down: behind the other pins of the same layer, without leaving the layer.
    void ToBack() {
        var same = Stack().Where(p => p.level == level).ToList();
        if (same.Count == 0 || same[same.Count - 1] == this) {
            Note(same.Count < 2 ? "这一层没有其他贴图" : "已经在其他贴图后面");
            return;
        }
        Order(same[same.Count - 1].Handle);
        StackTools();
        Note("已放到其他贴图后面");
    }
    // Open pins from front to back.
    List<Pin> Stack() {
        var pins = new Dictionary<IntPtr, Pin>();
        foreach (var p in Open)
            if (p.IsHandleCreated && p.Visible)
                pins[p.Handle] = p;
        var list = new List<Pin>();
        Pin hit;
        for (IntPtr h = GetWindow(Handle, GW_HWNDFIRST); h != IntPtr.Zero; h = GetWindow(h, GW_HWNDNEXT))
            if (pins.TryGetValue(h, out hit))
                list.Add(hit);
        return list;
    }
    // The edit toolbar sits right above the pin in z-order, so it is never left floating over a covered pin.
    void StackTools() {
        if (tools == null || !IsHandleCreated || !tools.IsHandleCreated)
            return;
        bool top = level == 0;
        if (tools.TopMost != top)
            tools.TopMost = top;
        IntPtr above = GetWindow(Handle, GW_HWNDPREV);
        if (above == tools.Handle)
            return;
        if (above != IntPtr.Zero && !top && IsTopMost(above))
            above = HWND_TOP;
        SetWindowPos(tools.Handle, above, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }
    void Note(string zh) {
        Toast.Pop(L.T(zh), Location, Toast.Busy, 1200, Bounds);
    }
    protected override void WndProc(ref Message m) {
        // WM_WINDOWPOSCHANGING: a pin behind other windows can still be clicked, dragged and edited,
        // but Windows may not lift it when it is clicked or activated.
        int flagsAt = IntPtr.Size * 2 + 16;
        if (m.Msg == 0x46 && level == 2 && !ordering)
            Marshal.WriteInt32(m.LParam, flagsAt, Marshal.ReadInt32(m.LParam, flagsAt) | (int)SWP_NOZORDER);
        base.WndProc(ref m);
        // WM_WINDOWPOSCHANGED with a z-order change: bring the toolbar along.
        if (m.Msg == 0x47 && tools != null && !ordering && (Marshal.ReadInt32(m.LParam, flagsAt) & (int)SWP_NOZORDER) == 0)
            StackTools();
    }

    void Copy() {
        ann.CommitText();
        using (var b = Flat())
            Desk.CopyImage(b, Location);
    }
    void Save() {
        ann.CommitText();
        using (var b = Flat())
            Desk.Save(b, this);
    }

    // ---- Painting ----
    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics;
        g.InterpolationMode = Math.Min(zx, zy) >= 1 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(doc, ClientRectangle, Whole, GraphicsUnit.Pixel);
        g.PixelOffsetMode = PixelOffsetMode.Default;
        ann.Paint(g, Editing);
        if (sizingText) {
            var r = View().ToWindow(textDrag);
            using (var pen = new Pen(Glyphs.Accent, 1.5f) {
            DashStyle = DashStyle.Dash
        })
            g.DrawRectangle(pen, r);
        }
        if (Editing)
            using (var pen = new Pen(Glyphs.Accent, 2))
                g.DrawRectangle(pen, 1, 1, ClientSize.Width - 2, ClientSize.Height - 2);
        else
            Outline(g);
    }
    // A dark outer line and a light inner line, so the pin's edge shows on light and dark backgrounds alike.
    // It is drawn on screen only: copying and saving use the image itself.
    void Outline(Graphics g) {
        int w = ClientSize.Width, h = ClientSize.Height;
        if (w < 4 || h < 4)
            return;
        using (var dark = new Pen(Color.FromArgb(70, 70, 70)))
            g.DrawRectangle(dark, 0, 0, w - 1, h - 1);
        using (var light = new Pen(Color.FromArgb(200, 255, 255, 255)))
            g.DrawRectangle(light, 1, 1, w - 3, h - 3);
    }
    // The system drop shadow lifts the pin off whatever is behind it.
    // WS_EX_TRANSPARENT on the layered window lets the mouse through while click-through is on.
    protected override CreateParams CreateParams {
        get {
            var cp = base.CreateParams;
            cp.ClassStyle |= 0x20000;
            if (clickThrough)
                cp.ExStyle |= 0x80000 | 0x20;
            return cp;
        }
    }

    // ---- Mouse and keys ----
    protected override void OnMouseDoubleClick(MouseEventArgs e) {
        if (e.Button != MouseButtons.Left)
            return;
        if (!Editing)
            BeginEdit();
        else
            ann.ReEdit(Image(e.Location));
    }
    protected override void OnMouseDown(MouseEventArgs e) {
        if (e.Button != MouseButtons.Left)
            return;
        bool typing = ann.Typing;
        ann.CommitText();
        press = MousePosition;
        moved = false;
        if ((edge = EdgeAt(e.Location)) != 0) {
            grab = MousePosition;
            startBounds = Bounds;
            Capture = true;
            return;
        }
        var p = Image(e.Location);
        // Erase, or grab an annotation (or a handle of the selected one) to move or resize it.
        if (Editing && ann.Press(p, tool)) {
            Capture = true;
            return;
        }
        if (!Editing || tool == Tool.Move) {
            grab = MousePosition;
            initial = Location;
            dragging = true;
            Capture = true;
            return;
        }
        if (tool == Tool.Text) {
            if (typing)
                return;
            sizingText = true;
            textAnchor = p;
            textDrag = new Rectangle(p, new Size(1, 1));
        } else
            ann.BeginShape(tool, p, Whole);
        Capture = true;
    }
    protected override void OnMouseMove(MouseEventArgs e) {
        if (Math.Abs(MousePosition.X - press.X) + Math.Abs(MousePosition.Y - press.Y) > 3)
            moved = true;
        if (edge != 0 && Capture) {
            ResizeFromEdge();
            return;
        }
        if (ann.DragTo(Image(e.Location)))
            return;
        if (e.Button == MouseButtons.None && !sizingText) {
            int h = EdgeAt(e.Location);
            Cursor = h != 0 ? EdgeCursor(h) : HoverCursor(e.Location);
        }
        if (dragging && Capture) {
            Point p = MousePosition;
            Location = new Point(initial.X + p.X - grab.X, initial.Y + p.Y - grab.Y);
            return;
        }
        if (sizingText) {
            textDrag = Mark.Inclusive(textAnchor, Image(e.Location));
            Invalidate();
        }
    }
    protected override void OnMouseUp(MouseEventArgs e) {
        if (e.Button != MouseButtons.Left)
            return;
        Capture = false;
        if (edge != 0) {
            edge = 0;
            return;
        }
        if (ann.Release())
            return;
        if (dragging) {
            dragging = false;
            if (!moved && !Editing)
                BeginEdit();
            return;
        }
        if (sizingText) {
            sizingText = false;
            ann.StartText(Mark.Inclusive(textAnchor, Image(e.Location)), Whole);
            return;
        }
        if (ann.Pending != null) {
            ann.DragTo(Image(e.Location));
            ann.FinishShape();
        }
    }
    protected override void OnMouseWheel(MouseEventArgs e) {
        double f = Math.Pow(1.2, e.Delta / 120.0);
        var mods = ModifierKeys;
        if ((mods & Keys.Shift) != 0)
            Stretch(zx * f, zy, e.Location);
        else if ((mods & Keys.Alt) != 0)
            Stretch(zx, zy * f, e.Location);
        else
            Zoom(f, e.Location);
    }
    protected override bool ProcessCmdKey(ref Message msg, Keys key) {
        if (ann.Typing)
            return ann.Key(key) || base.ProcessCmdKey(ref msg, key);
        if (ann.Key(key))
            return true;
        switch (key) {
        case Keys.Escape:
            if (Editing && !ann.Unselect())
                EndEdit();
            else if (!Editing)
                Close();
            return true;
        case Keys.Delete:
        case Keys.Back:
            return true;
        case Keys.Control | Keys.Up:
            ToFront();
            return true;
        case Keys.Control | Keys.Down:
            ToBack();
            return true;
        case Keys.Control | Keys.T:
            SetLevel(level == 0 ? 1 : 0, true);
            return true;
        case Keys.Control | Keys.C:
            Copy();
            return true;
        case Keys.Control | Keys.S:
            Save();
            return true;
        case Keys.Control | Keys.Oemplus:
        case Keys.Control | Keys.Add:
            Zoom(1.25, Middle());
            return true;
        case Keys.Control | Keys.OemMinus:
        case Keys.Control | Keys.Subtract:
            Zoom(1 / 1.25, Middle());
            return true;
        case Keys.Control | Keys.D0:
        case Keys.Control | Keys.NumPad0:
            Stretch(1, 1, Middle());
            return true;
        }
        return base.ProcessCmdKey(ref msg, key);
    }
}
