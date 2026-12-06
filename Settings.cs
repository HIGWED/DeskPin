using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

// User settings, kept as key=value lines in %AppData%\DeskPin\settings.ini.
static class Settings {
    public static string Folder {
        get {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskPin");
        }
    }
    static string FilePath {
        get {
            return Path.Combine(Folder, "settings.ini");
        }
    }
    static readonly Dictionary<string, string> values = new Dictionary<string, string>();
    static bool loaded;
    public static void Load() {
        loaded = true;
        values.Clear();
        try {
            if (File.Exists(FilePath)) {
                foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8)) {
                    int i = line.IndexOf('=');
                    if (i > 0)
                        values[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                }
            } else {
                // Version 1.0 kept only the language in settings.txt.
                string old = Path.Combine(Folder, "settings.txt");
                if (File.Exists(old)) {
                    values["lang"] = File.ReadAllText(old).Trim();
                    Save();
                }
            }
        } catch (Exception ex) {
            Log.Write("settings load", ex);
        }
    }
    public static void Save() {
        try {
            Directory.CreateDirectory(Folder);
            var sb = new StringBuilder();
            foreach (var pair in values)
                sb.Append(pair.Key).Append('=').Append(pair.Value).Append("\r\n");
            File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false));
        } catch (Exception ex) {
            Log.Write("settings save", ex);
        }
    }
    public static string Get(string key, string fallback) {
        if (!loaded)
            Load();
        string v;
        return values.TryGetValue(key, out v) ? v : fallback;
    }
    public static int GetInt(string key, int fallback) {
        int n;
        return int.TryParse(Get(key, ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : fallback;
    }
    public static bool GetBool(string key, bool fallback) {
        string v = Get(key, "");
        return v == "" ? fallback : v == "1";
    }
    public static void Set(string key, string value) {
        if (!loaded)
            Load();
        values[key] = value ?? "";
        Save();
    }
    public static void Set(string key, int value) {
        Set(key, value.ToString(CultureInfo.InvariantCulture));
    }
    public static void Set(string key, bool value) {
        Set(key, value ? "1" : "0");
    }

    // Ctrl + Alt + A by default.
    public const Keys DefaultHotkey = Keys.Control | Keys.Alt | Keys.A;
    public static Keys Hotkey {
        get {
            return (Keys)GetInt("hotkey", (int)DefaultHotkey);
        }
        set {
            Set("hotkey", (int)value);
        }
    }
    public static string SaveFolder {
        get {
            string d = Get("saveDir", "");
            return d.Length > 0 ? d : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "DeskPin");
        }
        set {
            Set("saveDir", value);
        }
    }
    public static bool AutoSave {
        get {
            return GetBool("autoSave", false);
        }
        set {
            Set("autoSave", value);
        }
    }
    public static int JpegQuality {
        get {
            return Math.Max(30, Math.Min(100, GetInt("jpegQuality", 92)));
        }
        set {
            Set("jpegQuality", value);
        }
    }
    // The last colour, line width and text size are remembered for the next screenshot or pin.
    public static Color Ink {
        get {
            return Color.FromArgb(GetInt("ink", Color.FromArgb(240, 55, 68).ToArgb()));
        }
        set {
            Set("ink", value.ToArgb());
        }
    }
    public static int Weight {
        get {
            int w = GetInt("weight", 3);
            return w == 2 || w == 3 || w == 6 || w == 10 ? w : 3;
        }
        set {
            Set("weight", value);
        }
    }
    public static int TextPx {
        get {
            int p = GetInt("textPx", 20);
            return Array.IndexOf(Annotator.TextSizes, p) >= 0 ? p : 20;
        }
        set {
            Set("textPx", value);
        }
    }

    // Start with Windows: a value under HKCU\...\Run that starts DeskPin in the tray.
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    // What the close button of the main window does: "ask" each time, keep running in the "tray", or "exit".
    public static string CloseAction {
        get {
            string v = Get("closeAction", "ask");
            return v == "tray" || v == "exit" ? v : "ask";
        }
        set {
            Set("closeAction", value);
        }
    }
    public static bool StartWithWindows {
        get {
            try {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && k.GetValue("DeskPin") != null;
            } catch (Exception) {
                return false;
            }
        }
        set {
            try {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) {
                    if (value)
                        k.SetValue("DeskPin", "\"" + Application.ExecutablePath + "\" /tray");
                    else
                        k.DeleteValue("DeskPin", false);
                }
            } catch (Exception ex) {
                Log.Write("startup", ex);
                MessageBox.Show(ex.Message, L.T("设置"));
            }
        }
    }
    public static string HotkeyText(Keys k) {
        if ((k & Keys.KeyCode) == Keys.None)
            return L.T("无");
        var parts = new List<string>();
        if ((k & Keys.Control) != 0)
            parts.Add("Ctrl");
        if ((k & Keys.Alt) != 0)
            parts.Add("Alt");
        if ((k & Keys.Shift) != 0)
            parts.Add("Shift");
        var code = k & Keys.KeyCode;
        parts.Add(code >= Keys.D0 && code <= Keys.D9 ? ((char)('0' + (code - Keys.D0))).ToString() : code.ToString());
        return string.Join(" + ", parts);
    }
    // RegisterHotKey modifier flags, with MOD_NOREPEAT.
    public static uint HotkeyMods(Keys k) {
        uint m = 0x4000;
        if ((k & Keys.Alt) != 0)
            m |= 1;
        if ((k & Keys.Control) != 0)
            m |= 2;
        if ((k & Keys.Shift) != 0)
            m |= 4;
        return m;
    }
}

