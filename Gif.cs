using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

// GIF recording. Frames are encoded on a background thread into a temporary file:
// - each frame gets its own palette (exact when it has 255 colours or fewer, median cut otherwise),
//   instead of the fixed web palette GDI+ uses;
// - only the area that changed since the previous frame is stored, with unchanged pixels transparent;
// - each frame is shown for as long as it really lasted, so playback runs at the recorded speed.
sealed class GifWriter: IDisposable {
    sealed class Frame {
        public int[] Px;
        public DateTime Time;
    }
    readonly int width, height;
    readonly string temp;
    readonly FileStream file;
    readonly BlockingCollection<Frame> queue = new BlockingCollection<Frame>(6);
    readonly Thread worker;
    int[] previous;
    long delayAt = -1;
    DateTime shownAt;
    Exception error;
    long length;
    int frames;
    bool finished;
    public long Length {
        get {
            return Interlocked.Read(ref length);
        }
    }
    public int Frames {
        get {
            return frames;
        }
    }
    public GifWriter(int w, int h) {
        width = w;
        height = h;
        temp = Path.Combine(Path.GetTempPath(), "DeskPin_" + Guid.NewGuid().ToString("N") + ".gif");
        file = new FileStream(temp, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 16);
        worker = new Thread(Run) {
            IsBackground = true, Name = "GIF encoder"
        };
        worker.Start();
    }
    // Called on the UI thread. When the encoder is behind, the frame is skipped; timing stays right
    // because every frame carries the time it was taken.
    public void Append(Bitmap b, DateTime time) {
        if (error != null)
            throw new IOException(error.Message, error);
        var data = b.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var px = new int[width * height];
        try {
            for (int y = 0; y < height; y++)
                Marshal.Copy(data.Scan0 + y * data.Stride, px, y * width, width);
        } finally {
            b.UnlockBits(data);
        }
        frames++;
        queue.TryAdd(new Frame {Px = px, Time = time});
    }
    void Run() {
        try {
            foreach (var f in queue.GetConsumingEnumerable())
                Encode(f);
        } catch (Exception ex) {
            error = ex;
            foreach (var f in queue.GetConsumingEnumerable()) {}
        }
    }
    static void Word(Stream s, int v) {
        s.WriteByte((byte)v);
        s.WriteByte((byte)(v >> 8));
    }
    void SetDelay(DateTime until) {
        if (delayAt < 0)
            return;
        int cs = Math.Max(2, (int)Math.Round((until - shownAt).TotalMilliseconds / 10));
        if (cs > 65535)
            cs = 65535;
        long here = file.Position;
        file.Position = delayAt;
        Word(file, cs);
        file.Position = here;
    }
    void Encode(Frame f) {
        int[] px = f.Px;
        // The area that changed; nothing changed means the previous frame simply stays longer.
        int l = 0, t = 0, r = width - 1, bt = height - 1;
        bool first = previous == null;
        if (!first) {
            l = width;
            t = height;
            r = -1;
            bt = -1;
            for (int y = 0; y < height; y++) {
                int row = y * width;
                for (int x = 0; x < width; x++)
                    if (((px[row + x]^previous[row + x]) & 0xFFFFFF) != 0) {
                        if (x < l)
                            l = x;
                        if (x > r)
                            r = x;
                        if (y < t)
                            t = y;
                        bt = y;
                    }
            }
            if (r < 0)
                return;
        }
        int w = r - l + 1, h = bt - t + 1;
        if (first) {
            file.Write(new byte[] {71, 73, 70, 56, 57, 97}, 0, 6);
            Word(file, width);
            Word(file, height);
            file.WriteByte(0);
            file.WriteByte(0);
            file.WriteByte(0);
            byte[] loop = {33, 255, 11, 78, 69, 84, 83, 67, 65, 80, 69, 50, 46, 48, 3, 1, 0, 0, 0};
            file.Write(loop, 0, loop.Length);
        } else
            SetDelay(f.Time);
        // Palette and indexes; index 255 is "unchanged" (transparent) after the first frame.
        bool clear = !first;
        var idx = new byte[w * h];
        var palette = new int[256];
        int colors = Quantize(px, l, t, w, h, clear ? previous : null, clear ? 255 : 256, idx, palette);
        // Graphic control: keep the previous frame (disposal 1), transparency, delay filled in later.
        file.WriteByte(33);
        file.WriteByte(249);
        file.WriteByte(4);
        file.WriteByte((byte)(4 | (clear ? 1 : 0)));
        delayAt = file.Position;
        Word(file, 10);
        file.WriteByte((byte)(clear ? 255 : 0));
        file.WriteByte(0);
        shownAt = f.Time;
        file.WriteByte(44);
        Word(file, l);
        Word(file, t);
        Word(file, w);
        Word(file, h);
        file.WriteByte(0x80 | 7);
        var table = new byte[768];
        for (int i = 0; i < colors; i++) {
            table[i * 3] = (byte)(palette[i] >> 16);
            table[i * 3 + 1] = (byte)(palette[i] >> 8);
            table[i * 3 + 2] = (byte)palette[i];
        }
        file.Write(table, 0, 768);
        Lzw(file, idx);
        previous = px;
        Interlocked.Exchange(ref length, file.Position);
    }

