using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Threading.Tasks;
using Windows.Globalization;
using Windows.Media.Ocr;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

partial class Picker {
    // OCR. The language follows the UI language and can be switched in the result window.
    async void Recognize() {
        CommitText();
        bar.Enabled = false;
        var cursor = Cursor;
        Cursor = Cursors.WaitCursor;
        var busy = Toast.Pop(L.T("正在识别文字…"), PointToScreen(selection.Location), Toast.Busy, 0);
        try {
            var langs = Languages();
            var lang = PickLanguage(langs);
            using (var image = Result()) {
                string text = await Ocr(image, lang);
                if (IsDisposed)
                    return;
                busy.Close();
                Cursor = cursor;
                bool found = text.Trim().Length > 0;
                using (var dialog = new Form {Text = L.T("提取文字"), Size = new Size(Glyphs.Px(520), Glyphs.Px(360)), StartPosition = FormStartPosition.CenterParent, Font = Font}) {
                    var pick = new ComboBox {Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList};
                    foreach (var l in langs)
                        pick.Items.Add(L.T("识别语言：") + l.DisplayName + "（" + l.LanguageTag + "）");
                    pick.SelectedIndex = langs.IndexOf(lang);
                    // An empty result says so instead of showing a blank box.
                    var box = new TextBox {Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, Text = found ? text : L.T("没有识别到文字。可以在上方换一种识别语言再试。")};
                    var copy = new Button {Dock = DockStyle.Bottom, Height = Glyphs.Px(36), Text = L.T("复制文字"), Enabled = found};
                    copy.Click += delegate {
                        if (box.TextLength > 0 && Desk.CopyText(box.Text)) {
                            Toast.Done(L.T("已复制文字"), dialog.PointToScreen(Point.Empty));
                            dialog.Close();
                        }
                    };
                    var translate = new Button {Dock = DockStyle.Bottom, Height = Glyphs.Px(32), Text = L.T("用浏览器打开翻译（发送所选文字）"), Enabled = found};
                    translate.Click += delegate {
                        string words = box.SelectionLength > 0 ? box.SelectedText : box.Text;
                        if (words.Length > 1500) {
                            MessageBox.Show(dialog, L.T("请先选中 1500 字以内的文字再翻译。"));
                            return;
                        }
                        if (words.Length > 0)
                            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://translate.google.com/?sl=auto&tl=" + (L.Ja ? "ja" : "zh-CN") + "&op=translate&text=" + Uri.EscapeDataString(words)) {
                            UseShellExecute = true
                        });
                    };
                    pick.SelectedIndexChanged += async delegate {
                        // Copy and translate stay off until a real, non-empty result arrives.
                        var l = langs[pick.SelectedIndex];
                        pick.Enabled = copy.Enabled = translate.Enabled = false;
                        box.Text = L.T("正在识别…");
                        bool ok = false;
                        try {
                            string t = await Ocr(image, l);
                            if (!box.IsDisposed) {
                                ok = t.Trim().Length > 0;
                                box.Text = ok ? t : L.T("没有识别到文字。可以在上方换一种识别语言再试。");
                            }
                        } catch (Exception ex) {
                            if (!box.IsDisposed)
                                box.Text = ex.Message;
                        } finally {
                            if (!pick.IsDisposed) {
                                pick.Enabled = true;
                                copy.Enabled = translate.Enabled = ok;
                            }
                        }
                    };
                    dialog.Controls.Add(box);
                    dialog.Controls.Add(pick);
                    dialog.Controls.Add(translate);
                    dialog.Controls.Add(copy);
                    dialog.ShowDialog(this);
                }
            }
        } catch (Exception ex) {
            busy.Close();
            if (!IsDisposed)
                MessageBox.Show(this, ex.Message, L.T("文字识别"));
        } finally {
            busy.Close();
            if (!IsDisposed) {
                bar.Enabled = true;
                Cursor = cursor;
            }
        }
    }
    // OCR follows the UI language: Japanese UI reads Japanese, Chinese UI reads simplified Chinese.
    static Language PickLanguage(List<Language> langs) {
        string[] order = L.Ja ? new[] {"ja", "zh-Hans", "zh-CN", "zh"}: new[] {"zh-Hans", "zh-CN", "zh", "ja"};
        foreach (string tag in order)
            foreach (var l in langs)
                if (l.LanguageTag.StartsWith(tag, StringComparison.OrdinalIgnoreCase))
                    return l;
        return langs[0];
    }
    static async Task<string> Ocr(Bitmap source, Language lang) {
        var result = await OcrRun(source, lang);
        return string.Join(Environment.NewLine, result.Lines.Select(LineText));
    }
    static async Task<OcrResult> OcrRun(Bitmap source, Language lang) {
        var engine = OcrEngine.TryCreateFromLanguage(lang);
        if (engine == null)
            throw new InvalidOperationException(L.T("无法使用这个识别语言。"));
        // Screen text is small; enlarging it first makes recognition much more reliable.
        double max = OcrEngine.MaxImageDimension, k = source.Height < 1500 ? 2 : 1;
        k = Math.Min(k, Math.Min(max / source.Width, max / source.Height));
        int w = Math.Max(1, (int)(source.Width * k)), h = Math.Max(1, (int)(source.Height * k));
        byte[] png;
        using (var big = new Bitmap(w, h, PixelFormat.Format32bppArgb)) {
            using (var g = Graphics.FromImage(big)) {
                g.Clear(Color.White);
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                g.DrawImage(source, 0, 0, w, h);
            }
            using (var ms = new MemoryStream()) {
                big.Save(ms, ImageFormat.Png);
                png = ms.ToArray();
            }
        }
        using (var stream = new InMemoryRandomAccessStream()) {
            using (var writer = new DataWriter(stream)) {
                writer.WriteBytes(png);
                await writer.StoreAsync();
                writer.DetachStream();
            }
            stream.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(stream);
            using (var pixels = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied)) {
                return await engine.RecognizeAsync(pixels);
            }
        }
    }
    // Table recognition: OCR the area, then rebuild rows and columns from where each word sits.
    async void RecognizeTable() {
        CommitText();
        bar.Enabled = false;
        var cursor = Cursor;
        Cursor = Cursors.WaitCursor;
        var busy = Toast.Pop(L.T("正在识别表格…"), PointToScreen(selection.Location), Toast.Busy, 0);
        try {
            var langs = Languages();
            List<List<string>> rows;
            using (var image = Result()) {
                var result = await OcrRun(image, PickLanguage(langs));
                var words = new List<KeyValuePair<string, RectangleF>>();
                foreach (var line in result.Lines)
                    foreach (var w in line.Words) {
                        var b = w.BoundingRect;
                        words.Add(new KeyValuePair<string, RectangleF>(w.Text, new RectangleF((float)b.X, (float)b.Y, (float)b.Width, (float)b.Height)));
                    }
                rows = Tables.Build(words);
            }
            if (IsDisposed)
                return;
            busy.Close();
            Cursor = cursor;
            if (rows.Count == 0) {
                Toast.Pop(L.T("没有识别到文字。"), PointToScreen(selection.Location), Toast.Bad);
                return;
            }
            Tables.Show(this, rows, Font);
        } catch (Exception ex) {
            busy.Close();
            if (!IsDisposed)
                MessageBox.Show(this, ex.Message, L.T("识别表格"));
        } finally {
            busy.Close();
            if (!IsDisposed) {
                bar.Enabled = true;
                Cursor = cursor;
            }
        }
    }
    // Windows OCR returns Chinese and Japanese one character per word; join those without spaces.
    static string LineText(OcrLine line) {
        string text = "";
        foreach (var word in line.Words)
            text = Tables.Join(text, word.Text);
        return text;
    }
    // The OCR languages Windows has, or an explanation of how to add one.
    static List<Language> Languages() {
        var langs = OcrEngine.AvailableRecognizerLanguages.ToList();
        if (langs.Count == 0)
            throw new InvalidOperationException(L.T("Windows 没有安装文字识别语言。请在「设置 → 时间和语言 → 语言和区域」添加「中文(简体)」等语言，并在语言选项里安装 OCR（光学字符识别）。"));
        return langs;
    }
    [DllImport("user32")]static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [DllImport("user32")]static extern bool UnregisterHotKey(IntPtr h, int id);
    Timer timer;
    Bitmap lastPage, candidate;
    Stitch.Lines lastLines;
    Stitch.Strip longImage;
    // Scroll capture only takes a screen after the user scrolls: the wheel (touchpad too), the scroll keys,
    // or a drag that started outside the captured area (a scroll bar). Screens that change on their own
    // (animations, videos, a blinking caret) are never joined. scrolledAt: Environment.TickCount of the last scroll.
    bool scrolled;
    int scrolledAt;
    bool pressOutside;
    Rectangle liveArea;
    IntPtr mouseHook, keyHook;
    HookProc mouseProc, keyProc;
    delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential)]struct MouseHookData {
        public int X, Y, MouseData, Flags, Time;
        public IntPtr Extra;
    }
    [DllImport("user32", SetLastError = true)]static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32")]static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32")]static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
    [DllImport("kernel32", CharSet = CharSet.Unicode)]static extern IntPtr GetModuleHandle(string name);
    GifWriter movie;
    DateTime started;
    int recorded;
    bool live, video, across;
    LiveStatus status;
    int pages;
    string endNote;
    // across: horizontal scroll capture, pages are joined left to right instead of top to bottom.
    void Live(bool gif, bool sideways = false) {
        CommitText();
        string tip = gif ? L.T("开始后录制选区，F8 完成，F9 取消。最多录制 45 秒。") : sideways ? L.T("开始后在原窗口向右滚动（Shift + 滚轮、触控板横向滑动或拖动横向滚动条）。每次滚动停下后截一屏并拼接，不滚动就不会截图；每次保留至少三分之一重叠区域。也可按 F7 手动接一屏。F8 完成并编辑长图，F9 取消。固定的侧边栏会自动识别。") : L.T("开始后在原窗口向下滚动（滚轮、触控板、拖动滚动条或翻页键）。每次滚动停下后截一屏并拼接，不滚动就不会截图；每次保留至少三分之一重叠区域。也可按 F7 手动接一屏。F8 完成并编辑长图，F9 取消。固定的标题栏和底栏会自动识别。");
        if (MessageBox.Show(this, tip, gif ? L.T("录制 GIF") : sideways ? L.T("横向滚动截图") : L.T("滚动长截图"), MessageBoxButtons.OKCancel) != DialogResult.OK)
            return;
        video = gif;
        across = !gif && sideways;
        if ((!gif && !RegisterHotKey(Handle, 77, 0x4000, (uint)Keys.F7)) || !RegisterHotKey(Handle, 78, 0x4000, (uint)Keys.F8) || !RegisterHotKey(Handle, 79, 0x4000, (uint)Keys.F9)) {
            ReleaseKeys();
            MessageBox.Show(this, L.T("F7、F8 或 F9 已被其他程序占用。"));
            return;
        }
        try {
            if (gif)
                movie = new GifWriter(selection.Width, selection.Height);
            else {
                lastPage = frame.Clone(selection, PixelFormat.Format32bppArgb);
                lastLines = Stitch.Read(lastPage, across);
                longImage = new Stitch.Strip(Result(), across);
            }
            live = true;
            Opacity = 0;
            TopMost = false;
            started = DateTime.UtcNow;
            recorded = 0;
            pages = 1;
            endNote = null;
            var screenArea = new Rectangle(PointToScreen(selection.Location), selection.Size);
            status = gif? new LiveStatus(screenArea, L.T("● 正在录制 GIF"), L.T("F8 保存 · F9 取消"), Color.FromArgb(220, 50, 60))
                     : new LiveStatus(screenArea, across ? L.T("横向滚动截图") : L.T("滚动长截图"), L.T("F7 接一屏 · F8 完成 · F9 取消"), Toast.Busy);
            if (gif)
                status.Progress(L.T("0 秒"));
            else {
                status.Progress(Pages());
                status.Result(across ? L.T("请向右滚动") : L.T("请向下滚动"), true);
            }
            status.Show();
            if (!gif) {
                liveArea = screenArea;
                scrolled = false;
                if (!WatchScrolling())
                    status.Result(L.T("无法监听滚动，请滚动后按 F7 拼接"), false);
            }
            timer = new Timer {Interval = gif ? 200 : 150};
            timer.Tick += delegate {
                if (video)
                    CaptureVideo();
                else
                    AutoPage();
            };
            timer.Start();
        } catch (Exception ex) {
            StopLive(false);
            Log.Write("live", ex);
            MessageBox.Show(this, ex.Message);
        }
    }
    void ReleaseKeys() {
        foreach (int id in new[] {77, 78, 79})
            UnregisterHotKey(Handle, id);
        StopWatching();
    }
    // Low-level mouse and keyboard hooks tell when the user scrolls, in any window. They only note the time:
    // the screen is taken by the timer once scrolling has stopped.
    bool WatchScrolling() {
        mouseProc = OnMouseHook;
        keyProc = OnKeyHook;
        var module = GetModuleHandle(null);
        mouseHook = SetWindowsHookEx(14, mouseProc, module, 0);
        keyHook = SetWindowsHookEx(13, keyProc, module, 0);
        return mouseHook != IntPtr.Zero;
    }
    void StopWatching() {
        if (mouseHook != IntPtr.Zero)
            UnhookWindowsHookEx(mouseHook);
        if (keyHook != IntPtr.Zero)
            UnhookWindowsHookEx(keyHook);
        mouseHook = keyHook = IntPtr.Zero;
    }
    IntPtr OnMouseHook(int code, IntPtr w, IntPtr l) {
        if (code >= 0 && live && !video) {
            int msg = w.ToInt32();
            if (msg == 0x20A || msg == 0x20E)          // vertical and horizontal wheel
                Scrolled();
            else if (msg == 0x201) {                    // left button down: outside the area it may be a scroll bar
                var data = (MouseHookData)Marshal.PtrToStructure(l, typeof(MouseHookData));
                pressOutside = !liveArea.Contains(data.X, data.Y);
            } else if (msg == 0x202 && pressOutside) {  // ...released: a clicked or dragged scroll bar
                pressOutside = false;
                Scrolled();
            }
        }
        return CallNextHookEx(IntPtr.Zero, code, w, l);
    }
    IntPtr OnKeyHook(int code, IntPtr w, IntPtr l) {
        if (code >= 0 && live && !video && (w.ToInt32() == 0x100 || w.ToInt32() == 0x104)) {
            int vk = Marshal.ReadInt32(l);
            // Space, Page Up/Down, End, Home and the arrow keys scroll most windows.
            if (vk >= 0x20 && vk <= 0x28)
                Scrolled();
        }
        return CallNextHookEx(IntPtr.Zero, code, w, l);
    }
    void Scrolled() {
        scrolledAt = Environment.TickCount;
        if (scrolled)
            return;
        scrolled = true;
        if (status != null)
            status.Result(L.T("检测到滚动，停下后自动拼接…"), true);
    }
    [StructLayout(LayoutKind.Sequential)]struct CursorInfo {
        public int Size, Flags;
        public IntPtr Cursor;
        public int X, Y;
    }
    [StructLayout(LayoutKind.Sequential)]struct IconInfo {
        public bool IsIcon;
        public int HotX, HotY;
        public IntPtr Mask, Color;
    }
    [DllImport("user32")]static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32")]static extern bool GetIconInfo(IntPtr icon, out IconInfo info);
    [DllImport("user32")]static extern bool DrawIconEx(IntPtr hdc, int x, int y, IntPtr icon, int w, int h, int step, IntPtr brush, int flags);
    [DllImport("gdi32")]static extern bool DeleteObject(IntPtr obj);
    // Screen copies do not include the mouse pointer; GIF recordings draw it in, since it shows what is going on.
    static void DrawCursor(Graphics g, Point origin) {
        var ci = new CursorInfo {Size = Marshal.SizeOf(typeof(CursorInfo))};
        if (!GetCursorInfo(ref ci) || (ci.Flags & 1) == 0 || ci.Cursor == IntPtr.Zero)
            return;
        IconInfo ii;
        if (!GetIconInfo(ci.Cursor, out ii))
            return;
        try {
            var hdc = g.GetHdc();
            try {
                DrawIconEx(hdc, ci.X - ii.HotX - origin.X, ci.Y - ii.HotY - origin.Y, ci.Cursor, 0, 0, 0, IntPtr.Zero, 3);
            } finally {
                g.ReleaseHdc(hdc);
            }
        } finally {
            if (ii.Mask != IntPtr.Zero)
                DeleteObject(ii.Mask);
            if (ii.Color != IntPtr.Zero)
                DeleteObject(ii.Color);
        }
    }
    Bitmap Sample(bool cursor = false) {
        var b = new Bitmap(selection.Width, selection.Height, PixelFormat.Format32bppArgb);
        try {
            var at = PointToScreen(selection.Location);
            using (var g = Graphics.FromImage(b)) {
                g.CopyFromScreen(at, Point.Empty, b.Size);
                if (cursor)
                    DrawCursor(g, at);
            }
            return b;
        } catch {
            b.Dispose();
            throw;
        }
    }
    void CaptureVideo() {
        try {
            var now = DateTime.UtcNow;
            using (var b = Sample(true))
                movie.Append(b, now);
            recorded++;
            double secs = (now - started).TotalSeconds;
            if (status != null)
                status.Progress(string.Format(L.T("{0:0.0} 秒 / 45 秒 · {1} 帧 · {2:0.0} MB"), secs, recorded, movie.Length / 1048576.0));
            if (secs >= 45) {
                endNote = L.T("已到 45 秒上限，自动停止");
                StopLive(true);
            } else if (movie.Length >= 100L * 1024 * 1024) {
                endNote = L.T("已到 100 MB 上限，自动停止");
                StopLive(true);
            }
        } catch (Exception ex) {
            StopLive(false);
            Log.Write("gif", ex);
            MessageBox.Show(this, ex.Message, L.T("录制失败"));
        }
    }
    // After a scroll: wait until the input has paused and the picture holds still (smooth scrolling has
    // finished), then join one screen. Without a scroll nothing is taken.
    void AutoPage() {
        if (!scrolled)
            return;
        int since = Environment.TickCount - scrolledAt;
        if (since < 250)
            return;
        try {
            using (var page = Sample()) {
                // Content that keeps moving (a video in the area) never holds still: join anyway after 3 seconds.
                if (!Stitch.Same(candidate, page) && since < 3000) {
                    if (candidate != null)
                        candidate.Dispose();
                    candidate = (Bitmap)page.Clone();
                    return;
                }
                scrolled = false;
                if (candidate != null) {
                    candidate.Dispose();
                    candidate = null;
                }
                MergePage(page, false);
            }
        } catch (Exception ex) {
            StopLive(false);
            Log.Write("scroll", ex);
            MessageBox.Show(this, ex.Message);
        }
    }
    void AppendPage() {
        scrolled = false;
        try {
            using (var page = Sample())
                MergePage(page, true);
        } catch (Exception ex) {
            StopLive(false);
            Log.Write("scroll", ex);
            MessageBox.Show(this, ex.Message);
        }
    }
    void MergePage(Bitmap b, bool manual) {
        var lines = Stitch.Read(b, across);
        int fixedEnd;
        int d = Stitch.Find(lastLines, lines, out fixedEnd);
        if (d == 0) {
            if (manual) {
                System.Media.SystemSounds.Beep.Play();
                status.Result(L.T("画面没有变化，请先滚动"), false);
            } else
                status.Result(across ? L.T("请向右滚动") : L.T("请向下滚动"), true);
            return;
        }
        if (d < 0) {
            if (manual)
                System.Media.SystemSounds.Exclamation.Play();
            status.Result(across ? L.T("没找到重叠部分：请往回滚一点，每次只滚动不到三分之二宽度") : L.T("没找到重叠部分：请往回滚一点，每次只滚动不到三分之二高度"), false);
            return;
        }
        int w = across ? longImage.Width + d : b.Width, h = across ? b.Height : longImage.Height + d;
        if ((long)w * h > 32000000 || w > 32000 || h > 32000) {
            endNote = L.T("已到图片尺寸上限，自动完成");
            StopLive(true);
            return;
        }
        longImage.Add(b, d, fixedEnd);
        lastPage.Dispose();
        lastPage = (Bitmap)b.Clone();
        lastLines = lines;
        System.Media.SystemSounds.Asterisk.Play();
        pages++;
        status.Progress(Pages());
        status.Result(string.Format(L.T("✓ 已拼接第 {0} 屏"), pages), true);
    }
    void StopLive(bool keep) {
        live = false;
        ReleaseKeys();
        if (timer != null) {
            timer.Stop();
            timer.Dispose();
            timer = null;
        }
        if (status != null) {
            status.Close();
            status = null;
        }
        Opacity = 1;
        TopMost = true;
        Activate();
        try {
            if (keep && video && recorded > 0) {
                if (endNote != null)
                    Toast.Pop(endNote, PointToScreen(selection.Location), Toast.Bad);
                movie.Finish(DateTime.UtcNow);
                using (var d = new SaveFileDialog {Filter = L.T("GIF 动图|*.gif"), FileName = L.T("录屏_") + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".gif"}) {
                    try {
                        System.IO.Directory.CreateDirectory(Settings.SaveFolder);
                        d.InitialDirectory = Settings.SaveFolder;
                    } catch (Exception) {}
                    if (d.ShowDialog(this) == DialogResult.OK) {
                        movie.Save(d.FileName);
                        Toast.Done(L.T("GIF 已保存：") + Path.GetFileName(d.FileName), PointToScreen(selection.Location));
                        Close();
                    }
                }
            } else if (keep && video) {
                Toast.Pop(L.T("没有录到画面"), PointToScreen(selection.Location), Toast.Bad);
            } else if (keep && !video && longImage != null) {
                string done = string.Format(L.T("长截图完成：共 {0} 屏，{1} × {2} px"), pages, longImage.Width, longImage.Height);
                if (endNote != null)
                    done = endNote + "。" + done;
                Desk.Edit(longImage.Compose(), PointToScreen(selection.Location), done);
                Close();
            }
        } catch (Exception ex) {
            Log.Write("finish live", ex);
            MessageBox.Show(this, ex.Message, L.T("录制失败"));
        } finally {
            ReleaseMedia();
        }
    }
    void ReleaseMedia() {
        scrolled = false;
        lastLines = null;
        if (candidate != null) {
            candidate.Dispose();
            candidate = null;
        }
        if (movie != null) {
            movie.Dispose();
            movie = null;
        }
        if (lastPage != null) {
            lastPage.Dispose();
            lastPage = null;
        }
        if (longImage != null) {
            longImage.Dispose();
            longImage = null;
        }
    }
    protected override void WndProc(ref Message m) {
        if (live && m.Msg == 0x312) {
            int id = m.WParam.ToInt32();
            if (id == 77)
                AppendPage();
            else if (id == 78 || id == 79) {
                // F8 also joins the last screen, if the user scrolled after the last join.
                if (id == 78 && !video && scrolled)
                    AppendPage();
                if (live)
                    StopLive(id == 78);
            }
            return;
        }
        base.WndProc(ref m);
    }
    string Pages() {
        return string.Format(L.T("已截 {0} 屏 · {1} × {2}"), pages, longImage.Width, longImage.Height);
    }
    protected override void OnFormClosed(FormClosedEventArgs e) {
        if (status != null) {
            status.Close();
            status = null;
        }
        if (live) {
            ReleaseKeys();
            if (timer != null)
                timer.Dispose();
            ReleaseMedia();
        }
        base.OnFormClosed(e);
    }
}