// Errors go to %AppData%\DeskPin\error.log with the full stack, so problems can be reported and found.
static class Log {
    public static string FilePath {
        get {
            return Path.Combine(Settings.Folder, "error.log");
        }
    }
    public static void Write(string where, Exception ex) {
        try {
            Directory.CreateDirectory(Settings.Folder);
            var f = new FileInfo(FilePath);
            if (f.Exists && f.Length > 1024 * 1024)
                File.Delete(FilePath);
            File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " [" + where + "] " + Desk.Version + " " + Environment.OSVersion + "\r\n" + ex + "\r\n\r\n", new UTF8Encoding(false));
        } catch (Exception) {}
    }
}

// A box that records a key combination when the user presses it.
sealed class HotkeyBox: TextBox {
    Keys keys;
    public Keys Keys {
        get {
            return keys;
        }
        set {
            keys = value;
            Text = Settings.HotkeyText(value);
        }
    }
    public HotkeyBox() {
        ReadOnly = true;
        BackColor = Color.White;
        ShortcutsEnabled = false;
    }
    protected override bool ProcessCmdKey(ref Message msg, Keys key) {
        var code = key & Keys.KeyCode;
        if (code == Keys.ControlKey || code == Keys.Menu || code == Keys.ShiftKey || code == Keys.LWin || code == Keys.RWin)
            return true;
        if (code == Keys.Tab && (key & (Keys.Control | Keys.Alt)) == 0)
            return base.ProcessCmdKey(ref msg, key);
        if ((code == Keys.Back || code == Keys.Delete) && (key & Keys.Modifiers) == 0) {
            Keys = Keys.None;
            return true;
        }
        // A global hotkey needs Ctrl or Alt, otherwise it would take over normal typing.
        if ((key & (Keys.Control | Keys.Alt)) == 0) {
            System.Media.SystemSounds.Beep.Play();
            return true;
        }
        Keys = key;
        return true;
    }
}

