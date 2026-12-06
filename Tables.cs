using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

// Turns OCR words with their positions into rows and columns, and shows them as an editable table
// that can be copied (pastes into Excel as cells) or saved as CSV.
static class Tables {
    sealed class Cell {
        public float L, R;
        public string Text;
        public int Row, Column;
    }
    // Chinese and Japanese characters (and their punctuation), which are written without spaces between them.
    public static bool Cjk(char c) {
        return (c >= 0x2E80 && c <= 0x9FFF) || (c >= 0xF900 && c <= 0xFAFF) || (c >= 0xFF00 && c <= 0xFFEF) || (c >= 0x3000 && c <= 0x303F);
    }
    // Joins two pieces of OCR text: no space between Chinese or Japanese characters, a space otherwise.
    public static string Join(string a, string b) {
        if (a.Length == 0)
            return b;
        if (b.Length == 0)
            return a;
        return Cjk(a[a.Length - 1]) && Cjk(b[0]) ? a + b : a + " " + b;
    }
    public static List<List<string>> Build(List<KeyValuePair<string, RectangleF>> words) {
        var result = new List<List<string>>();
        words = words.Where(w => w.Key.Trim().Length > 0 && w.Value.Height > 0).ToList();
        if (words.Count == 0)
            return result;
        var heights = words.Select(w => w.Value.Height).OrderBy(h => h).ToList();
        float h0 = heights[heights.Count / 2];
        // Rows: words whose vertical centres are close belong to the same row.
        var rows = new List<List<KeyValuePair<string, RectangleF>>>();
        var centres = new List<float>();
        foreach (var w in words.OrderBy(w => w.Value.Top + w.Value.Height / 2)) {
            float cy = w.Value.Top + w.Value.Height / 2;
            int last = rows.Count - 1;
            if (last >= 0 && Math.Abs(cy - centres[last]) < h0 * 0.6f) {
                rows[last].Add(w);
                centres[last] = rows[last].Average(x => x.Value.Top + x.Value.Height / 2);
            } else {
                rows.Add(new List<KeyValuePair<string, RectangleF>> {w});
                centres.Add(cy);
            }
        }
        // Cells: within a row, words separated by a gap wider than about one character height start a new cell.
        var cells = new List<Cell>();
        for (int r = 0; r < rows.Count; r++) {
            Cell cur = null;
            foreach (var w in rows[r].OrderBy(x => x.Value.Left)) {
                if (cur != null && w.Value.Left - cur.R < h0 * 1.0f) {
                    cur.Text = Join(cur.Text, w.Key);
                    cur.R = Math.Max(cur.R, w.Value.Right);
                } else {
                    cur = new Cell {L = w.Value.Left, R = w.Value.Right, Text = w.Key, Row = r};
                    cells.Add(cur);
                }
            }
        }
        // Columns: narrow cells define the column ranges first; a wide cell that spans several columns
        // (a title, a merged cell) is put in the one it overlaps most and does not merge them.
        var cols = new List<float[]>();
        foreach (var c in cells.OrderBy(c => c.R - c.L)) {
            var over = new List<int>();
            for (int i = 0; i < cols.Count; i++)
                if (Math.Min(c.R, cols[i][1]) - Math.Max(c.L, cols[i][0]) > 0)
                    over.Add(i);
            if (over.Count == 0)
                cols.Add(new[] {c.L, c.R});
            else if (over.Count == 1) {
                cols[over[0]][0] = Math.Min(cols[over[0]][0], c.L);
                cols[over[0]][1] = Math.Max(cols[over[0]][1], c.R);
            }
        }
        // Expanding can make neighbouring columns overlap; merge those.
        cols = cols.OrderBy(c => c[0]).ToList();
        for (int i = 1; i < cols.Count; i++)
            if (cols[i][0] < cols[i - 1][1]) {
                cols[i - 1][1] = Math.Max(cols[i - 1][1], cols[i][1]);
                cols.RemoveAt(i);
                i--;
            }
        foreach (var c in cells) {
            int best = 0;
            float most = float.MinValue;
            for (int i = 0; i < cols.Count; i++) {
                float o = Math.Min(c.R, cols[i][1]) - Math.Max(c.L, cols[i][0]);
                if (o > most) {
                    most = o;
                    best = i;
                }
            }
            c.Column = best;
        }
        for (int r = 0; r < rows.Count; r++) {
            var line = Enumerable.Repeat("", cols.Count).ToList();
            foreach (var c in cells.Where(c => c.Row == r).OrderBy(c => c.L))
                line[c.Column] = Join(line[c.Column], c.Text);
            result.Add(line);
        }
        return result;
    }
    static string Clean(object v) {
        return (v == null ? "" : v.ToString()).Replace("\r", "").Replace("\n", " ").Replace("\t", " ");
    }
    static string Csv(string s) {
        return s.IndexOfAny(new[] {',', '"', '\n', '\r'}) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }
    static List<List<string>> Read(DataGridView grid) {
        var rows = new List<List<string>>();
        foreach (DataGridViewRow row in grid.Rows) {
            if (row.IsNewRow)
                continue;
            rows.Add(row.Cells.Cast<DataGridViewCell>().Select(c => Clean(c.Value)).ToList());
        }
        // Drop rows that were emptied while editing.
        return rows.Where(r => r.Any(c => c.Trim().Length > 0)).ToList();
    }
    public static void Show(IWin32Window owner, List<List<string>> rows, Font font) {
        int count = rows.Max(r => r.Count);
        using (var dialog = new Form {Text = L.T("识别表格"), Size = new Size(Glyphs.Px(760), Glyphs.Px(480)), StartPosition = FormStartPosition.CenterParent, Font = font, MinimizeBox = false, ShowInTaskbar = false}) {
            var grid = new DataGridView {Dock = DockStyle.Fill, AllowUserToAddRows = true, AllowUserToDeleteRows = true, BackgroundColor = Color.White, BorderStyle = BorderStyle.None,
                                         AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.DisplayedCells, RowHeadersWidth = Glyphs.Px(44), ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableWithoutHeaderText
                                        };
            for (int i = 0; i < count; i++) {
                string name = i < 26 ? ((char)('A' + i)).ToString() : "C" + (i + 1);
                grid.Columns.Add("c" + i, name);
                grid.Columns[i].SortMode = DataGridViewColumnSortMode.NotSortable;
            }
            foreach (var r in rows)
                grid.Rows.Add(r.Cast<object>().ToArray());
            var tip = new Label {Dock = DockStyle.Top, Height = Glyphs.Px(30), Padding = new Padding(Glyphs.Px(8), Glyphs.Px(6), 0, 0), ForeColor = Color.FromArgb(100, 106, 116),
            Text = string.Format(L.T("识别出 {0} 行 × {1} 列。可以直接修改单元格，再复制到 Excel 或保存为 CSV。"), rows.Count, count)
                                };
            var buttons = new FlowLayoutPanel {Dock = DockStyle.Bottom, Height = Glyphs.Px(46), FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(Glyphs.Px(6))};
            var copy = new Button {Text = L.T("复制表格（可粘贴到 Excel）"), AutoSize = true, Height = Glyphs.Px(32)};
            var save = new Button {Text = L.T("另存为 CSV…"), AutoSize = true, Height = Glyphs.Px(32)};
            copy.Click += delegate {
                grid.EndEdit();
                var data = Read(grid);
                if (data.Count == 0)
                    return;
                if (!Desk.CopyText(string.Join("\r\n", data.Select(r => string.Join("\t", r)))))
                    return;
                Toast.Done(L.T("已复制表格，可以粘贴到 Excel"), dialog.PointToScreen(Point.Empty));
            };
            save.Click += delegate {
                grid.EndEdit();
                var data = Read(grid);
                if (data.Count == 0)
                    return;
                using (var d = new SaveFileDialog {Filter = L.T("CSV 文件|*.csv"), FileName = L.T("表格_") + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".csv"}) {
                    if (d.ShowDialog(dialog) != DialogResult.OK)
                        return;
                    // UTF-8 with BOM so Excel reads Chinese and Japanese correctly.
                    File.WriteAllText(d.FileName, string.Join("\r\n", data.Select(r => string.Join(",", r.Select(Csv)))) + "\r\n", new UTF8Encoding(true));
                    Toast.Done(L.T("已保存：") + Path.GetFileName(d.FileName), dialog.PointToScreen(Point.Empty));
                }
            };
            buttons.Controls.Add(copy);
            buttons.Controls.Add(save);
            dialog.Controls.Add(grid);
            dialog.Controls.Add(tip);
            dialog.Controls.Add(buttons);
            dialog.ShowDialog(owner);
        }
    }
}
