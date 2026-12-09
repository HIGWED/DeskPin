using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

// Small windows that tell the user what is happening. They never take focus and let the mouse through,
// so the window being captured keeps receiving scrolls and clicks.
class QuietForm: Form {
    public QuietForm() {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        Font = Glyphs.UiFont(9.5f, FontStyle.Regular);
    }
    protected override bool ShowWithoutActivation {
        get {
            return true;
        }
    }
    // WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT (mouse passes through)
    protected override CreateParams CreateParams {
        get {
            var p = base.CreateParams;
            p.ExStyle |= 0x80 | 0x8 | 0x08000000 | 0x20;
            return p;
        }
    }
    // Keep these windows out of every screen capture (WDA_EXCLUDEFROMCAPTURE, Windows 10 2004+), so the
    // status bar never lands in a scroll capture or GIF even when it has to sit inside the selection.
    // Older Windows refuses the call; there the layered window is still skipped by CopyFromScreen.
    [System.Runtime.InteropServices.DllImport("user32")]static extern bool SetWindowDisplayAffinity(IntPtr h, uint affinity);
    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);
        try {
            SetWindowDisplayAffinity(Handle, 0x11);
        } catch {}
    }
}

// A short message at the bottom of the screen, e.g. "copied" or "saved", that fades by itself.
sealed class Toast: QuietForm {
    static Toast current;
    readonly string text;
    readonly Color tone;
    readonly Timer timer = new Timer {Interval = 40};
    int ticks;
    readonly int life;
    Toast(string message, Color color, int ms) {
        text = message;
        tone = color;
        life = ms;
        Opacity = 0.96;
        timer.Tick += delegate {
            ticks++;
            if (life > 0 && ticks * 40 >= life) {
                Opacity -= 0.12;
                if (Opacity <= 0.05)
                    Close();
            }
        };
    }
    public static readonly Color Good = Color.FromArgb(46, 160, 80), Busy = Color.FromArgb(0, 120, 212), Bad = Color.FromArgb(214, 120, 0);
    // ms = 0 keeps the message until Close() is called (used while something is still working).
    // over: centre the message on this screen rectangle (e.g. a pin) instead of the bottom of the screen.
    public static Toast Pop(string message, Point near, Color color, int ms = 1800, Rectangle? over = null) {
        if (current != null && !current.IsDisposed)
            current.Close();
        var t = new Toast(message, color, ms);
        current = t;
        using (var g = t.CreateGraphics()) {
            var sz = TextRenderer.MeasureText(g, message, t.Font);
            t.Size = new Size(sz.Width + Glyphs.Px(44), sz.Height + Glyphs.Px(20));
        }
        var area = Screen.FromPoint(near).WorkingArea;
        t.Location = new Point(area.Left + (area.Width - t.Width) / 2, area.Bottom - t.Height - Glyphs.Px(48));
        if (over.HasValue) {
            var r = over.Value;
            area = Screen.FromRectangle(r).WorkingArea;
            t.Location = new Point(Math.Max(area.Left, Math.Min(area.Right - t.Width, r.X + (r.Width - t.Width) / 2)),
                                   Math.Max(area.Top, Math.Min(area.Bottom - t.Height, r.Y + (r.Height - t.Height) / 2)));
        }
        using (var path = Glyphs.Round(new RectangleF(0, 0, t.Width, t.Height), Glyphs.Px(10)))
            t.Region = new Region(path);
        t.Show();
        t.timer.Start();
        return t;
    }
    public static void Done(string message, Point near) {
        Pop(message, near, Good);
    }
    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics;
        g.Clear(Color.FromArgb(36, 40, 47));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int d = Glyphs.Px(10);
        using (var b = new SolidBrush(tone))
            g.FillEllipse(b, Glyphs.Px(14), (Height - d) / 2, d, d);
        TextRenderer.DrawText(g, text, Font, new Rectangle(Glyphs.Px(32), 0, Width - Glyphs.Px(32), Height), Color.White, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding);
    }
    protected override void OnFormClosed(FormClosedEventArgs e) {
        timer.Dispose();
        if (current == this)
            current = null;
        base.OnFormClosed(e);
    }
}

