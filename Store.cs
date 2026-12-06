using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

// The last closed pins are kept on disk (%AppData%\DeskPin\closed), so a pin closed by mistake
// can be reopened from the tray menu. Pins still open when DeskPin quits are not kept.
static class PinStore {
    const int KeepClosed = 12;
    // Set while DeskPin quits, so the pins it closes do not go to the closed list.
    public static bool Exiting;
    static string ClosedFolder {
        get {
            return Path.Combine(Settings.Folder, "closed");
        }
    }
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // Reads a PNG without keeping the file open, as a 32-bit image like every other image in DeskPin.
    static Bitmap Load(string file) {
        using (var ms = new MemoryStream(File.ReadAllBytes(file)))
            using (var img = Image.FromStream(ms)) {
                var b = new Bitmap(img.Width, img.Height, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(b))
                    g.DrawImage(img, new Rectangle(0, 0, img.Width, img.Height));
                return b;
            }
    }

    public sealed class Entry {
        public string File, Title;
        public Bitmap Thumb;
    }
    public static void RememberClosed(Bitmap b) {
        try {
            Directory.CreateDirectory(ClosedFolder);
            b.Save(Path.Combine(ClosedFolder, "closed_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff", Inv) + ".png"), ImageFormat.Png);
            foreach (var old in Directory.GetFiles(ClosedFolder, "closed_*.png").OrderByDescending(f => f).Skip(KeepClosed))
                try {
                    File.Delete(old);
                } catch (Exception) {}
        } catch (Exception ex) {
            Log.Write("remember pin", ex);
        }
    }
    // Newest first, with a small picture for the menu.
    public static List<Entry> Closed() {
        var list = new List<Entry>();
        try {
            if (!Directory.Exists(ClosedFolder))
                return list;
            foreach (var f in Directory.GetFiles(ClosedFolder, "closed_*.png").OrderByDescending(f => f).Take(KeepClosed)) {
                try {
                    var e = new Entry {File = f};
                    string stamp = Path.GetFileNameWithoutExtension(f).Substring(7);
                    DateTime t;
                    string when = DateTime.TryParseExact(stamp, "yyyyMMdd_HHmmss_fff", Inv, DateTimeStyles.None, out t) ? t.ToString("MM-dd HH:mm") : stamp;
                    using (var b = Load(f)) {
                        int n = Glyphs.Px(40);
                        double k = Math.Min((double)n / b.Width, (double)n / b.Height);
                        e.Thumb = new Bitmap(Math.Max(1, (int)(b.Width * k)), Math.Max(1, (int)(b.Height * k)));
                        using (var g = Graphics.FromImage(e.Thumb)) {
                            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                            g.DrawImage(b, 0, 0, e.Thumb.Width, e.Thumb.Height);
                        }
                        e.Title = when + "   " + b.Width + " × " + b.Height;
                    }
                    list.Add(e);
                } catch (Exception) {}
            }
        } catch (Exception ex) {
            Log.Write("closed pins", ex);
        }
        return list;
    }
    public static void Reopen(Entry e) {
        try {
            var pos = Cursor.Position;
            Glyphs.Use(pos);
            var pin = new Pin(Load(e.File), pos);
            try {
                File.Delete(e.File);
            } catch (Exception) {} pin.Show();
            pin.Activate();
        } catch (Exception ex) {
            Desk.Failed("reopen pin", ex);
        }
    }
}
