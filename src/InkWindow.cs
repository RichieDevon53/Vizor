using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace Inky
{
    /* The answer: brush strokes laid in the bottom-right corner, written on in ink.
       Each text line gets its own stroke; the text of a line can never outrun its stroke.
       Never takes focus, and never slower than the stream: the pen speeds up with backlog. */
    public class InkWindow : LayeredForm
    {
        class Act { public string Label; public Action Run; public RectangleF Hit; public double Hover; }

        const double StrokeMs = 420, StaggerMs = 46;

        InkLayout layout = new InkLayout();
        string source = "", status = "", meta = "";
        bool active, streaming, waiting, closing, dirty;
        double revealed, statusT, opacity = 1, lastMs, baseShift, scroll, scrollTo;
        double footStart = -1;
        float penX = -1, penY;
        bool follow = true;
        readonly List<double> rowStart = new List<double>();
        List<Act> acts = new List<Act>();
        Rectangle area;
        int maxH;
        Tween fade;
        readonly Action loop;

        int frames; double drawMsSum, drawMsMax;
        public string FrameStats { get { return "frames=" + frames + " avg=" + (drawMsSum / Math.Max(1, frames)).ToString("0.0") + "ms max=" + drawMsMax.ToString("0.0") + "ms"; } } // dev: --demo ink

        public double CurrentOpacity { get { return active ? opacity : 0; } }
        public bool Active { get { return active && !closing; } }
        public string PlainText { get { return Markdown.Plain(source, false); } }

        public InkWindow() { loop = Tick; Text = "Inky"; linger.Interval = 100; linger.Tick += delegate { LingerTick(); }; }

        static int RowH { get { return InkLayout.RowH; } }
        static int FootH { get { return Theme.P(34); } }
        static int PadBottom { get { return Theme.P(16); } }

        public static bool OnLeft;
        static int AreaX(Rectangle wa) { return OnLeft ? wa.Left + Theme.P(4) : wa.Right - BrushStroke.Width - Theme.P(14); }

        public static Point Landing(Rectangle wa)
        {
            return new Point(AreaX(wa) + BrushStroke.TextX + Theme.P(6), wa.Bottom - PadBottom - Theme.P(10) - FootH - RowH / 2);
        }

        /* Draws every stroke variant once while idle, so the first answer does not stutter. */
        public static void Warm()
        {
            using (Bitmap b = new Bitmap(BrushStroke.Width, Theme.P(80)))
            using (Graphics g = Graphics.FromImage(b))
            {
                int[] heights = { RowH, RowH + Theme.P(9), FootH };
                foreach (int h in heights)
                    for (int i = 0; i < 6; i++)
                    {
                        BrushStroke s = BrushStroke.Get(i, h + BrushStroke.Bleed * 2);
                        s.DrawShadow(g, 0, 1, 1);
                        s.Draw(g, 0, 1, 1);
                    }
            }
            InkLayout.Build("**a** *b* `c`\n## d", false, BrushStroke.TextW);
        }

        /* --------------------------- lifecycle --------------------------- */

        public void Begin(Rectangle wa, string statusText)
        {
            Motion.Stop(fade); fade = null;
            lingerMs = 0; leaving = false; linger.Stop();
            source = ""; status = statusText; meta = "";
            layout = new InkLayout();
            rowStart.Clear();
            revealed = 0; statusT = 0; scroll = scrollTo = 0; baseShift = 0; footStart = -1; penX = -1;
            streaming = true; waiting = true; closing = false; follow = true; active = true; opacity = 1;
            acts = new List<Act>();
            maxH = Math.Min(Theme.P(660), (int)(wa.Height * 0.7));
            area = new Rectangle(AreaX(wa), wa.Bottom - maxH - Theme.P(10), BrushStroke.Width, maxH);
            Bounds = area;
            lastMs = Motion.NowMs;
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

        public void Finish(string text, string metaText)
        {
            source = text; streaming = false; meta = metaText; dirty = true;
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

        /* What the answer covers now, or could still cover while it is being written. */
        public Rectangle Reach
        {
            get
            {
                int h = streaming ? area.Height : Math.Min(area.Height, ContentHeight() + PadBottom + FootH + BrushStroke.Bleed);
                return new Rectangle(area.X, area.Bottom - h, area.Width, h);
            }
        }

        public Rectangle ReachOnOtherSide(Rectangle wa)
        {
            Rectangle r = Reach;
            bool left = area.X < wa.X + wa.Width / 2 - area.Width / 2;
            r.X = left ? wa.Right - BrushStroke.Width - Theme.P(14) : wa.Left + Theme.P(4);
            return r;
        }

        /* Steps to the other corner when the answer would hide what it is about. */
        public void MoveTo(int x)
        {
            Motion.Run(area.X, x, 260, Motion.OutCubic, delegate(double v) { area.X = (int)Math.Round(v); if (active) Render(); }, null);
        }

        /* --------------------------- time --------------------------- */

        double Progress(double start, double now)
        {
            if (start < 0) return 0;
            if (Motion.Reduced) return 1;
            double t = (now - start) * Motion.Pace / StrokeMs;
            return t <= 0 ? 0 : t >= 1 ? 1 : Motion.OutCubic(t);
        }

        void Tick()
        {
            if (!active) return;
            double now = Motion.NowMs, dt = Math.Min(100, now - lastMs);
            lastMs = now;
            bool reduced = Motion.Reduced;
            if (dirty)
            {
                dirty = false;
                layout = InkLayout.Build(source, streaming, BrushStroke.TextW);
                if (layout.Lines.Count > 0) waiting = false;
                if (revealed > layout.Total) revealed = layout.Total;
            }
            if (!waiting || !streaming) statusT = Math.Max(0, statusT - dt / 120);
            else statusT = Math.Min(1, statusT + dt / 260);

            // Pen speed: a calm floor, then proportional to how far behind the stream we are.
            double backlog = layout.Total - revealed;
            double rate = Math.Max(streaming ? 75 : 260, backlog * (streaming ? 6 : 9)) * Motion.Pace;
            revealed = reduced ? layout.Total : Math.Min(layout.Total, revealed + rate * dt / 1000);

            int wanted = waiting ? 1 : 0;
            for (int i = 0; i < layout.Lines.Count; i++) if (layout.Lines[i].Start <= revealed + 14) wanted = i + 1;
            while (rowStart.Count < wanted)
            {
                double prev = rowStart.Count > 0 ? rowStart[rowStart.Count - 1] : now - StaggerMs;
                // Long answers arriving at once are laid faster, so the last row is never far off.
                double step = wanted - rowStart.Count > 8 ? StaggerMs / 3 : StaggerMs;
                rowStart.Add(Math.Max(now, prev + step));
            }
            if (rowStart.Count > Math.Max(1, layout.Lines.Count)) rowStart.RemoveRange(Math.Max(1, layout.Lines.Count), rowStart.Count - Math.Max(1, layout.Lines.Count));
            if (footStart < 0) footStart = now + 130;

            // New rows push the writing upward; glide instead of jumping a line at a time.
            double target = ContentHeight();
            double k = reduced ? 1 : 1 - Math.Exp(-dt / 70);
            baseShift += (target - baseShift) * k;
            if (Math.Abs(target - baseShift) < 0.4) baseShift = target;
            double maxScroll = MaxScroll();
            if (follow) scrollTo = 0;
            scrollTo = Math.Max(0, Math.Min(maxScroll, scrollTo));
            scroll += (scrollTo - scroll) * (reduced ? 1 : 1 - Math.Exp(-dt / 55));
            if (Math.Abs(scroll - scrollTo) < 0.4) scroll = scrollTo;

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

            bool settled = !streaming && revealed >= layout.Total && statusT <= 0 && baseShift == target && scroll == scrollTo && !hovering
                && Progress(footStart, now) >= 1 && (rowStart.Count == 0 || Progress(rowStart[rowStart.Count - 1], now) >= 1);
            if (settled) { Motion.RemoveLoop(loop); Motion.Fast = false; StartLinger(); }
        }

        int ContentHeight()
        {
            int h = 0;
            for (int i = 0; i < rowStart.Count; i++) h += i < layout.Lines.Count ? layout.Lines[i].H : RowH;
            return Math.Max(RowH, h);
        }

        int TopLimit { get { return Theme.P(18); } }
        double MaxScroll() { return Math.Max(0, ContentHeight() - (area.Height - PadBottom - FootH - TopLimit)); }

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

        bool Hovered()
        {
            return Reach.Contains(Cursor.Position);
        }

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
            if (leaving || now < leaveAt) return;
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
            int footY = area.Height - PadBottom - FootH;
            int top0 = footY - (int)Math.Round(baseShift) + (int)Math.Round(scroll);
            int bleed = BrushStroke.Bleed;
            int n = Math.Max(rowStart.Count, 0);
            int[] ys = new int[n], hs = new int[n];
            float[] alphas = new float[n];
            double[] prog = new double[n];
            int y = top0;
            for (int i = 0; i < n; i++)
            {
                ys[i] = y;
                hs[i] = i < layout.Lines.Count ? layout.Lines[i].H : RowH;
                y += hs[i];
                // Whole rows fade as they pass the top; rows scrolled below the footer are hidden by it.
                float a = 1f - Math.Max(0f, Math.Min(1f, (TopLimit - ys[i]) / (float)Theme.P(18)));
                if (ys[i] >= footY) a = 0;
                alphas[i] = a;
                prog[i] = Progress(rowStart[i], now);
            }
            double footP = Progress(footStart, now);
            BrushStroke foot = BrushStroke.Get(4, FootH + bleed * 2);

            for (int i = 0; i < n; i++) BrushStroke.Get(i, hs[i] + bleed * 2).DrawShadow(g, ys[i] - bleed, prog[i], alphas[i]);
            foot.DrawShadow(g, footY - bleed, footP, 1);
            for (int i = 0; i < n; i++) BrushStroke.Get(i, hs[i] + bleed * 2).Draw(g, ys[i] - bleed, prog[i], alphas[i]);

            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            penX = -1;
            for (int i = 0; i < n && i < layout.Lines.Count; i++)
                if (alphas[i] > 0) PaintLine(g, layout.Lines[i], ys[i], BrushStroke.Front(prog[i]), alphas[i]);

            if (statusT > 0 && n > 0) PaintStatus(g, ys[0], BrushStroke.Front(prog[0]), now);
            else if (streaming && penX >= 0) Drop(g, penX + Theme.P(7), penY, now, 0.8f);

            // The footer sits above scrolled text, so it is painted last.
            foot.Draw(g, footY - bleed, footP, 1);
            PaintFooter(g, footY, BrushStroke.Front(footP));
            PaintScrollMark(g, footY);
        }

        void PaintLine(Graphics g, InkLine line, int y, float front, float alpha)
        {
            int x0 = BrushStroke.TextX, ty = y + line.Gap;
            if (line.Code)
            {
                float w = Math.Min(BrushStroke.TextW, front - x0);
                if (w > 0) using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(255 * alpha), Theme.PaperTint))) g.FillRectangle(b, x0, ty, w, line.H - line.Gap);
            }
            if (line.Rule)
            {
                float w = Math.Min(BrushStroke.TextW, front - x0) * (float)Math.Max(0, Math.Min(1, revealed - line.Start));
                if (w > 0) using (Pen p = new Pen(Color.FromArgb((int)(90 * alpha), Theme.Bg), Theme.P(1))) g.DrawLine(p, x0, ty + RowH / 2, x0 + w, ty + RowH / 2);
                return;
            }
            foreach (InkWord w in line.Words)
            {
                double f = (revealed - w.Start) / Math.Max(1, w.Text.Length);
                if (f <= 0) break;
                float wx = x0 + w.X;
                if (wx >= front) break;
                float visible = Math.Min((float)Math.Min(1, f) * w.W, front - wx);
                Font font = w.Font;
                float h = font.GetHeight(g), fy = ty + (RowH - h) / 2f;
                if (w.Code && !line.Code)
                {
                    using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(255 * alpha), Theme.PaperTint)))
                        g.FillRectangle(b, wx - Theme.P(2), ty + Theme.P(3), visible + Theme.P(4), RowH - Theme.P(6));
                }
                using (SolidBrush ink = new SolidBrush(Color.FromArgb((int)(255 * alpha), w.Soft ? Theme.InkSoft : Theme.Bg)))
                {
                    if (visible >= w.W - 0.01f) g.DrawString(w.Text, font, ink, wx, fy, InkLayout.Format);
                    else
                    {
                        Region keep = g.Clip;
                        g.SetClip(new RectangleF(wx - Theme.P(2), ty, visible + Theme.P(2), RowH), CombineMode.Intersect);
                        g.DrawString(w.Text, font, ink, wx, fy, InkLayout.Format);
                        g.Clip = keep;
                        keep.Dispose();
                    }
                }
                penX = wx + visible; penY = ty + RowH * 0.52f;
            }
        }

        void PaintStatus(Graphics g, int y, float front, double now)
        {
            int x = BrushStroke.TextX;
            if (front < x + Theme.P(16)) return;
            Drop(g, x + Theme.P(6), y + RowH * 0.5f, now, 1.15f * (float)statusT);
            using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(255 * statusT), Theme.InkSoft)))
            {
                Font f = InkLayout.FontFor(InkStyle.Normal);
                Region keep = g.Clip;
                g.SetClip(new RectangleF(0, y, Math.Min(front, area.Width), RowH), CombineMode.Intersect);
                g.DrawString(status, f, b, x + Theme.P(20), y + (RowH - f.GetHeight(g)) / 2f, InkLayout.Format);
                g.Clip = keep;
                keep.Dispose();
            }
        }

        /* The nib: a wet drop that swells and settles while the model is working. */
        void Drop(Graphics g, float cx, float cy, double now, float scale)
        {
            float beat = Motion.Reduced ? 1f : (float)(0.86 + 0.14 * Math.Cos(now / 1100.0 * Math.PI * 2));
            float r = Theme.P(5) * scale * beat;
            if (r < 0.5f) return;
            using (GraphicsPath p = Theme.DropPath(new RectangleF(cx - r, cy - r * 1.35f, r * 2, r * 2.5f)))
            using (SolidBrush b = new SolidBrush(Theme.Bg)) g.FillPath(b, p);
        }

        void PaintFooter(Graphics g, int y, float front)
        {
            Region keep = g.Clip;
            g.SetClip(new RectangleF(0, y, Math.Min(front, area.Width), FootH), CombineMode.Intersect);
            Font f = Theme.FootFont;
            float h = f.GetHeight(g), fy = y + (FootH - h) / 2f, x = BrushStroke.TextX;
            foreach (Act a in acts)
            {
                float w = g.MeasureString(a.Label, f, PointF.Empty, InkLayout.Format).Width;
                a.Hit = new RectangleF(x - Theme.P(8), y, w + Theme.P(16), FootH);
                using (SolidBrush b = new SolidBrush(Theme.Mix(Theme.InkSoft, Theme.Bg, a.Hover))) g.DrawString(a.Label, f, b, x, fy, InkLayout.Format);
                if (a.Hover > 0.01) using (Pen p = new Pen(Theme.Bg, Theme.P(1.5f))) g.DrawLine(p, x, fy + h + Theme.P(1), x + w * (float)a.Hover, fy + h + Theme.P(1));
                x += w + Theme.P(20);
            }
            if (meta.Length > 0)
            {
                float mw = g.MeasureString(meta, f, PointF.Empty, InkLayout.Format).Width, mx = BrushStroke.TextX + BrushStroke.TextW - mw;
                if (mx > x) using (SolidBrush b = new SolidBrush(Theme.InkSoft)) g.DrawString(meta, f, b, mx, fy, InkLayout.Format);
            }
            g.Clip = keep;
            keep.Dispose();
        }

        void PaintScrollMark(Graphics g, int footY)
        {
            double max = MaxScroll();
            if (max <= 0) return;
            float view = footY - TopLimit, len = Math.Max(Theme.P(28), view * view / (view + (float)max));
            float y = TopLimit + (view - len) * (float)(1 - scroll / max);
            using (Pen p = new Pen(Color.FromArgb(120, Theme.Bg), Theme.P(2)))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                float x = BrushStroke.TextX + BrushStroke.TextW + Theme.P(4);
                g.DrawLine(p, x, y, x, y + len);
            }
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
