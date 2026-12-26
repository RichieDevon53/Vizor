using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.Text;

namespace Vizor
{
    public class TextWord
    {
        public string Text;
        public string Url = "";
        public Font Font;
        public float X, W;
        public int Start;    // position in the reveal order, in characters
        public bool Code, Soft, Mark, Emoji; // Emoji is drawn whole: half of one is not a character
    }

    public class TextLine
    {
        public List<TextWord> Words = new List<TextWord>();
        public int Y, H, Gap;       // Gap is included in H, above the text
        public int Start, End;
        public bool Code, Rule;
        public bool Table, TableHeader, TableFirst, TableLast;
        public float[] TableCols;
        public float TableWidth;
        public int CodeBlock;      // 1-based fenced block id, 0 for prose or inline code
        public bool CodeFirst;     // first visual line of a fenced block (holds the Copy chip)
    }

    /* Word-wraps parsed markdown into fixed-height lines. Positions only ever grow at the
       tail while text streams in, so what is already written stays where it is. */
    public class AnswerLayout
    {
        public List<TextLine> Lines = new List<TextLine>();
        public List<string> CodeBlocks = new List<string>(); // raw text of each fenced block, in order
        public string Title = "";                            // first heading, or first prose line
        public int Height, Total;

        static readonly StringFormat Fmt = MakeFormat();
        static readonly Dictionary<Font, Dictionary<string, float>> widths = new Dictionary<Font, Dictionary<string, float>>(); // a font's hash is shared by other typefaces of its size
        static int cached;
        static readonly Dictionary<RunStyle, Font> fonts = new Dictionary<RunStyle, Font>();
        static readonly Bitmap probe = new Bitmap(1, 1);
        static readonly Graphics pg = MakeProbe();

        static float scale = 1f;
        public static float Scale
        {
            get { return scale; }
            set { if (scale == value) return; scale = value; fonts.Clear(); widths.Clear(); cached = 0; }
        }
        public static int RowH { get { return Theme.P(24 * scale); } }

        static StringFormat MakeFormat()
        {
            StringFormat f = (StringFormat)StringFormat.GenericTypographic.Clone();
            f.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
            return f;
        }

        static Graphics MakeProbe()
        {
            Graphics g = Graphics.FromImage(probe);
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            return g;
        }

        public static StringFormat Format { get { return Fmt; } }

        public static Font FontFor(RunStyle s)
        {
            RunStyle key = s & ~RunStyle.Soft;
            Font f;
            if (fonts.TryGetValue(key, out f)) return f;
            bool head = (s & RunStyle.Head) != 0;
            FontStyle fs = FontStyle.Regular;
            if ((s & RunStyle.Bold) != 0) fs |= FontStyle.Bold;
            if ((s & RunStyle.Italic) != 0) fs |= FontStyle.Italic;
            if ((s & RunStyle.Code) != 0) f = Theme.Mono((head ? 11f : 9.25f) * scale);
            else if (head) f = Theme.Display(12.5f * scale, fs);
            else f = Theme.Font(10.5f * scale, fs);
            fonts[key] = f;
            return f;
        }

        public static float Measure(string text, Font font)
        {
            Dictionary<string, float> known;
            float w;
            if (widths.TryGetValue(font, out known) && known.TryGetValue(text, out w)) return w;
            w = pg.MeasureString(text, font, PointF.Empty, Fmt).Width;
            if (cached > 6000) { widths.Clear(); cached = 0; known = null; }
            if (known == null) widths[font] = known = new Dictionary<string, float>();
            known[text] = w;
            cached++;
            return w;
        }

        /* How many characters fit, at least one whole one. Doubles, then halves: a token may be very long. */
        static int Fit(string t, Font f, float room)
        {
            int good = 1, bad = 16;
            while (bad < t.Length && Measure(t.Substring(0, bad), f) <= room) { good = bad; bad *= 2; }
            if (bad >= t.Length) { bad = t.Length; if (bad <= 400 && Measure(t, f) <= room) return bad; }
            while (bad - good > 1)
            {
                int mid = (good + bad) / 2;
                if (Measure(t.Substring(0, mid), f) <= room) good = mid; else bad = mid;
            }
            int n = good;
            while (n > 0 && n < t.Length && Joined(t, n)) n--;
            if (n == 0) for (n = 1; n < t.Length && Joined(t, n); ) n++;
            return n;
        }

        static bool Joined(string t, int i) { return char.IsLowSurrogate(t[i]) && char.IsHighSurrogate(t[i - 1]) || t[i] == 0xFE0F || t[i] == 0x200D || t[i - 1] == 0x200D; }

