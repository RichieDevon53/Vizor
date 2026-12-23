using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace Inky
{
    /* Where one thing is on a screenshot, as told by the screen model. */
    public class ScreenPoint
    {
        // In tests every wrong location came back at 75 or lower. No circle beats a wrong one.
        const int MinSure = 80;

        /* Self-reported confidence means something different for every model, and some are sure
           while wrong. Only models measured against MinSure may point. */
        public static bool Tested(string model) { return (model ?? "").EndsWith("muse-ember-1.1"); }

        public bool Found;
        public int Sure;
        public string Label = "";
        public RectangleF Box; // fractions of the image

        public bool Usable { get { return Found && Sure >= MinSure && Box.Width > 0 && Box.Height > 0 && Box.Width * Box.Height < 0.35f; } }
    }

    /* The circle, arrow and title drawn over the thing the question is about. Clicks pass
       through, focus stays put, and it leaves as soon as that spot on the screen changes. */
    public class PointWindow : LayeredForm
    {
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);

        PointF[] loop = new PointF[0], arrow = new PointF[0];
        RectangleF title;
        string label = "";
        Rectangle area;
        double t, opacity = 1;
        bool active, onDark;
        Tween draw, fade;
        readonly Timer watch = new Timer();
        Func<bool> stillThere;
        Action escaped;

        public PointWindow() { Text = "Inky"; watch.Interval = 120; watch.Tick += delegate { Watch(); }; }

        public bool Active { get { return active; } }
        public Rectangle Area { get { return area; } }

        protected override CreateParams CreateParams
        {
            get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x20; return cp; } // TRANSPARENT: mouse goes to the app below
        }

        /* target and screen are in desktop pixels; avoid is where the answer sits. */
        public void Point(Rectangle target, string text, Rectangle screen, Rectangle avoid, Func<Point, Color> under, Func<bool> stillThere, Action escaped)
        {
            Dismiss(true);
            this.stillThere = stillThere; this.escaped = escaped;
            label = Clean(text);
            loop = Loop(target, screen);
            float light = 0;
            foreach (PointF p in loop) light += under(System.Drawing.Point.Round(p)).GetBrightness();
            onDark = light / loop.Length < 0.42f;
            RectangleF around = BoundsOf(loop);
            title = label.Length == 0 ? RectangleF.Empty : PlaceTitle(around, screen, avoid);
            arrow = title.IsEmpty ? new PointF[0] : Arrow(title, around, loop);
            RectangleF all = around;
            if (!title.IsEmpty) all = RectangleF.Union(RectangleF.Union(all, title), BoundsOf(arrow));
            all.Inflate(Theme.P(18), Theme.P(18));
            area = Rectangle.Round(all);
            t = 0; opacity = 1; active = true;
            Bounds = area;
            Show();
            TopMost = true;
            GetAsyncKeyState(0x1B); // forget an Esc pressed before the circle existed
            watch.Start();
            draw = Motion.Run(0, 1, 950 / Motion.Pace, delegate(double v) { return v; }, delegate(double v) { t = v; Render(); }, delegate { draw = null; });
        }

        public void Dismiss(bool instant)
        {
            if (!active) return;
            active = false;
            watch.Stop();
            Motion.Stop(draw); draw = null;
            Motion.Stop(fade); fade = null;
            if (instant) { Hide(); return; }
            fade = Motion.Run(opacity, 0, 150, Motion.InQuad, delegate(double v) { opacity = v; Render(); }, delegate { fade = null; Hide(); });
        }

        /* Esc is only observed, never taken: the app in front still receives it. */
        void Watch()
        {
            if (GetAsyncKeyState(0x1B) != 0) { Dismiss(false); if (escaped != null) escaped(); return; }
            if (stillThere != null && !stillThere()) Dismiss(false);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) watch.Dispose();
            base.Dispose(disposing);
        }

        static string Clean(string s)
        {
            s = (s ?? "").Replace('\n', ' ').Replace('\r', ' ').Trim();
            return s.Length > 32 ? s.Substring(0, 31).TrimEnd() + "\u2026" : s;
        }

        /* --------------------------- geometry --------------------------- */

        /* A hand-drawn turn and a bit around the target. The curve gets squarer until the whole
           target fits inside, so ink never covers what is being pointed at. */
        public static PointF[] Loop(Rectangle target, Rectangle screen)
        {
            float hw = Math.Max(target.Width, Theme.P(18)) / 2f, hh = Math.Max(target.Height, Theme.P(18)) / 2f;
            float cx = target.X + target.Width / 2f, cy = target.Y + target.Height / 2f, pad = Theme.P(9);
            float a = hw + Math.Min(hw * 0.3f, Theme.P(26)) + pad, b = hh + Math.Min(hh * 0.3f, Theme.P(26)) + pad;
            double n = 2;
            while (n < 14 && Math.Pow((hw + pad * 0.6) / a, n) + Math.Pow((hh + pad * 0.6) / b, n) > 1) n += 0.25;
            const int Steps = 132;
            PointF[] pts = new PointF[Steps + 1];
            float edge = Theme.P(5);
            for (int i = 0; i <= Steps; i++)
            {
                double u = i / (double)Steps, ang = (-128 + 392 * u) * Math.PI / 180, c = Math.Cos(ang), s = Math.Sin(ang);
                float drift = Theme.P(1) + (float)(u * u) * Theme.P(6); // the end passes outside the start
                float x = cx + (float)(Math.Sign(c) * Math.Pow(Math.Abs(c), 2 / n)) * (a + drift);
                float y = cy + (float)(Math.Sign(s) * Math.Pow(Math.Abs(s), 2 / n)) * (b + drift);
                pts[i] = new PointF(Math.Max(screen.Left + edge, Math.Min(screen.Right - edge, x)), Math.Max(screen.Top + edge, Math.Min(screen.Bottom - edge, y)));
            }
            return pts;
        }

        static RectangleF BoundsOf(PointF[] p)
        {
            float l = p[0].X, t = p[0].Y, r = l, b = t;
            foreach (PointF q in p) { l = Math.Min(l, q.X); r = Math.Max(r, q.X); t = Math.Min(t, q.Y); b = Math.Max(b, q.Y); }
            return RectangleF.FromLTRB(l, t, r, b);
        }

        static Font TitleFont { get { return InkLayout.FontFor(InkStyle.Bold); } }

        RectangleF PlaceTitle(RectangleF around, Rectangle screen, Rectangle avoid)
        {
            float w = TextRenderer.MeasureText(label, TitleFont).Width + Theme.P(26), h = Theme.P(34), gap = Theme.P(44), rise = Theme.P(30);
            float cx = around.X + around.Width / 2, cy = around.Y + around.Height / 2;
            RectangleF[] spots =
            {
                new RectangleF(around.Right + gap, around.Top - rise, w, h),
                new RectangleF(around.Left - gap - w, around.Top - rise, w, h),
                new RectangleF(around.Right + gap, around.Bottom + rise - h, w, h),
                new RectangleF(around.Left - gap - w, around.Bottom + rise - h, w, h),
                new RectangleF(cx + Theme.P(20), around.Bottom + gap, w, h),
                new RectangleF(cx - Theme.P(20) - w, around.Bottom + gap, w, h),
                new RectangleF(cx + Theme.P(20), around.Top - gap - h, w, h),
                new RectangleF(cx - Theme.P(20) - w, around.Top - gap - h, w, h)
            };
            RectangleF room = RectangleF.Inflate(screen, -Theme.P(10), -Theme.P(10));
            foreach (RectangleF s in spots) if (room.Contains(s) && !s.IntersectsWith(avoid)) return s;
            return RectangleF.Empty; // the circle alone still answers the question
        }

        static PointF[] Arrow(RectangleF from, RectangleF around, PointF[] loop)
        {
            float cx = around.X + around.Width / 2, cy = around.Y + around.Height / 2, m = Theme.P(5);
            PointF start = new PointF(from.X > cx ? from.Left - m : from.Right + m, from.Y + from.Height / 2);
            if (from.Bottom < around.Top || from.Top > around.Bottom) // above or below: leave from the near edge
                if (from.Left < around.Right && from.Right > around.Left) start = new PointF(from.X + from.Width / 2, from.Y > cy ? from.Top - m : from.Bottom + m);
            PointF end = loop[0];
            double best = double.MaxValue;
            foreach (PointF p in loop)
            {
                double d = (p.X - start.X) * (p.X - start.X) + (p.Y - start.Y) * (p.Y - start.Y);
                if (d < best) { best = d; end = p; }
            }
            float dx = end.X - start.X, dy = end.Y - start.Y, len = Math.Max(1, (float)Math.Sqrt(dx * dx + dy * dy)), stop = Theme.P(9);
            end = new PointF(end.X - dx / len * stop, end.Y - dy / len * stop);
            float bow = len * 0.2f * (dx * (cy - start.Y) > 0 ? -1 : 1);
            PointF mid = new PointF((start.X + end.X) / 2 - dy / len * bow, (start.Y + end.Y) / 2 + dx / len * bow);
            PointF[] pts = new PointF[25];
            for (int i = 0; i < pts.Length; i++)
            {
                float u = i / (float)(pts.Length - 1), v = 1 - u;
                pts[i] = new PointF(v * v * start.X + 2 * v * u * mid.X + u * u * end.X, v * v * start.Y + 2 * v * u * mid.Y + u * u * end.Y);
            }
            return pts;
        }

        /* --------------------------- drawing --------------------------- */

        static double Part(double t, double from, double to) { return Motion.OutCubic(Math.Max(0, Math.Min(1, (t - from) / (to - from)))); }

        void Render() { Present(area, opacity, PaintFrame); }

        void PaintFrame(Graphics g)
        {
            g.TranslateTransform(-area.X, -area.Y);
            double circle = Part(t, 0, 0.6), paper = Part(t, 0.45, 0.75), line = Part(t, 0.68, 1);
            PointF[] head = line >= 0.999 && arrow.Length > 1 ? Head() : null;
            // Black ink with a paper rim, or the reverse over dark windows, so the stroke stays solid on both.
            for (int pass = 0; pass < 2; pass++)
            {
                Color c = (pass == 0) != onDark ? Theme.PaperInk : Theme.Bg;
                float rim = pass == 0 ? Theme.P(4) : 0;
                Stroke(g, loop, circle, c, Theme.P(5), rim);
                Stroke(g, arrow, line, c, Theme.P(4), rim);
                if (head != null) using (Pen p = RoundPen(c, Theme.P(4) + rim)) g.DrawLines(p, head);
            }
            if (!title.IsEmpty && paper > 0) PaintTitle(g, paper);
        }

        static Pen RoundPen(Color c, float w)
        {
            Pen p = new Pen(c, w);
            p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
            return p;
        }

        /* Pressure: lands light, leans in, lifts off thin. */
        static void Stroke(Graphics g, PointF[] pts, double p, Color c, float w, float rim)
        {
            if (p <= 0 || pts.Length < 2) return;
            int n = Math.Max(1, (int)Math.Round((pts.Length - 1) * p));
            using (Pen pen = RoundPen(c, w))
                for (int i = 0; i < n; i++)
                {
                    double u = i / (double)(pts.Length - 1);
                    pen.Width = w * (float)(0.45 + 0.65 * Math.Pow(Math.Sin(Math.PI * Math.Min(1, 0.08 + u * 0.9)), 0.7)) + rim;
                    g.DrawLine(pen, pts[i], pts[i + 1]);
                }
        }

        PointF[] Head()
        {
            PointF tip = arrow[arrow.Length - 1], back = arrow[arrow.Length - 5];
            double ang = Math.Atan2(back.Y - tip.Y, back.X - tip.X), open = 32 * Math.PI / 180;
            float r = Theme.P(12);
            return new PointF[] {
                new PointF(tip.X + r * (float)Math.Cos(ang - open), tip.Y + r * (float)Math.Sin(ang - open)), tip,
                new PointF(tip.X + r * (float)Math.Cos(ang + open), tip.Y + r * (float)Math.Sin(ang + open)) };
        }

        void PaintTitle(Graphics g, double p)
        {
            Random rnd = new Random(label.Length * 31 + 7);
            const int Lanes = 11;
            float h = title.Height / Lanes, front = title.X + title.Width * (float)p;
            using (SolidBrush paper = new SolidBrush(Theme.PaperInk))
            using (SolidBrush shade = new SolidBrush(Color.FromArgb(46, 0, 0, 0)))
            {
                RectangleF[] bars = new RectangleF[Lanes];
                for (int i = 0; i < Lanes; i++)
                {
                    float edge = Math.Abs(2f * i / (Lanes - 1) - 1), l = title.X + (float)rnd.NextDouble() * Theme.P(5) + edge * edge * Theme.P(3);
                    float r = Math.Min(front, title.Right - (float)rnd.NextDouble() * Theme.P(9) - edge * edge * Theme.P(4));
                    bars[i] = new RectangleF(l, title.Y + i * h, Math.Max(0, r - l), h + 0.8f);
                }
                foreach (RectangleF b in bars) if (b.Width > 0) g.FillRectangle(shade, b.X, b.Y + Theme.P(3), b.Width, b.Height);
                foreach (RectangleF b in bars) if (b.Width > 0) g.FillRectangle(paper, b);
            }
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            using (SolidBrush ink = new SolidBrush(Theme.Bg))
            {
                Region keep = g.Clip;
                g.SetClip(new RectangleF(title.X, title.Y, Math.Max(0, front - title.X), title.Height), CombineMode.Intersect);
                SizeF m = g.MeasureString(label, TitleFont, PointF.Empty, InkLayout.Format);
                g.DrawString(label, TitleFont, ink, title.X + (title.Width - m.Width) / 2, title.Y + (title.Height - m.Height) / 2, InkLayout.Format);
                g.Clip = keep;
                keep.Dispose();
            }
        }
    }
}
