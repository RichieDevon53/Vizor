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
        class Act { public string Label; public Action Run; public string Key; public RectangleF Hit; public double Hover; }
        class LinkHit { public RectangleF Hit; public string Url; }
        class CopyHit { public RectangleF Hit; public int Block; }

        AnswerLayout layout = new AnswerLayout();
        string source = "", status = "", meta = "";
        bool active, streaming, waiting, closing, dirty, failed;
        double revealed, opacity = 1, lastMs, bornMs, doneMs, scroll, scrollTo, surge;
        double panelW, panelH, bodyH; // eased sizes
        bool follow = true;
        List<Act> acts = new List<Act>();
        readonly List<Act> headActs = new List<Act>();
        readonly List<LinkHit> linkHits = new List<LinkHit>();
        readonly List<CopyHit> codeHits = new List<CopyHit>();
        string hoverUrl = "", pressUrl = "";
        Act pressAct;
        RectangleF view; // the visible part of the text; links scrolled out of it cannot be clicked
        public Action<string> OnOpenLink;
        public int LinkHitCount { get { return linkHits.Count; } }
        Rectangle area;               // the largest the panel may get; the window itself never resizes
        Tween fade;
        readonly Action loop;

        // Reading mode: a wider, resizable reader panel with its own header controls and per-block Copy.
        bool reading, pinned, dragging;
        double readerW, dragStartX, dragStartW;
        int areaMaxW, anchorLeft, anchorRightEdge, layoutWidth;
        string explicitTitle = "", derivedTitle = "";
        double copyAt = -1e9;
        int copyBlock = -1;
        bool copyOk = true;
        int copyHoverBlock = -1;
        double copyHover;
        bool resizeHover;
        public Func<string, bool> OnCopy; // tests can observe copies without touching the clipboard

        int frames; double drawMsSum, drawMsMax;
        public string FrameStats { get { return "frames=" + frames + " avg=" + (drawMsSum / Math.Max(1, frames)).ToString("0.0") + "ms max=" + drawMsMax.ToString("0.0") + "ms"; } } // dev: --demo answer

        public double CurrentOpacity { get { return active ? opacity : 0; } }
        public bool Active { get { return active && !closing; } }
        public string PlainText { get { return Markdown.Plain(source, false); } }
        public bool ReaderMode { get { return reading; } }
        public bool Pinned { get { return pinned; } }
        public int ReaderWidth { get { return (int)Math.Round(readerW); } }
        public int ReaderMaxWidth { get { return areaMaxW; } }
        public static int MinReaderWidth { get { return Theme.P(360); } }
        public int CodeBlockCount { get { return layout == null ? 0 : layout.CodeBlocks.Count; } }
        public int CodeCopyHitCount { get { return codeHits.Count; } }
        public int CopiedBlock { get { return Motion.NowMs - copyAt < 1500 ? copyBlock : -1; } }
        public bool CopiedOk { get { return copyOk; } }
        public string Title
        {
            get
            {
                if (explicitTitle.Length > 0) return explicitTitle;
                if (derivedTitle.Length > 0) return derivedTitle;
                return status.Length > 0 ? status : "Vizor";
            }
        }
        public AnswerWindow() { readerW = FullW; loop = Tick; Text = "Vizor"; linger.Interval = 100; linger.Tick += delegate { LingerTick(); }; }

        public string CodeBlockText(int block)
        {
            if (layout == null || block < 1 || block > layout.CodeBlocks.Count) return "";
            return layout.CodeBlocks[block - 1].TrimEnd('\n');
        }

        public RectangleF ReaderControlHit(string key)
        {
            foreach (Act a in headActs) if (a.Key == key) return a.Hit;
            return RectangleF.Empty;
        }

        public RectangleF CodeCopyHitRect(int block)
        {
            foreach (CopyHit h in codeHits) if (h.Block == block) return h.Hit;
            return RectangleF.Empty;
        }

        public Rectangle ReaderHandle
        {
            get
            {
                if (!reading) return Rectangle.Empty;
                int w = (int)Math.Round(panelW), h = (int)Math.Round(panelH);
                if (w <= 0) w = ReaderWidth;
                if (h <= 0) h = area.Height;
                Rectangle p = Panel(w, h);
                int grip = Math.Max(6, Theme.P(9));
                int high = Math.Max(Theme.P(24), p.Height);
                return onLeft ? new Rectangle(p.Right - grip, p.Y, grip, high) : new Rectangle(p.X, p.Y, grip, high);
            }
        }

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
            reading = false; pinned = false; dragging = false; readerW = FullW;
            explicitTitle = ""; derivedTitle = ""; layoutWidth = 0;
            copyAt = -1e9; copyBlock = -1; copyOk = true; copyHoverBlock = -1; copyHover = 0; resizeHover = false;
            headActs.Clear(); codeHits.Clear(); linkHits.Clear();
            onLeft = OnLeft;
            int maxH = Math.Min(Theme.P(660), (int)(wa.Height * 0.7));
            area = new Rectangle(AreaX(wa), wa.Bottom - maxH - Inset, FullW, maxH);
            anchorLeft = area.X; anchorRightEdge = area.X + FullW;
            int room = Math.Max(FullW, wa.Width - 2 * Inset);
            areaMaxW = Math.Min(room, Math.Max(FullW, Theme.P(920)));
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

        public string LabelAt(int index) { return index >= 0 && index < acts.Count ? acts[index].Label : ""; }

        /* --------------------------- reading mode --------------------------- */

        public void SetTitle(string title) { explicitTitle = title ?? ""; Wake(); }

        /* Opens the reader panel explicitly: never called by the answer itself, and never takes focus. */
        public void OpenReader()
        {
            if (reading) return;
            reading = true;
            if (areaMaxW < FullW) areaMaxW = Math.Max(FullW, Theme.P(920));
            ApplyReaderWidth(FullW);
        }

        public void SetReaderWidth(int width)
        {
            if (!reading) return;
            ApplyReaderWidth(width);
        }

        public void SetPinned(bool on)
        {
            if (pinned == on)
            {
                if (pinned) linger.Stop();
                return;
            }
            pinned = on;
            if (pinned)
            {
                linger.Stop();
                if (leaving) { leaving = false; Motion.Stop(fade); fade = null; opacity = 1; if (active) Render(); }
            }
            else if (active && !closing && lingerMs > 0) StartLinger();
            Wake();
        }

        void ApplyReaderWidth(int width)
        {
            if (!reading) return;
            int min = MinReaderWidth, max = Math.Max(FullW, areaMaxW);
            if (width < min) width = min;
            if (width > max) width = max;
            readerW = width;
            if (area.Width <= 0) area.Width = width;
            if (onLeft) area.X = anchorLeft; else area.X = anchorRightEdge - width;
            area.Width = width;
            panelW = width;
            if (active) { try { Bounds = area; } catch { } }
            RebuildLayout();
            dirty = false;
            if (!active)
            {
                double maxScroll = MaxScroll();
                if (scrollTo > maxScroll) scrollTo = maxScroll;
                if (scroll > maxScroll) scroll = maxScroll;
                bodyH = ContentHeight();
            }
            else
            {
                Wake();
                Render();
            }
        }

        int CurrentTextW()
        {
            int w = reading ? (int)Math.Round(readerW) : FullW;
            return Math.Max(80, w - 2 * Pad);
        }

        void RebuildLayout()
        {
            int tw = CurrentTextW();
            layout = AnswerLayout.Build(source, streaming, tw, reading);
            layoutWidth = tw;
            derivedTitle = layout.Title ?? "";
            if (layout.Lines.Count > 0) waiting = false;
            if (revealed > layout.Total) revealed = layout.Total;
        }

        bool CopyText(string text, int block)
        {
            bool ok;
            if (OnCopy != null)
            {
                try { ok = OnCopy(text ?? ""); } catch { ok = false; }
            }
            else
            {
                ok = true;
                try { if (text == null || text.Length == 0) ok = false; else Clipboard.SetText(text); }
                catch { ok = false; }
            }
            copyAt = Motion.NowMs; copyBlock = block; copyOk = ok;
            Wake();
            return ok;
        }

        void CloseAnswer()
        {
            foreach (Act a in acts)
                if (a.Label == Lang.T("Close") || a.Label == "Close") { if (a.Run != null) a.Run(); return; }
            Dismiss(false);
        }

        Act HeadAct(string key)
        {
            foreach (Act a in headActs) if (a.Key == key) return a;
            Act n = new Act { Key = key };
            headActs.Add(n);
            return n;
        }

        static bool InKeys(string key, params string[] keys)
        {
            foreach (string k in keys) if (k == key) return true;
            return false;
        }

        void KeepHeadActs(params string[] keys)
        {
            for (int i = headActs.Count - 1; i >= 0; i--) if (!InKeys(headActs[i].Key, keys)) headActs.RemoveAt(i);
        }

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
                int w = reading ? (int)Math.Round(readerW) : FullW;
                Rectangle p = Panel(w, Math.Min(area.Height, HeadH + FootH + 2 * PadY + ContentHeight()));
                p.Offset(area.Location);
                return p;
            }
        }

        public Rectangle ReachOnOtherSide(Rectangle wa)
        {
            Rectangle r = Reach;
            int w = reading ? (int)Math.Round(readerW) : FullW;
            r.X = onLeft ? wa.Right - w - Inset : wa.Left + Inset;
            return r;
        }

        /* Steps to the other corner when the answer would hide what it is about. */
        public void MoveTo(int x)
        {
            onLeft = !onLeft;
            int w = reading ? (int)Math.Round(readerW) : FullW;
            anchorLeft = x;                  // the reader/resize must stay anchored to the side the answer moved to
            anchorRightEdge = x + w;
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
            if (!active || IsDisposed) return;
            double now = Motion.NowMs, dt = Math.Min(100, now - lastMs);
            lastMs = now;
            int textW = CurrentTextW();
            if (dirty || layoutWidth != textW)
            {
                dirty = false;
                RebuildLayout();
            }

            // Print speed: a calm floor, then proportional to how far behind the stream we are.
            double backlog = layout.Total - revealed;
            double rate = Math.Max(streaming ? 75 : 260, backlog * (streaming ? 6 : 9)) * Motion.Pace;
            revealed = Motion.Reduced ? layout.Total : Math.Min(layout.Total, revealed + rate * dt / 1000);

            // The card opens into the panel; new lines glide it upward instead of jumping.
            double wantBody = ContentHeight(), wantW = waiting ? Card.Width : (reading ? readerW : FullW);
            double beforeBody = bodyH;
            bodyH = waiting ? 0 : Ease(bodyH, wantBody, 14, dt);
            // While the user reads above the tail, growing text must not slide their place: move scroll with the body.
            if (!follow && !waiting)
            {
                double grew = bodyH - beforeBody;
                if (Math.Abs(grew) > 0.0001) { scroll += grew; scrollTo += grew; }
            }
            double wantH = waiting ? Card.Height : Math.Min(area.Height, HeadH + FootH + 2 * PadY + wantBody);
            panelW = reading ? readerW : Ease(panelW, wantW, 15, dt);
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
            foreach (Act a in headActs)
            {
                bool h = !a.Hit.IsEmpty && a.Hit.Contains(mouse);
                over |= h;
                double to = h ? 1 : 0;
                a.Hover += (to - a.Hover) * (1 - Math.Exp(-dt / 45));
                if (Math.Abs(to - a.Hover) < 0.01) a.Hover = to; else hovering = true;
            }
            int hoverBlock = -1;
            foreach (CopyHit ch in codeHits) if (ch.Hit.Contains(mouse)) { hoverBlock = ch.Block; break; }
            if (hoverBlock >= 0) over = true;
            copyHoverBlock = hoverBlock;
            double copyTo = hoverBlock >= 0 ? 1 : 0;
            copyHover += (copyTo - copyHover) * (1 - Math.Exp(-dt / 45));
            if (Math.Abs(copyTo - copyHover) < 0.01) copyHover = copyTo; else hovering = true;
            resizeHover = reading && ReaderHandle.Contains(mouse);
            string nextHoverUrl = "";
            nextHoverUrl = LinkAt(mouse);
            over |= nextHoverUrl.Length > 0;
            if (nextHoverUrl != hoverUrl) { hoverUrl = nextHoverUrl; hovering = true; }
            Cursor = (resizeHover || dragging) ? Cursors.SizeWE : over ? Cursors.Hand : Cursors.Default;

            Render();

            bool settled = !streaming && revealed >= layout.Total && now - doneMs > 300 && surge <= 0 && bodyH == wantBody && panelW == wantW && panelH == wantH && scroll == scrollTo && !hovering && now - copyAt > 1500 && !dragging;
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
            if (lingerMs <= 0 || linger.Enabled || closing || pinned) return;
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
            if (Hovered() || pinned || (Hold != null && Hold()))
            {
                leaveAt = Math.Max(leaveAt, now + GraceMs);
                if (pinned) linger.Stop();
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
            if (disposing)
            {
                active = false; closing = false; leaving = false; dragging = false;
                Motion.RemoveLoop(loop);
                Motion.Stop(fade); fade = null;
                linger.Stop();
                linger.Dispose();
                linkHits.Clear();
                codeHits.Clear();
            }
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

            linkHits.Clear();
            codeHits.Clear();
            Region all = g.Clip;
            using (GraphicsPath path = Theme.RoundRect(p, Theme.P(4))) g.SetClip(path, CombineMode.Intersect);
            PaintHead(g, new Rectangle(p.X, p.Y, p.Width, HeadH), hot, now);
            if (waiting) PaintStatus(g, p, now);
            else
            {
                Rectangle foot = new Rectangle(p.X, p.Bottom - FootH, p.Width, FootH), body = Rectangle.FromLTRB(p.X, p.Y + HeadH, p.Right, foot.Y);
                Region keep = g.Clip;
                g.SetClip(body, CombineMode.Intersect);
                view = body;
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

            if (reading)
            {
                int midY = p.Y + HeadH + Math.Max(Theme.P(12), (p.Height - HeadH - FootH) / 2);
                int gx = onLeft ? p.Right - Theme.P(6) : p.X + Theme.P(3);
                Color grip = dragging ? s.Accent : resizeHover ? s.Fg2 : s.Fg3;
                for (int i = -1; i <= 1; i++) Theme.Fill(g, grip, gx, midY + i * Theme.P(6), Theme.P(4), Math.Max(1, Theme.Px));
            }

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
            if (reading) { PaintReaderHead(g, r, ty, now); return; }

            float free = Theme.Track(g, "Vizor", Theme.LabelBold, s.Fg, r.X + Theme.P(28), ty) + Theme.P(12);
            string info = streaming ? ((now - bornMs) / 1000).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "s" : meta ?? "";
            // Over a link: where it goes. The end is kept, because that is the part that names the site.
            bool target = hoverUrl.Length > 0;
            if (target) info = Markdown.Destination(hoverUrl);
            info = Short(info, Theme.Label, r.Right - Theme.P(14) - free, target);
            float infoW = AnswerLayout.Measure(info, Theme.Label);
            float infoX = r.Right - Theme.P(14) - infoW;
            using (SolidBrush b = new SolidBrush(target ? s.Fg : s.Fg2)) g.DrawString(info, Theme.Label, b, infoX, ty, AnswerLayout.Format);

            // Long finished answers offer the reader; it never opens itself.
            if (!streaming && !waiting && MaxScroll() > 1)
            {
                Act a = HeadAct("read");
                string lab = Lang.T("Read");
                float lw = AnswerLayout.Measure(lab, Theme.Label);
                float lx = infoX - Theme.P(10) - lw;
                if (lx > free + Theme.P(2))
                {
                    a.Label = lab; a.Run = delegate { OpenReader(); };
                    a.Hit = new RectangleF(lx - Theme.P(8), r.Y, lw + Theme.P(16), r.Height);
                    Color c = Theme.Mix(s.Fg2, s.Accent, a.Hover);
                    using (SolidBrush b = new SolidBrush(c)) g.DrawString(lab, Theme.Label, b, lx, ty, AnswerLayout.Format);
                    Theme.Fill(g, s.Accent, lx, r.Y, lw * (float)a.Hover, Theme.P(2));
                }
                else { a.Hit = RectangleF.Empty; }
                KeepHeadActs("read");
            }
            else KeepHeadActs();
        }

        void PaintReaderHead(Graphics g, Rectangle r, float ty, double now)
        {
            Skin s = Theme.T;
            string pinLab = Lang.T("Pin");
            bool flash = now - copyAt < 1500 && copyBlock == 0;
            string copyLab = flash ? Lang.T(copyOk ? "Copied" : "Copy failed") : Lang.T("Copy");
            string closeLab = Lang.T("Close");
            float pinW = AnswerLayout.Measure(pinLab, Theme.Label);
            float copySlot = Math.Max(AnswerLayout.Measure(Lang.T("Copy"), Theme.Label), Math.Max(AnswerLayout.Measure(Lang.T("Copied"), Theme.Label), AnswerLayout.Measure(Lang.T("Copy failed"), Theme.Label)));
            float closeW = AnswerLayout.Measure(closeLab, Theme.Label);
            float gap = Theme.P(12), padX = Theme.P(5);
            float x = r.Right - Theme.P(14) - (pinW + copySlot + closeW + 2 * gap);

            Act pin = HeadAct("pin"), copy = HeadAct("copy"), close = HeadAct("close");
            KeepHeadActs("pin", "copy", "close");
            pin.Label = pinLab; pin.Run = delegate { SetPinned(!pinned); };
            copy.Label = copyLab; copy.Run = delegate { CopyText(source, 0); };
            close.Label = closeLab; close.Run = delegate { CloseAnswer(); };

            pin.Hit = new RectangleF(x - padX, r.Y, pinW + 2 * padX, r.Height);
            DrawHeadControl(g, r, pin, x, ty, pinned, false);
            x += pinW + gap;
            copy.Hit = new RectangleF(x - padX, r.Y, copySlot + 2 * padX, r.Height);
            DrawHeadControl(g, r, copy, x, ty, flash && copyOk, flash && !copyOk);
            x += copySlot + gap;
            close.Hit = new RectangleF(x - padX, r.Y, closeW + 2 * padX, r.Height);
            DrawHeadControl(g, r, close, x, ty, false, false);
            x += closeW;

            float titleX = r.X + Theme.P(28);
            float room = pin.Hit.X - Theme.P(8) - titleX;
            string shown = Short(Title, Theme.FootFont, room, false);
            if (shown.Length > 0)
            {
                float th = Theme.FootFont.GetHeight(g);
                using (SolidBrush b = new SolidBrush(s.Fg)) g.DrawString(shown, Theme.FootFont, b, titleX, r.Y + (r.Height - th) / 2f, AnswerLayout.Format);
            }
        }

        void DrawHeadControl(Graphics g, Rectangle r, Act a, float x, float ty, bool active, bool bad)
        {
            Skin s = Theme.T;
            Color c = bad ? s.Tension : active ? s.Accent : Theme.Mix(s.Fg2, s.Accent, a.Hover);
            float w = AnswerLayout.Measure(a.Label, Theme.Label);
            using (SolidBrush b = new SolidBrush(c)) g.DrawString(a.Label, Theme.Label, b, x, ty, AnswerLayout.Format);
            if (active || bad) Theme.Fill(g, c, x, r.Y, w, Theme.P(2));
            else Theme.Fill(g, s.Accent, x, r.Y, w * (float)a.Hover, Theme.P(2));
        }

        static string Short(string s, Font f, float room, bool keepEnd)
        {
            if (s.Length > 300) s = keepEnd ? s.Substring(s.Length - 300) : s.Substring(0, 300);
            if (AnswerLayout.Measure(s, f) <= room) return s;
            for (int n = s.Length - 1; n > 0; n--)
            {
                string cut = keepEnd ? "\u2026" + s.Substring(s.Length - n) : s.Substring(0, n) + "\u2026";
                if (AnswerLayout.Measure(cut, f) <= room) return cut;
            }
            return "";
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
            int lineW = Math.Max(60, (int)Math.Round(panelW) - 2 * Pad);
            if (line.Code)
            {
                Theme.Fill(g, s.Canvas, x0, ty, lineW, line.H - line.Gap);
                Theme.Fill(g, s.Strong, x0, ty, Theme.P(2), line.H - line.Gap);
            }
            if (line.Table && line.TableCols != null && line.TableCols.Length > 0)
            {
                float tw = Math.Min(lineW, line.TableWidth > 0 ? line.TableWidth : lineW);
                int rh = line.H - line.Gap;
                if (line.TableHeader) Theme.Fill(g, s.Muted, x0, ty, tw, rh);
                if (line.TableFirst && line.TableHeader) Theme.Fill(g, s.Border, x0, ty, tw, Theme.Px);
                Theme.Fill(g, s.Border, x0, ty, Theme.Px, rh);
                Theme.Fill(g, s.Border, x0 + tw - Theme.Px, ty, Theme.Px, rh);
                for (int c = 1; c < line.TableCols.Length; c++)
                    Theme.Fill(g, s.Border, x0 + line.TableCols[c], ty, Theme.Px, rh);
                if (line.TableLast)
                    Theme.Fill(g, line.TableHeader ? s.Strong : s.Border, x0, ty + rh - Theme.Px, tw, Theme.Px);
            }
            if (line.Rule) { Theme.Fill(g, s.Strong, x0, ty + RowH / 2, lineW * (float)Math.Max(0, Math.Min(1, revealed - line.Start)), Theme.Px); return; }
            foreach (TextWord w in line.Words)
            {
                int shown = (int)Math.Ceiling(revealed - w.Start);
                if (shown <= 0) break;
                int hot = revealed >= layout.Total ? 0 : Math.Max(0, Math.Min(2, 2 - (shown - w.Text.Length)));
                float wx = x0 + w.X, fy = ty + (RowH - w.Font.GetHeight(g)) / 2f;
                bool isLink = !string.IsNullOrEmpty(w.Url);
                if (w.Code && !line.Code) Theme.Fill(g, s.Border, wx - Theme.P(2), ty + Theme.P(3), Math.Min(1f, shown / (float)w.Text.Length) * w.W + Theme.P(4), RowH - Theme.P(6));
                Color wc = isLink ? (hoverUrl == w.Url ? Theme.Mix(s.Accent, s.Fg, 0.25) : s.Accent) : w.Mark ? s.Accent : w.Soft ? s.Fg3 : s.Fg;
                AnswerLayout.PrintTo(g, w.Text, w.Font, wc, wx, fy, w.Emoji ? w.Text.Length : shown, w.Emoji ? 0 : shown < w.Text.Length ? 2 : hot);
                if (isLink && shown >= w.Text.Length)
                {
                    float ulY = fy + w.Font.GetHeight(g) - Theme.Px;
                    Theme.Fill(g, Theme.A(wc, hoverUrl == w.Url ? 0.95 : 0.65), wx, ulY, w.W, Theme.Px);
                    RectangleF hit = RectangleF.Intersect(new RectangleF(wx, ty, w.W, RowH), view);
                    if (hit.Width > 0 && hit.Height > 0) linkHits.Add(new LinkHit { Hit = hit, Url = w.Url });
                }
            }
            if (reading && line.Code && line.CodeFirst && line.CodeBlock > 0)
            {
                double now = Motion.NowMs;
                bool flash = now - copyAt < 1500 && copyBlock == line.CodeBlock;
                string label = flash ? Lang.T(copyOk ? "Copied" : "Copy failed") : Lang.T("Copy");
                float tw = AnswerLayout.Measure(label, Theme.Label);
                float rowH = Math.Max(1, line.H - line.Gap);
                float chH = Math.Min(rowH, Math.Max(Theme.P(14), Theme.Label.GetHeight(g) + Theme.P(5)));
                float chW = tw + Theme.P(14);
                float cx = x0 + lineW - Theme.P(6) - chW;
                float cy = ty + Math.Max(0, (rowH - chH) / 2f);
                RectangleF chip = new RectangleF(cx, cy, chW, chH);
                bool hot = copyHoverBlock == line.CodeBlock;
                Color border = flash ? (copyOk ? s.Accent : s.Tension) : Theme.Mix(s.Strong, s.Accent, hot ? copyHover : 0);
                Color tint = flash ? Theme.Mix(s.Canvas, copyOk ? s.Accent : s.Tension, 0.12) : hot ? Theme.Mix(s.Muted, s.Accent, 0.12 * copyHover) : s.Muted;
                Theme.Fill(g, tint, chip.X, chip.Y, chip.Width, chip.Height);
                Theme.Outline(g, border, Rectangle.Round(chip), Theme.Px);
                Color tc = flash ? (copyOk ? s.Accent : s.Tension) : Theme.Mix(s.Fg2, s.Fg, hot ? copyHover : 0);
                using (SolidBrush b = new SolidBrush(tc)) g.DrawString(label, Theme.Label, b, cx + Theme.P(7), cy + (chH - Theme.Label.GetHeight(g)) / 2f, AnswerLayout.Format);
                RectangleF hit = RectangleF.Intersect(chip, view);
                if (hit.Width > 0 && hit.Height > 0) codeHits.Add(new CopyHit { Hit = hit, Block = line.CodeBlock });
            }
        }

        public bool OpenLink(string rawUrl)
        {
            string safe = Markdown.SafeUrl(rawUrl);
            if (string.IsNullOrEmpty(safe)) return false;
            if (OnOpenLink != null) { OnOpenLink(safe); return true; }
            try { using (Process.Start(new ProcessStartInfo(safe) { UseShellExecute = true })) { } return true; }
            catch { return false; }
        }

        public bool ClickLinkAt(int index)
        {
            if (index < 0 || index >= linkHits.Count) return false;
            return OpenLink(linkHits[index].Url);
        }

        public Bitmap RenderStatic(string markdown, string statusLabel, string metaLabel, int width, int height)
        {
            source = markdown ?? ""; status = statusLabel ?? ""; meta = metaLabel ?? "";
            streaming = false; waiting = false; failed = false; closing = false;
            reading = false; pinned = false; dragging = false; readerW = FullW;
            explicitTitle = ""; copyAt = -1e9; copyBlock = -1; copyOk = true; copyHoverBlock = -1; copyHover = 0; resizeHover = false;
            areaMaxW = Math.Max(FullW, Theme.P(920)); anchorLeft = 0; anchorRightEdge = width;
            onLeft = OnLeft;
            panelW = width; panelH = height; area = new Rectangle(0, 0, width, height);
            layoutWidth = Math.Max(80, width - 2 * Pad);
            layout = AnswerLayout.Build(source, false, layoutWidth);
            derivedTitle = layout.Title ?? "";
            revealed = layout.Total; scroll = 0; scrollTo = 0; follow = true;
            bodyH = Math.Max(RowH, Math.Min(height - HeadH - FootH - 2 * PadY, ContentHeight()));
            acts = new List<Act> { new Act { Label = "Copy", Run = delegate { } }, new Act { Label = "Follow up", Run = delegate { } }, new Act { Label = "Close", Run = delegate { } } };
            headActs.Clear(); codeHits.Clear(); linkHits.Clear();
            Bitmap bmp = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Theme.T.Canvas);
                PaintFrame(g);
            }
            return bmp;
        }

        /* A seeded reader fixture for renders and harness checks. scrollFraction: 0 bottom, 1 top. */
        public Bitmap RenderReaderStatic(string markdown, string title, int width, int height, bool pin, double scrollFraction)
        {
            source = markdown ?? ""; status = ""; meta = "";
            streaming = false; waiting = false; failed = false; closing = false;
            reading = true; pinned = pin; dragging = false; readerW = width;
            panelW = width; panelH = height; area = new Rectangle(0, 0, width, height);
            anchorLeft = 0; anchorRightEdge = width;
            areaMaxW = Math.Max(width, Math.Max(FullW, Theme.P(920)));
            explicitTitle = title ?? "";
            copyAt = -1e9; copyBlock = -1; copyOk = true; copyHoverBlock = -1; copyHover = 0; resizeHover = false;
            onLeft = OnLeft;
            layoutWidth = Math.Max(80, width - 2 * Pad);
            layout = AnswerLayout.Build(source, false, layoutWidth, true);
            derivedTitle = layout.Title ?? "";
            revealed = layout.Total;
            bodyH = Math.Max(RowH, ContentHeight());
            double max = MaxScroll();
            double frac = Math.Max(0, Math.Min(1, scrollFraction));
            scroll = scrollTo = Math.Max(0, Math.Min(max, max * frac));
            follow = scrollTo <= 0;
            acts = new List<Act> { new Act { Label = Lang.T("Copy"), Run = delegate { } }, new Act { Label = Lang.T("Follow up"), Run = delegate { } }, new Act { Label = Lang.T("Close"), Run = delegate { } } };
            headActs.Clear(); codeHits.Clear(); linkHits.Clear();
            Bitmap bmp = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Theme.T.Canvas);
                PaintFrame(g);
            }
            return bmp;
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
                // In reading mode Copy and Close live in the header; the footer keeps the other actions.
                if (reading && (a.Label == Lang.T("Copy") || a.Label == Lang.T("Copied") || a.Label == Lang.T("Copy failed") || a.Label == Lang.T("Close") || a.Label == "Copy" || a.Label == "Copied" || a.Label == "Copy failed" || a.Label == "Close"))
                {
                    a.Hit = RectangleF.Empty;
                    continue;
                }
                float w = AnswerLayout.Measure(a.Label, f);
                a.Hit = new RectangleF(x - Theme.P(9), r.Y, w + Theme.P(18), r.Height);
                using (SolidBrush b = new SolidBrush(Theme.Mix(s.Fg2, s.Accent, a.Hover))) g.DrawString(a.Label, f, b, x, y, AnswerLayout.Format);
                Theme.Fill(g, s.Accent, x, r.Y, w * (float)a.Hover, Theme.P(2));
                x += w + Theme.P(22);
            }
            if (reading)
            {
                string note = Math.Round(readerW / Math.Max(0.1, Theme.S)).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " px";
                Font lf = Theme.Label;
                float nw = AnswerLayout.Measure(note, lf);
                float ny = r.Y + (r.Height - lf.GetHeight(g)) / 2f;
                using (SolidBrush b = new SolidBrush(s.Fg2)) g.DrawString(note, lf, b, r.Right - Pad - nw, ny, AnswerLayout.Format);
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

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging && reading)
            {
                int screenX = Left + e.X;
                double delta = onLeft ? screenX - dragStartX : dragStartX - screenX;
                ApplyReaderWidth((int)Math.Round(dragStartW + delta));
                return;
            }
            Wake();
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Wake(); }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            scrollTo = Math.Max(0, Math.Min(MaxScroll(), scrollTo + e.Delta / 120.0 * RowH * 3));
            follow = scrollTo <= 0;
            Wake();
        }

        string LinkAt(PointF at)
        {
            foreach (LinkHit lh in linkHits) if (lh.Hit.Contains(at)) return lh.Url;
            return "";
        }

        Act ActAt(PointF at)
        {
            foreach (Act a in headActs) if (a.Hit.Contains(at)) return a;
            foreach (Act a in acts) if (a.Hit.Contains(at)) return a;
            return null;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                if (reading && ReaderHandle.Contains(e.Location))
                {
                    dragging = true; dragStartX = Left + e.X; dragStartW = readerW; pressUrl = ""; pressAct = null; Wake();
                    return;
                }
                pressUrl = LinkAt(e.Location);
                pressAct = ActAt(e.Location);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            if (dragging) { dragging = false; Wake(); return; }
            string pressed = pressUrl;
            Act began = pressAct, act = ActAt(e.Location);
            pressUrl = ""; pressAct = null;
            if (closing) return;
            // The row is replaced when an answer ends: a press on Stop must not become Try again, which sends.
            if (act != null) { if (act == began && act.Run != null) act.Run(); return; }
            foreach (CopyHit ch in codeHits) if (ch.Hit.Contains(e.Location)) { CopyText(CodeBlockText(ch.Block), ch.Block); return; }
            // Text still moves while it streams: only open the link that was pressed.
            if (pressed.Length > 0 && LinkAt(e.Location) == pressed) OpenLink(pressed);
        }
    }
}