        /* Longer than any line, so its exact width does not matter. */
        static float Wide(string t, Font f) { return t.Length > 400 ? 1e6f : Measure(t, f); }

        /* Text prints left to right without shifting; the newest letters are in the accent colour. */
        public static void Print(Graphics g, string s, Font f, Color c, float x, float y, double part)
        {
            int shown = (int)Math.Ceiling(Math.Max(0, Math.Min(1, part)) * s.Length);
            PrintTo(g, s, f, c, x, y, shown, shown < s.Length ? 2 : 0);
        }

        public static void PrintTo(Graphics g, string s, Font f, Color c, float x, float y, int shown, int hot)
        {
            shown = Math.Min(shown, s.Length);
            if (shown <= 0) return;
            int cool = Math.Max(0, shown - hot);
            if (cool > 0) using (SolidBrush b = new SolidBrush(c)) g.DrawString(s.Substring(0, cool), f, b, x, y, Fmt);
            if (cool < shown) using (SolidBrush b = new SolidBrush(Theme.T.Accent)) g.DrawString(s.Substring(cool, shown - cool), f, b, x + (cool > 0 ? Measure(s.Substring(0, cool), f) : 0), y, Fmt);
        }

        public static AnswerLayout Build(string source, bool streaming, int width)
        {
            return Build(source, streaming, width, false);
        }

        /* Reader mode keeps a gutter on the first code line for its Copy chip. */
        public static AnswerLayout Build(string source, bool streaming, int width, bool reader)
        {
            AnswerLayout L = new AnswerLayout();
            int lineH = RowH, pos = 0, y = 0;
            List<MdBlock> blocks = Markdown.Parse(source, streaming);
            L.Title = FindTitle(blocks);
            int codeId = 0;
            StringBuilder code = null;
            bool prevCode = false;
            float codeGutter = reader ? CodeGutter() : 0f;
            for (int bi = 0; bi < blocks.Count; bi++)
            {
                MdBlock b = blocks[bi];
                bool newCodeBlock = false;
                if (b.Code)
                {
                    if (!prevCode || b.Gap)
                    {
                        if (code != null) { L.CodeBlocks[codeId - 1] = code.ToString(); code = null; }
                        codeId++; L.CodeBlocks.Add(""); code = new StringBuilder(); newCodeBlock = true;
                    }
                    else if (code == null) code = new StringBuilder(L.CodeBlocks[codeId - 1]);
                    foreach (MdRun cr in b.Runs) code.Append(cr.Text);
                    code.Append('\n');
                }
                else if (code != null) { L.CodeBlocks[codeId - 1] = code.ToString(); code = null; }
                // With too many columns each would be a few letters wide: such rows are written as wrapped lines instead.
                if (b.Table && b.TableCols > 0 && b.Cells != null && (b.TableCols == 1 || width / b.TableCols >= Theme.P(52 * Math.Max(1, scale))))
                {
                    int end = bi;
                    while (end < blocks.Count && blocks[end].Table && blocks[end].TableCols == b.TableCols && blocks[end].Cells != null && (end == bi || !blocks[end].Gap)) end++;
                    LayoutTable(L, blocks, bi, end, width, lineH, ref pos, ref y);
                    bi = end - 1;
                    prevCode = false;
                    continue;
                }
                int gap = b.Gap ? Theme.P(9) : 0;
                float indent = b.Code ? Theme.P(10) : b.Indent * Theme.P(20);
                bool firstVisual = newCodeBlock;
                float limit = width;
                if (b.Code && firstVisual && reader) limit = Math.Max(indent + Theme.P(40), width - codeGutter);
                TextLine line = null;
                Action newLine = delegate
                {
                    line = new TextLine { Y = y, Gap = gap, H = lineH + gap, Start = pos, End = pos, Code = b.Code, Rule = b.Rule, CodeBlock = b.Code ? codeId : 0, CodeFirst = b.Code && firstVisual };
                    if (b.Code) firstVisual = false;
                    y += line.H;
                    gap = 0;
                    L.Lines.Add(line);
                };
                newLine();
                if (b.Rule) { pos++; line.End = pos; prevCode = false; continue; }
                if (b.Marker.Length > 0)
                {
                    Font mf = FontFor(RunStyle.Normal);
                    float mw = Measure(b.Marker, mf);
                    line.Words.Add(new TextWord { Text = b.Marker, Font = mf, X = Math.Max(0, indent - mw - Theme.P(7)), W = mw, Start = pos, Mark = true });
                    pos += b.Marker.Length;
                    line.End = pos;
                }
                float x = indent;
                foreach (MdRun run in b.Runs)
                {
                    Font f = FontFor(run.Style);
                    foreach (string piece in Pieces(run.Text))
                    {
                        string t = piece;
                        bool emoji = IsEmoji(piece, 0);
                        f = emoji ? EmojiFont : FontFor(run.Style);
                        while (t.Length > 0)
                        {
                            float w = Wide(t, f);
                            string rest = "";
                            if (x + w > limit && t.Trim().Length > 0)
                            {
                                if (x > indent) { newLine(); x = indent; limit = width; }
                                if (w > limit - indent)
                                {
                                    // One unbreakable token wider than the paper (URLs, long code).
                                    int n = Fit(t, f, limit - indent);
                                    rest = t.Substring(n);
                                    t = t.Substring(0, n);
                                    w = Measure(t, f);
                                }
                            }
                            if (t.Trim().Length > 0)
                            {
                                line.Words.Add(new TextWord { Emoji = emoji, Text = t, Url = run.Url ?? "", Font = f, X = x, W = w, Start = pos, Code = (run.Style & RunStyle.Code) != 0, Soft = (run.Style & RunStyle.Soft) != 0 });
                                pos += t.Length;
                                line.End = pos;
                            }
                            x += w;
                            t = rest;
                        }
                    }
                }
                prevCode = b.Code;
            }
            if (code != null) { L.CodeBlocks[codeId - 1] = code.ToString(); code = null; }
            L.Height = y;
            L.Total = pos;
            return L;
        }