    // Fills idx with palette indexes for the area; pixels equal to the previous frame get index 255.
    // Returns the number of palette entries used.
    int Quantize(int[] px, int l, int t, int w, int h, int[] prev, int max, byte[] idx, int[] palette) {
        // Exact palette when the area has few colours (most screen content).
        var exact = new Dictionary<int, int>();
        bool fits = true;
        for (int y = 0; y < h && fits; y++) {
            int row = (t + y) * width + l;
            for (int x = 0; x < w; x++) {
                int c = px[row + x] & 0xFFFFFF;
                if (prev != null && c == (prev[row + x] & 0xFFFFFF))
                    continue;
                if (!exact.ContainsKey(c)) {
                    if (exact.Count >= max) {
                        fits = false;
                        break;
                    }
                    exact[c] = exact.Count;
                }
            }
        }
        if (fits) {
            foreach (var pair in exact)
                palette[pair.Value] = pair.Key;
            for (int y = 0; y < h; y++) {
                int row = (t + y) * width + l, o = y * w;
                for (int x = 0; x < w; x++) {
                    int c = px[row + x] & 0xFFFFFF;
                    idx[o + x] = prev != null && c == (prev[row + x] & 0xFFFFFF) ? (byte)255 : (byte)exact[c];
                }
            }
            return Math.Max(1, exact.Count);
        }
        // Median cut over a 15-bit colour histogram; each box becomes the average of its pixels.
        var count = new int[32768];
        var sum = new long[32768 * 3];
        for (int y = 0; y < h; y++) {
            int row = (t + y) * width + l;
            for (int x = 0; x < w; x++) {
                int c = px[row + x] & 0xFFFFFF;
                if (prev != null && c == (prev[row + x] & 0xFFFFFF))
                    continue;
                int k = ((c >> 9) & 0x7C00) | ((c >> 6) & 0x3E0) | ((c >> 3) & 0x1F);
                count[k]++;
                sum[k * 3] += (c >> 16) & 255;
                sum[k * 3 + 1] += (c >> 8) & 255;
                sum[k * 3 + 2] += c & 255;
            }
        }
        var bins = new List<int>();
        for (int k = 0; k < 32768; k++)
            if (count[k] > 0)
                bins.Add(k);
        var boxes = new List<int[]> {bins.ToArray()};
        while (boxes.Count < max) {
            int pick = -1, pickRange = 0, pickAxis = 0;
            for (int i = 0; i < boxes.Count; i++) {
                var bx = boxes[i];
                if (bx.Length < 2)
                    continue;
                for (int axis = 0; axis < 3; axis++) {
                    int lo = 31, hi = 0;
                    foreach (int k in bx) {
                        int v = (k >> (10 - 5 * axis)) & 31;
                        if (v < lo)
                            lo = v;
                        if (v > hi)
                            hi = v;
                    }
                    if (hi - lo > pickRange) {
                        pickRange = hi - lo;
                        pick = i;
                        pickAxis = axis;
                    }
                }
            }
            if (pick < 0)
                break;
            var box = boxes[pick];
            int shift = 10 - 5 * pickAxis;
            Array.Sort(box, (a, c) => ((a >> shift) & 31).CompareTo((c >> shift) & 31));
            long total = 0;
            foreach (int k in box)
                total += count[k];
            long half = 0;
            int cut = 1;
            for (int i = 0; i < box.Length - 1; i++) {
                half += count[box[i]];
                if (half * 2 >= total) {
                    cut = i + 1;
                    break;
                }
                cut = i + 1;
            }
            var a1 = new int[cut];
            var a2 = new int[box.Length - cut];
            Array.Copy(box, a1, cut);
            Array.Copy(box, cut, a2, 0, a2.Length);
            boxes[pick] = a1;
            boxes.Add(a2);
        }
        var map = new int[32768];
        for (int i = 0; i < boxes.Count; i++) {
            long n = 0, r = 0, g = 0, bl = 0;
            foreach (int k in boxes[i]) {
                n += count[k];
                r += sum[k * 3];
                g += sum[k * 3 + 1];
                bl += sum[k * 3 + 2];
                map[k] = i;
            }
            palette[i] = n == 0 ? 0 : (int)(r / n) << 16 | (int)(g / n) << 8 | (int)(bl / n);
        }
        for (int y = 0; y < h; y++) {
            int row = (t + y) * width + l, o = y * w;
            for (int x = 0; x < w; x++) {
                int c = px[row + x] & 0xFFFFFF;
                if (prev != null && c == (prev[row + x] & 0xFFFFFF)) {
                    idx[o + x] = 255;
                    continue;
                }
                idx[o + x] = (byte)map[((c >> 9) & 0x7C00) | ((c >> 6) & 0x3E0) | ((c >> 3) & 0x1F)];
            }
        }
        return Math.Max(1, boxes.Count);
    }

