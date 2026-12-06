using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

// Scroll capture: finds how far the content moved between two screens and joins them.
// Every line of the picture (a row, or a column when scrolling sideways) is summed up as the
// brightness of 64 strips across it. Two screens are compared line by line over the whole overlap,
// and lines of one flat colour are left out, so blank margins cannot fake a match.
// Bars that stay put at the start and end (a fixed header, footer or sidebar) are found and kept in place.
static class Stitch {
    const int Strips = 64;
    public sealed class Lines {
        public int Count;
        public float[][] Sig;
        public bool[] Flat;
        public long Hash;
    }
    static int[] Pixels(Bitmap b, out int stride) {
        var r = new Rectangle(0, 0, b.Width, b.Height);
        var data = b.LockBits(r, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try {
            stride = data.Stride / 4;
            var px = new int[stride * b.Height];
            Marshal.Copy(data.Scan0, px, 0, px.Length);
            return px;
        } finally {
            b.UnlockBits(data);
        }
    }
    public static Lines Read(Bitmap b, bool across) {
        int stride;
        var px = Pixels(b, out stride);
        int count = across ? b.Width : b.Height, side = across ? b.Height : b.Width;
        int k = Math.Min(Strips, side);
        var lines = new Lines {Count = count, Sig = new float[count][], Flat = new bool[count]};
        long hash = 17;
        for (int i = 0; i < count; i++) {
            var sig = new float[k];
            int first = -1;
            bool flat = true;
            for (int s = 0; s < k; s++) {
                int from = s * side / k, to = (s + 1) * side / k;
                long sum = 0;
                for (int j = from; j < to; j++) {
                    int c = across ? px[j * stride + i] : px[i * stride + j];
                    c &= 0xFFFFFF;
                    if (first < 0)
                        first = c;
                    else if (flat && c != first)
                        flat = false;
                    sum += ((c >> 16) & 255) * 299 + ((c >> 8) & 255) * 587 + (c & 255) * 114;
                    hash = hash * 31 + c;
                }
                sig[s] = sum / 1000f / Math.Max(1, to - from);
            }
            lines.Sig[i] = sig;
            lines.Flat[i] = flat;
        }
        lines.Hash = hash;
        return lines;
    }
    // Exactly the same picture (used to tell when scrolling has stopped).
    public static bool Same(Bitmap a, Bitmap b) {
        if (a == null || b == null || a.Size != b.Size)
            return false;
        int sa, sb;
        var pa = Pixels(a, out sa);
        var pb = Pixels(b, out sb);
        for (int y = 0; y < a.Height; y++)
            for (int x = 0; x < a.Width; x++)
                if (((pa[y * sa + x]^pb[y * sb + x]) & 0xFFFFFF) != 0)
                    return false;
        return true;
    }
    static float Diff(float[] a, float[] b) {
        float d = 0;
        for (int i = 0; i < a.Length; i++)
            d += Math.Abs(a[i] - b[i]);
        return d / a.Length;
    }

    // shift: how many lines the content moved (0 = nothing moved, -1 = no overlap found).
    // fixedEnd: lines at the end (footer or right sidebar) that stayed in place.
    public static int Find(Lines prev, Lines next, out int fixedEnd) {
        fixedEnd = 0;
        int n = prev.Count;
        if (n != next.Count || n < 8)
            return -1;
        if (prev.Hash == next.Hash)
            return 0;
        const float Same = 0.6f;
        // Fixed bars: lines equal in both screens at the very start or end, up to a third each.
        int top = 0;
        while (top < n / 3 && Diff(prev.Sig[top], next.Sig[top]) < Same)
            top++;
        int bottom = 0;
        while (bottom < n / 3 && Diff(prev.Sig[n - 1 - bottom], next.Sig[n - 1 - bottom]) < Same)
            bottom++;
        int end = n - bottom;              // lines [top, end) scroll
        int span = end - top;
        if (span < 8)
            return 0;
        // Moved content: next line i shows what prev line i+d showed.
        double best = double.MaxValue;
        int shift = -1;
        var costs = new double[span];
        for (int d = 1; d <= span * 3 / 4; d++) {
            double sum = 0;
            int used = 0;
            for (int i = top; i + d < end; i++) {
                if (prev.Flat[i + d] && next.Flat[i])
                    continue;   // blank on both: tells nothing
                sum += Diff(next.Sig[i], prev.Sig[i + d]);
                used++;
            }
            // Too few informative lines in the overlap to trust this shift.
            if (used < Math.Max(6, (span - d) / 12)) {
                costs[d] = double.MaxValue;
                continue;
            }
            double cost = sum / used;
            costs[d] = cost;
            if (cost < best) {
                best = cost;
                shift = d;
            }
        }
        if (shift < 0 || best > 4.0)
            return -1;
        // Repeating content (equal table rows) can match at several shifts; take the smallest shift that is
        // practically as good, since the overlap the user is asked to keep makes the move small.
        for (int d = 1; d < shift; d++)
            if (costs[d] <= best + 0.15 && costs[d] <= 1.0) {
                shift = d;
                break;
            }
        fixedEnd = bottom;
        return shift;
    }

    // A long image kept as strips, so each joined screen adds a strip instead of copying everything so far.
    public sealed class Strip: IDisposable {
        readonly List<Bitmap> parts = new List<Bitmap>();
        readonly bool across;
        public int Width, Height;
        public Strip(Bitmap first, bool sideways) {
            across = sideways;
            parts.Add(first);
            Width = first.Width;
            Height = first.Height;
        }
        int Along {
            get {
                return across ? Width : Height;
            }
        }
        // Joins the next screen: the last fixedEnd lines (a fixed footer) move to the new end,
        // and the d new lines of content go in front of them.
        public void Add(Bitmap page, int d, int fixedEnd) {
            int n = across ? page.Width : page.Height;
            Trim(fixedEnd);
            var r = across ? new Rectangle(n - fixedEnd - d, 0, d + fixedEnd, page.Height) : new Rectangle(0, n - fixedEnd - d, page.Width, d + fixedEnd);
            parts.Add(page.Clone(r, PixelFormat.Format32bppArgb));
            if (across)
                Width += d + fixedEnd;
            else
                Height += d + fixedEnd;
        }
        void Trim(int lines) {
            while (lines > 0 && parts.Count > 0) {
                var last = parts[parts.Count - 1];
                int len = across ? last.Width : last.Height;
                if (len <= lines) {
                    parts.RemoveAt(parts.Count - 1);
                    last.Dispose();
                    lines -= len;
                    if (across)
                        Width -= len;
                    else
                        Height -= len;
                    continue;
                }
                var keep = across ? new Rectangle(0, 0, len - lines, last.Height) : new Rectangle(0, 0, last.Width, len - lines);
                parts[parts.Count - 1] = last.Clone(keep, PixelFormat.Format32bppArgb);
                last.Dispose();
                if (across)
                    Width -= lines;
                else
                    Height -= lines;
                lines = 0;
            }
        }
        public Bitmap Compose() {
            var b = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
            int at = 0;
            using (var g = Graphics.FromImage(b))
                foreach (var p in parts) {
                    if (across) {
                        g.DrawImageUnscaled(p, at, 0);
                        at += p.Width;
                    } else {
                        g.DrawImageUnscaled(p, 0, at);
                        at += p.Height;
                    }
                }
            return b;
        }
        public void Dispose() {
            foreach (var p in parts)
                p.Dispose();
            parts.Clear();
        }
    }
}
