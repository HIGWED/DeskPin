using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

// Automated checks for the parts that are pure computation: scroll capture joining, GIF encoding,
// table rebuilding and the annotation layer. Run test.bat; it prints each check and exits with 1 on failure.
static class DeskPinTests {
    static int failures;
    static void Check(bool ok, string what) {
        Console.WriteLine((ok ? "  ok    " : "  FAIL  ") + what);
        if (!ok)
            failures++;
    }
    static int Main() {
        Console.WriteLine("Scroll capture");
        TestStitch();
        Console.WriteLine("GIF");
        TestGif();
        Console.WriteLine("Tables");
        TestTables();
        Console.WriteLine("Annotations");
        TestMarks();
        Console.WriteLine(failures == 0 ? "All checks passed." : failures + " check(s) failed.");
        return failures == 0 ? 0 : 1;
    }

    // A white document with rows of dark "words" and many blank lines, like a web page.
    static Bitmap Document(int seed, int w, int h) {
        var b = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        var r = new Random(seed);
        using (var g = Graphics.FromImage(b)) {
            g.Clear(Color.White);
            for (int y = 40; y < h - 40; y += 22) {
                if (r.Next(5) == 0)
                    continue;
                int x = 60, len = r.Next(5, 40);
                for (int i = 0; i < len && x < w - 60; i++) {
                    int cw = r.Next(4, 10);
                    g.FillRectangle(Brushes.Black, x, y + r.Next(0, 4), cw, r.Next(8, 13));
                    x += cw + r.Next(2, 8);
                }
            }
        }
        return b;
    }
    // What the screen shows at scroll position y, with a fixed header and footer drawn over it.
    static Bitmap Screen(Bitmap doc, int y, int h, int header, int footer) {
        var b = doc.Clone(new Rectangle(0, y, doc.Width, h), PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(b)) {
            if (header > 0)
                g.FillRectangle(Brushes.SteelBlue, 0, 0, b.Width, header);
            if (footer > 0) {
                g.FillRectangle(Brushes.DarkGreen, 0, h - footer, b.Width, footer);
                g.FillRectangle(Brushes.Yellow, 10, h - footer + 5, 50, 10);
            }
        }
        return b;
    }
    static void TestStitch() {
        foreach (int header in new[] { 0, 50 })
            foreach (int footer in new[] { 0, 40 }) {
                using (var doc = Document(header + footer, 800, 6000)) {
                    int view = 700, pos = 0, wrong = 0;
                    var first = Screen(doc, 0, view, header, footer);
                    var lines = Stitch.Read(first, false);
                    using (var strip = new Stitch.Strip(first, false)) {
                        var rnd = new Random(7);
                        while (pos + view < doc.Height) {
                            int old = pos;
                            pos = Math.Min(pos + rnd.Next(60, (view - header - footer) * 2 / 3), doc.Height - view);
                            using (var page = Screen(doc, pos, view, header, footer)) {
                                var next = Stitch.Read(page, false);
                                int fixedEnd, d = Stitch.Find(lines, next, out fixedEnd);
                                if (d != pos - old)
                                    wrong++;
                                if (d > 0) {
                                    strip.Add(page, d, fixedEnd);
                                    lines = next;
                                }
                            }
                        }
                        int bad = 0;
                        using (var result = strip.Compose()) {
                            bool size = result.Height == doc.Height;
                            if (size)
                                for (int y = header; y < doc.Height - footer; y += 3)
                                    for (int x = 0; x < doc.Width; x += 7)
                                        if (result.GetPixel(x, y) != doc.GetPixel(x, y))
                                            bad++;
                            Check(wrong == 0 && size && bad == 0, string.Format("vertical, header {0}, footer {1}: every shift found, result matches", header, footer));
                        }
                    }
                }
            }
        using (var wide = new Bitmap(3000, 400)) {
            using (var g = Graphics.FromImage(wide))
                for (int i = 0; i < 6; i++)
                    using (var part = Document(10 + i, 500, 400))
                        g.DrawImage(part, i * 500, 0);
            using (var a = wide.Clone(new Rectangle(0, 0, 600, 400), PixelFormat.Format32bppArgb))
            using (var b = wide.Clone(new Rectangle(250, 0, 600, 400), PixelFormat.Format32bppArgb)) {
                int fixedEnd;
                Check(Stitch.Find(Stitch.Read(a, true), Stitch.Read(b, true), out fixedEnd) == 250, "horizontal shift found");
                Check(Stitch.Find(Stitch.Read(a, false), Stitch.Read((Bitmap)a.Clone(), false), out fixedEnd) == 0, "no scroll gives 0");
                Check(Stitch.Same(a, (Bitmap)a.Clone()) && !Stitch.Same(a, b), "same picture detected");
            }
        }
    }