    // GIF LZW with 8-bit codes, written in 255-byte sub-blocks.
    readonly int[] codes = new int[4096 * 256];
    readonly int[] stamp = new int[4096 * 256];
    int generation;
    sealed class Bits {
        readonly Stream s;
        readonly byte[] block = new byte[256];
        int used, acc, count;
        public Bits(Stream o) {
            s = o;
        }
        public void Put(int code, int size) {
            acc |= code << count;
            count += size;
            while (count >= 8) {
                Byte((byte)acc);
                acc >>= 8;
                count -= 8;
            }
        }
        void Byte(byte b) {
            block[used++] = b;
            if (used == 255) {
                s.WriteByte(255);
                s.Write(block, 0, 255);
                used = 0;
            }
        }
        public void Flush() {
            if (count > 0) {
                Byte((byte)acc);
                acc = 0;
                count = 0;
            }
            if (used > 0) {
                s.WriteByte((byte)used);
                s.Write(block, 0, used);
                used = 0;
            }
            s.WriteByte(0);
        }
    }
    void Lzw(Stream s, byte[] data) {
        const int Clear = 256, End = 257;
        s.WriteByte(8);
        var bits = new Bits(s);
        int size = 9, next = 258;
        generation++;
        bits.Put(Clear, size);
        int cur = data[0];
        for (int i = 1; i < data.Length; i++) {
            int c = data[i], key = (cur << 8) | c;
            if (stamp[key] == generation) {
                cur = codes[key];
                continue;
            }
            bits.Put(cur, size);
            stamp[key] = generation;
            codes[key] = next;
            if (next >= (1 << size))
                size++;
            next++;
            if (next == 4096) {
                bits.Put(Clear, size);
                generation++;
                size = 9;
                next = 258;
            }
            cur = c;
        }
        bits.Put(cur, size);
        // The decoder adds one more entry after reading the last code; its code size can grow with it.
        if (next >= (1 << size) && size < 12)
            size++;
        bits.Put(End, size);
        bits.Flush();
    }
    public void Finish(DateTime end) {
        if (finished)
            return;
        finished = true;
        queue.CompleteAdding();
        worker.Join();
        if (error != null)
            throw new IOException(error.Message, error);
        SetDelay(end);
        file.WriteByte(59);
        file.Flush();
    }
    public void Save(string target) {
        file.Flush();
        file.Position = 0;
        using (var o = File.Create(target))
            file.CopyTo(o);
    }
    public void Dispose() {
        if (!finished) {
            finished = true;
            queue.CompleteAdding();
            worker.Join();
        }
        file.Dispose();
        queue.Dispose();
        try {
            File.Delete(temp);
        } catch (Exception) {}
    }
}
