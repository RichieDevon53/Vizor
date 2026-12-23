using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace Vizor
{
    /* Where one thing is on a screenshot, as told by the screen model. */
    public class ScreenPoint
    {
        // In tests every wrong location came back at 75 or lower. No target beats a wrong one.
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

    /* The target lock drawn around the thing the question is about: brackets close in on it, then
       a line runs to a tag with its name. Clicks pass through, focus stays put, and it leaves as
       soon as that spot on the screen changes. */
    public class PointWindow : LayeredForm
    {
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);

        const double LockMs = 950;

        Rectangle frame, tag, area;
        PointF[] lead = new PointF[0];
        string label = "", sure = "";
        double t, opacity = 1;
        bool active;
        Tween draw, fade;
        readonly Timer watch = new Timer();
        Func<bool> stillThere;
        Action escaped;

        public PointWindow() { Text = "Vizor"; watch.Interval = 120; watch.Tick += delegate { Watch(); }; }

        public bool Active { get { return active; } }
        public Rectangle Area { get { return area; } }

        protected override CreateParams CreateParams
        {
            get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x20; return cp; } // TRANSPARENT: mouse goes to the app below
        }

        /* target and screen are in desktop pixels; avoid is where the answer sits. */
        public void Point(Rectangle target, string text, int confidence, Rectangle screen, Rectangle avoid, Func<bool> stillThere, Action escaped)
        {
            Dismiss(true);
            this.stillThere = stillThere; this.escaped = escaped;
            label = Clean(text);
            sure = confidence + "%";
            frame = Frame(target, screen);
            tag = label.Length == 0 ? Rectangle.Empty : PlaceTag(screen, avoid);
            lead = tag.IsEmpty ? new PointF[0] : Lead();
            area = Rectangle.Inflate(tag.IsEmpty ? frame : Rectangle.Union(frame, tag), Theme.P(64), Theme.P(64));
            t = 0; opacity = 1; active = true;
            Bounds = area;
            Show();
            TopMost = true;
            GetAsyncKeyState(0x1B); // forget an Esc pressed before the target existed
            watch.Start();
            draw = Motion.Run(0, 1, LockMs / Motion.Pace, delegate(double v) { return v; }, delegate(double v) { t = v; Render(); }, delegate { draw = null; });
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

        /* Always outside the target, so nothing covers what is being pointed at. */
        public static Rectangle Frame(Rectangle target, Rectangle screen)
        {
            int growX = Math.Max(Theme.P(9), (Theme.P(36) - target.Width) / 2), growY = Math.Max(Theme.P(9), (Theme.P(36) - target.Height) / 2);
            Rectangle r = Rectangle.Inflate(target, growX, growY);
            return Rectangle.Intersect(r, Rectangle.Inflate(screen, -Theme.P(3), -Theme.P(3)));
        }

        Rectangle PlaceTag(Rectangle screen, Rectangle avoid)
        {
            int w = (int)Math.Ceiling(AnswerLayout.Measure(label, TagFont) + AnswerLayout.Measure(sure, Theme.Label)) + Theme.P(36), h = Theme.P(30), gap = Theme.P(40), off = Theme.P(26);
            Rectangle f = frame;
            Rectangle[] spots =
            {
                new Rectangle(f.Right + gap, f.Top - off, w, h), new Rectangle(f.Left - gap - w, f.Top - off, w, h),
                new Rectangle(f.Right + gap, f.Bottom + off - h, w, h), new Rectangle(f.Left - gap - w, f.Bottom + off - h, w, h),
                new Rectangle(f.Left + off, f.Bottom + gap, w, h), new Rectangle(f.Right - off - w, f.Bottom + gap, w, h),
                new Rectangle(f.Left + off, f.Top - gap - h, w, h), new Rectangle(f.Right - off - w, f.Top - gap - h, w, h)
            };
            Rectangle room = Rectangle.Inflate(screen, -Theme.P(10), -Theme.P(10));
            foreach (Rectangle s in spots) if (room.Contains(s) && !s.IntersectsWith(avoid)) return s;
            return Rectangle.Empty; // the frame alone still answers the question
        }

        /* From a corner of the frame, diagonal first, then straight into the tag. */
        PointF[] Lead()
        {
            bool right = tag.Left >= frame.Right, left = tag.Right <= frame.Left;
            float ty = tag.Y + tag.Height / 2f;
            bool above = ty < frame.Y + frame.Height / 2f;
            if (right || left)
            {
                PointF from = new PointF(right ? frame.Right : frame.Left, above ? frame.Top : frame.Bottom);
                float end = right ? tag.Left : tag.Right, dir = right ? 1 : -1;
                return new PointF[] { from, new PointF(from.X + dir * Math.Min(Math.Abs(end - from.X), Math.Abs(ty - from.Y)), ty), new PointF(end, ty) };
            }
            bool nearLeft = Math.Abs(tag.Left - frame.Left) < Math.Abs(tag.Right - frame.Right);
            PointF corner = new PointF(nearLeft ? frame.Left : frame.Right, above ? frame.Top : frame.Bottom);
            float edge = above ? tag.Bottom : tag.Top, x = nearLeft ? tag.Left + Theme.P(14) : tag.Right - Theme.P(14);
            float drop = Math.Min(Math.Abs(edge - corner.Y), Math.Abs(x - corner.X)) * (above ? -1 : 1);
            return new PointF[] { corner, new PointF(x, corner.Y + drop), new PointF(x, edge) };
        }

        static Font tagFont;
        static Font TagFont { get { return tagFont ?? (tagFont = Theme.Font(10f, FontStyle.Bold)); } }

        /* --------------------------- drawing --------------------------- */

        static double Part(double t, double from, double to) { double u = 1 - Math.Max(0, Math.Min(1, (t - from) / (to - from))); return 1 - u * u * u * u; }

        void Render() { Present(area, opacity, PaintFrame); }

        void PaintFrame(Graphics g)
        {
            g.TranslateTransform(-area.X, -area.Y);
            double seen = Math.Min(1, t * 7), locked = Part(t, 0, 0.5), line = Part(t, 0.42, 0.68), open = Part(t, 0.6, 0.8);
            Color accent = Theme.A(Theme.T.Accent, seen), rim = Theme.A(Theme.T.Canvas, seen * 0.9);
            int off = (int)Math.Round((1 - locked) * Theme.P(46)), w = Theme.P(2), edge = Theme.P(2);

            Ring(g, 1 - Part(t, 0.3, 0.62), locked);
            Rectangle b = Rectangle.Inflate(frame, off, off);
            int leg = Math.Max(Theme.P(8), Math.Min(Theme.P(18), Math.Min(frame.Width, frame.Height) / 3));
            // A dark rim under every accent line keeps it readable on white windows.
            Theme.Brackets(g, rim, Rectangle.Inflate(b, edge, edge), leg + 2 * edge, w + 2 * edge);
            Theme.Brackets(g, accent, b, leg, w);

            if (line > 0 && lead.Length > 1)
            {
                PointF[] part = Cut(lead, line);
                using (Pen under = new Pen(rim, Theme.P(5.5f))) using (Pen over = new Pen(accent, Theme.P(1.5f))) { g.DrawLines(under, part); g.DrawLines(over, part); }
                int d = Theme.P(6);
                Theme.Fill(g, rim, lead[0].X - d / 2f - edge, lead[0].Y - d / 2f - edge, d + 2 * edge, d + 2 * edge);
                Theme.Fill(g, accent, lead[0].X - d / 2f, lead[0].Y - d / 2f, d, d);
            }
            if (open > 0 && !tag.IsEmpty) PaintTag(g, open);
        }

        void PaintTag(Graphics g, double open)
        {
            Region keep = g.Clip;
            int w = (int)Math.Round(tag.Width * open);
            g.SetClip(new Rectangle(tag.Right <= frame.Left ? tag.Right - w : tag.X, tag.Y, w, tag.Height), CombineMode.Intersect);
            Theme.Fill(g, Theme.T.Surface, tag.X, tag.Y, tag.Width, tag.Height);
            Theme.Outline(g, Theme.T.Accent, tag, Theme.Px);
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            AnswerLayout.Print(g, label, TagFont, Theme.T.Fg, tag.X + Theme.P(12), tag.Y + (tag.Height - TagFont.GetHeight(g)) / 2f, (t - 0.68) / 0.3);
            using (SolidBrush b = new SolidBrush(Theme.T.Accent))
                g.DrawString(sure, Theme.Label, b, tag.Right - Theme.P(12) - AnswerLayout.Measure(sure, Theme.Label), tag.Y + (tag.Height - Theme.Label.GetHeight(g)) / 2f, AnswerLayout.Format);
            g.Clip = keep;
            keep.Dispose();
        }

        /* The scope that tightens around the target and disappears once it has locked. */
        void Ring(Graphics g, double alpha, double locked)
        {
            float cx = frame.X + frame.Width / 2f, cy = frame.Y + frame.Height / 2f;
            float r = (float)Math.Sqrt(frame.Width * frame.Width + frame.Height * frame.Height) / 2 + Theme.P(8) + (float)(1 - locked) * Theme.P(30);
            if (alpha <= 0.02 || r > Math.Min(frame.Width, frame.Height) / 2f + Theme.P(60)) return;
            using (Pen under = new Pen(Theme.A(Theme.T.Canvas, alpha * 0.6), Theme.P(4)))
            using (Pen over = new Pen(Theme.A(Theme.T.Accent, alpha), Theme.P(1.25f)))
                foreach (Pen p in new Pen[] { under, over })
                {
                    if (Theme.T.Key == "elite") { g.DrawArc(p, cx - r, cy - r, 2 * r, 2 * r, -44, 88); g.DrawArc(p, cx - r, cy - r, 2 * r, 2 * r, 136, 88); }
                    else for (int q = 0; q < 4; q++) g.DrawArc(p, cx - r, cy - r, 2 * r, 2 * r, q * 90 + 16 + (float)(1 - locked) * 60, 58);
                }
        }

        static PointF[] Cut(PointF[] p, double u)
        {
            double all = 0;
            for (int i = 1; i < p.Length; i++) all += Dist(p[i - 1], p[i]);
            double left = all * u;
            List<PointF> r = new List<PointF> { p[0] };
            for (int i = 1; i < p.Length; i++)
            {
                double d = Dist(p[i - 1], p[i]);
                if (d < 0.01) continue;
                float k = (float)Math.Min(1, left / d);
                r.Add(new PointF(p[i - 1].X + (p[i].X - p[i - 1].X) * k, p[i - 1].Y + (p[i].Y - p[i - 1].Y) * k));
                left -= d;
                if (left <= 0) break;
            }
            if (r.Count == 1) r.Add(p[0]);
            return r.ToArray();
        }

        static double Dist(PointF a, PointF b) { return Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)); }
    }
}
