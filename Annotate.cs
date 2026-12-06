using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

// Where the image sits on the window that shows it: window point = (X, Y) + image point × (Kx, Ky).
// The screenshot overlay shows the image 1:1, a pin scales it, the editor scales and scrolls it.
struct ImageView {
    public double X, Y, Kx, Ky;
    public static readonly ImageView Identity = new ImageView { Kx = 1, Ky = 1 };
    public Rectangle ToWindow(Rectangle r) {
        int l = (int)Math.Round(X + r.Left * Kx), t = (int)Math.Round(Y + r.Top * Ky);
        return Rectangle.FromLTRB(l, t, (int)Math.Round(X + r.Right * Kx), (int)Math.Round(Y + r.Bottom * Ky));
    }
    public Rectangle ToImage(Rectangle r) {
        int l = (int)((r.Left - X) / Kx), t = (int)((r.Top - Y) / Ky);
        return Rectangle.FromLTRB(l, t, Math.Max(l + 1, (int)((r.Right - X) / Kx)), Math.Max(t + 1, (int)((r.Bottom - Y) / Ky)));
    }
}

// Toolbar pieces shared by the overlay, the pin and the editor.
static class Bars {
    // A white, flat toolbar that reacts to the first click (see ClickStrip).
    public static ClickStrip Strip(Font font, bool noActivate) {
        return new ClickStrip {
            NoActivate = noActivate, Dock = DockStyle.None, GripStyle = ToolStripGripStyle.Hidden, BackColor = Color.White,
            Renderer = new FlatRenderer(), AutoSize = true, CanOverflow = false, ShowItemToolTips = true, Font = font,
            Padding = new Padding(Glyphs.Px(4), Glyphs.Px(3), Glyphs.Px(4), Glyphs.Px(3))
        };
    }
    // A square icon button. size is in 100% pixels.
    public static ToolStripButton Icon(ToolStrip strip, Bitmap image, string tip, int size, Action act) {
        var b = new ToolStripButton {
            Image = image, ToolTipText = tip, AutoToolTip = false, ImageScaling = ToolStripItemImageScaling.None,
            DisplayStyle = ToolStripItemDisplayStyle.Image, AutoSize = false, Size = new Size(Glyphs.Px(size), Glyphs.Px(size))
        };
        b.Click += delegate {
            act();
        };
        strip.Items.Add(b);
        return b;
    }
    // The blue "done" style button with a tick and bold text.
    public static ToolStripButton Done(ToolStrip strip, string text, int height, Action act) {
        text = L.T(text);
        var font = Glyphs.Bold(strip.Font);
        var b = new ToolStripButton {
            Image = Glyphs.Make("完成", Glyphs.Accent), Text = text, ToolTipText = text, ForeColor = Glyphs.Accent, Font = font, AutoToolTip = false,
            ImageScaling = ToolStripItemImageScaling.None, DisplayStyle = ToolStripItemDisplayStyle.ImageAndText, AutoSize = false,
            Size = new Size(TextRenderer.MeasureText(text, font).Width + Glyphs.Px(42), Glyphs.Px(height))
        };
        b.Click += delegate {
            act();
        };
        strip.Items.Add(b);
        return b;
    }
}

// Everything about annotating one image that the overlay, the pin and the editor have in common:
// the current colour, line width and text size with their palette, the text box, drawing a shape,
// moving and erasing annotations, the keys for them, and painting them. The window that uses it turns
// mouse positions into image pixels, decides which tool does what, and repaints when Changed fires.
sealed class Annotator : IDisposable {
    public static readonly int[] Widths = { 2, 3, 6, 10 };
    // Text size in pixels, separate from the line width; the A-/A+ buttons step through these.
    public static readonly int[] TextSizes = { 12, 14, 16, 18, 20, 24, 28, 32, 40, 48, 56, 64, 72 };
    static readonly string[] colorNames = { "红色", "橙色", "黄色", "绿色", "蓝色", "紫色", "黑色", "白色" };
    static readonly Color[] colors = {
        Color.FromArgb(240, 55, 68), Color.FromArgb(255, 140, 0), Color.FromArgb(255, 200, 0), Color.FromArgb(46, 184, 92),
        Glyphs.Accent, Color.FromArgb(140, 90, 220), Color.FromArgb(30, 30, 30), Color.White
    };