// While scroll capture or GIF recording runs: a coloured frame around the captured area and a status bar
// under it showing progress, the last result and the keys. The frame sits just outside the area,
// so it never ends up in the picture.
sealed class LiveStatus: QuietForm {
    readonly Rectangle area;
    readonly Color frameColor;
    readonly int border = Glyphs.Px(3);
    Rectangle bar;
    string title, detail, keys, note;
    Color noteColor;
    bool flash;
    readonly Timer flashTimer = new Timer {Interval = 700};
    public LiveStatus(Rectangle screenArea, string heading, string keyHelp, Color color) {
        area = screenArea;
        title = heading;
        keys = keyHelp;
        frameColor = color;
        detail = "";
        Opacity = 0.95;
        flashTimer.Tick += delegate {
            flashTimer.Stop();
            flash = false;
            Invalidate();
        };
        Layout2();
    }
    void Layout2() {
        var outer = Rectangle.Inflate(area, border, border);
        int h = Glyphs.Px(30);
        var screen = Screen.FromRectangle(area).Bounds;
        int w;
        using (var g = CreateGraphics())
            w = TextRenderer.MeasureText(g, Line(), Font).Width + Glyphs.Px(28);
        w = Math.Max(w, Glyphs.Px(260));
        int x = Math.Max(screen.Left, Math.Min(outer.Left, screen.Right - w));
        // Prefer below the area, then above, then inside its bottom edge.
        int y = outer.Bottom + Glyphs.Px(4);
        if (y + h > screen.Bottom)
            y = outer.Top - h - Glyphs.Px(4);
        if (y < screen.Top)
            y = Math.Max(screen.Top, area.Bottom - h - Glyphs.Px(8));
        var barScreen = new Rectangle(x, y, w, h);
        var all = Rectangle.Union(outer, barScreen);
        Bounds = all;
        bar = barScreen;
        bar.Offset(-all.X, -all.Y);
        var o = outer;
        o.Offset(-all.X, -all.Y);
        var inner = area;
        inner.Offset(-all.X, -all.Y);
        var region = new Region(o);
        region.Exclude(inner);
        region.Union(bar);
        var old = Region;
        Region = region;
        if (old != null)
            old.Dispose();
        Invalidate();
    }
    string Line() {
        return title + (detail.Length > 0 ? "  ·  " + detail : "") + (note != null ? "  ·  " + note : "") + "     " + keys;
    }
    // Progress text such as "3 screens · 1280 × 3400".
    public void Progress(string text) {
        if (text == detail)
            return;
        detail = text;
        Layout2();
    }
    // A one-off result: good (green flash) or a warning that stays until the next result.
    public void Result(string text, bool good) {
        note = text;
        noteColor = good ? Toast.Good : Toast.Bad;
        flash = good;
        if (good) {
            flashTimer.Stop();
            flashTimer.Start();
        }
        Layout2();
    }
    protected override void OnPaint(PaintEventArgs e) {
        var g = e.Graphics;
        g.Clear(flash ? Toast.Good : frameColor);
        using (var b = new SolidBrush(Color.FromArgb(36, 40, 47)))
            g.FillRectangle(b, bar);
        int x = bar.X + Glyphs.Px(10);
        int d = Glyphs.Px(9);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var b = new SolidBrush(frameColor))
            g.FillEllipse(b, x, bar.Y + (bar.Height - d) / 2, d, d);
        g.SmoothingMode = SmoothingMode.None;
        x += d + Glyphs.Px(6);
        x = Part(g, title + (detail.Length > 0 ? "  ·  " + detail : ""), x, Color.White);
        if (note != null)
            x = Part(g, "  ·  " + note, x, noteColor == Toast.Good ? Color.FromArgb(120, 220, 140) : Color.FromArgb(255, 190, 90));
        Part(g, "     " + keys, x, Color.FromArgb(170, 176, 186));
    }
    int Part(Graphics g, string s, int x, Color c) {
        var r = new Rectangle(x, bar.Y, bar.Right - x, bar.Height);
        TextRenderer.DrawText(g, s, Font, r, c, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        return x + TextRenderer.MeasureText(g, s, Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
    }
    protected override void OnFormClosed(FormClosedEventArgs e) {
        flashTimer.Dispose();
        base.OnFormClosed(e);
    }
}