sealed class SettingsForm: Form {
    public SettingsForm() {
        Text = L.T("设置");
        Font = Glyphs.UiFont(9f, FontStyle.Regular);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        ClientSize = new Size(Glyphs.Px(470), Glyphs.Px(330));
        int x = Glyphs.Px(16), lw = Glyphs.Px(120), y = Glyphs.Px(18), row = Glyphs.Px(36), cw = Glyphs.Px(318);
        Func<string, Label> label = t => {
            var l = new Label {Text = L.T(t), Location = new Point(x, y + Glyphs.Px(3)), Size = new Size(lw, Glyphs.Px(22))};
            Controls.Add(l);
            return l;
        };
        label("截图快捷键");
        var hot = new HotkeyBox {Location = new Point(x + lw, y), Width = Glyphs.Px(200), Keys = Settings.Hotkey};
        Controls.Add(hot);
        var reset = new Button {Text = L.T("默认"), Location = new Point(x + lw + Glyphs.Px(208), y - 1), Size = new Size(Glyphs.Px(80), Glyphs.Px(26))};
        reset.Click += delegate {
            hot.Keys = Settings.DefaultHotkey;
        };
        Controls.Add(reset);
        y += row;
        label("保存位置");
        var folder = new TextBox {Location = new Point(x + lw, y), Width = Glyphs.Px(230), Text = Settings.SaveFolder};
        Controls.Add(folder);
        var browse = new Button {Text = L.T("浏览…"), Location = new Point(x + lw + Glyphs.Px(238), y - 1), Size = new Size(Glyphs.Px(80), Glyphs.Px(26))};
        browse.Click += delegate {
            using (var d = new FolderBrowserDialog {
            SelectedPath = folder.Text
        })
            if (d.ShowDialog(this) == DialogResult.OK)
                folder.Text = d.SelectedPath;
        };
        Controls.Add(browse);
        y += row;
        var auto = new CheckBox {Text = L.T("复制或贴图时同时自动保存 PNG 到保存位置"), Location = new Point(x + lw, y), Width = cw, Checked = Settings.AutoSave};
        Controls.Add(auto);
        y += row;
        label("JPEG 质量");
        var quality = new NumericUpDown {Location = new Point(x + lw, y), Width = Glyphs.Px(80), Minimum = 30, Maximum = 100, Value = Settings.JpegQuality};
        Controls.Add(quality);
        y += row;
        var startup = new CheckBox {Text = L.T("开机时启动（在托盘运行）"), Location = new Point(x + lw, y), Width = cw, Checked = Settings.StartWithWindows};
        Controls.Add(startup);
        y += row;
        label("关闭主窗口时");
        string[] closeValues = { "ask", "tray", "exit" };
        var close = new ComboBox {Location = new Point(x + lw, y), Width = Glyphs.Px(200), DropDownStyle = ComboBoxStyle.DropDownList};
        close.Items.AddRange(new object[] { L.T("每次询问"), L.T("最小化到托盘"), L.T("退出程序") });
        close.SelectedIndex = Array.IndexOf(closeValues, Settings.CloseAction);
        Controls.Add(close);
        y += row;
        var logLink = new LinkLabel {Text = L.T("打开错误日志所在文件夹"), Location = new Point(x + lw, y), AutoSize = true};
        logLink.LinkClicked += delegate {
            try {
                Directory.CreateDirectory(Settings.Folder);
                System.Diagnostics.Process.Start(Settings.Folder);
            } catch (Exception ex) {
                MessageBox.Show(this, ex.Message);
            }
        };
        Controls.Add(logLink);
        var ok = new Button {Text = L.T("确定"), DialogResult = DialogResult.OK, Size = new Size(Glyphs.Px(90), Glyphs.Px(30)), Location = new Point(ClientSize.Width - Glyphs.Px(206), ClientSize.Height - Glyphs.Px(44))};
        var cancel = new Button {Text = L.T("取消"), DialogResult = DialogResult.Cancel, Size = ok.Size, Location = new Point(ClientSize.Width - Glyphs.Px(106), ok.Top)};
        Controls.Add(ok);
        Controls.Add(cancel);
        AcceptButton = ok;
        CancelButton = cancel;
        FormClosing += (s, e) => {
            if (DialogResult != DialogResult.OK)
                return;
            if (hot.Keys == Keys.None) {
                MessageBox.Show(this, L.T("请设置一个快捷键。"));
                e.Cancel = true;
                return;
            }
            Settings.Hotkey = hot.Keys;
            Settings.SaveFolder = folder.Text.Trim();
            Settings.AutoSave = auto.Checked;
            Settings.JpegQuality = (int)quality.Value;
            Settings.CloseAction = closeValues[close.SelectedIndex];
            if (startup.Checked != Settings.StartWithWindows)
                Settings.StartWithWindows = startup.Checked;
        };
    }
}

// Asked when the main window is closed: keep DeskPin in the tray, or quit. The choice can be remembered.
sealed class CloseDialog : Form {
    // "tray", "exit", or null when the user cancelled.
    public string Choice;
    public CloseDialog() {
        Text = L.T("截图贴图");
        Font = Glyphs.UiFont(9f, FontStyle.Regular);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(Glyphs.Px(400), Glyphs.Px(150));
        int pad = Glyphs.Px(16);
        Controls.Add(new Label {
            Text = L.T("关闭窗口后，要让截图贴图留在托盘继续运行，还是退出程序？"),
            Location = new Point(pad, pad), Size = new Size(ClientSize.Width - pad * 2, Glyphs.Px(40))
        });
        var remember = new CheckBox {
            Text = L.T("记住我的选择（可在设置中修改）"), Location = new Point(pad, Glyphs.Px(62)), AutoSize = true
        };
        Controls.Add(remember);
        var tray = new Button {Text = L.T("最小化到托盘"), Size = new Size(Glyphs.Px(120), Glyphs.Px(30))};
        var exit = new Button {Text = L.T("退出程序"), Size = tray.Size};
        tray.Location = new Point(ClientSize.Width - pad - tray.Width * 2 - Glyphs.Px(8), ClientSize.Height - pad - tray.Height);
        exit.Location = new Point(ClientSize.Width - pad - exit.Width, tray.Top);
        tray.Click += delegate {
            Pick("tray", remember.Checked);
        };
        exit.Click += delegate {
            Pick("exit", remember.Checked);
        };
        Controls.Add(tray);
        Controls.Add(exit);
        AcceptButton = tray;
        // Esc or the title bar's X: neither, the window stays open.
        var cancel = new Button {DialogResult = DialogResult.Cancel, Size = Size.Empty, Location = new Point(-100, -100), TabStop = false};
        Controls.Add(cancel);
        CancelButton = cancel;
    }
    void Pick(string choice, bool remember) {
        Choice = choice;
        if (remember)
            Settings.CloseAction = choice;
        DialogResult = DialogResult.OK;
    }
}
