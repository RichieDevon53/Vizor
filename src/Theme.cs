using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Vizor
{
    /* One palette. Accent marks what is live or chosen; Tension only what failed. */
    public class Skin
    {
        public string Key, Name;
        public Color Canvas, Surface, Focus, Muted, Fg, Fg2, Fg3, Border, Strong, Accent, Tension;
        public int Radius;
    }

    /* Cockpit instruments: near-black panels, 1 px lines, one accent.
       The look follows chuanqisun's "Helios" study; the drawing code is our own. */
    public static class Theme
    {
        static Color C(int rgb) { return Color.FromArgb(255, Color.FromArgb(rgb)); }

        public static readonly Skin[] Skins =
        {
            new Skin { Key = "oblivion", Name = "Oblivion", Canvas = C(0x06090E), Surface = C(0x0B1017), Focus = C(0x0F1723), Muted = C(0x080C12), Fg = C(0xEEF4FB), Fg2 = C(0xAEBED0), Fg3 = C(0x7C8DA3), Border = C(0x192330), Strong = C(0x2D3F56), Accent = C(0x38E8FF), Tension = C(0xFF4D3D), Radius = 2 },
            new Skin { Key = "elite", Name = "Elite", Canvas = C(0x080705), Surface = C(0x120F0B), Focus = C(0x1B160F), Muted = C(0x0D0B08), Fg = C(0xF6F0E6), Fg2 = C(0xC9BCA7), Fg3 = C(0x988971), Border = C(0x282016), Strong = C(0x4D3D28), Accent = C(0xFF9E1B), Tension = C(0xFF453A), Radius = 1 },
            new Skin { Key = "nasa", Name = "NASA", Canvas = C(0x0B0C0F), Surface = C(0x14161B), Focus = C(0x1B1E25), Muted = C(0x0F1115), Fg = C(0xF7F7F3), Fg2 = C(0xB7BDC6), Fg3 = C(0x8A919B), Border = C(0x252932), Strong = C(0x444B59), Accent = C(0xFF4F1F), Tension = C(0xE5B94E), Radius = 4 }
        };

        public static Skin T = Skins[0];
        public static float S = 1f;

        /* Roles used by the controls. */
        public static Color Bg { get { return T.Canvas; } }
        public static Color BgSoft { get { return T.Surface; } }
        public static Color Hover { get { return T.Focus; } }
        public static Color Press { get { return T.Border; } }
        public static Color Line { get { return T.Border; } }
        public static Color LineStrong { get { return T.Strong; } }
        public static Color TextCol { get { return T.Fg; } }
        public static Color TextBody { get { return Mix(T.Fg2, T.Fg, 0.6); } }
        public static Color TextSoft { get { return T.Fg2; } }
        public static Color Muted { get { return T.Fg3; } }
        public static Color Dim { get { return T.Fg3; } }

        public static bool Use(string key)
        {
            Skin next = Skins[0];
            foreach (Skin s in Skins) if (s.Key == key) next = s;
            bool changed = next != T;
            T = next;
            return changed;
        }

        /* --------------------------- type --------------------------- */

        [DllImport("gdi32.dll")] static extern IntPtr AddFontMemResourceEx(IntPtr data, uint size, IntPtr reserved, out uint count);

        static readonly PrivateFontCollection files = new PrivateFontCollection();
        static readonly FontFamily prose, proseBold, mono, monoBold;

        static Theme()
        {
            foreach (string n in new string[] { "SpaceGrotesk-Medium.ttf", "SpaceGrotesk-Bold.ttf", "IBMPlexMono-Regular.ttf", "IBMPlexMono-SemiBold.ttf" })
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(n))
                {
                    byte[] b = new byte[s.Length];
                    s.Read(b, 0, b.Length);
                    IntPtr p = Marshal.AllocCoTaskMem(b.Length); // both text engines keep reading it
                    Marshal.Copy(b, 0, p, b.Length);
                    uint added;
                    files.AddMemoryFont(p, b.Length);
                    AddFontMemResourceEx(p, (uint)b.Length, IntPtr.Zero, out added); // text boxes use the older engine
                }
            prose = Family("Space Grotesk Medium"); proseBold = Family("Space Grotesk");
            mono = Family("IBM Plex Mono"); monoBold = Family("IBM Plex Mono SemiBold");
        }

        static FontFamily Family(string name)
        {
            foreach (FontFamily f in files.Families) if (f.Name == name) return f;
            return FontFamily.GenericSansSerif;
        }

        static Font Make(FontFamily f, float size, FontStyle want)
        {
            foreach (FontStyle s in new FontStyle[] { want, FontStyle.Regular, FontStyle.Bold }) if (f.IsStyleAvailable(s)) return new Font(f, size, s);
            return new Font("Segoe UI", size, want);
        }

        public static Font Font(float size, FontStyle style)
        {
            bool bold = (style & FontStyle.Bold) != 0;
            return Make(bold ? proseBold : prose, size, bold ? style : style & ~FontStyle.Bold);
        }
        public static Font Display(float size, FontStyle style) { return Font(size, style); }
        public static Font Mono(float size) { return Make(mono, size, FontStyle.Regular); }

        static Font footFont, label, labelBold;
        public static Font FootFont { get { return footFont ?? (footFont = Font(9f, FontStyle.Regular)); } }
        public static Font Label { get { return label ?? (label = Mono(8.25f)); } }
        public static Font LabelBold { get { return labelBold ?? (labelBold = Make(monoBold, 8.25f, FontStyle.Regular)); } }

        /* --------------------------- paint --------------------------- */

        public static int P(float v) { return (int)Math.Round(v * S); }
        public static int Px { get { return Math.Max(1, (int)Math.Round(S)); } }
        public static Color A(Color c, double a) { return Color.FromArgb((int)Math.Round(255 * Math.Max(0, Math.Min(1, a))), c); }

        public static Color Mix(Color a, Color b, double t)
        {
            if (t <= 0) return a;
            if (t >= 1) return b;
            return Color.FromArgb((int)Math.Round(a.A + (b.A - a.A) * t), (int)Math.Round(a.R + (b.R - a.R) * t), (int)Math.Round(a.G + (b.G - a.G) * t), (int)Math.Round(a.B + (b.B - a.B) * t));
        }

        static double RelLum(Color c)
        {
            double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
            r = r <= 0.03928 ? r / 12.92 : Math.Pow((r + 0.055) / 1.055, 2.4);
            g = g <= 0.03928 ? g / 12.92 : Math.Pow((g + 0.055) / 1.055, 2.4);
            b = b <= 0.03928 ? b / 12.92 : Math.Pow((b + 0.055) / 1.055, 2.4);
            return 0.2126 * r + 0.7152 * g + 0.0722 * b;
        }
        public static double Contrast(Color a, Color b)
        {
            double la = RelLum(a), lb = RelLum(b);
            return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
        }

        /* The palette decides how soft corners may be; callers only ask for a maximum. */
        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            float d = Math.Min(Math.Min(radius, T.Radius * S) * 2, Math.Min(r.Width, r.Height));
            GraphicsPath p = new GraphicsPath();
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Fill(Graphics g, Color c, float x, float y, float w, float h)
        {
            if (w <= 0 || h <= 0) return;
            SmoothingMode keep = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.None;
            using (SolidBrush b = new SolidBrush(c)) g.FillRectangle(b, x, y, w, h);
            g.SmoothingMode = keep;
        }

        public static void Outline(Graphics g, Color c, Rectangle r, int w)
        {
            Fill(g, c, r.X, r.Y, r.Width, w); Fill(g, c, r.X, r.Bottom - w, r.Width, w);
            Fill(g, c, r.X, r.Y + w, w, r.Height - 2 * w); Fill(g, c, r.Right - w, r.Y + w, w, r.Height - 2 * w);
        }

        public static void Brackets(Graphics g, Color c, Rectangle r, int leg, int w)
        {
            foreach (int y in new int[] { r.Y, r.Bottom - w }) { Fill(g, c, r.X, y, leg, w); Fill(g, c, r.Right - leg, y, leg, w); }
            foreach (int x in new int[] { r.X, r.Right - w }) { Fill(g, c, x, r.Y + w, w, leg - w); Fill(g, c, x, r.Bottom - leg, w, leg - w); }
        }

        /* Letter-spaced capitals for instrument labels. Returns the x after the last letter. */
        public static float Track(Graphics g, string s, Font f, Color c, float x, float y)
        {
            using (SolidBrush b = new SolidBrush(c))
                foreach (char ch in s.ToUpperInvariant())
                {
                    g.DrawString(ch.ToString(), f, b, x, y, AnswerLayout.Format);
                    x += AnswerLayout.Measure(ch.ToString(), f) + f.Size * S * 0.13f;
                }
            return x;
        }

        /* Thin bars lit up to a real value between 0 and 1. */
        public static void Meter(Graphics g, Rectangle r, double value)
        {
            int step = Px * 3, n = Math.Max(2, r.Width / step), head = (int)Math.Round(Math.Max(0, Math.Min(1, value)) * (n - 1));
            for (int i = 0; i < n; i++) Fill(g, i == head ? T.Fg : i < head ? A(T.Accent, 0.76) : T.Strong, r.X + i * step, r.Y, Px, r.Height);
        }

        /* 18 px dots with a cross on every fourth. Near the cursor they are pushed outward and lit. */
        public static void Field(Graphics g, Rectangle r, PointF at, double lens)
        {
            float reach = P(90), step = P(18);
            for (int ix = 0; ix * step < r.Width; ix++)
                for (int iy = 0; iy * step < r.Height; iy++)
                {
                    float x = r.X + step / 2 + ix * step, y = r.Y + step / 2 + iy * step, dx = x - at.X, dy = y - at.Y, d = (float)Math.Sqrt(dx * dx + dy * dy);
                    bool cross = ix % 4 == 1 && iy % 4 == 1;
                    double glow = 0;
                    if (lens > 0.02 && d < reach && d > 1)
                    {
                        double u = 1 - d / reach, push = Math.Sin(u * Math.PI) * P(10) * lens;
                        x += (float)(dx / d * push); y += (float)(dy / d * push);
                        glow = u * u * (3 - 2 * u) * lens;
                    }
                    Color c = glow > 0.1 ? A(T.Accent, 0.2 + glow * 0.6) : A(T.Fg2, cross ? 0.24 : 0.14);
                    int px = (int)Math.Round(x), py = (int)Math.Round(y), arm = 2 * Px;
                    if (cross) { Fill(g, c, px - arm, py, 2 * arm + Px, Px); Fill(g, c, px, py - arm, Px, 2 * arm + Px); }
                    else Fill(g, c, px, py, Px, Px);
                }
        }

        /* The scope around the cursor; every palette has its own. */
        public static void Lens(Graphics g, PointF at, double lens)
        {
            if (lens < 0.02) return;
            float r = P(46), x = at.X, y = at.Y;
            SmoothingMode keep = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (Pen arc = new Pen(A(T.Accent, 0.34 * lens), Px))
            using (Pen tick = new Pen(A(T.Accent, 0.46 * lens), Px))
            {
                if (T.Key == "nasa")
                {
                    int half = P(39);
                    Brackets(g, arc.Color, new Rectangle((int)x - half, (int)y - half, 2 * half, 2 * half), P(12), Px);
                    for (int i = -4; i <= 4; i++) Fill(g, tick.Color, (int)(x + i * P(6)), y + half - P(i == 0 ? 7 : 4), Px, P(i == 0 ? 6 : 3));
                }
                else
                {
                    bool elite = T.Key == "elite";
                    if (elite) foreach (int side in new int[] { 0, 180 }) g.DrawArc(arc, x - r, y - r, 2 * r, 2 * r, side - 43.5f, 87);
                    else for (int q = 0; q < 4; q++) g.DrawArc(arc, x - r, y - r, 2 * r, 2 * r, q * 90 + 16, 58);
                    for (int deg = 0; deg < 360; deg += elite ? 12 : 15)
                    {
                        if (elite && Math.Min(deg % 180, 180 - deg % 180) > 36) continue;
                        bool major = deg % (elite ? 180 : 90) == 0;
                        double a = deg * Math.PI / 180;
                        float from = r - P(major ? 7 : 3), c = (float)Math.Cos(a), s = (float)Math.Sin(a);
                        g.DrawLine(tick, x + c * from, y + s * from, x + c * r, y + s * r);
                    }
                }
            }
            g.SmoothingMode = keep;
        }

        /* The mark: a target frame with a V, the visor locking on. Mirrored in scripts/generate_icon.py. */
        public static void DrawMark(Graphics g, RectangleF r)
        {
            SmoothingMode keep = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float w = r.Width * 0.085f, leg = r.Width * 0.27f, i = w / 2;
            using (Pen frame = new Pen(T.Fg2, w))
            using (Pen v = new Pen(T.Accent, r.Width * 0.135f))
            {
                foreach (int sx in new int[] { 0, 1 })
                    foreach (int sy in new int[] { 0, 1 })
                    {
                        float x = sx == 0 ? r.X + i : r.Right - i, y = sy == 0 ? r.Y + i : r.Bottom - i, dx = sx == 0 ? leg : -leg, dy = sy == 0 ? leg : -leg;
                        g.DrawLines(frame, new PointF[] { new PointF(x + dx, y), new PointF(x, y), new PointF(x, y + dy) });
                    }
                g.DrawLines(v, new PointF[] { new PointF(r.X + r.Width * 0.27f, r.Y + r.Height * 0.28f), new PointF(r.X + r.Width * 0.5f, r.Y + r.Height * 0.70f), new PointF(r.X + r.Width * 0.73f, r.Y + r.Height * 0.28f) });
            }
            g.SmoothingMode = keep;
        }

        /* Working: a ring with a runner. Failed: a triangle. */
        public static void Glyph(Graphics g, bool failed, float x, float y, float size, double ms)
        {
            float u = size / 12f;
            using (Pen p = new Pen(failed ? T.Tension : T.Accent, 1.25f * u))
            using (Pen run = new Pen(T.Fg, 1.6f * u))
            using (SolidBrush dot = new SolidBrush(T.Accent))
            {
                if (failed) { g.DrawPolygon(p, new PointF[] { new PointF(x + 6 * u, y + 1.6f * u), new PointF(x + 10.5f * u, y + 9.8f * u), new PointF(x + 1.5f * u, y + 9.8f * u) }); return; }
                g.DrawEllipse(p, x + 1.5f * u, y + 1.5f * u, 9 * u, 9 * u);
                g.FillEllipse(dot, x + 4.4f * u, y + 4.4f * u, 3.2f * u, 3.2f * u);
                if (!Motion.Reduced) g.DrawArc(run, x + 1.5f * u, y + 1.5f * u, 9 * u, 9 * u, (float)(ms * 0.18 % 360), 70);
            }
        }
    }
}
