using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Inky
{
    /* One horizontal pass of a wide dry brush, built from overlapping bristle lanes.
       Solid under the text; only the two ends are ragged. */
    public class BrushStroke
    {
        const int Variants = 6;
        static readonly Dictionary<int, BrushStroke> cache = new Dictionary<int, BrushStroke>();

        struct Lane { public float Y, H, X0, X1, Lag, GapAt, GapW; }

        readonly Lane[] lanes;
        readonly int width, height;
        readonly float tilt;
        Bitmap full, shadow;

        // Horizontal geometry shared with the text layout.
        public static int Width { get { return Theme.P(560); } }
        public static int TextX { get { return Theme.P(34); } }
        public static int TextW { get { return Theme.P(452); } }
        public static int Bleed { get { return Theme.P(5); } } // overlap into neighbouring rows

        public static BrushStroke Get(int seed, int height)
        {
            int v = ((seed % Variants) + Variants) % Variants;
            int key = height * 100 + v;
            BrushStroke s;
            if (!cache.TryGetValue(key, out s)) { s = new BrushStroke(v, height); cache[key] = s; }
            return s;
        }

        BrushStroke(int seed, int h)
        {
            width = Width; height = h;
            Random rnd = new Random(seed * 7919 + 17);
            tilt = (float)(rnd.NextDouble() - 0.5) * Theme.P(2.4f);
            int n = Math.Max(9, (int)(h / (2.1f * Theme.S)));
            float laneH = h / (float)n;
            float left = TextX - Theme.P(7), right = TextX + TextW + Theme.P(6);
            float reach = Theme.P(16) + (float)rnd.NextDouble() * Theme.P(20);
            lanes = new Lane[n];
            for (int k = 0; k < n; k++)
            {
                float t = k / (float)(n - 1);
                float edge = (float)Math.Pow(Math.Abs(2 * t - 1), 2.6); // 0 mid-stroke, 1 at the outer bristles
                Lane l = new Lane();
                l.Y = k * laneH;
                l.H = laneH + 0.9f * Theme.S;
                l.X0 = left - (float)(rnd.NextDouble() * Theme.P(9)) * (1 - edge) - Theme.P(3) * (1 - edge);
                l.X1 = Math.Min(width - 2, right + reach * (1 - edge * 0.85f) + (float)Math.Pow(rnd.NextDouble(), 2.2) * Theme.P(24));
                l.Lag = (float)rnd.NextDouble() * Theme.P(26) + edge * Theme.P(16);
                if (rnd.NextDouble() < 0.4)
                {
                    l.GapAt = right + Theme.P(4) + (float)rnd.NextDouble() * Theme.P(16);
                    l.GapW = Theme.P(3) + (float)rnd.NextDouble() * Theme.P(9);
                }
                lanes[k] = l;
            }
        }

        /* X of the solid part of the brush front at progress p; text must stay behind it. */
        public static float Front(double p)
        {
            return p >= 1 ? float.MaxValue : (float)(TextX - Theme.P(48) + (Width + Theme.P(10) - TextX) * p);
        }

        void Lanes(Graphics g, Color color, double p, float dy)
        {
            using (SolidBrush b = new SolidBrush(color))
            {
                SmoothingMode keep = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float head = p >= 1 ? float.MaxValue : (float)(TextX + (width + Theme.P(44) - TextX) * p);
                foreach (Lane l in lanes)
                {
                    float x1 = Math.Min(l.X1, head - l.Lag);
                    if (x1 <= l.X0) continue;
                    float y = dy + l.Y;
                    if (l.GapW > 0 && x1 > l.GapAt)
                    {
                        Bar(g, b, l.X0, l.GapAt, y, l.H);
                        if (x1 > l.GapAt + l.GapW) Bar(g, b, l.GapAt + l.GapW, x1, y, l.H);
                    }
                    else Bar(g, b, l.X0, x1, y, l.H);
                }
                g.SmoothingMode = keep;
            }
        }

        void Bar(Graphics g, Brush b, float x0, float x1, float y, float h)
        {
            float a = tilt * (x0 / width - 0.5f), z = tilt * (x1 / width - 0.5f), tip = Math.Min(h, (x1 - x0) / 2);
            g.FillPolygon(b, new PointF[] {
                new PointF(x0, y + a), new PointF(x1 - tip, y + z), new PointF(x1, y + z + h * 0.45f),
                new PointF(x1 - tip * 0.6f, y + z + h), new PointF(x0 + tip * 0.3f, y + a + h) });
        }

        public void Draw(Graphics g, int y, double p, float alpha)
        {
            if (p <= 0 || alpha <= 0) return;
            if (p < 1) { Lanes(g, Color.FromArgb((int)(255 * alpha), Theme.PaperInk), p, y); return; }
            if (full == null)
            {
                full = new Bitmap(width, height + Theme.P(4), PixelFormat.Format32bppPArgb);
                using (Graphics bg = Graphics.FromImage(full)) Lanes(bg, Theme.PaperInk, 1, Theme.P(2));
            }
            Blit(g, full, y - Theme.P(2), full.Width, alpha);
        }

        public void DrawShadow(Graphics g, int y, double p, float alpha)
        {
            if (p <= 0.05 || alpha <= 0) return;
            int pad = Theme.P(12);
            if (shadow == null)
            {
                // Blur by shrinking and growing back: soft enough, and done once per variant.
                int q = Math.Max(4, Theme.P(6));
                using (Bitmap src = new Bitmap(width, height + pad * 2, PixelFormat.Format32bppPArgb))
                using (Bitmap tiny = new Bitmap(Math.Max(1, src.Width / q), Math.Max(1, src.Height / q), PixelFormat.Format32bppPArgb))
                {
                    using (Graphics bg = Graphics.FromImage(src)) Lanes(bg, Color.FromArgb(104, 0, 0, 0), 1, pad);
                    using (Graphics tg = Graphics.FromImage(tiny)) { tg.InterpolationMode = InterpolationMode.HighQualityBilinear; tg.DrawImage(src, 0, 0, tiny.Width, tiny.Height); }
                    shadow = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppPArgb);
                    using (Graphics sg = Graphics.FromImage(shadow)) { sg.InterpolationMode = InterpolationMode.HighQualityBicubic; sg.DrawImage(tiny, 0, 0, shadow.Width, shadow.Height); }
                }
            }
            int w = p >= 1 ? shadow.Width : (int)Math.Max(0, Math.Min(shadow.Width, Front(p)));
            Blit(g, shadow, y - pad + Theme.P(5), w, alpha);
        }

        static void Blit(Graphics g, Bitmap b, int y, int w, float alpha)
        {
            if (w <= 0) return;
            Rectangle dst = new Rectangle(0, y, w, b.Height);
            if (alpha >= 0.999f) { g.DrawImage(b, dst, 0, 0, w, b.Height, GraphicsUnit.Pixel); return; }
            using (ImageAttributes ia = new ImageAttributes())
            {
                ia.SetColorMatrix(new ColorMatrix { Matrix33 = alpha });
                g.DrawImage(b, dst, 0, 0, w, b.Height, GraphicsUnit.Pixel, ia);
            }
        }
    }
}
