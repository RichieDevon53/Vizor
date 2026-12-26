using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace Vizor.Deck
{
    // Look and motion measured from https://code.chuanqisun.com/continuous-ui/ ("Helios"):
    // its three palettes, dot grid, lens, fisheye list, print-out text and sparks on wires. Own drawing code.
    class Skin
    {
        public string Key, Label;
        public Color Bg, Surface, Focus, Muted, Fg, Fg2, Fg3, Invert, Border, Strong, Accent, Tension, Inflow, Grid, Edge;
        public int Radius;
    }

    static class He
    {
        public static readonly Skin[] All = {
            new Skin { Key = "oblivion", Label = "Oblivion", Bg = Px.C(0x06090E), Surface = Px.C(0x0B1017), Focus = Px.C(0x0F1723), Muted = Px.C(0x080C12), Fg = Px.C(0xEEF4FB), Fg2 = Px.C(0xAEBED0), Fg3 = Px.C(0x7C8DA3), Invert = Px.C(0x05080D), Border = Px.C(0x192330), Strong = Px.C(0x2D3F56), Accent = Px.C(0x38E8FF), Tension = Px.C(0xFF4D3D), Inflow = Px.C(0x7AA8FF), Grid = Px.C(0xA2C2E6), Edge = Px.C(0x1A2433), Radius = 2 },
            new Skin { Key = "elite", Label = "Elite", Bg = Px.C(0x080705), Surface = Px.C(0x120F0B), Focus = Px.C(0x1B160F), Muted = Px.C(0x0D0B08), Fg = Px.C(0xF6F0E6), Fg2 = Px.C(0xC9BCA7), Fg3 = Px.C(0x988971), Invert = Px.C(0x080705), Border = Px.C(0x282016), Strong = Px.C(0x4D3D28), Accent = Px.C(0xFF9E1B), Tension = Px.C(0xFF453A), Inflow = Px.C(0xF5D08A), Grid = Px.C(0xDEC296), Edge = Px.C(0x261F15), Radius = 1 },
            new Skin { Key = "nasa", Label = "NASA", Bg = Px.C(0x0B0C0F), Surface = Px.C(0x14161B), Focus = Px.C(0x1B1E25), Muted = Px.C(0x0F1115), Fg = Px.C(0xF7F7F3), Fg2 = Px.C(0xB7BDC6), Fg3 = Px.C(0x8A919B), Invert = Px.C(0x0B0C0F), Border = Px.C(0x252932), Strong = Px.C(0x444B59), Accent = Px.C(0xFF4F1F), Tension = Px.C(0xE5B94E), Inflow = Px.C(0xCFD6E0), Grid = Px.C(0xCDD2DC), Edge = Px.C(0x21252D), Radius = 4 } };
        public static Skin T = All[0];
        // "Passed" colour. NASA's accent is red-orange and would read as a failure, so it stays neutral there.
        public static Color Good { get { return T.Key == "nasa" ? T.Fg : T.Accent; } }
        public static string Key { get { return T.Key; } }
        public static void Use(string key) { T = All.FirstOrDefault(s => s.Key == key) ?? All[0]; }
        public static string Next() { return All[(Array.IndexOf(All, T) + 1) % All.Length].Key; }

        static readonly PrivateFontCollection fonts = new PrivateFontCollection();
        public static readonly Font Mono, MonoB, Small, SmallB, Prose, Name, Title;
        static readonly StringFormat Fmt; static readonly Dictionary<Font, float> drop = new Dictionary<Font, float>();
        static readonly Graphics Ruler = Graphics.FromImage(new Bitmap(1, 1));
        public static readonly float MonoW;

        static He()
        {
            foreach (string n in new[] { "IBMPlexMono-Regular.ttf", "IBMPlexMono-SemiBold.ttf", "SpaceGrotesk-Medium.ttf", "SpaceGrotesk-Bold.ttf" })
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(n))
                {
                    byte[] b = new byte[s.Length]; s.Read(b, 0, b.Length);
                    IntPtr p = Marshal.AllocCoTaskMem(b.Length); Marshal.Copy(b, 0, p, b.Length);
                    fonts.AddMemoryFont(p, b.Length);
                }
            Mono = Make("IBM Plex Mono", 12); MonoB = Make("IBM Plex Mono SemiBold", 12); Small = Make("IBM Plex Mono", 11); SmallB = Make("IBM Plex Mono SemiBold", 11);
            Prose = Make("Space Grotesk Medium", 13); Name = Make("Space Grotesk Medium", 14); Title = Make("Space Grotesk", 18);
            Fmt = new StringFormat(StringFormat.GenericTypographic); Fmt.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
            Ruler.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            drop[MonoB] = Baseline(Mono) - Baseline(MonoB); drop[SmallB] = Baseline(Small) - Baseline(SmallB); // the weights sit on different lines, so measure drawn pixels
            MonoW = Ruler.MeasureString(new string('0', 100), Mono, 100000, Fmt).Width / 100f;
        }
        static int Baseline(Font f)
        {
            using (Bitmap b = new Bitmap(24, 40)) using (Graphics g = Graphics.FromImage(b))
            {
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; g.Clear(Color.Black); g.DrawString("H", f, Brushes.White, 4, 4, Fmt);
                for (int y = 39; y > 0; y--) for (int x = 0; x < 24; x++) if (b.GetPixel(x, y).R > 110) return y;
            }
            return 0;
        }
        static Font Make(string family, float px)
        {
            FontFamily f = fonts.Families.FirstOrDefault(x => x.Name == family) ?? fonts.Families.First(x => x.Name.StartsWith(family.Substring(0, 9)));
            return new Font(f, px, f.IsStyleAvailable(FontStyle.Regular) ? FontStyle.Regular : FontStyle.Bold, GraphicsUnit.Pixel);
        }

        // ---- motion ----
        public static double Quad(double t) { t = Clamp(t); return 1 - (1 - t) * (1 - t); }
        public static double Quart(double t) { return 1 - Math.Pow(1 - Clamp(t), 4); }
        public static double Clamp(double t) { return t < 0 ? 0 : t > 1 ? 1 : t; }
        public static double Ease(double from, double to, double rate, double dt) { return from + (to - from) * (1 - Math.Exp(-rate * dt)); }

        // ---- paint ----
        public static Color A(Color c, double a) { return Color.FromArgb((int)(255 * Clamp(a)), c.R, c.G, c.B); }
        public static Color Mix(Color a, Color b, double t) { t = Clamp(t); return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }
        static double RelLum(Color c)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            r = r <= 0.03928 ? r / 12.92 : Math.Pow((r + 0.055) / 1.055, 2.4);
            g = g <= 0.03928 ? g / 12.92 : Math.Pow((g + 0.055) / 1.055, 2.4);
            b = b <= 0.03928 ? b / 12.92 : Math.Pow((b + 0.055) / 1.055, 2.4);
            return 0.2126 * r + 0.7152 * g + 0.0722 * b;
        }
        public static double Contrast(Color a, Color b) { double la = RelLum(a), lb = RelLum(b); return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05); }
        public static void DashLine(Graphics g, Color c, float x, float y, float w, float h, int dash = 6, int gap = 4)
        {
            for (float px = x; px < x + w; px += dash + gap)
            {
                float len = Math.Min(dash, x + w - px);
                if (len > 0) Fill(g, c, px, y, len, h);
            }
        }
        // Measuring is the slow part of a frame and the same strings come back every frame.
        static readonly Dictionary<Font, Dictionary<string, float>> widths = new Dictionary<Font, Dictionary<string, float>>();
        public static float Width(string s, Font f)
        {
            Dictionary<string, float> d; float w; if (!widths.TryGetValue(f, out d)) widths[f] = d = new Dictionary<string, float>();
            if (d.TryGetValue(s, out w)) return w;
            if (d.Count > 1500) d.Clear();
            return d[s] = Ruler.MeasureString(s, f, 100000, Fmt).Width;
        }
        public static void Text(Graphics g, string s, Font f, Color c, float x, float y)
        {
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            float d; if (drop.TryGetValue(f, out d)) y += (float)Math.Round(d);
            using (SolidBrush b = new SolidBrush(c)) g.DrawString(s, f, b, x, y, Fmt);
        }
        public static float Track(Graphics g, string s, Font f, Color c, float x, float y, float gap)
        {
            foreach (char ch in s) { Text(g, ch.ToString(), f, c, x, y); x += Width(ch.ToString(), f) + gap; }
            return x;
        }
        // Zero-shift print-out: the line keeps its place, the last two letters run ahead in the accent colour.
        public static void Print(Graphics g, string s, Font f, Color c, Color head, float x, float y, double ms, double delay, double dur)
        {
            double p = (ms - delay) / dur; if (p >= 1) { Text(g, s, f, c, x, y); return; }
            if (p <= 0 || s.Length == 0) return;
            int k = Math.Max(1, (int)Math.Ceiling(Quad(p) * s.Length)), h = Math.Min(k, s.Length <= 10 ? 1 : 2);
            Text(g, s.Substring(0, k - h), f, c, x, y);
            Text(g, s.Substring(k - h, h), f, head, x + Width(s.Substring(0, k - h), f), y);
        }
        public static string Fit(string s, Font f, float w)
        {
            // This runs on every frame and a whole reply can be the text: more than this never fits on one line.
            int most = 200 + 4 * (int)Math.Max(0, w); bool cut = s.Length > most; if (cut) s = s.Substring(0, most);
            s = Px.Prose(s).Replace('\n', ' '); if (!cut && Width(s, f) <= w) return s;
            int lo = 0, hi = s.Length; while (lo < hi) { int m = (lo + hi + 1) / 2; if (Width(s.Substring(0, m) + "...", f) <= w) lo = m; else hi = m - 1; }
            return s.Substring(0, lo).TrimEnd() + "...";
        }
        public static List<string> Wrap(string s, Font f, float w)
        {
            List<string> r = new List<string>();
            foreach (string para in s.Split('\n'))
            {
                string line = "";
                foreach (string word in para.TrimEnd().Split(' '))
                {
                    string next = line == "" ? word : line + " " + word;
                    if (next.Length <= w && Width(next, f) <= w) { line = next; continue; }
                    if (line != "") r.Add(line);
                    line = word;
                    while (line.Length > w || Width(line, f) > w) { int n = 1, hi = Math.Min(line.Length, (int)Math.Max(1, w)); while (n < hi) { int m = (n + hi + 1) / 2; if (Width(line.Substring(0, m), f) <= w) n = m; else hi = m - 1; } r.Add(line.Substring(0, n)); line = line.Substring(n); }
                }
                r.Add(line);
            }
            return r;
        }

        public static void Fill(Graphics g, Color c, float x, float y, float w, float h) { using (SolidBrush b = new SolidBrush(c)) g.FillRectangle(b, x, y, w, h); }
        public static void Box(Graphics g, Rectangle r, Color fill, Color edge)
        {
            int k = T.Radius >= 3 ? 1 : 0; // the NASA skin has visibly softer corners
            Fill(g, fill, r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2);
            Fill(g, edge, r.X + 1 + k, r.Y, r.Width - 2 - 2 * k, 1); Fill(g, edge, r.X + 1 + k, r.Bottom - 1, r.Width - 2 - 2 * k, 1);
            Fill(g, edge, r.X, r.Y + 1 + k, 1, r.Height - 2 - 2 * k); Fill(g, edge, r.Right - 1, r.Y + 1 + k, 1, r.Height - 2 - 2 * k);
            if (k == 1) foreach (int y in new[] { r.Y + 1, r.Bottom - 2 }) { Fill(g, edge, r.X + 1, y, 1, 1); Fill(g, edge, r.Right - 2, y, 1, 1); }
        }
        public static void Brackets(Graphics g, Rectangle r, Color c, int leg)
        {
            foreach (int y in new[] { r.Y, r.Bottom - 1 }) { Fill(g, c, r.X, y, leg, 1); Fill(g, c, r.Right - leg, y, leg, 1); }
            foreach (int x in new[] { r.X, r.Right - 1 }) { Fill(g, c, x, r.Y + 1, 1, leg - 1); Fill(g, c, x, r.Bottom - leg, 1, leg - 1); }
        }
        // Status glyphs on the 12x12 grid of the original kind icons.
        public static void Glyph(Graphics g, string kind, Color c, float x, float y, double ms)
        {
            SmoothingMode old = g.SmoothingMode; PixelOffsetMode po = g.PixelOffsetMode; g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.Half;
            using (Pen p = new Pen(c, 1.25f)) using (SolidBrush b = new SolidBrush(c))
            {
                if (kind == "run")
                {
                    g.DrawEllipse(p, x + 1.5f, y + 1.5f, 9, 9); g.FillEllipse(b, x + 4.4f, y + 4.4f, 3.2f, 3.2f);
                    using (Pen q = new Pen(T.Fg, 1.6f)) g.DrawArc(q, x + 1.5f, y + 1.5f, 9, 9, (float)(ms * 0.18 % 360), 70);
                }
                else if (kind == "wait")
                {
                    g.DrawPolygon(p, new[] { new PointF(x + 6, y + 1.2f), new PointF(x + 10.8f, y + 6), new PointF(x + 6, y + 10.8f), new PointF(x + 1.2f, y + 6) }); g.DrawLine(p, x + 6, y + 3.6f, x + 6, y + 8.4f);
                }
                else if (kind == "open") g.DrawRectangle(p, x + 1.5f, y + 1.5f, 9, 9);
                else if (kind == "unclear")
                {
                    using (Pen dp = new Pen(c, 1.3f)) { dp.DashStyle = DashStyle.Dash; g.DrawRectangle(dp, x + 1.5f, y + 1.5f, 9, 9); }
                    g.FillEllipse(b, x + 4.8f, y + 4.8f, 2.4f, 2.4f);
                }
                else if (kind == "tick") { g.DrawRectangle(p, x + 1.5f, y + 1.5f, 9, 9); g.DrawLines(p, new[] { new PointF(x + 3.8f, y + 6.2f), new PointF(x + 5.4f, y + 7.8f), new PointF(x + 8.3f, y + 4.4f) }); }
                else if (kind == "done") { g.DrawEllipse(p, x + 1.5f, y + 1.5f, 9, 9); g.DrawLines(p, new[] { new PointF(x + 3.8f, y + 6.2f), new PointF(x + 5.4f, y + 7.8f), new PointF(x + 8.3f, y + 4.4f) }); }
                else if (kind == "fail")
                {
                    using (Pen xp = new Pen(c, 1.7f)) { g.DrawLine(xp, x + 2.2f, y + 2.2f, x + 9.8f, y + 9.8f); g.DrawLine(xp, x + 9.8f, y + 2.2f, x + 2.2f, y + 9.8f); }
                }
                else { g.DrawLines(p, new[] { new PointF(x + 4.2f, y + 1.8f), new PointF(x + 1.8f, y + 1.8f), new PointF(x + 1.8f, y + 10.2f), new PointF(x + 4.2f, y + 10.2f) }); g.DrawLines(p, new[] { new PointF(x + 7.8f, y + 1.8f), new PointF(x + 10.2f, y + 1.8f), new PointF(x + 10.2f, y + 10.2f), new PointF(x + 7.8f, y + 10.2f) }); g.DrawLine(p, x + 4.2f, y + 6, x + 7.8f, y + 6); }
            }
            g.SmoothingMode = old; g.PixelOffsetMode = po;
        }
        // One instrument per kind of work, in a 22x22 box.
        public static void Act(Graphics g, string act, Color c, float x, float y, double ms)
        {
            SmoothingMode old = g.SmoothingMode; Color dim = A(T.Fg3, 0.55); Action<Color, double, double, double, double> F = (k, a, b, w, h) => { if (w > 0) Fill(g, k, x + (float)a, y + (float)b, (float)w, (float)h); };
            Action<Color, double, double, double> O = (k, a, b, r) => { using (SolidBrush s = new SolidBrush(k)) g.FillEllipse(s, x + (float)(a - r), y + (float)(b - r), (float)(2 * r), (float)(2 * r)); };
            g.SmoothingMode = SmoothingMode.None;
            if (act == "think") // a slow wave
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                for (int i = 0; i < 7; i++) { double w = Math.Sin(ms * 0.0042 - i * 0.85); O(A(c, 0.45 + 0.5 * (w + 1) / 2), 2 + i * 3, 11 - w * 5, 1.1 + 0.5 * (w + 1) / 2); }
            }
            else if (act == "write") // the page prints itself, head first
            {
                double[] len = { 18, 13, 17, 9 }; double at = ms / 1900 % 1 * 5;
                for (int i = 0; i < 4; i++) { double w = len[i] * Quad(at - i); F(A(c, 0.8), 2, 3 + i * 5, w, 2); if (at > i && at < i + 1) F(T.Fg, 2 + w - 2, 2 + i * 5, 2, 4); }
            }
            else if (act == "terminal") // prompt, keystrokes, cursor
            {
                int n = (int)(ms / 130 % 11); Box(g, new Rectangle((int)x + 1, (int)y + 3, 20, 16), T.Muted, T.Strong);
                for (int i = 0; i < 3; i++) { F(c, 4 + i, 7 + i, 1, 1); F(c, 4 + i, 11 - i, 1, 1); }
                for (int i = 0; i < Math.Min(n, 5); i++) F(T.Fg2, 9 + i * 2, 9, 1, 1); if (n < 6 || n % 2 == 0) F(T.Fg, 9 + Math.Min(n, 5) * 2 - (n >= 5 ? 1 : 0), 7, 2, 5);
                for (int i = 0; i < 2; i++) if (n > 6 + i) F(A(c, 0.6), 4, 14 + i * 2, 13 - i * 5, 1);
            }
            else if (act == "read") // a scan line lights the text it passes
            {
                double at = 1 + (1 - Math.Cos(ms * 0.0024)) / 2 * 19; double[] len = { 16, 18, 12, 17, 10 };
                for (int i = 0; i < 5; i++) { double near = Clamp(1 - Math.Abs(at - (3 + i * 4)) / 5); F(Mix(T.Strong, c, near), 2, 3 + i * 4, len[i], 1 + (near > 0.6 ? 1 : 0)); }
                F(A(c, 0.22), 0, at - 2, 22, 5); F(c, 0, at, 22, 1);
            }
            else if (act == "edit") // the old line goes, the new one comes in
            {
                double t = ms / 1500 % 1; F(dim, 5, 3, 15, 2); F(dim, 5, 17, 11, 2);
                if (t < 0.4) { double w = 14 * (1 - Quart(t / 0.4)); F(T.Fg2, 1, 11, 3, 1); F(T.Fg2, 6, 10, w, 2); }
                else { double w = 16 * Quart((t - 0.4) / 0.45); F(c, 1, 11, 3, 1); F(c, 2, 10, 1, 3); F(c, 6, 10, w, 2); if (t < 0.8) F(T.Fg, 6 + w, 8, 1, 6); }
            }
            else if (act == "search") // radar
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; float deg = (float)(ms * 0.2 % 360); double[][] blips = { new[] { 40.0, 6 }, new[] { 165.0, 4.5 }, new[] { 280.0, 7 } };
                using (SolidBrush s = new SolidBrush(A(c, 0.09))) for (int i = 1; i <= 4; i++) g.FillPie(s, x + 1.5f, y + 1.5f, 19, 19, deg - i * 17, i * 17);
                using (Pen p = new Pen(T.Strong, 1)) { g.DrawEllipse(p, x + 1.5f, y + 1.5f, 19, 19); g.DrawEllipse(p, x + 6.5f, y + 6.5f, 9, 9); }
                using (Pen p = new Pen(c, 1.3f)) Ray(g, p, x + 11, y + 11, deg, 0, 9.5f);
                foreach (double[] b in blips) { double since = (deg - b[0] + 360) % 360 / 360, r = b[0] * Math.PI / 180; O(A(T.Fg, Math.Exp(-since * 4)), 11 + Math.Cos(r) * b[1], 11 + Math.Sin(r) * b[1], 1.5); }
            }
            else if (act == "web") // a turning wire globe
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; double turn = ms * 0.0011;
                using (Pen p = new Pen(c, 1.2f)) using (Pen q = new Pen(A(c, 0.6), 1))
                {
                    g.DrawEllipse(p, x + 2, y + 2, 18, 18); g.DrawLine(q, x + 2, y + 11, x + 20, y + 11); g.DrawLine(q, x + 4.4f, y + 5.8f, x + 17.6f, y + 5.8f); g.DrawLine(q, x + 4.4f, y + 16.2f, x + 17.6f, y + 16.2f);
                    for (int i = 0; i < 3; i++) { double a = (turn + i * Math.PI / 3) % Math.PI, k = Math.Cos(a) * 9; g.DrawArc(q, x + 11 - (float)Math.Abs(k), y + 2, Math.Max(0.5f, (float)Math.Abs(k) * 2), 18, k > 0 ? -90 : 90, 180); }
                }
                double o = ms * 0.0026; O(T.Fg, 11 + Math.Cos(o) * 9, 11 + Math.Sin(o) * 9, 1.5);
            }
            else if (act == "delegate") // one node feeding three
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                for (int i = 0; i < 3; i++)
                {
                    float ty = 3 + i * 8; double u = (ms * 0.0009 + i * 0.33) % 1; using (Pen p = new Pen(T.Strong, 1)) g.DrawLine(p, x + 4, y + 11, x + 18, y + ty);
                    O(u > 0.85 ? T.Fg : A(c, 0.85), 18, ty, u > 0.85 ? 2.6 : 2); O(T.Fg, 4 + 14 * Quad(u), 11 + (ty - 11) * Quad(u), 1.3);
                }
                O(c, 4, 11, 3);
            }
            else // turning rings
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; float d = (float)(ms * 0.16 % 360);
                using (Pen p = new Pen(T.Strong, 1)) g.DrawEllipse(p, x + 2, y + 2, 18, 18);
                using (Pen p = new Pen(c, 1.6f)) { g.DrawArc(p, x + 2, y + 2, 18, 18, d, 80); g.DrawArc(p, x + 6, y + 6, 10, 10, -d * 2, 120); } O(c, 11, 11, 1.8);
            }
            g.SmoothingMode = old;
        }
        // Sparks follow the work: up the wire when it produces, down when it gathers, faster for commands.
        public static double Flow(string act) { return act == "think" ? 0.5 : act == "write" || act == "edit" ? -1 : act == "terminal" ? 1.9 : act == "web" ? 1.4 : 1; }
        public static string Kind(Sess s)
        {
            if (s.Status == "waiting") return "wait";
            if (s.Active) return "run";
            if (!s.Unseen) return "idle";
            if (Tracker.Failed(s) || Tracker.Stopped(s) || s.Did.Tests.Any(r => r.Bad)) return "fail";
            if (s.Steps.Any(st => !st.Done) || !s.Seen || s.Did.Partial || s.Outcome != "completed" || s.Did.Tests.Any(r => !r.Ok)) return "unclear";
            if (s.Did.Tests.Count > 0 && s.Did.Tests.All(r => r.Ok)) return "done";
            return "open";
        }

        // 18 px dots, a 5 px cross on every fourth, and a lens that pushes them outward and tints them.
        static Bitmap still; static string stillKey = "";
        public static void Field(Graphics g, int w, int h, float lx, float ly, double lens)
        {
            if (lens > 0.02) { Dots(g, w, h, lx, ly, lens); return; }
            string key = T.Key + w + "x" + h;
            if (key != stillKey)
            {
                if (still != null) still.Dispose();
                still = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb); stillKey = key;
                using (Graphics x = Graphics.FromImage(still)) { x.Clear(T.Bg); Dots(x, w, h, 0, 0, 0); }
            }
            g.DrawImage(still, new Rectangle(0, 0, w, h), 0, 0, w, h, GraphicsUnit.Pixel);
        }
        static void Dots(Graphics g, int w, int h, float lx, float ly, double lens)
        {
            const float R = 90;
            using (SolidBrush dot = new SolidBrush(A(T.Grid, 0.13)), cross = new SolidBrush(A(T.Grid, 0.24)))
                for (int ix = 0; ix * 18 < w; ix++) for (int iy = 0; iy * 18 < h; iy++)
                {
                    float x = 9 + ix * 18, y = 9 + iy * 18; bool big = ix % 4 == 1 && iy % 4 == 1; double glow = 0;
                    if (lens > 0.02)
                    {
                        float dx = x - lx, dy = y - ly, d = (float)Math.Sqrt(dx * dx + dy * dy);
                        if (d < R && d > 1) { double u = 1 - d / R, push = Math.Sin(u * Math.PI) * 10 * lens; x += (float)(dx / d * push); y += (float)(dy / d * push); glow = u * u * (3 - 2 * u) * lens; }
                    }
                    int px = (int)Math.Round(x), py = (int)Math.Round(y);
                    if (glow > 0.14) using (SolidBrush b = new SolidBrush(A(T.Accent, 0.13 + glow * (big ? 0.6 : 0.4)))) Dot(g, b, px, py, big);
                    else Dot(g, big ? cross : dot, px, py, big);
                }
        }
        static void Dot(Graphics g, Brush b, int x, int y, bool big)
        {
            if (!big) { g.FillRectangle(b, x, y, 1, 1); return; }
            g.FillRectangle(b, x - 2, y, 5, 1); g.FillRectangle(b, x, y - 2, 1, 2); g.FillRectangle(b, x, y + 1, 1, 2);
        }

        // Each palette has its own reticle: ring with degree ticks, split arcs, or a bracketed scale.
        public static void Lens(Graphics g, float x, float y, double op, double ms)
        {
            if (op < 0.02) return;
            float R = 46; SmoothingMode old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (Pen arc = new Pen(A(T.Accent, 0.34 * op), 1)) using (Pen tick = new Pen(A(T.Accent, 0.46 * op), 1))
            {
                RectangleF box = new RectangleF(x - R, y - R, 2 * R, 2 * R);
                if (T.Key == "elite")
                    foreach (int side in new[] { 0, 180 })
                    {
                        g.DrawArc(arc, box, side - 43.5f, 87);
                        for (int deg = -36; deg <= 36; deg += 12) Ray(g, tick, x, y, side + deg, R - (deg == 0 ? 8 : 3.5f), R);
                    }
                else if (T.Key == "nasa")
                {
                    g.SmoothingMode = SmoothingMode.None; int half = (int)(R * 0.85f), sw = (int)(half * 0.68f), sy = (int)y + half;
                    Brackets(g, new Rectangle((int)x - half, (int)y - half, half * 2, half * 2), arc.Color, 12);
                    Fill(g, tick.Color, x - sw, sy, sw * 2, 1);
                    for (int i = -4; i <= 4; i++) Fill(g, tick.Color, (int)(x + i / 4f * sw), sy - (i == 0 ? 6 : 3), 1, i == 0 ? 6 : 3);
                }
                else
                {
                    for (int q = 0; q < 4; q++) g.DrawArc(arc, box, q * 90 + 16, 58);
                    for (int deg = 0; deg < 360; deg += 15) Ray(g, tick, x, y, deg, R - (deg % 90 == 0 ? 6 : 2.5f), R + (deg % 90 == 0 ? 2 : 0));
                    RectangleF inner = RectangleF.Inflate(box, -R * 0.06f, -R * 0.06f); float rot = (float)(ms * 0.0004 * 180 / Math.PI % 360);
                    g.DrawArc(tick, inner, rot, 27.5f); g.DrawArc(tick, inner, rot + 180, 27.5f);
                }
            }
            g.SmoothingMode = old;
        }
        static void Ray(Graphics g, Pen p, float x, float y, float deg, float a, float b)
        {
            double r = deg * Math.PI / 180; float c = (float)Math.Cos(r), s = (float)Math.Sin(r); g.DrawLine(p, x + c * a, y + s * a, x + c * b, y + s * b);
        }

        // A wire from the header to one session; two white sparks run along it while it works.
        public static void Wire(Graphics g, float x, float y0, float x1, float y1, Color c, bool live, double ms, int index, double wave, double flow = 1, int sparks = 2)
        {
            SmoothingMode old = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias;
            PointF a = new PointF(x, y0), m = new PointF(x, y1), b = new PointF(x1, y1);
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddBezier(a, new PointF(a.X + (m.X - a.X) * 2 / 3, a.Y + (m.Y - a.Y) * 2 / 3), new PointF(b.X + (m.X - b.X) * 2 / 3, b.Y + (m.Y - b.Y) * 2 / 3), b);
                using (Pen dim = new Pen(live ? A(c, 0.24) : T.Edge, 1)) g.DrawPath(dim, p);
            }
            if (live)
            {
                const int N = 24; int upto = (int)Math.Ceiling(N * Clamp(wave)); PointF[] pts = new PointF[upto + 1];
                for (int i = 0; i <= upto; i++) pts[i] = Bez(a, m, b, Math.Min(Clamp(wave), i / (double)N));
                if (upto > 0) using (Pen glow = new Pen(A(c, 0.24), 4.5f)) using (Pen wire = new Pen(A(c, 0.95), 1.6f)) { g.DrawLines(glow, pts); g.DrawLines(wire, pts); }
                for (int i = 0; i < (wave < 1 ? 1 : sparks); i++)
                {
                    double u = (ms * 0.00058 * Math.Abs(flow) + index * 0.17 + i / (double)sparks) % 1; PointF s = Bez(a, m, b, wave < 1 ? wave : flow < 0 ? 1 - u : u);
                    using (SolidBrush halo = new SolidBrush(A(c, 0.32))) g.FillEllipse(halo, s.X - 4.2f, s.Y - 4.2f, 8.4f, 8.4f);
                    g.FillEllipse(Brushes.White, s.X - 1.9f, s.Y - 1.9f, 3.8f, 3.8f);
                }
            }
            g.SmoothingMode = old;
        }
        static PointF Bez(PointF a, PointF m, PointF b, double u)
        {
            double v = 1 - u; return new PointF((float)(v * v * a.X + 2 * v * u * m.X + u * u * b.X), (float)(v * v * a.Y + 2 * v * u * m.Y + u * u * b.Y));
        }

        // Eight real samples: how many events the session produced in each of the last polls.
        public static void Pulse(Graphics g, Sess s, float right, float bottom, Color hot, double ms)
        {
            for (int i = 0; i < s.Pulse.Length; i++)
            {
                float h = (float)((2 + 8 * Math.Min(1, Math.Log(1 + s.Pulse[i]) / Math.Log(60))) * Quart((ms - i * 24) / 260));
                Fill(g, i == s.Pulse.Length - 1 ? hot : A(T.Fg3, 0.7), right - (s.Pulse.Length - i) * 3, bottom - h, 2, h);
            }
        }
        // One segment per step of the plan: finished ones lit, the running one breathing.
        public static void Steps(Graphics g, Sess s, float x, float y, float w, Color hot, double ms)
        {
            int n = s.Steps.Count; if (n == 0) return;
            float gap = n > 40 ? 0 : 2, seg = (w - gap * (n - 1)) / n; Step now = s.Active ? s.Now : null; int i = 0;
            foreach (Step p in s.Steps.OrderBy(k => k.Done ? 0 : k == now ? 1 : 2))
            {
                float a = (float)Math.Round(x + i * (seg + gap)), b = (float)Math.Round(x + i * (seg + gap) + seg); i++;
                Fill(g, p.Done ? A(hot, 0.85) : p == now ? A(hot, 0.4 + 0.18 * Math.Sin(ms * 0.004)) : T.Strong, a, y, Math.Max(1, b - a), 2);
            }
        }
        // The meter slider of the original: 1 px bars, lit up to the value, white head.
        public static void Meter(Graphics g, Rectangle r, double value, Color lit)
        {
            Box(g, r, T.Muted, T.Border); int n = (r.Width - 6) / 3, head = (int)(Clamp(value) * (n - 1));
            for (int i = 0; i < n; i++) Fill(g, i == head ? T.Fg : i < head ? A(lit, 0.76) : A(T.Strong, 0.5), r.X + 4 + i * 3, r.Y + 3, 1, r.Height - 6);
        }

        public static Region Shape(int w, int h, int k)
        {
            Region r = new Region(new Rectangle(0, 0, w * k, h * k)); if (T.Radius < 3) return r;
            foreach (int[] c in new[] { new[] { 0, 0, 2, 1 }, new[] { 0, 1, 1, 1 } })
                foreach (int x in new[] { c[0], w - c[0] - c[2] }) foreach (int y in new[] { c[1], h - c[1] - c[3] }) r.Exclude(new Rectangle(x * k, y * k, c[2] * k, c[3] * k));
            return r;
        }

        // Two short "lab pulses", pitched like the site's Monolith sound pack.
        public static byte[] Wave(string name)
        {
            double[][] n = name == "ask" ? new[] { new[] { 0, 587.33, .07 }, new[] { .05, 880, .16 }, new[] { .3, 587.33, .07 }, new[] { .35, 880, .2 } }
                : name == "fail" ? new[] { new[] { 0, 880, .07 }, new[] { .034, 698.46, .2 } } : new[] { new[] { 0, 880, .08 }, new[] { .06, 1174.66, .34 } };
            const int rate = 44100; int len = (int)(rate * 0.8); double[] mix = new double[len];
            foreach (double[] t in n) for (int i = 0; i < len; i++)
            {
                double s = i / (double)rate - t[0]; if (s < 0) continue;
                mix[i] += Math.Min(1, s / 0.003) * Math.Exp(-s / t[2] * 4) * (Math.Sin(2 * Math.PI * t[1] * s) + 0.28 * Math.Sin(4 * Math.PI * t[1] * s)) * 0.11;
            }
            MemoryStream m = new MemoryStream(); BinaryWriter w = new BinaryWriter(m);
            w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + len * 2); w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16);
            w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16); w.Write(Encoding.ASCII.GetBytes("data")); w.Write(len * 2);
            foreach (double v in mix) w.Write((short)(Math.Max(-1, Math.Min(1, v)) * 32767));
            return m.ToArray();
        }
    }

    // Fixed-height session list with a dedicated preview/detail panel below it so hovering never shifts rows.
    class HeliosList
    {
        public const int Top = 112, Base = 62, Gap = 6, Budget = 72, Foot = 32, Bar = 38, Left = 34, GroupH = 28, GroupGap = 6;
        // V013: one repo group in the session list. Key is canonical; Label is what the header shows.
        public class Section
        {
            public string Key = "", Label = "";
            public int Working, Waiting, Failed, Total, Y;
            public bool Collapsed;
            public readonly List<Sess> Items = new List<Sess>();
            public Rectangle HeaderBounds(int w) { return new Rectangle(14, Y, Math.Max(0, w - 28), GroupH); }
        }
        public bool Grouped;
        public readonly Dictionary<string, bool> CollapsedGroups = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        public readonly List<Section> Sections = new List<Section>();
        public readonly List<Sess> Shown = new List<Sess>();   // sessions in visual order after collapse
        int previewY;
        class Row { public double Y = -1, H = Base, Att, Surge = 1, Wave; public string Status = ""; public DateTime Born = DateTime.Now, Open = DateTime.MinValue; }
        readonly Dictionary<string, Row> rows = new Dictionary<string, Row>();
        readonly DateTime start = DateTime.Now;
        public Pace Pace; public Func<Sess, Sess> Clash = s => null;
        public string Selected = "", Hover = "", Focus = "";
        public double Lens; public PointF Mouse; bool settled, near;
        public static int Height(int n) { return Top + (n == 0 ? 40 : n * (Base + Gap) + Budget) + Bar + Foot; }
        public bool Busy { get; private set; }
        public void Select(string id) { Selected = id ?? ""; }
        public void ClearSelection() { Selected = ""; }
        public void ToggleGroup(string key) { bool c; CollapsedGroups[key ?? ""] = !(CollapsedGroups.TryGetValue(key ?? "", out c) && c); }

        // V013: height of the grouped list for the same scope handed to Step, so headers never overflow the widget.
        public int Measure(List<Sess> list)
        {
            if (!Grouped) return Height(list == null ? 0 : list.Count);
            if (list == null || list.Count == 0) return Top + 40 + Bar + Foot;
            List<string> keys = new List<string>(); int visible = 0;
            foreach (Sess s in list)
            {
                string k = Hud.ProjectKey(s);
                if (!keys.Contains(k)) keys.Add(k);
                bool c; if (!(CollapsedGroups.TryGetValue(k, out c) && c)) visible++;
            }
            return Top + keys.Count * (GroupH + GroupGap) + visible * (Base + Gap) + Budget + Bar + Foot;
        }
        void GroupLayout(List<Sess> list, PointF mouse, bool inside, double dt)
        {
            Busy = false; Sections.Clear(); Shown.Clear();
            Dictionary<string, Section> map = new Dictionary<string, Section>(StringComparer.OrdinalIgnoreCase);
            foreach (Sess s in list)
            {
                string k = Hud.ProjectKey(s); Section sec;
                if (!map.TryGetValue(k, out sec)) { sec = new Section { Key = k, Label = Hud.ProjectLabel(s) }; map[k] = sec; Sections.Add(sec); }
                sec.Items.Add(s); sec.Total++;
                if (s.Status == "working") sec.Working++; else if (s.Status == "waiting") sec.Waiting++;
                if (Tracker.Failed(s) || s.Did.Tests.Any(r => r.Bad)) sec.Failed++;
            }
            // Stable repo order, never just last-active; sessions without a cwd always sit last.
            Sections.Sort(delegate(Section a, Section b)
            {
                if (a.Key == "" && b.Key == "") return 0; if (a.Key == "") return 1; if (b.Key == "") return -1;
                return string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase);
            });
            HashSet<string> keep = new HashSet<string>();
            double y = Top;
            foreach (Section sec in Sections)
            {
                bool c; sec.Collapsed = CollapsedGroups.TryGetValue(sec.Key, out c) && c;
                sec.Y = (int)y; y += GroupH + GroupGap;
                if (sec.Collapsed) continue;
                foreach (Sess s in sec.Items)
                {
                    Shown.Add(s); keep.Add(s.Id);
                    Row r; if (!rows.TryGetValue(s.Id, out r)) rows[s.Id] = r = new Row();
                    r.Y = y; r.H = Base;
                    if (r.Status != s.Status) { if (r.Status != "") r.Surge = 0.95; r.Status = s.Status; r.Wave = 0; }
                    y += Base + Gap;
                }
            }
            previewY = (int)y;
            foreach (string k in rows.Keys.Where(k => !keep.Contains(k)).ToList()) rows.Remove(k);
            if (Selected != "" && !keep.Contains(Selected)) Selected = "";
            string over = "";
            if (inside)
            {
                Mouse = mouse;
                foreach (Sess s in Shown)
                {
                    Row r; if (rows.TryGetValue(s.Id, out r) && mouse.Y >= r.Y && mouse.Y < r.Y + Base) { over = s.Id; break; }
                }
            }
            Hover = over;
            Focus = Selected != "" ? Selected : (Hover != "" ? Hover : (Shown.Count > 0 ? Shown[0].Id : ""));
            Lens = Near(He.Ease(Lens, inside ? 1 : 0, 16, dt), inside ? 1 : 0, 0.01);
            foreach (Sess s in Shown)
            {
                Row r = rows[s.Id];
                double wantAtt = s.Id == Selected ? 1 : s.Id == Hover ? 0.55 : 0;
                r.Att = Near(He.Ease(r.Att, wantAtt, 17, dt), wantAtt, 0.01);
                r.Surge = Near(r.Surge * Math.Exp(-5.5 * dt), 0, 0.01);
                r.Wave = Math.Min(1, r.Wave + dt / 0.42);
                if (r.Att != wantAtt || r.Surge > 0 || r.Wave < 1 || (DateTime.Now - r.Born).TotalMilliseconds < 400) Busy = true;
            }
            if (inside || Lens > 0) Busy = true;
        }

        // New data between two frames: the rows get their places, while hover and motion go on where they were.
        public void Relay(List<Sess> list) { Step(list, Mouse, near, PixelForm.Motion ? 0 : 10); }
        public void Step(List<Sess> list, PointF mouse, bool inside, double dt)
        {
            near = inside;
            if (Grouped) { GroupLayout(list ?? new List<Sess>(), mouse, inside, dt); return; }
            Busy = false;
            foreach (string k in rows.Keys.Where(k => !list.Any(s => s.Id == k)).ToList()) rows.Remove(k);
            if (Selected != "" && !list.Any(s => s.Id == Selected)) Selected = "";
            double y = Top;
            foreach (Sess s in list)
            {
                Row r; if (!rows.TryGetValue(s.Id, out r)) rows[s.Id] = r = new Row();
                r.Y = y; r.H = Base;
                if (r.Status != s.Status) { if (r.Status != "") r.Surge = 0.95; r.Status = s.Status; r.Wave = 0; }
                y += Base + Gap;
            }
            string over = "";
            if (inside)
            {
                Mouse = mouse;
                foreach (Sess s in list)
                {
                    Row r; if (rows.TryGetValue(s.Id, out r) && mouse.Y >= r.Y && mouse.Y < r.Y + Base) { over = s.Id; break; }
                }
            }
            Hover = over;
            Focus = Selected != "" ? Selected : (Hover != "" ? Hover : (list.Count > 0 ? list[0].Id : ""));
            Lens = Near(He.Ease(Lens, inside ? 1 : 0, 16, dt), inside ? 1 : 0, 0.01);
            foreach (Sess s in list)
            {
                Row r = rows[s.Id];
                double wantAtt = s.Id == Selected ? 1 : s.Id == Hover ? 0.55 : 0;
                r.Att = Near(He.Ease(r.Att, wantAtt, 17, dt), wantAtt, 0.01);
                r.Surge = Near(r.Surge * Math.Exp(-5.5 * dt), 0, 0.01);
                r.Wave = Math.Min(1, r.Wave + dt / 0.42);
                if (r.Att != wantAtt || r.Surge > 0 || r.Wave < 1 || (DateTime.Now - r.Born).TotalMilliseconds < 400) Busy = true;
            }
            if (inside || Lens > 0) Busy = true;
        }
        double Near(double v, double to, double eps) { return Math.Abs(v - to) < eps ? to : v; }
        public void Settle() { settled = true; }
        public Rectangle Bounds(string id, int w) { Row r; return rows.TryGetValue(id, out r) ? new Rectangle(Left, (int)Math.Round(r.Y), w - Left - 14, Base) : new Rectangle(Left, 0, 0, 0); }
        public Rectangle PreviewBounds(int count, int w)
        {
            if (Grouped) return Shown.Count <= 0 ? Rectangle.Empty : new Rectangle(Left, previewY, w - Left - 14, Budget);
            return count <= 0 ? Rectangle.Empty : new Rectangle(Left, Top + count * (Base + Gap), w - Left - 14, Budget);
        }

        // V013: repo header with chevron, full repo label and working/waiting/failed counts.
        void DrawSection(Graphics g, Section sec, int w)
        {
            Skin t = He.T; Rectangle r = sec.HeaderBounds(w);
            He.Fill(g, t.Muted, r.X, r.Y, r.Width, r.Height);
            He.Fill(g, t.Border, r.X, r.Y + r.Height - 1, r.Width, 1);
            He.Fill(g, sec.Collapsed ? t.Fg3 : t.Accent, r.X, r.Y, 2, r.Height);
            List<string> cnt = new List<string>(); List<Color> col = new List<Color>();
            if (sec.Working > 0) { cnt.Add(sec.Working + " working"); col.Add(t.Accent); }
            if (sec.Waiting > 0) { cnt.Add(sec.Waiting + " waiting"); col.Add(t.Tension); }
            if (sec.Failed > 0) { cnt.Add(sec.Failed + " failed"); col.Add(t.Tension); }
            float cw = 0; foreach (string c in cnt) cw += He.Width(c, He.Small) + 10; if (cw > 0) cw -= 10;
            string sign = sec.Collapsed ? "+ " : "- "; float room = r.Width - cw - 24 - He.Width(sign, He.SmallB);
            string label = sign + (sec.Key == "" ? He.Fit(sec.Label, He.SmallB, room) : He.Fit(Folders.Tail(sec.Label, He.SmallB, room), He.SmallB, room));   // the end of a path names the repo
            He.Text(g, label, He.SmallB, sec.Collapsed ? t.Fg2 : t.Fg, r.X + 8, r.Y + 7);
            float x = r.Right - cw;
            for (int i = 0; i < cnt.Count; i++) { He.Text(g, cnt[i], He.Small, col[i], x, r.Y + 7); x += He.Width(cnt[i], He.Small) + 10; }
        }
        public void Draw(Graphics g, int w, int h, List<Sess> list, double op)
        {
            Skin t = He.T; double ms = (DateTime.Now - start).TotalMilliseconds; int i = 0;
            if (Grouped) { list = Shown; foreach (Section sec in Sections) DrawSection(g, sec, w); }
            for (int pass = 0; pass < 2; pass++) // live wires over dim ones
            {
                i = 0;
                foreach (Sess s in list)
                {
                    Row r; i++; if (!rows.TryGetValue(s.Id, out r) || s.Active != (pass == 1)) continue;
                    He.Wire(g, 17, Top - 10, Left, (float)r.Y + 15, s.Status == "waiting" ? t.Tension : t.Accent, s.Active, PixelForm.Motion ? ms : 0, i, settled ? 1 : r.Wave, s.Status == "working" ? He.Flow(s.Doing) : 1, s.Doing == "delegate" ? 4 : 2);
                }
            }
            foreach (Sess s in list)
            {
                Row r; if (!rows.TryGetValue(s.Id, out r)) continue;
                Rectangle b = Bounds(s.Id, w); bool wait = s.Status == "waiting", sel = s.Id == Selected, hov = s.Id == Hover;
                string kind = He.Kind(s);
                Color hot = wait || kind == "fail" ? t.Tension : kind == "unclear" || kind == "open" ? t.Fg2 : kind == "done" ? He.Good : t.Accent;
                Color bg = sel ? t.Focus : He.Mix(t.Surface, t.Focus, r.Att * 0.65);
                // Selection always uses 1px Accent border; Tension is reserved for waiting/failure, never selection.
                Color edge = sel ? t.Accent : wait ? He.Mix(t.Surface, t.Tension, 0.56) : kind == "fail" ? He.Mix(t.Border, t.Tension, 0.6) : hov ? t.Strong : t.Border;
                He.Box(g, b, bg, edge);
                if (kind == "unclear") He.DashLine(g, t.Fg2, b.X, b.Y, b.Width, 2, 6, 4);
                else He.Fill(g, He.A(sel ? t.Accent : hot, sel ? 0.95 : Math.Max(r.Surge, wait ? 0.55 : hov ? 0.45 : 0)), b.X, b.Y, b.Width, 2);
                if (sel) { Rectangle u = b; u.Inflate(3, 2); He.Brackets(g, u, He.A(t.Accent, 0.9), 8); }
                if (r.Surge > 0) { Rectangle u = b; u.Inflate(2, 2); He.Brackets(g, u, He.A(hot, r.Surge), u.Height); }
            }
            He.Lens(g, Mouse.X, Mouse.Y, Lens * op, ms); // over the panels, under the words
            foreach (Sess s in list)
            {
                Row r; if (!rows.TryGetValue(s.Id, out r)) continue;
                Rectangle b = Bounds(s.Id, w); bool wait = s.Status == "waiting", sel = s.Id == Selected, hov = s.Id == Hover;
                string kind = He.Kind(s); Color hot = wait || kind == "fail" ? t.Tension : kind == "unclear" || kind == "open" ? t.Fg2 : kind == "done" ? He.Good : t.Accent;
                double age = settled || !PixelForm.Motion ? 1e9 : (DateTime.Now - r.Born).TotalMilliseconds;
                GraphicsState st = g.Save(); g.SetClip(b, CombineMode.Intersect);
                string when = s.Active ? Hud.Ago((DateTime.Now - s.Since).TotalSeconds) : Hud.Ago(Tracker.Unix(DateTime.UtcNow) - s.LastActive);
                float right = b.Right - 10, ww = He.Width(when, He.Small);
                if (s.Status == "working") He.Act(g, s.Doing, hot, b.X + 9, b.Y + 18, PixelForm.Motion ? ms : 700);
                else He.Glyph(g, kind, kind == "idle" ? t.Fg3 : hot, b.X + 14, b.Y + 23, PixelForm.Motion ? ms : 0);
                He.Print(g, He.Fit(Tracker.Name(s), He.Name, right - ww - 10 - b.X - 40), He.Name, kind == "idle" && !sel && !hov ? t.Fg2 : t.Fg, hot, b.X + 40, b.Y + 6, age, 0, 170);
                He.Text(g, when, He.Small, sel || hov || s.Active || wait || s.Unseen ? t.Fg2 : t.Fg3, right - ww, b.Y + 8);
                bool plan = s.Steps.Count > 0 && kind != "idle"; Step now = s.Now; string count = plan ? s.Done + "/" + s.Steps.Count : "";
                double quiet = s.Quiet; if (quiet > 0) hot = t.Tension;
                string line = wait ? Need(s) : quiet > 0 ? "quiet for " + Hud.Ago(quiet) + ", " + s.DoingText : s.Status == "starting" ? "starting" : s.Active ? (plan ? count + " " + (now == null ? "steps done, " + s.DoingText : now.Text) : s.DoingText) : kind == "done" ? "tests passed" + (s.Took >= 1 ? " in " + Hud.Ago(s.Took) : "") : kind == "open" ? "turn finished" + (s.Took >= 1 ? " in " + Hud.Ago(s.Took) : "") : kind == "unclear" ? (s.Steps.Any(x => !x.Done) ? "work remains" : "result unclear") : kind == "fail" ? (Tracker.Failed(s) ? "failed" : Tracker.Stopped(s) ? "stopped" : "tests failed") : "idle";
                He.Print(g, He.Fit(line, He.Small, right - b.X - 40 - (s.Active ? 34 : 0)), He.Small, wait || quiet > 0 || kind == "fail" ? t.Tension : kind == "done" ? He.Good : kind == "idle" ? t.Fg3 : t.Fg2, hot, b.X + 40, b.Y + 25, age, 20, 220);
                Sess other = Clash(s); float mx = b.X + 40;
                if (s.From != "") { He.Text(g, s.From, He.SmallB, sel || hov || s.Active ? t.Fg2 : t.Fg3, mx, b.Y + 41); mx += He.Width(s.From + " ", He.SmallB) + 2; }
                string at = (sel || hov ? Folders.Tail(s.Cwd, He.Small, right - mx) : Grouped && other == null ? "" : Folders.Short(s.Cwd)) + (other == null ? "" : Folders.Shared(s, other) != "" ? ", " + Folders.Shared(s, other) + " with " + Tracker.Name(other) : ", also used by " + Tracker.Name(other));
                He.Text(g, He.Fit(at, He.Small, right - mx), He.Small, other != null ? t.Tension : sel || hov || s.Active || wait ? t.Fg2 : t.Fg3, mx, b.Y + 41);
                if (plan) He.Steps(g, s, b.X + 40, b.Y + 57, right - b.X - 40, hot, PixelForm.Motion ? ms : 0);
                if (s.Active) He.Pulse(g, s, right, b.Y + 37, hot, age);
                g.Restore(st);
            }
            // Dedicated detail preview panel (never shifts row bounds above).
            if (list.Count > 0)
            {
                Sess ds = list.FirstOrDefault(s => s.Id == Focus) ?? list[0];
                Rectangle pb = PreviewBounds(list.Count, w);
                bool locked = Selected != "" && ds.Id == Selected;
                bool dWait = ds.Status == "waiting", dPlan = ds.Steps.Count > 0 && He.Kind(ds) != "idle";
                string dKind = He.Kind(ds);
                Color dHot = dWait || dKind == "fail" ? t.Tension : dKind == "unclear" || dKind == "open" ? t.Fg2 : dKind == "done" ? He.Good : t.Accent;
                He.Box(g, pb, locked ? t.Focus : t.Surface, locked ? t.Accent : dWait || dKind == "fail" ? He.Mix(t.Border, t.Tension, 0.65) : t.Strong);
                if (dKind == "unclear" && !locked) He.DashLine(g, t.Fg2, pb.X, pb.Y, pb.Width, 2, 6, 4);
                else He.Fill(g, locked ? t.Accent : dHot, pb.X, pb.Y, pb.Width, 2);
                if (locked) { Rectangle u = pb; u.Inflate(3, 2); He.Brackets(g, u, He.A(t.Accent, 0.85), 8); }
                GraphicsState pst = g.Save(); g.SetClip(pb, CombineMode.Intersect);
                float pr = pb.Right - 10;
                string badge = locked ? "SELECTED" : "PREVIEW";
                float bw = He.Width(badge, He.SmallB);
                He.Text(g, badge, He.SmallB, locked ? t.Accent : t.Fg2, pr - bw, pb.Y + 7);
                string hdr = Tracker.Name(ds) + (ds.Cwd != "" ? "  ·  " + Folders.Short(ds.Cwd) : "");
                He.Text(g, He.Fit(hdr, He.SmallB, pr - bw - pb.X - 18), He.SmallB, t.Fg, pb.X + 10, pb.Y + 7);
                bool run = dPlan && ds.Active && !dWait;
                string about = run ? (ds.Next == null ? "Last step: " + ds.DoingText : "Next: " + ds.Next.Text) : (ds.Prompts.Count > 0 ? ds.Prompts[0].Text : ds.LastReply == "" ? "No reply yet." : ds.LastReply);
                He.Text(g, He.Fit(about, He.Prose, pb.Width - 20), He.Prose, t.Fg2, pb.X + 10, pb.Y + 26);
                Sess dOther = Clash(ds);
                string dir = dOther != null ? (Folders.Shared(ds, dOther) != "" ? Folders.Shared(ds, dOther) + " with " : "same folder as ") + Tracker.Name(dOther) : ds.Active && !dWait && Pace != null ? Pace.Say(ds) : Folders.Tail(ds.Cwd, He.Small, pb.Width - 130);
                string tag = dWait ? "CLICK TO ANSWER" : run ? ds.Done + "/" + ds.Steps.Count + " STEPS" : locked ? "CLICK TO FREE" : "CLICK TO LOCK";
                float tw = He.Width(tag, He.SmallB);
                He.Text(g, He.Fit(dir, He.Small, pb.Width - 30 - tw), He.Small, dOther != null ? t.Tension : t.Fg2, pb.X + 10, pb.Y + 50);
                He.Text(g, tag, He.SmallB, locked ? t.Accent : dHot, pr - tw, pb.Y + 50);
                g.Restore(pst);
            }
        }
        static string Need(Sess s) { Prompt q = s.Prompts.FirstOrDefault(); return q == null || q.Kind == "other" ? "waiting for you" : q.Kind == "approval" ? "needs your OK" : "has a question"; }
    }
}