    readonly Control host;
    readonly Func<ImageView> view;
    MarkDrag drag;
    public MarkLayer Layer {
        get;
        private set;
    }
    public Color Ink = Settings.Ink;
    public int Weight = Settings.Weight;
    public int TextPx = Settings.TextPx;
    // The shape being drawn, until the mouse button is released.
    public Mark Pending;
    bool marking, erasing;
    // Something changed that the window should show: annotations, undo state or style.
    public event Action Changed;
    // Repaints what the annotations cover; the whole window unless the window says otherwise.
    public Action Repaint;
    void Redraw() {
        if (Repaint != null)
            Repaint();
        else
            host.Invalidate();
    }

    public Annotator(Control window, Bitmap image, Func<ImageView> imageView) {
        host = window;
        view = imageView;
        Layer = new MarkLayer(image);
        drag = new MarkDrag(Layer);
    }
    // A new image (the pin's image after the editor): annotations and undo start over.
    public void Reset(Bitmap image) {
        DropText();
        Cancel();
        Layer.Dispose();
        Layer = new MarkLayer(image);
        drag = new MarkDrag(Layer);
        OnChanged();
    }
    void OnChanged() {
        RefreshPalette();
        if (Changed != null)
            Changed();
        Redraw();
    }
    // How near (in image pixels) a press must be to pick an annotation: 5 screen pixels.
    public int Tolerance {
        get {
            var v = view();
            return Math.Max(2, (int)Math.Round(Glyphs.Px(5) / Math.Min(v.Kx, v.Ky)));
        }
    }
    public bool Busy {
        get {
            return marking || erasing || Pending != null;
        }
    }

    // ---- Style: colour, width and text size, with the palette that sets them ----
    ToolStrip palette;
    readonly Dictionary<int, ToolStripButton> widthButtons = new Dictionary<int, ToolStripButton>();
    readonly List<KeyValuePair<Color, ToolStripButton>> colorButtons = new List<KeyValuePair<Color, ToolStripButton>>();
    ToolStripLabel sizeLabel;
    // Adds the width dots, the colours and the text size buttons to a toolbar (size: button size at 100%).
    public void AddPalette(ToolStrip strip, int size) {
        palette = strip;
        widthButtons.Clear();
        colorButtons.Clear();
        foreach (int w in Widths) {
            int n = w;
            widthButtons[n] = Bars.Icon(strip, Glyphs.Dot(n), L.T("粗细") + " " + n + " px", size, delegate {
                SetWeight(n);
            });
        }
        strip.Items.Add(new ToolStripSeparator());
        for (int i = 0; i < colors.Length; i++) {
            Color c = colors[i];
            colorButtons.Add(new KeyValuePair<Color, ToolStripButton>(c, Bars.Icon(strip, Glyphs.Swatch(c), L.T(colorNames[i]), size, delegate {
                SetInk(c);
            })));
        }
        strip.Items.Add(new ToolStripSeparator());
        Bars.Icon(strip, Glyphs.Make("字号小", Glyphs.Ink), L.T("文字变小"), size, delegate {
            StepText(-1);
        });
        sizeLabel = new ToolStripLabel { AutoSize = false, Width = Glyphs.Px(48) };
        strip.Items.Add(sizeLabel);
        Bars.Icon(strip, Glyphs.Make("字号大", Glyphs.Ink), L.T("文字变大"), size, delegate {
            StepText(1);
        });
        RefreshPalette();
    }
    // The palette is gone (the pin's toolbar closed).
    public void RemovePalette() {
        palette = null;
        widthButtons.Clear();
        colorButtons.Clear();
        sizeLabel = null;
    }
    void RefreshPalette() {
        if (palette == null)
            return;
        foreach (var pair in widthButtons)
            pair.Value.Checked = pair.Key == Weight;
        foreach (var pair in colorButtons)
            pair.Value.Checked = pair.Key.ToArgb() == Ink.ToArgb();
        sizeLabel.Text = TextPx + " px";
    }
    // Each style button also restyles the selected annotation, and is remembered for next time.
    public void SetInk(Color c) {
        Ink = c;
        Settings.Ink = c;
        var m = Layer.Selected;
        if (m != null) {
            Layer.Save();
            m.Color = c;
        }
        RestyleText();
        OnChanged();
    }
    public void SetWeight(int w) {
        Weight = w;
        Settings.Weight = w;
        var m = Layer.Selected;
        if (m != null && m.Type != Tool.Text) {
            Layer.Save();
            m.Diameter = Math.Max(12, m.Diameter + (w - m.Width) * 2);
            m.Width = w;
            m.Pixelate(Layer.Base);
        }
        OnChanged();
    }
    public void StepText(int step) {
        int i = Array.IndexOf(TextSizes, TextPx);
        if (i < 0)
            i = 4;
        TextPx = TextSizes[Math.Max(0, Math.Min(TextSizes.Length - 1, i + step))];
        Settings.TextPx = TextPx;
        var m = Layer.Selected;
        if (m != null && m.Type == Tool.Text) {
            Layer.Save();
            m.FontPx = TextPx;
        }
        RestyleText();
        OnChanged();
    }
    // A light colour is typed on a dark box and the other way round, so the text can always be read.
    public static Color Backdrop(Color c) {
        return c.R * 0.299 + c.G * 0.587 + c.B * 0.114 > 170 ? Color.FromArgb(58, 62, 70) : Color.White;
    }