        /* The first fenced code line in a reader holds a Copy chip on the right. */
        static float CodeGutter()
        {
            float w = Measure(Lang.T("Copy"), Theme.Label);
            float copied = Measure(Lang.T("Copied"), Theme.Label);
            float failed = Measure(Lang.T("Copy failed"), Theme.Label);
            if (copied > w) w = copied;
            if (failed > w) w = failed;
            return w + Theme.P(22);
        }

        static string FindTitle(List<MdBlock> blocks)
        {
            string first = "";
            foreach (MdBlock b in blocks)
            {
                if (b.Rule || b.Table || b.Code) continue;
                StringBuilder sb = new StringBuilder();
                bool head = false;
                foreach (MdRun r in b.Runs)
                {
                    if ((r.Style & RunStyle.Head) != 0) head = true;
                    sb.Append(r.Text);
                }
                string text = sb.ToString().Trim();
                if (text.Length == 0) continue;
                if (text.Length > 140) text = text.Substring(0, 140);
                if (head) return text;
                if (first.Length == 0) first = text;
            }
            return first;
        }

        static void LayoutTable(AnswerLayout L, List<MdBlock> blocks, int start, int end, int width, int lineH, ref int pos, ref int y)
        {
            int cols = blocks[start].TableCols;
            float pad = width < 240 ? 3f : Theme.P(7);
            float[] minW = new float[cols];
            float[] prefW = new float[cols];
            float maxMin = Math.Max(14f, width / (float)cols);
            float baseMin = Math.Min(maxMin, Theme.P(36 * Math.Max(1, scale)));
            for (int c = 0; c < cols; c++) { minW[c] = baseMin; prefW[c] = baseMin; }
            for (int r = start; r < end; r++)
            {
                MdBlock b = blocks[r];
                for (int c = 0; c < cols && c < b.Cells.Count; c++)
                {
                    float cw = 2 * pad;
                    foreach (MdRun run in b.Cells[c])
                    {
                        foreach (string piece in Pieces(run.Text))
                        {
                            float pw = Wide(piece, IsEmoji(piece, 0) ? EmojiFont : FontFor(run.Style));
                            cw += pw;
                            if (piece.Trim().Length == 0) continue;
                            pw += 2 * pad;
                            if (pw > minW[c]) minW[c] = Math.Min(maxMin, pw);
                        }
                    }
                    if (cw > prefW[c]) prefW[c] = Math.Min(width * 0.65f, cw);
                    if (prefW[c] < minW[c]) prefW[c] = minW[c];
                }
            }
            float[] colW = new float[cols];
            float sumMin = 0, sumPref = 0;
            for (int c = 0; c < cols; c++) { sumMin += minW[c]; sumPref += prefW[c]; }
            float tableW = width;
            if (sumMin >= width)
            {
                float sc = width / sumMin;
                for (int c = 0; c < cols; c++) colW[c] = minW[c] * sc;
            }
            else if (sumPref <= width)
            {
                float extra = (width - sumPref) / cols;
                for (int c = 0; c < cols; c++) colW[c] = prefW[c] + extra;
            }
            else
            {
                float avail = width - sumMin;
                float flex = sumPref - sumMin;
                for (int c = 0; c < cols; c++)
                    colW[c] = minW[c] + (flex > 0.5f ? avail * (prefW[c] - minW[c]) / flex : 0);
            }
            float[] colXs = new float[cols];
            float curX = 0;
            for (int c = 0; c < cols; c++) { colXs[c] = curX; curX += colW[c]; }

            for (int r = start; r < end; r++)
            {
                MdBlock b = blocks[r];
                int gap = r == start && b.Gap ? Theme.P(9) : 0;
                List<List<TextWord>>[] cellLines = new List<List<TextWord>>[cols];
                int maxSub = 1;
                for (int c = 0; c < cols; c++)
                {
                    cellLines[c] = new List<List<TextWord>>();
                    List<TextWord> cur = new List<TextWord>();
                    cellLines[c].Add(cur);
                    float innerW = Math.Max(6f, colW[c] - 2 * pad);
                    float cx = 0;
                    if (c < b.Cells.Count)
                    {
                        foreach (MdRun run in b.Cells[c])
                        {
                            foreach (string piece in Pieces(run.Text))
                            {
                                string t = piece;
                                bool emoji = IsEmoji(piece, 0);
                                Font f = emoji ? EmojiFont : FontFor(run.Style);
                                while (t.Length > 0)
                                {
                                    float w = Wide(t, f);
                                    string rest = "";
                                    if (cx + w > innerW && t.Trim().Length > 0)
                                    {
                                        if (cx > 0) { cur = new List<TextWord>(); cellLines[c].Add(cur); cx = 0; }
                                        if (w > innerW)
                                        {
                                            int n = Fit(t, f, innerW);
                                            rest = t.Substring(n);
                                            t = t.Substring(0, n);
                                            w = Measure(t, f);
                                        }
                                    }
                                    if (t.Trim().Length > 0)
                                        cur.Add(new TextWord { Emoji = emoji, Text = t, Url = run.Url ?? "", Font = f, X = colXs[c] + pad + cx, W = w, Code = (run.Style & RunStyle.Code) != 0, Soft = (run.Style & RunStyle.Soft) != 0 });
                                    cx += w;
                                    t = rest;
                                }
                            }
                        }
                    }
                    if (cellLines[c].Count > maxSub) maxSub = cellLines[c].Count;
                }
                for (int sub = 0; sub < maxSub; sub++)
                {
                    int lg = sub == 0 ? gap : 0;
                    TextLine tl = new TextLine
                    {
                        Y = y, Gap = lg, H = lineH + lg, Start = pos, End = pos,
                        Table = true, TableHeader = b.TableHeader,
                        TableFirst = sub == 0, TableLast = sub == maxSub - 1,
                        TableCols = colXs, TableWidth = tableW
                    };
                    for (int c = 0; c < cols; c++)
                    {
                        if (sub >= cellLines[c].Count) continue;
                        foreach (TextWord w in cellLines[c][sub])
                        {
                            w.Start = pos;
                            pos += w.Text.Length;
                            tl.Words.Add(w);
                        }
                    }
                    tl.End = pos;
                    y += tl.H;
                    L.Lines.Add(tl);
                }
            }
        }

        /* The embedded typefaces have no emoji, and Windows does not substitute them for private fonts. */
        static bool IsEmoji(string s, int i)
        {
            char c = s[i];
            return (c >= 0xD83C && c <= 0xD83E) || (c >= 0x2600 && c <= 0x27BF) || c == 0xFE0F || c == 0x200D || (char.IsLowSurrogate(c) && i > 0 && s[i - 1] >= 0xD83C && s[i - 1] <= 0xD83E);
        }

        static Font emojiFont;
        static float emojiScale;
        static Font EmojiFont
        {
            get
            {
                if (emojiFont == null || emojiScale != scale) { emojiFont = new Font("Segoe UI Emoji", 10.5f * scale); emojiScale = scale; }
                return emojiFont;
            }
        }

        static IEnumerable<string> Pieces(string s)
        {
            int start = 0;
            for (int i = 1; i <= s.Length; i++)
            {
                if (i == s.Length || IsEmoji(s, i) != IsEmoji(s, i - 1) || (s[i] == ' ') != (s[i - 1] == ' '))
                {
                    yield return s.Substring(start, i - start);
                    start = i;
                }
            }
        }
    }
}
