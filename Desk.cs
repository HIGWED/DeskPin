using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.IO;

static class Desk {
    [DllImport("user32")] static extern bool SetProcessDPIAware();
    [DllImport("user32")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
    [DllImport("user32")] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    // A second start shows the running copy's window instead of starting another tray icon.
    public static readonly uint ShowMessage = RegisterWindowMessage("DeskPin.ShowMainWindow");
    public static string Version {
        get {
            return "v" + typeof(Desk).Assembly.GetName().Version.ToString(3);
        }
    }
    [STAThread] static void Main(string[] args) {
        try {
            if (!SetProcessDpiAwarenessContext(new IntPtr(-4)))
                SetProcessDPIAware();
        } catch (EntryPointNotFoundException) {
            SetProcessDPIAware();
        }
        bool first;
        using (var single = new System.Threading.Mutex(true, "DeskPin.SingleInstance." + Environment.UserName, out first)) {
            if (!first) {
                PostMessage(new IntPtr(0xffff), ShowMessage, IntPtr.Zero, IntPtr.Zero);
                return;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e) {
                Failed("ui", e.Exception);
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e) {
                var ex = e.ExceptionObject as Exception;
                if (ex != null)
                    Log.Write("fatal", ex);
            };
            L.Load();
            bool tray = Array.Exists(args, a => a.Equals("/tray", StringComparison.OrdinalIgnoreCase));
            Application.Run(new Home(tray));
            GC.KeepAlive(single);
        }
    }
    // Shows the message, and writes the details (stack included) to the log for later.
    public static void Failed(string where, Exception ex) {
        Log.Write(where, ex);
        MessageBox.Show(ex.Message + Environment.NewLine + Environment.NewLine + L.T("详细信息已写入：") + Log.FilePath, L.T("截图贴图"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }
    public static Rectangle Box(Point a, Point b) {
        return Rectangle.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
    }
    static string Stamp() {
        return DateTime.Now.ToString("yyyyMMdd_HHmmss");
    }
    // The format follows the file name's extension; a name without one gets the type picked in the dialog.
    public static bool Save(Bitmap b, IWin32Window owner = null) {
        using (var d = new SaveFileDialog { Filter = L.T("PNG 图片|*.png|JPEG 图片|*.jpg"), FileName = L.T("截图_") + Stamp(), AddExtension = true, DefaultExt = "png" }) {
            try {
                Directory.CreateDirectory(Settings.SaveFolder);
                d.InitialDirectory = Settings.SaveFolder;
            } catch (Exception) {}
            if ((owner == null ? d.ShowDialog() : d.ShowDialog(owner)) != DialogResult.OK)
                return false;
            string file = d.FileName, ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext != ".png" && ext != ".jpg" && ext != ".jpeg") {
                file += d.FilterIndex == 2 ? ".jpg" : ".png";
                ext = Path.GetExtension(file);
            }
            try {
                Write(b, file);
            } catch (Exception ex) {
                if (ex is IOException || ex is UnauthorizedAccessException || ex is System.Runtime.InteropServices.ExternalException) {
                    MessageBox.Show(owner, ex.Message, L.T("保存失败"));
                    return false;
                }
                throw;
            }
            try {
                string dir = Path.GetDirectoryName(file);
                if (!string.IsNullOrEmpty(dir))
                    Settings.SaveFolder = dir;
            } catch (Exception) {}
            Toast.Done(L.T("已保存：") + Path.GetFileName(file), Cursor.Position);
            return true;
        }
    }
    static void Write(Bitmap b, string file) {
        string ext = Path.GetExtension(file).ToLowerInvariant();
        if (ext == ".jpg" || ext == ".jpeg") {
            var codec = Array.Find(ImageCodecInfo.GetImageEncoders(), c => c.FormatID == ImageFormat.Jpeg.Guid);
            using (var opts = new EncoderParameters(1)) {
                opts.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)Settings.JpegQuality);
                // JPEG has no transparency: put the image on white first.
                using (var flat = new Bitmap(b.Width, b.Height, PixelFormat.Format24bppRgb)) {
                    using (var g = Graphics.FromImage(flat)) {
                        g.Clear(Color.White);
                        g.DrawImage(b, 0, 0, b.Width, b.Height);
                    }
                    flat.Save(file, codec, opts);
                }
            }
        } else
            b.Save(file, ImageFormat.Png);
    }
    // With auto-save on, every copied or pinned screenshot is also written to the save folder as PNG.
    public static void AutoSave(Bitmap b) {
        if (!Settings.AutoSave)
            return;
        try {
            string dir = Settings.SaveFolder;
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, L.T("截图_") + Stamp() + ".png");
            int n = 2;
            while (File.Exists(file))
                file = Path.Combine(dir, L.T("截图_") + Stamp() + "_" + (n++) + ".png");
            Write(b, file);
        } catch (Exception ex) {
            Log.Write("auto save", ex);
            Toast.Pop(L.T("自动保存失败：") + ex.Message, Cursor.Position, Toast.Bad);
        }
    }
    // Another program can hold the clipboard for a moment; retry instead of failing at once.
    // The image goes in both as a bitmap and as PNG, which keeps transparency for apps that read PNG.
    public static bool CopyImage(Bitmap b, Point near) {
        var data = new DataObject();
        data.SetImage(b);
        var png = new MemoryStream();
        b.Save(png, ImageFormat.Png);
        data.SetData("PNG", false, png);
        if (!SetClipboard(data))
            return false;
        Copied(near);
        return true;
    }
    public static bool CopyText(string text) {
        var data = new DataObject();
        data.SetText(text, TextDataFormat.UnicodeText);
        return SetClipboard(data);
    }
    static bool SetClipboard(DataObject data) {
        try {
            Clipboard.SetDataObject(data, true, 10, 100);
            return true;
        } catch (ExternalException ex) {
            Log.Write("clipboard", ex);
            MessageBox.Show(L.T("剪贴板正被其他程序占用，请稍后再试。"), L.T("复制失败"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
    }
    public static void Edit(Bitmap b, Point pos, string note = null, Pin pin = null) {
        Glyphs.Use(pos);
        var e = new Editor(b, pos, pin);
        e.Show();
        if (note != null)
            e.Note(note);
    }
    // Confirms a copy, since the clipboard itself shows nothing.
    public static void Copied(Point near) {
        Toast.Done(L.T("已复制到剪贴板"), near);
    }
    // Asks before throwing work away. Returns true when the user agrees.
    public static bool Discard(IWin32Window owner, string question) {
        return MessageBox.Show(owner, L.T(question), L.T("截图贴图"), MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.OK;
    }
}

class Home: Form {
    [DllImport("user32")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint key);
    [DllImport("user32")] static extern bool UnregisterHotKey(IntPtr h, int id);
    readonly NotifyIcon tray = new NotifyIcon();
    static Icon appIcon;
    // The icon built into the exe (build.bat adds DeskPin.ico), for the tray and the windows.
    public static Icon AppIcon {
        get {
            if (appIcon == null) {
                try {
                    appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                } catch (Exception) {} if (appIcon == null)
                    appIcon = SystemIcons.Application;
            }
            return appIcon;
        }
    }
    readonly Label help = new Label(), langLabel = new Label();
    readonly ComboBox lang = new ComboBox();
    readonly LinkLabel settingsLink = new LinkLabel();
    readonly string[] names = {"区域截图", "窗口截图", "整个桌面"};
    readonly List<Button> shots = new List<Button>();
    readonly List<ToolStripMenuItem> shotItems = new List<ToolStripMenuItem>();
    ToolStripMenuItem openItem, exitItem, langItem, zhItem, jaItem, settingsItem, pinsItem, showPinsItem, hidePinsItem, closedItem;
    int hotkey;
    bool busy, exiting, trayTold;
    readonly bool startInTray;
    public Home(bool inTray) {
        startInTray = inTray;
        Glyphs.Use(Screen.PrimaryScreen.WorkingArea.Location);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        // Sizes are written for 100% scaling and multiplied by the screen scale (125%, 150%...) here,
        // so the layout grows together with the point-sized font instead of the text outgrowing the window.
        ClientSize = new Size(Glyphs.Px(430), Glyphs.Px(200));
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        Font = Glyphs.UiFont(9f, FontStyle.Regular);
        BackColor = Color.White;
        Icon = AppIcon;
        var bar = new FlowLayoutPanel {Dock = DockStyle.Top, Height = Glyphs.Px(68), Padding = new Padding(Glyphs.Px(12), Glyphs.Px(14), Glyphs.Px(12), Glyphs.Px(4))};
        string[] icons = {"矩形", "窗口", "桌面"};
        var menu = new ContextMenuStrip();
        for (int i = 0; i < 3; i++) {
            int mode = i;
            bool main = i == 0;
            var btn = new Button {Width = Glyphs.Px(123), Height = Glyphs.Px(40), FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
                                  Image = Glyphs.Make(icons[i], main ? Color.White : Glyphs.Ink), TextImageRelation = TextImageRelation.ImageBeforeText,
                                  BackColor = main ? Glyphs.Accent : Color.FromArgb(244, 246, 249), ForeColor = main ? Color.White : Glyphs.Ink, Margin = new Padding(0, 0, Glyphs.Px(10), 0)
                                 };
            btn.FlatAppearance.BorderColor = main ? Glyphs.Accent : Color.FromArgb(214, 219, 226);
            btn.FlatAppearance.MouseOverBackColor = main ? Color.FromArgb(16, 132, 224) : Color.FromArgb(232, 238, 246);
            btn.Click += delegate {
                Shot(mode);
            };
            bar.Controls.Add(btn);
            shots.Add(btn);
            var item = new ToolStripMenuItem("", null, delegate {
                Shot(mode);
            });
            menu.Items.Add(item);
            shotItems.Add(item);
        }
        // Pins: show or hide them all, and bring back the ones closed recently.
        pinsItem = new ToolStripMenuItem();
        showPinsItem = new ToolStripMenuItem("", null, delegate {
            Pin.ShowAll(true);
        });
        hidePinsItem = new ToolStripMenuItem("", null, delegate {
            Pin.ShowAll(false);
        });
        closedItem = new ToolStripMenuItem();
        pinsItem.DropDownItems.Add(showPinsItem);
        pinsItem.DropDownItems.Add(hidePinsItem);
        pinsItem.DropDownItems.Add(new ToolStripSeparator());
        pinsItem.DropDownItems.Add(closedItem);
        pinsItem.DropDownOpening += delegate {
            FillClosed();
        };
        langItem = new ToolStripMenuItem();
        zhItem = new ToolStripMenuItem("中文", null, delegate {
            ChangeLanguage(false);
        });
        jaItem = new ToolStripMenuItem("日本語", null, delegate {
            ChangeLanguage(true);
        });
        langItem.DropDownItems.Add(zhItem);
        langItem.DropDownItems.Add(jaItem);
        settingsItem = new ToolStripMenuItem("", null, delegate {
            OpenSettings();
        });
        openItem = new ToolStripMenuItem("", null, delegate {
            Reveal();
        });
        exitItem = new ToolStripMenuItem("", null, delegate {
            Exit();
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(pinsItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(langItem);
        menu.Items.Add(settingsItem);
        menu.Items.Add(openItem);
        menu.Items.Add(exitItem);
        tray.Icon = Icon;
        tray.ContextMenuStrip = menu;
        tray.Visible = true;
        tray.DoubleClick += delegate {
            Reveal();
        };
        var bottom = new Panel {Dock = DockStyle.Bottom, Height = Glyphs.Px(40), Padding = new Padding(Glyphs.Px(12), Glyphs.Px(4), Glyphs.Px(12), Glyphs.Px(8))};
        lang.DropDownStyle = ComboBoxStyle.DropDownList;
        lang.Items.AddRange(new object[] {"中文", "日本語"});
        lang.Width = Glyphs.Px(110);
        lang.Dock = DockStyle.Right;
        lang.SelectedIndex = L.Ja ? 1 : 0;
        lang.SelectedIndexChanged += delegate {
            ChangeLanguage(lang.SelectedIndex == 1);
        };
        langLabel.Dock = DockStyle.Right;
        langLabel.AutoSize = false;
        langLabel.Width = Glyphs.Px(80);
        langLabel.TextAlign = ContentAlignment.MiddleRight;
        langLabel.ForeColor = Color.FromArgb(100, 106, 116);
        settingsLink.Dock = DockStyle.Left;
        settingsLink.AutoSize = false;
        settingsLink.Width = Glyphs.Px(160);
        settingsLink.TextAlign = ContentAlignment.MiddleLeft;
        settingsLink.LinkClicked += delegate {
            OpenSettings();
        };
        bottom.Controls.Add(settingsLink);
        bottom.Controls.Add(langLabel);
        bottom.Controls.Add(lang);
        help.Dock = DockStyle.Fill;
        help.Padding = new Padding(Glyphs.Px(14), Glyphs.Px(6), Glyphs.Px(8), Glyphs.Px(4));
        help.ForeColor = Color.FromArgb(100, 106, 116);
        Controls.Add(help);
        Controls.Add(bottom);
        Controls.Add(bar);
        Resize += delegate {
            if (WindowState == FormWindowState.Minimized)
                Hide();
        };
        // The window's handle is made at once, so the hotkey works even when DeskPin starts in the tray.
        HandleCreated += delegate {
            RegisterKey();
        };
        ApplyTexts();
        // The close button keeps DeskPin in the tray or quits, as set in the settings (or asked each time).
        // "Exit" in the tray menu always quits.
        FormClosing += (s, e) => {
            if (!exiting && e.CloseReason == CloseReason.UserClosing) {
                e.Cancel = true;
                string action = Settings.CloseAction;
                if (action == "ask")
                    using (var ask = new CloseDialog()) {
                        ask.ShowDialog(this);
                        action = ask.Choice;
                        ApplyTexts();
                    }
                if (action == "tray")
                    ToTray();
                else if (action == "exit")
                    BeginInvoke((Action)Exit);
                return;
            }
            PinStore.Exiting = true;
        };
        FormClosed += delegate {
            UnregisterHotKey(Handle, 17);
            tray.Dispose();
        };
    }
    protected override void SetVisibleCore(bool value) {
        // Started with /tray (with Windows): stay hidden until opened from the tray.
        if (startInTray && !IsHandleCreated) {
            CreateHandle();
            value = false;
        }
        base.SetVisibleCore(value);
    }
    void RegisterKey() {
        UnregisterHotKey(Handle, 17);
        var k = Settings.Hotkey;
        bool ok = RegisterHotKey(Handle, 17, Settings.HotkeyMods(k), (uint)(k & Keys.KeyCode));
        // The usual Ctrl + Alt + A is often taken by chat apps; fall back to Ctrl + Alt + Q.
        bool fallback = !ok && k == Settings.DefaultHotkey && RegisterHotKey(Handle, 17, 0x4003, (uint)Keys.Q);
        hotkey = ok ? 0 : fallback ? 1 : 2;
        ApplyTexts();
    }
    void OpenSettings() {
        using (var f = new SettingsForm()) {
            if (Visible)
                f.StartPosition = FormStartPosition.CenterParent;
            if (f.ShowDialog(Visible ? this : null) == DialogResult.OK)
                RegisterKey();
        }
    }
    void FillClosed() {
        foreach (ToolStripItem old in closedItem.DropDownItems)
            if (old.Image != null)
                old.Image.Dispose();
        closedItem.DropDownItems.Clear();
        var list = PinStore.Closed();
        closedItem.Enabled = list.Count > 0;
        showPinsItem.Enabled = hidePinsItem.Enabled = Pin.Open.Count > 0;
        foreach (var c in list) {
            var entry = c;
            var item = new ToolStripMenuItem(entry.Title, entry.Thumb, delegate {
                PinStore.Reopen(entry);
            });
            item.ImageScaling = ToolStripItemImageScaling.None;
            closedItem.DropDownItems.Add(item);
        }
    }
    void ToTray() {
        Hide();
        if (!trayTold) {
            trayTold = true;
            tray.ShowBalloonTip(3000, Text, L.T("截图贴图仍在托盘运行。右键托盘图标可退出。"), ToolTipIcon.Info);
        }
    }
    void Exit() {
        // Quitting closes the pins for good: say so first.
        if (Pin.Open.Count > 0 && !Desk.Discard(Visible ? this : null, "退出后所有贴图都会关闭，且不会保存。确定退出吗？"))
            return;
        foreach (Form f in Application.OpenForms) {
            var e = f as Editor;
            if (e != null && e.Dirty) {
                e.Activate();
                if (!Desk.Discard(e, "这张图片还没有复制、保存或贴到桌面。确定关闭吗？"))
                    return;
                break;
            }
        }
        exiting = true;
        Close();
    }
    void ChangeLanguage(bool ja) {
        if (L.Ja == ja && lang.SelectedIndex == (ja ? 1 : 0))
            return;
        L.Set(ja);
        if (lang.SelectedIndex != (ja ? 1 : 0))
            lang.SelectedIndex = ja ? 1 : 0;
        ApplyTexts();
    }
    // New screenshot and pin windows read the language when they open; this window updates in place.
    void ApplyTexts() {
        Text = L.T("截图贴图") + " " + Desk.Version;
        tray.Text = Text;
        for (int i = 0; i < 3; i++) {
            shots[i].Text = " " + L.T(names[i]);
            shotItems[i].Text = L.T(names[i]);
        }
        langItem.Text = L.T("语言") + " / Language";
        zhItem.Checked = !L.Ja;
        jaItem.Checked = L.Ja;
        pinsItem.Text = L.T("贴图");
        showPinsItem.Text = L.T("显示全部贴图");
        hidePinsItem.Text = L.T("隐藏全部贴图");
        closedItem.Text = L.T("恢复关闭的贴图");
        settingsItem.Text = L.T("设置…");
        settingsLink.Text = L.T("设置…");
        openItem.Text = L.T("打开控制台");
        exitItem.Text = L.T("退出");
        langLabel.Text = L.T("语言") + "：";
        string key = Settings.HotkeyText(Settings.Hotkey);
        help.Text = (hotkey == 0 ? key + "   " + L.T("截图") : hotkey == 1 ? key + " " + L.T("已被占用，改用") + " Ctrl + Alt + Q" : L.T("快捷键已被占用，请在设置里换一个，或用按钮、托盘菜单截图")) + "\n" + L.T(Settings.CloseAction == "tray" ? "关闭此窗口后在托盘继续运行。退出程序时所有贴图都会关闭。" : Settings.CloseAction == "exit" ? "关闭此窗口将退出程序，所有贴图都会关闭。" : "关闭此窗口时会询问留在托盘还是退出。退出程序时所有贴图都会关闭。");
    }
    void Reveal() {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }
    protected override void WndProc(ref Message m) {
        if (m.Msg == 0x312 && m.WParam.ToInt32() == 17)
            Shot(0);
        else if (m.Msg == (int)Desk.ShowMessage && Desk.ShowMessage != 0) {
            Reveal();
            return;
        }
        base.WndProc(ref m);
    }
    async void Shot(int mode) {
        if (busy)
            return;
        busy = true;
        bool visible = Visible;
        try {
            Hide();
            await System.Threading.Tasks.Task.Delay(230);
            if (IsDisposed)
                return;
            var bounds = SystemInformation.VirtualScreen;
            using (var frame = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb)) {
                using (var g = Graphics.FromImage(frame))
                    g.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
                Glyphs.Use(Cursor.Position);
                using (var pick = new Picker(frame, bounds, mode))
                    pick.ShowDialog();
            }
        } catch (System.ComponentModel.Win32Exception ex) {
            Log.Write("capture", ex);
            MessageBox.Show(L.T("无法读取当前桌面。请在已解锁的交互式 Windows 桌面重试。") + Environment.NewLine + ex.Message, L.T("截图失败"));
        } finally {
            busy = false;
            if (visible && !Visible && !IsDisposed)
                Reveal();
        }
    }
}

partial class Picker: Form {
    [StructLayout(LayoutKind.Sequential)] struct Rect {
        public int L, T, R, B;
    }
    delegate bool Visit(IntPtr h, IntPtr data);
    [DllImport("user32")]static extern bool EnumWindows(Visit visit, IntPtr data);
    [DllImport("user32")]static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")]static extern bool IsIconic(IntPtr h);
    [DllImport("user32")]static extern bool GetWindowRect(IntPtr h, out Rect r);
    [DllImport("dwmapi", EntryPoint = "DwmGetWindowAttribute")]static extern int FrameRect(IntPtr h, int attr, out Rect r, int size);
    [DllImport("dwmapi", EntryPoint = "DwmGetWindowAttribute")]static extern int Cloaked(IntPtr h, int attr, out int flag, int size);
    readonly List<Rectangle> windows = new List<Rectangle>();
    void ReadWindows(Rectangle bounds) {
        EnumWindows(delegate(IntPtr h, IntPtr unused) {
            int flag;
            Rect r;
            if (IsWindowVisible(h) && !IsIconic(h) && (Cloaked(h, 14, out flag, 4) != 0 || flag == 0) && (FrameRect(h, 9, out r, 16) == 0 || GetWindowRect(h, out r))) {
                var box = Rectangle.Intersect(bounds, Rectangle.FromLTRB(r.L, r.T, r.R, r.B));
                box.Offset(-bounds.X, -bounds.Y);
                if (box.Width > 1 && box.Height > 1)
                    windows.Add(box);
            }
            return true;
        }, IntPtr.Zero);
    }
}