    // ---- Text: drag a box on the image, then type in it ----
    TextBox box;
    Font boxFont;
    Rectangle textArea, textLimit;
    public bool Typing {
        get {
            return box != null;
        }
    }
    // Starts typing in area (image pixels), kept inside limit. A small area (a plain click) gets a default size.
    public void StartText(Rectangle area, Rectangle limit) {
        CommitText();
        int px = TextPx;
        if (area.Width < Math.Max(20, px * 2))
            area.Width = px * 10;
        if (area.Height < px + 8)
            area.Height = px * 2;
        area.Width = Math.Min(area.Width, limit.Width);
        area.Height = Math.Min(area.Height, limit.Height);
        area.X = Math.Max(limit.Left, Math.Min(area.X, limit.Right - area.Width));
        area.Y = Math.Max(limit.Top, Math.Min(area.Y, limit.Bottom - area.Height));
        textArea = area;
        textLimit = limit;
        box = new TextBox {
            Multiline = true, AcceptsReturn = true, WordWrap = true, ScrollBars = ScrollBars.None, BorderStyle = BorderStyle.None,
            ForeColor = Ink, BackColor = Backdrop(Ink)
        };
        box.TextChanged += delegate {
            Fit();
        };
        host.Controls.Add(box);
        box.BringToFront();
        PlaceText();
        box.Focus();
    }
    // Puts the text box over its place on the image again, after zooming or scrolling.
    public void PlaceText() {
        if (box == null)
            return;
        var v = view();
        var old = boxFont;
        boxFont = Glyphs.TextFont(null, (float)(TextPx * v.Kx));
        box.Font = boxFont;
        if (old != null)
            old.Dispose();
        var r = v.ToWindow(textArea);
        box.Bounds = new Rectangle(r.X, r.Y, Math.Max(8, r.Width), Math.Max(boxFont.Height, r.Height));
        Fit();
    }
    // The box grows downward while typing so wrapped lines stay visible, but not past the limit.
    void Fit() {
        if (box == null)
            return;
        var v = view();
        int need = TextRenderer.MeasureText(box.Text + "W", box.Font, new Size(box.Width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl).Height;
        int min = Math.Max(box.Font.Height, v.ToWindow(textArea).Height);
        int bottom = v.ToWindow(textLimit).Bottom;
        box.Height = Math.Max(min, Math.Min(need, bottom - box.Top));
        textArea.Height = Math.Max(textArea.Height, (int)Math.Ceiling(box.Height / v.Ky));
        Redraw();
    }
    void RestyleText() {
        if (box == null)
            return;
        box.ForeColor = Ink;
        box.BackColor = Backdrop(Ink);
        PlaceText();
        box.Focus();
    }
    // Writes the typed text as an annotation (or updates the one being re-typed).
    public void CommitText() {
        if (box == null)
            return;
        string text = box.Text;
        if (Layer.Hidden != null)
            Layer.FinishText(text, textArea, TextPx, Ink);
        else if (text.Trim().Length > 0) {
            var m = new Mark(Tool.Text, Ink, Weight, textArea.Location, textLimit);
            m.Area = textArea;
            m.Text = text;
            m.FontPx = TextPx;
            Layer.Add(m);
        }
        DropText();
        OnChanged();
    }
    // Closes the text box without writing.
    public void DropText() {
        Layer.Hidden = null;
        if (box == null)
            return;
        var b = box;
        box = null;
        b.Dispose();
        if (boxFont != null) {
            boxFont.Dispose();
            boxFont = null;
        }
        host.Focus();
        Redraw();
    }
    // Double-click on a text annotation: type its words again, in its colour and size.
    public bool ReEdit(Point ip) {
        var m = Layer.HitTest(ip, Tolerance);
        if (m == null || m.Type != Tool.Text)
            return false;
        CommitText();
        Layer.Selected = null;
        Layer.Hidden = m;
        Ink = m.Color;
        TextPx = (int)m.FontPx;
        RefreshPalette();
        StartText(m.Area, m.Clip);
        box.Text = m.Text;
        box.SelectAll();
        return true;
    }

    // ---- Mouse ----
    // A press with the eraser, or on an annotation or a handle of the selected one: erase, move or resize it.
    // Returns false when the press is free for the window's own use (drawing, moving the view...).
    public bool Press(Point ip, Tool tool) {
        if (tool == Tool.Eraser) {
            erasing = true;
            drag.BeginErase(ip, Tolerance);
            OnChanged();
            return true;
        }
        if (tool != Tool.Crop && drag.Begin(ip, Tolerance)) {
            marking = true;
            Redraw();
            return true;
        }
        return false;
    }
    // Starts drawing a shape at ip, kept inside clip.
    public void BeginShape(Tool tool, Point ip, Rectangle clip) {
        BeginShape(tool, Ink, Weight, ip, clip);
    }
    public void BeginShape(Tool tool, Color color, int width, Point ip, Rectangle clip) {
        Pending = new Mark(tool, color, width, ip, clip);
        Pending.Number = Layer.NextNumber();
        Redraw();
    }
    // Mouse moved with the button down. Returns false when nothing of the annotator's was going on.
    public bool DragTo(Point ip) {
        if (marking)
            drag.Move(ip);
        else if (erasing) {
            if (drag.Erase(ip, Tolerance))
                OnChanged();
            return true;
        } else if (Pending != null)
            Pending.Update(ip);
        else
            return false;
        Redraw();
        return true;
    }
    // Button released after moving or erasing. Returns false when it was neither.
    public bool Release() {
        if (marking) {
            marking = false;
            drag.End();
        } else if (erasing) {
            erasing = false;
            drag.EndErase();
        } else
            return false;
        OnChanged();
        return true;
    }
    // Button released after drawing: keeps the shape, unless it was a plain click.
    public void FinishShape() {
        var m = Pending;
        Pending = null;
        if (m == null)
            return;
        if (m.IsClick) {
            m.Dispose();
            Redraw();
            return;
        }
        m.Pixelate(Layer.Base);
        Layer.Add(m);
        OnChanged();
    }
    // Takes the shape out without keeping it (the editor uses it for the text and crop boxes).
    public Mark TakeShape() {
        var m = Pending;
        Pending = null;
        Redraw();
        return m;
    }
    // The mouse was taken away mid-gesture: end it without keeping a half-drawn shape.
    public void Cancel() {
        if (marking) {
            marking = false;
            drag.End();
        }
        if (erasing) {
            erasing = false;
            drag.EndErase();
        }
        if (Pending != null) {
            Pending.Dispose();
            Pending = null;
        }
        Redraw();
    }
    // The cursor over an annotation or a handle of the selected one; null elsewhere.
    public Cursor CursorAt(Point ip) {
        int h = Layer.HandleAt(ip, Tolerance);
        if (h >= 0)
            return Layer.Selected.IsLine ? Cursors.SizeAll : HandleCursor(h);
        return Layer.HitTest(ip, Tolerance) != null ? Cursors.SizeAll : null;
    }
    // Resize cursors for the eight box handles, clockwise from the top left.
    public static Cursor HandleCursor(int h) {
        switch (h % 4) {
        case 0:
            return Cursors.SizeNWSE;
        case 1:
            return Cursors.SizeNS;
        case 2:
            return Cursors.SizeNESW;
        default:
            return Cursors.SizeWE;
        }
    }

    // ---- Keys ----
    // Enter and Esc while typing; undo, redo, delete and arrow keys for the selected annotation.
    // Returns false for keys the window should handle itself.
    public bool Key(Keys key) {
        if (box != null) {
            if (key == Keys.Escape) {
                DropText();
                return true;
            }
            if (key == Keys.Enter) {
                CommitText();
                return true;
            }
            return false;
        }
        switch (key) {
        case Keys.Control | Keys.Z:
            Travel(false);
            return true;
        case Keys.Control | Keys.Y:
            Travel(true);
            return true;
        case Keys.Delete:
        case Keys.Back:
            if (Layer.Selected == null)
                return false;
            Layer.Save();
            Layer.Remove(Layer.Selected);
            OnChanged();
            return true;
        case Keys.Left:
        case Keys.Right:
        case Keys.Up:
        case Keys.Down:
            if (!Layer.Nudge(key == Keys.Left ? -1 : key == Keys.Right ? 1 : 0, key == Keys.Up ? -1 : key == Keys.Down ? 1 : 0))
                return false;
            OnChanged();
            return true;
        }
        return false;
    }
    public void Travel(bool forward) {
        CommitText();
        if (forward ? Layer.Redo() : Layer.Undo())
            OnChanged();
    }
    // Esc: first unselect the annotation. Returns false when nothing was selected.
    public bool Unselect() {
        if (Layer.Selected == null)
            return false;
        Layer.Selected = null;
        OnChanged();
        return true;
    }

    // ---- Painting ----
    // Annotations, the shape being drawn and, when wanted, the selected annotation's handles and the text box frame.
    public void Paint(Graphics g, bool showSelection) {
        var v = view();
        var state = g.Save();
        g.TranslateTransform((float)v.X, (float)v.Y);
        g.ScaleTransform((float)v.Kx, (float)v.Ky);
        Layer.Paint(g);
        if (Pending != null)
            Pending.Paint(g);
        g.Restore(state);
        if (showSelection && Pending == null)
            Layer.PaintSelection(g, (float)v.Kx, (float)v.Ky, (float)v.X, (float)v.Y);
        if (box != null) {
            var r = box.Bounds;
            r.Inflate(3, 3);
            using (var pen = new Pen(Glyphs.Accent, 1.5f) {
            DashStyle = DashStyle.Dash
        })
            g.DrawRectangle(pen, r);
        }
    }
    public void Dispose() {
        DropText();
        if (Pending != null)
            Pending.Dispose();
        Layer.Dispose();
    }
}
