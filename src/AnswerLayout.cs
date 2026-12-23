using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;

namespace Vizor
{
    public class TextWord
    {
        public string Text;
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
    }

    /* Word-wraps parsed markdown into fixed-height lines. Positions only ever grow at the
       tail while text streams in, so what is already written stays where it is. */
    public class AnswerLayout
    {
        public List<TextLine> Lines = new List<TextLine>();
        public int Height, Total;

        static readonly StringFormat Fmt = MakeFormat();
        static readonly Dictionary<string, float> widths = new Dictionary<string, float>();
        static readonly Dictionary<RunStyle, Font> fonts = new Dictionary<RunStyle, Font>();
        static readonly Bitmap probe = new Bitmap(1, 1);
        static readonly Graphics pg = MakeProbe();

        static float scale = 1f;
        public static float Scale
        {
            get { return scale; }
            set { if (scale == value) return; scale = value; fonts.Clear(); widths.Clear(); }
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
            string key = font.GetHashCode() + "|" + text;
            float w;
            if (widths.TryGetValue(key, out w)) return w;
            w = pg.MeasureString(text, font, PointF.Empty, Fmt).Width;
            if (widths.Count > 6000) widths.Clear();
            widths[key] = w;
            return w;
        }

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
            AnswerLayout L = new AnswerLayout();
            int lineH = RowH, pos = 0, y = 0;
            foreach (MdBlock b in Markdown.Parse(source, streaming))
            {
                int gap = b.Gap ? Theme.P(9) : 0;
                float indent = b.Code ? Theme.P(10) : b.Indent * Theme.P(20);
                TextLine line = null;
                Action newLine = delegate
                {
                    line = new TextLine { Y = y, Gap = gap, H = lineH + gap, Start = pos, End = pos, Code = b.Code, Rule = b.Rule };
                    y += line.H;
                    gap = 0;
                    L.Lines.Add(line);
                };
                newLine();
                if (b.Rule) { pos++; line.End = pos; continue; }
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
                            float w = Measure(t, f);
                            string rest = "";
                            if (x + w > width && t.Trim().Length > 0)
                            {
                                if (x > indent) { newLine(); x = indent; }
                                if (w > width - indent)
                                {
                                    // One unbreakable token wider than the paper (URLs, long code).
                                    int n = t.Length;
                                    while (n > 1 && Measure(t.Substring(0, n), f) > width - indent) n--;
                                    rest = t.Substring(n);
                                    t = t.Substring(0, n);
                                    w = Measure(t, f);
                                }
                            }
                            if (t.Trim().Length > 0)
                            {
                                line.Words.Add(new TextWord { Emoji = emoji, Text = t, Font = f, X = x, W = w, Start = pos, Code = (run.Style & RunStyle.Code) != 0, Soft = (run.Style & RunStyle.Soft) != 0 });
                                pos += t.Length;
                                line.End = pos;
                            }
                            x += w;
                            t = rest;
                        }
                    }
                }
            }
            L.Height = y;
            L.Total = pos;
            return L;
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
