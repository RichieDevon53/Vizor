using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace Vizor
{
    /* The answer: a small status card in the corner that grows into a panel as text arrives.
       Never takes focus, and never slower than the stream: printing speeds up with backlog. */
    public class AnswerWindow : LayeredForm
    {
        class Act { public string Label; public Action Run; public RectangleF Hit; public double Hover; }

        AnswerLayout layout = new AnswerLayout();
        string source = "", status = "", meta = "";
        bool active, streaming, waiting, closing, dirty, failed;
        double revealed, opacity = 1, lastMs, bornMs, doneMs, scroll, scrollTo, surge;
        double panelW, panelH, bodyH; // eased sizes
        bool follow = true;
        List<Act> acts = new List<Act>();
        Rectangle area;               // the largest the panel may get; the window itself never resizes
        Tween fade;
        readonly Action loop;

        int frames; double drawMsSum, drawMsMax;
        public string FrameStats { get { return "frames=" + frames + " avg=" + (drawMsSum / Math.Max(1, frames)).ToString("0.0") + "ms max=" + drawMsMax.ToString("0.0") + "ms"; } } // dev: --demo answer

        public double CurrentOpacity { get { return active ? opacity : 0; } }
        public bool Active { get { return active && !closing; } }
        public string PlainText { get { return Markdown.Plain(source, false); } }

        public AnswerWindow() { loop = Tick; Text = "Vizor"; linger.Interval = 100; linger.Tick += delegate { LingerTick(); }; }

        static int RowH { get { return AnswerLayout.RowH; } }
        static int HeadH { get { return Theme.P(30); } }
        static int FootH { get { return Theme.P(34); } }
        static int Pad { get { return Theme.P(18); } }
        static int PadY { get { return Theme.P(13); } }
        static int Inset { get { return Theme.P(16); } }
        static int FullW { get { return Theme.P(520); } }
        static int TextW { get { return FullW - 2 * Pad; } }
        static Size Card { get { return new Size(Theme.P(300), HeadH + Theme.P(44)); } }

        public static bool OnLeft;
        public static Func<Rectangle> Widget = delegate { return Rectangle.Empty; };

        /* An answer opens next to the widget, never on top of it. */
        public static Rectangle Beside(Rectangle wa)
        {
            Rectangle w = Widget(), usual = new Rectangle(AreaX(wa), wa.Bottom - Theme.P(660), FullW, Theme.P(660));
            if (!w.IntersectsWith(usual)) return wa;
            Rectangle free = OnLeft ? Rectangle.FromLTRB(w.Right, wa.Top, wa.Right, wa.Bottom) : Rectangle.FromLTRB(wa.Left, wa.Top, w.Left, wa.Bottom);
            return free.Width < FullW + 2 * Inset ? wa : free;
        }
        static int AreaX(Rectangle wa) { return OnLeft ? wa.Left + Inset : wa.Right - FullW - Inset; }

        /* Where the status card appears; the palette shrinks into this. */
        public static Rectangle Landing(Rectangle wa)
        {
            wa = Beside(wa);
            return new Rectangle(OnLeft ? wa.Left + Inset : wa.Right - Inset - Card.Width, wa.Bottom - Inset - Card.Height, Card.Width, Card.Height);
        }

        /* Touches the fonts once while idle, so the first answer does not stutter. */
        public static void Warm()
        {
            using (Bitmap b = new Bitmap(64, 32))
            using (Graphics g = Graphics.FromImage(b))
                foreach (TextLine l in AnswerLayout.Build("**a** *b* `c`\n## d", false, TextW).Lines)
                    foreach (TextWord w in l.Words) g.DrawString(w.Text, w.Font, Brushes.Black, 0, 0, AnswerLayout.Format);
        }

        /* --------------------------- lifecycle --------------------------- */

        public void Begin(Rectangle wa, string statusText)
        {
            wa = Beside(wa);
            Motion.Stop(fade); fade = null;
            lingerMs = 0; leaving = false; linger.Stop();
            source = ""; status = statusText; meta = "";
            layout = new AnswerLayout();
            revealed = 0; scroll = scrollTo = 0; bodyH = 0; surge = 0.95;
            panelW = Card.Width; panelH = Card.Height;
            streaming = true; waiting = true; closing = false; failed = false; follow = true; active = true; opacity = 1;
            acts = new List<Act>();
            onLeft = OnLeft;
            int maxH = Math.Min(Theme.P(660), (int)(wa.Height * 0.7));
            area = new Rectangle(AreaX(wa), wa.Bottom - maxH - Inset, FullW, maxH);
            Bounds = area;
            lastMs = bornMs = Motion.NowMs; doneMs = -1;
            frames = 0; drawMsSum = drawMsMax = 0;
            if (!Visible) Show();
            TopMost = true;
            Wake();
        }

        public void SetStatus(string text) { status = text; Wake(); }

        public void SetText(string text)
        {
            if (!active || text == source) return;
            source = text;
            dirty = true;
            Wake();
        }

        public void Finish(string text, string metaText) { Finish(text, metaText, false); }

        public void Finish(string text, string metaText, bool error)
        {
            source = text; streaming = false; meta = metaText; failed = error; dirty = true; surge = 0.95; doneMs = Motion.NowMs;
            Wake();
        }

        public void SetActions(params object[] labelThenAction)
        {
            List<Act> list = new List<Act>();
            for (int i = 0; i + 1 < labelThenAction.Length; i += 2)
                list.Add(new Act { Label = (string)labelThenAction[i], Run = (Action)labelThenAction[i + 1] });
            acts = list;
            Wake();
        }

        public void Relabel(int index, string label) { if (index < acts.Count) { acts[index].Label = label; Wake(); } }

        public void Dismiss(bool instant)
        {
            if (!active || (closing && !instant)) return;
            closing = true;
            linger.Stop(); leaving = false;
            Motion.Stop(fade);
            if (instant || Motion.Reduced) { Gone(); return; }
            fade = Motion.Run(opacity, 0, 150, Motion.InQuad, delegate(double v) { opacity = v; Render(); }, Gone);
        }

        void Gone()
        {
            fade = null; active = false; closing = false; leaving = false; linger.Stop();
            Motion.RemoveLoop(loop); Motion.Fast = false;
            Hide();
        }

        void Wake()
        {
            if (!active) return;
            Motion.Fast = true;
            Motion.AddLoop(loop);
        }

        /* --------------------------- geometry --------------------------- */

        Rectangle Panel(int w, int h) { return new Rectangle(onLeft ? 0 : area.Width - w, area.Height - h, w, h); }
        bool onLeft;

        int ContentHeight()
        {
            int h = 0;
            foreach (TextLine l in layout.Lines) if (l.Start <= revealed + 14) h += l.H;
            return Math.Max(RowH, h);
        }

        int Room { get { return area.Height - HeadH - FootH - 2 * PadY; } }
        double MaxScroll() { return Math.Max(0, ContentHeight() - Room); }

        /* What the answer covers now, or could still cover while it is being written. */
        public Rectangle Reach
        {
            get
            {
                if (streaming) return area;
                Rectangle p = Panel(FullW, Math.Min(area.Height, HeadH + FootH + 2 * PadY + ContentHeight()));
                p.Offset(area.Location);
                return p;
            }
        }

        public Rectangle ReachOnOtherSide(Rectangle wa)
        {
            Rectangle r = Reach;
            r.X = onLeft ? wa.Right - FullW - Inset : wa.Left + Inset;
            return r;
        }

        /* Steps to the other corner when the answer would hide what it is about. */
        public void MoveTo(int x)
        {
            onLeft = !onLeft;
            Motion.Run(area.X, x, 260, Motion.OutCubic, delegate(double v) { area.X = (int)Math.Round(v); if (active) Render(); }, null);
        }

        /* --------------------------- time --------------------------- */

        static double Ease(double from, double to, double rate, double dt)
        {
            double v = Motion.Reduced ? to : from + (to - from) * (1 - Math.Exp(-rate * Motion.Pace * dt / 1000));
            return Math.Abs(to - v) < 0.4 ? to : v;
        }

        void Tick()
        {
            if (!active) return;
            double now = Motion.NowMs, dt = Math.Min(100, now - lastMs);
            lastMs = now;
            if (dirty)
            {
                dirty = false;
                layout = AnswerLayout.Build(source, streaming, TextW);
                if (layout.Lines.Count > 0) waiting = false;
                if (revealed > layout.Total) revealed = layout.Total;
            }

            // Print speed: a calm floor, then proportional to how far behind the stream we are.
            double backlog = layout.Total - revealed;
            double rate = Math.Max(streaming ? 75 : 260, backlog * (streaming ? 6 : 9)) * Motion.Pace;
            revealed = Motion.Reduced ? layout.Total : Math.Min(layout.Total, revealed + rate * dt / 1000);

            // The card opens into the panel; new lines glide it upward instead of jumping.
            double wantBody = ContentHeight(), wantW = waiting ? Card.Width : FullW;
            bodyH = waiting ? 0 : Ease(bodyH, wantBody, 14, dt);
            double wantH = waiting ? Card.Height : Math.Min(area.Height, HeadH + FootH + 2 * PadY + wantBody);
            panelW = Ease(panelW, wantW, 15, dt);
            panelH = Ease(panelH, wantH, 14, dt);
            surge = Motion.Reduced || surge < 0.01 ? 0 : surge * Math.Exp(-4 * dt / 1000);

            double maxScroll = MaxScroll();
            if (follow) scrollTo = 0;
            scrollTo = Math.Max(0, Math.Min(maxScroll, scrollTo));
            scroll = Ease(scroll, scrollTo, 18, dt);

            Point mouse = PointToClient(Cursor.Position);
            bool hovering = false, over = false;
            foreach (Act a in acts)
            {
                bool h = a.Hit.Contains(mouse);
                over |= h;
                double to = h ? 1 : 0;
                a.Hover += (to - a.Hover) * (1 - Math.Exp(-dt / 45));
                if (Math.Abs(to - a.Hover) < 0.01) a.Hover = to; else hovering = true;
            }
            Cursor = over ? Cursors.Hand : Cursors.Default;

            Render();

            bool settled = !streaming && revealed >= layout.Total && now - doneMs > 300 && surge <= 0 && bodyH == wantBody && panelW == wantW && panelH == wantH && scroll == scrollTo && !hovering;
            if (settled) { Motion.RemoveLoop(loop); Motion.Fast = false; StartLinger(); }
        }

        /* --------------------------- leaving --------------------------- */

        const double LeaveMs = 3200, GraceMs = 5000;
        readonly System.Windows.Forms.Timer linger = new System.Windows.Forms.Timer();
        double lingerMs, leaveAt;
        bool leaving;
        public Func<bool> Hold; // e.g. while a follow-up is being typed

        /* seconds: 0 stays until closed, -1 gives time to read according to length. */
        public void LeaveAfter(int seconds)
        {
            lingerMs = seconds > 0 ? seconds * 1000.0 : seconds == 0 ? 0 : ReadingMs(PlainText);
            Wake();
        }

        public static double ReadingMs(string text)
        {
            int words = text.Split(new char[] { ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries).Length;
            return Math.Min(180000, 8000 + words * 330); // about 180 words a minute, plus time to notice it
        }

        void StartLinger()
        {
            if (lingerMs <= 0 || linger.Enabled || closing) return;
            leaveAt = Motion.NowMs + lingerMs;
            linger.Start();
        }

        bool Hovered() { return Reach.Contains(Cursor.Position); }

        /* The clock runs only while nobody is looking after it. Hovering brings a fading
           answer straight back and always leaves a few seconds once the mouse moves off. */
        void LingerTick()
        {
            if (!active || closing) { linger.Stop(); return; }
            double now = Motion.NowMs;
            if (Hovered() || (Hold != null && Hold()))
            {
                leaveAt = Math.Max(leaveAt, now + GraceMs);
                if (leaving)
                {
                    leaving = false;
                    Motion.Stop(fade);
                    fade = Motion.Run(opacity, 1, 160, Motion.OutCubic, delegate(double v) { opacity = v; Render(); }, delegate { fade = null; });
                }
                return;
            }
            if (leaving) return;
            if (now < leaveAt) { Render(); return; } // the time left is shown on the top edge
            leaving = true;
            if (Motion.Reduced) { Gone(); return; }
            fade = Motion.Run(opacity, 0, LeaveMs, Motion.InQuad, delegate(double v) { opacity = v; Render(); }, Gone);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) linger.Dispose();
            base.Dispose(disposing);
        }

        /* --------------------------- drawing --------------------------- */

        void Render()
        {
            Stopwatch sw = Stopwatch.StartNew();
            Present(area, opacity, PaintFrame);
            double ms = sw.Elapsed.TotalMilliseconds;
            frames++; drawMsSum += ms; if (ms > drawMsMax) drawMsMax = ms;
        }

        void PaintFrame(Graphics g)
        {
            double now = Motion.NowMs;
            Skin s = Theme.T;
            Color hot = failed ? s.Tension : s.Accent;
            Rectangle p = Panel((int)Math.Round(panelW), (int)Math.Round(panelH));
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            using (GraphicsPath path = Theme.RoundRect(p, Theme.P(4))) using (SolidBrush b = new SolidBrush(s.Surface)) g.FillPath(b, path);

            Region all = g.Clip;
            using (GraphicsPath path = Theme.RoundRect(p, Theme.P(4))) g.SetClip(path, CombineMode.Intersect);
            PaintHead(g, new Rectangle(p.X, p.Y, p.Width, HeadH), hot, now);
            if (waiting) PaintStatus(g, p, now);
            else
            {
                Rectangle foot = new Rectangle(p.X, p.Bottom - FootH, p.Width, FootH), body = Rectangle.FromLTRB(p.X, p.Y + HeadH, p.Right, foot.Y);
                Region keep = g.Clip;
                g.SetClip(body, CombineMode.Intersect);
                int y = foot.Y - PadY - (int)Math.Round(bodyH) + (int)Math.Round(scroll);
                foreach (TextLine l in layout.Lines)
                {
                    if (l.Start > revealed + 14) break;
                    if (y + l.H > body.Y && y < body.Bottom) PaintLine(g, l, p.X + Pad, y);
                    y += l.H;
                }
                PaintScrollMark(g, body);
                g.Clip = keep;
                keep.Dispose();
                PaintFoot(g, foot);
            }
            g.Clip = all;
            all.Dispose();

            using (GraphicsPath path = Theme.RoundRect(new RectangleF(p.X + 0.5f, p.Y + 0.5f, p.Width - 1, p.Height - 1), Theme.P(4))) using (Pen edge = new Pen(Theme.Mix(s.Strong, hot, surge))) g.DrawPath(edge, path);
            // Top edge: flashes on arrival, then runs down until the answer leaves by itself.
            double left = linger.Enabled && lingerMs > 0 ? Math.Max(0, Math.Min(1, (leaveAt - now) / lingerMs)) : 0;
            Theme.Fill(g, Theme.A(hot, 0.75), p.X, p.Y, (float)(p.Width * left), Theme.P(2));
            Theme.Fill(g, Theme.A(hot, surge), p.X, p.Y, p.Width, Theme.P(2));
            Theme.Brackets(g, Theme.A(hot, 0.85), p, Theme.P(10), Theme.Px);
        }

        void PaintHead(Graphics g, Rectangle r, Color hot, double now)
        {
            Skin s = Theme.T;
            Theme.Fill(g, s.Muted, r.X, r.Y, r.Width, r.Height);
            Theme.Fill(g, s.Border, r.X, r.Bottom - Theme.Px, r.Width, Theme.Px);
            float ty = r.Y + (r.Height - Theme.Label.GetHeight(g)) / 2f + Theme.Px;
            Theme.Fill(g, hot, r.X + Theme.P(14), r.Y + (r.Height - Theme.P(6)) / 2 + Theme.Px, Theme.P(6), Theme.P(6));
            Theme.Track(g, "Vizor", Theme.LabelBold, s.Fg, r.X + Theme.P(28), ty);
            string info = streaming ? ((now - bornMs) / 1000).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "s" : meta;
            using (SolidBrush b = new SolidBrush(s.Fg3)) g.DrawString(info, Theme.Label, b, r.Right - Theme.P(14) - AnswerLayout.Measure(info, Theme.Label), ty, AnswerLayout.Format);
        }

        void PaintStatus(Graphics g, Rectangle p, double now)
        {
            float mid = p.Y + HeadH + (p.Height - HeadH) / 2f, size = Theme.P(15);
            Theme.Glyph(g, false, p.X + Theme.P(13), mid - size / 2, size, now);
            Font f = AnswerLayout.FontFor(RunStyle.Normal);
            AnswerLayout.Print(g, status, f, Theme.T.Fg, p.X + Theme.P(38), mid - f.GetHeight(g) / 2, Motion.Reduced ? 1 : (now - bornMs) / 220);
        }

        void PaintLine(Graphics g, TextLine line, int x0, int y)
        {
            Skin s = Theme.T;
            int ty = y + line.Gap;
            if (line.Code)
            {
                Theme.Fill(g, s.Canvas, x0, ty, TextW, line.H - line.Gap);
                Theme.Fill(g, s.Strong, x0, ty, Theme.P(2), line.H - line.Gap);
            }
            if (line.Rule) { Theme.Fill(g, s.Strong, x0, ty + RowH / 2, TextW * (float)Math.Max(0, Math.Min(1, revealed - line.Start)), Theme.Px); return; }
            foreach (TextWord w in line.Words)
            {
                int shown = (int)Math.Ceiling(revealed - w.Start);
                if (shown <= 0) break;
                int hot = revealed >= layout.Total ? 0 : Math.Max(0, Math.Min(2, 2 - (shown - w.Text.Length)));
                float wx = x0 + w.X, fy = ty + (RowH - w.Font.GetHeight(g)) / 2f;
                if (w.Code && !line.Code) Theme.Fill(g, s.Border, wx - Theme.P(2), ty + Theme.P(3), Math.Min(1f, shown / (float)w.Text.Length) * w.W + Theme.P(4), RowH - Theme.P(6));
                AnswerLayout.PrintTo(g, w.Text, w.Font, w.Mark ? s.Accent : w.Soft ? s.Fg3 : s.Fg, wx, fy, w.Emoji ? w.Text.Length : shown, w.Emoji ? 0 : shown < w.Text.Length ? 2 : hot);
            }
        }

        void PaintFoot(Graphics g, Rectangle r)
        {
            Skin s = Theme.T;
            Theme.Fill(g, s.Muted, r.X, r.Y, r.Width, r.Height);
            Theme.Fill(g, s.Border, r.X, r.Y, r.Width, Theme.Px);
            Font f = Theme.FootFont;
            float h = f.GetHeight(g), y = r.Y + (r.Height - h) / 2f, x = r.X + Pad;
            foreach (Act a in acts)
            {
                float w = AnswerLayout.Measure(a.Label, f);
                a.Hit = new RectangleF(x - Theme.P(9), r.Y, w + Theme.P(18), r.Height);
                using (SolidBrush b = new SolidBrush(Theme.Mix(s.Fg2, s.Accent, a.Hover))) g.DrawString(a.Label, f, b, x, y, AnswerLayout.Format);
                Theme.Fill(g, s.Accent, x, r.Y, w * (float)a.Hover, Theme.P(2));
                x += w + Theme.P(22);
            }
        }

        void PaintScrollMark(Graphics g, Rectangle body)
        {
            double max = MaxScroll();
            if (max <= 0) return;
            float view = body.Height - Theme.P(8), len = Math.Max(Theme.P(28), view * view / (view + (float)max));
            Theme.Fill(g, Theme.T.Strong, body.Right - Theme.P(7), body.Y + Theme.P(4) + (view - len) * (float)(1 - scroll / max), Theme.P(2), len);
        }

        /* --------------------------- mouse --------------------------- */

        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Wake(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Wake(); }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            scrollTo = Math.Max(0, Math.Min(MaxScroll(), scrollTo + e.Delta / 120.0 * RowH * 3));
            follow = scrollTo <= 0;
            Wake();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left || closing) return;
            foreach (Act a in acts) if (a.Hit.Contains(e.Location)) { a.Run(); return; }
        }
    }
}