    static void TestGif() {
        int w = 320, h = 200;
        string file = Path.Combine(Path.GetTempPath(), "DeskPin_test.gif");
        var t = new DateTime(2026, 1, 1);
        Bitmap first = null;
        using (var gif = new GifWriter(w, h)) {
            for (int i = 0; i < 8; i++) {
                using (var b = new Bitmap(w, h, PixelFormat.Format32bppArgb)) {
                    using (var g = Graphics.FromImage(b)) {
                        g.Clear(Color.White);
                        g.FillRectangle(Brushes.Navy, 10 + i * 10, 20, 60, 40);
                        if (i >= 4)
                            for (int x = 0; x < w; x++)
                                using (var p = new Pen(Color.FromArgb(x * 255 / w, (x * 3) % 256, 255 - x * 255 / w)))
                                    g.DrawLine(p, x, 150, x, 199);
                    }
                    if (i == 0)
                        first = (Bitmap)b.Clone();
                    gif.Append(b, t.AddMilliseconds(i * 200));
                    // The same picture again: no new frame, the previous one just lasts longer.
                    if (i == 2)
                        gif.Append(b, t.AddMilliseconds(i * 200 + 100));
                }
                System.Threading.Thread.Sleep(30);
            }
            gif.Finish(t.AddMilliseconds(8 * 200));
            gif.Save(file);
        }
        // Frame count and delays are read from the file's own blocks; the first frame is decoded by GDI+.
        var delays = GifDelays(File.ReadAllBytes(file));
        Check(delays.Count == 8, "8 frames (the repeated picture adds none)");
        Check(delays.All(d => d == 20), "every frame lasts 0.2 s as recorded");
        using (var img = Image.FromFile(file)) {
            Check(img.Width == w && img.Height == h, "size kept");
            using (var f = new Bitmap(img)) {
                bool same = true;
                for (int y = 0; y < h; y += 2)
                    for (int x = 0; x < w; x += 2)
                        same &= f.GetPixel(x, y).ToArgb() == first.GetPixel(x, y).ToArgb();
                Check(same, "first frame has exact colours");
            }
        }
        first.Dispose();
        File.Delete(file);
    }

    // Walks the GIF blocks and returns each frame's delay in 1/100 s.
    static List<int> GifDelays(byte[] d) {
        var delays = new List<int>();
        int at = 13 + ((d[10] & 0x80) != 0 ? 3 * (2 << (d[10] & 7)) : 0), delay = 0;
        while (at < d.Length && d[at] != 0x3B) {
            if (d[at] == 0x21) {
                if (d[at + 1] == 0xF9)
                    delay = d[at + 4] | d[at + 5] << 8;
                at += 2;
            } else if (d[at] == 0x2C) {
                delays.Add(delay);
                int packed = d[at + 9];
                at += 10 + ((packed & 0x80) != 0 ? 3 * (2 << (packed & 7)) : 0) + 1;
            } else
                throw new InvalidDataException("unexpected GIF block");
            while (d[at] != 0)
                at += d[at] + 1;
            at++;
        }
        return delays;
    }

    static void TestTables() {
        var words = new List<KeyValuePair<string, RectangleF>>();
        string[,] cells = { { "名前", "数量", "価格" }, { "apple", "3", "120" }, { "orange", "10", "80" } };
        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 3; c++)
                words.Add(new KeyValuePair<string, RectangleF>(cells[r, c], new RectangleF(20 + c * 150, 10 + r * 30, 60, 16)));
        var rows = Tables.Build(words);
        Check(rows.Count == 3 && rows.All(r => r.Count == 3), "3 x 3 grid rebuilt");
        Check(rows[1][0] == "apple" && rows[2][2] == "80", "cells in place");
        Check(Tables.Join("中", "文") == "中文" && Tables.Join("a", "b") == "a b", "Chinese joined without spaces, Latin with");
    }

    static void TestMarks() {
        using (var image = new Bitmap(200, 200))
        using (var layer = new MarkLayer(image)) {
            var whole = new Rectangle(0, 0, 200, 200);
            for (int i = 0; i < 3; i++)
                layer.Add(new Mark(Tool.Number, Color.Red, 3, new Point(30 + i * 50, 50), whole));
            Check(string.Join(",", layer.Items.Select(m => m.Number)) == "1,2,3", "numbers 1, 2, 3");
            layer.Save();
            layer.Remove(layer.Items[1]);
            Check(string.Join(",", layer.Items.Select(m => m.Number)) == "1,2", "renumbered after removing one");
            layer.Undo();
            Check(layer.Items.Count == 3, "undo brings it back");
            layer.Redo();
            Check(layer.Items.Count == 2, "redo removes it again");
            var text = new Mark(Tool.Text, Color.Black, 3, Point.Empty, whole) { Area = new Rectangle(10, 10, 80, 10), Text = "a", FontPx = 16 };
            int shortText = text.Bounds.Height;
            text.Text = "a long line that wraps over several lines in a narrow box";
            Check(text.Bounds.Height > shortText, "text height follows the text (measure cache refreshed)");
        }
    }
}
