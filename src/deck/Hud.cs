using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace Vizor.Deck
{
    class Hit { public Rectangle R; public Action Do; public string Label = ""; public int Style; public bool Off; public List<string> Lines; }

    // Borderless, always on top. Unless it has to be typed in, it never takes the keyboard from the app in front.
    abstract class PixelForm : Form
    {
        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint how);
        public static int K = 1;                 // whole-number zoom on high-DPI screens
        public static bool Motion = true;
        public static bool Hidden = true;        // left out of screen sharing, recordings and screenshots
        protected readonly List<Hit> Hits = new List<Hit>();
        protected Hit Over, Down;
        protected int Frame;
        public int W, H; string shape = "";

        protected PixelForm()
        {
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None; DoubleBuffered = true; BackColor = He.T.Bg; Text = "Vizor";
        }
        public bool Shield() { return SetWindowDisplayAffinity(Handle, Hidden ? 0x11u : 0u); }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Shield(); }
        protected virtual bool Typed { get { return false; } }
        protected override bool ShowWithoutActivation { get { return !Typed; } }
        protected override CreateParams CreateParams { get { CreateParams c = base.CreateParams; c.ExStyle |= (Typed ? 0 : 0x08000000) | 0x80 | 0x8; return c; } }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x21 && !Typed) { m.Result = (IntPtr)3; return; } // WM_MOUSEACTIVATE -> MA_NOACTIVATE
            base.WndProc(ref m);
        }
        protected void SetSize(int w, int h)
        {
            string key = w + "x" + h + He.Key; if (key == shape) return;
            shape = key; W = w; H = h; ClientSize = new Size(w * K, h * K); BackColor = He.T.Bg;
            Region old = Region; Region = He.Shape(w, h, K); if (old != null) old.Dispose();
        }
        protected override void OnPaint(PaintEventArgs e) { if (K != 1) e.Graphics.ScaleTransform(K, K); Px.Prep(e.Graphics); Draw(e.Graphics); }
        public abstract void Draw(Graphics g);
        // Rebuilding while a button is held must not lose the click: carry hover and press over to the same button.
        protected void Fresh(Action fill)
        {
            Hit o = Over, d = Down; Hits.Clear(); fill();
            Over = Same(o); Down = Same(d);
        }
        Hit Same(Hit h) { return h == null ? null : Hits.FirstOrDefault(x => x.R == h.R && x.Label == h.Label && (x.Lines == null) == (h.Lines == null) && (x.Lines == null || x.Lines.SequenceEqual(h.Lines))); }
        protected Hit At(Point p) { p = new Point(p.X / K, p.Y / K); return Hits.LastOrDefault(h => h.R.Contains(p)); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            Hit h = At(e.Location);
            if (h != Over) { Over = h; Cursor = h != null && !h.Off ? Cursors.Hand : Cursors.Default; Invalidate(); }
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e) { Over = null; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { Down = At(e.Location); Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            Hit d = Down; Down = null; Invalidate();
            if (e.Button == MouseButtons.Left && d != null && !d.Off && At(e.Location) == d) d.Do();
            base.OnMouseUp(e);
        }
        protected void Button(Graphics g, Hit h)
        {
            Skin t = He.T; Rectangle r = h.R; bool press = Down == h && Over == h && !h.Off, hot = Over == h && !h.Off;
            if (h.Lines != null)
            {
                He.Box(g, r, hot ? t.Focus : t.Surface, hot ? t.Accent : t.Border); if (hot) He.Fill(g, t.Accent, r.X, r.Y, 2, r.Height);
                He.Text(g, h.Style.ToString("00"), He.SmallB, h.Off ? t.Fg3 : t.Accent, r.X + 11, r.Y + 9);
                for (int i = 0; i < h.Lines.Count; i++) He.Text(g, h.Lines[i], He.Prose, h.Off ? t.Fg3 : hot ? t.Fg : t.Fg2, r.X + 38, r.Y + 7 + i * 17);
                return;
            }
            bool main = h.Style == 1 && !h.Off;
            He.Box(g, r, main ? hot ? He.Mix(t.Accent, Color.White, press ? 0 : 0.25) : t.Accent : press ? t.Muted : t.Surface, main || hot ? t.Accent : h.Off ? t.Border : t.Strong);
            He.Text(g, h.Label, He.MonoB, main ? t.Invert : h.Off ? t.Fg3 : t.Fg, r.X + (int)((r.Width - He.Width(h.Label, He.MonoB)) / 2), r.Y + (r.Height - 16) / 2);
            if (hot && r.Height > 26) { Rectangle b = r; b.Inflate(3, 3); He.Brackets(g, b, He.A(t.Accent, 0.84), 6); }
        }
    }

    // One line of the scrolling tabs. Colours are picked when drawing, so a theme change needs no rebuild.
    class Row { public string Text = "", Time = "", Right = "", Glyph = "", Tone = "2", Btn = ""; public Font F; public int X = 14, H = 18; public bool Dot, Rule; public double Meter = -1; public int MX = 14, MW; public Action Do; }

    class Hud : PixelForm
    {
        const int Wide = 348, MaxRows = 7, HeadH = 34, StripH = 42, TabH = 28, Body = HeliosList.Top, MinBody = 300;
        public static readonly string[] Tabs = { "SESSIONS", "TODAY", "MOM", "JOBS", "USAGE" };
        readonly HeliosList field = new HeliosList(); DateTime last = DateTime.Now;
        public Gateway Gw; public Iris Ir; public Quota Quota = new Quota(null); public bool Collapsed; public int Tab;
        public Action NextTheme = delegate { }, ToggleSound = delegate { }, Ask = delegate { }, Settings = delegate { }, Moved = delegate { }, Relayout = delegate { }, PickDevice = delegate { };
        public Action<Sess> Picked = delegate { }; public Action<string> Open = delegate { };
        readonly Timer clock = new Timer(); readonly HashSet<string> shown = new HashSet<string>();
        public int AnchorX = int.MinValue, AnchorY; public bool FromBottom = true;  // AnchorY is the edge that stays put
        Point grab; bool dragging, moved; List<Row> rows = new List<Row>(); double scroll, scrollTo;

        public Hud(Gateway gw, Iris ir) { Gw = gw; Ir = ir; field.Pace = gw.T.Pace; clock.Interval = 140; clock.Tick += delegate { Frame++; Animate(); }; Build(); }

        // Fast frames only while something moves; sparks need about 30 fps, a sleeping list needs none.
        void Animate()
        {
            DateTime now = DateTime.Now; double dt = Math.Min(0.1, (now - last).TotalSeconds); last = now;
            if (Collapsed) { clock.Interval = 250; Invalidate(); return; }
            if (Tab != 0)
            {
                double was = scroll; scrollTo = Math.Max(0, Math.Min(scrollTo, Reach)); scroll = Motion ? He.Ease(scroll, scrollTo, 17, dt) : scrollTo; if (Math.Abs(scroll - scrollTo) < 0.5) scroll = scrollTo;
                bool glide = scroll != was; clock.Interval = glide ? 15 : 200; if (glide) Fresh(Lay); if (glide || Frame % 5 == 0) Invalidate(); return;
            }
            List<Sess> list = List().Take(MaxRows).ToList(); Point m = PointToClient(Cursor.Position);
            bool inside = !dragging && ClientRectangle.Contains(m) && m.Y > Body * K && m.Y < (H - HeliosList.Foot) * K;
            field.Step(list, new PointF(m.X / (float)K, m.Y / (float)K), inside, Motion ? dt : 10); Fresh(Lay);
            bool live = Motion && list.Any(s => s.Active); clock.Interval = field.Busy ? 15 : live ? 45 : 200;
            if (field.Busy || live || Frame % 5 == 0) Invalidate();
        }
        public void Settle(float x, float y, bool inside)
        {
            field.Settle(); List<Sess> l = List().Take(MaxRows).ToList(); for (int i = 0; i < 3; i++) field.Step(l, new PointF(x, y), inside, 10); Fresh(Lay);
        }
        public void ScrollTo(double y) { scroll = scrollTo = Math.Max(0, Math.Min(y, Reach)); Fresh(Lay); Invalidate(); }

        int View { get { return H - Body - HeliosList.Foot; } }
        double Reach { get { return Math.Max(0, rows.Sum(r => r.H) + 16 - View); } }
        List<Sess> List() { return Gw.T.Visible(Tracker.Unix(DateTime.UtcNow)); }

        void Lay()
        {
            if (Collapsed) return;
            if (Tab == 0) foreach (Sess s in List().Take(MaxRows)) { Sess k = s; Hits.Add(new Hit { R = field.Bounds(s.Id, W), Label = s.Id, Do = delegate { Picked(k); } }); }
            else
            {
                int y = Body + 8 - (int)scroll; Rectangle view = new Rectangle(0, Body, W, View);
                foreach (Row r in rows)
                {
                    if (r.Do != null)
                    {
                        Rectangle b = r.Btn != "" ? new Rectangle(W - 16 - (int)He.Width(r.Btn, He.MonoB) - 18, y, (int)He.Width(r.Btn, He.MonoB) + 18, 22) : new Rectangle(8, y, W - 20, r.H);
                        Rectangle seen = Rectangle.Intersect(b, view); if (seen.Height > 8) Hits.Add(new Hit { R = seen, Label = "row:" + r.Btn + r.Text, Do = r.Do });
                    }
                    y += r.H;
                }
            }
            if (Ir.Known) LayStrip();
            for (int i = 0; i < Tabs.Length; i++) { int n = i; Hits.Add(new Hit { R = TabAt(i), Label = "tab" + i, Do = delegate { Go(n); } }); }
            int w = (int)He.Width(He.T.Label.ToUpperInvariant(), He.Small) + 28, f = H - 25;
            Hits.Add(new Hit { R = new Rectangle(W - 14 - w, f, w, 18), Label = "theme", Do = delegate { NextTheme(); } });
            Hits.Add(new Hit { R = new Rectangle(W - 20 - w - 46, f, 46, 18), Label = "sound", Do = delegate { ToggleSound(); } });
            Hits.Add(new Hit { R = new Rectangle(W - 26 - w - 46 - 38, f, 38, 18), Label = "ask", Do = delegate { Ask(); } });
            Hits.Add(new Hit { R = new Rectangle(W - 32 - w - 46 - 38 - 38, f, 38, 18), Label = "set", Do = delegate { Settings(); } });
        }
        void LayStrip()
        {
            int y = HeadH + 8;
            if (Ir.State == "off") Hits.Add(new Hit { R = new Rectangle(W - 14 - 96, y, 96, 26), Label = "START IRIS", Style = 1, Do = Ir.Start });
            if (Ir.State == "off") Hits.Add(new Hit { R = new Rectangle(8, y, W - 14 - 96 - 16, 26), Label = "devices", Do = delegate { PickDevice(); } });
            if (Ir.State == "recording" || Ir.State == "paused")
            {
                Hits.Add(new Hit { R = new Rectangle(W - 14 - 54, y, 54, 26), Label = "STOP", Do = delegate { Ir.Send("stop", null); } });
                bool p = Ir.State == "paused"; Hits.Add(new Hit { R = new Rectangle(W - 14 - 54 - 72, y, 66, 26), Label = p ? "RESUME" : "PAUSE", Style = p ? 1 : 0, Do = delegate { Ir.Send(p ? "resume" : "pause", null); } });
                Hits.Add(new Hit { R = new Rectangle(8, y, W - 14 - 54 - 72 - 16, 26), Label = "devices", Do = delegate { PickDevice(); } });
            }
        }
        Rectangle TabAt(int i) { int w = (W - 16) / Tabs.Length; return new Rectangle(8 + i * w, HeadH + StripH, w, TabH); }
        public void Go(int tab) { if (tab == Tab) return; Tab = tab; scroll = scrollTo = 0; clock.Interval = 15; Build(); Moved(); }

        /* ---- what the text tabs say ---- */
        void Put(string text, Font f, string tone, int x, int h, string time = "", bool dot = false)
        {
            bool one = true;
            foreach (string l in He.Wrap(Px.Prose(text), f, Wide - x - 20)) { rows.Add(new Row { Text = l, F = f, Tone = tone, X = x, H = h, Time = one ? time : "", Dot = one && dot }); one = false; }
        }
        void Space(int h, bool rule = false) { rows.Add(new Row { H = h, Rule = rule }); }
        void Fill()
        {
            rows = new List<Row>();
            if (Tab == 1) FillToday(); else if (Tab == 2) FillMom(); else if (Tab == 3) FillJobs(); else if (Tab == 4) FillUsage();
        }
        void Trouble() { if (Ir.Errors.Count > 0) { Put("Summary is on hold: " + string.Join(", ", Ir.Errors) + ". It tries again by itself.", He.Prose, "!", 14, 18); Space(10); } }
        void FillToday()
        {
            if (!Ir.Known) { Put("Iris is not set up on this computer.", He.Prose, "2", 14, 18); return; }
            Trouble();
            foreach (Bullet b in Ir.Today) { Put(b.Text, He.Prose, "1", 72, 18, b.Start, true); Space(7); }
            if (Ir.Today.Count == 0 && Ir.Errors.Count == 0) Put(Ir.Last != "" ? "No work found in today's recording yet." : "Nothing recorded today. Start Iris when you are ready.", He.Prose, "2", 14, 18);
        }
        void FillMom()
        {
            if (!Ir.Known) { Put("Iris is not set up on this computer.", He.Prose, "2", 14, 18); return; }
            Trouble();
            if (Ir.Pending.Count > 0) { Put("Meeting from " + string.Join(", ", Ir.Pending) + ": the MoM follows once it is over and processed.", He.Prose, "2", 14, 18); Space(10); }
            int n = 0; List<Todo> mine = Ir.Tasks.Shown;
            if (mine.Count > 0)
            {
                n++; int open = Ir.Tasks.Open.Count(); Put("MY ACTIONS" + (open > 0 ? "" : ", ALL DONE"), He.SmallB, "a", 14, 20);
                foreach (Todo d in mine)
                {
                    Todo k = d; bool veil = k.Private && !shown.Contains(k.Meeting), done = k.Done != "", one = true; string from = k.Meeting;
                    Action act = delegate { if (veil) shown.Add(from); else Ir.Tasks.Tick(k); Build(); };
                    foreach (string l in He.Wrap(veil ? "Private task, click to show" : Px.Prose(k.Text), He.Prose, Wide - 38 - 20)) { rows.Add(new Row { Text = l, F = He.Prose, Tone = done ? "3" : "1", X = 38, H = 18, Glyph = one ? (done ? "tick" : "open") : "", Do = act }); one = false; }
                    DateTime day; string when = DateTime.TryParse(k.Day, out day) && day.Date != DateTime.Today ? ", " + day.ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture) : "";
                    rows.Add(new Row { Text = He.Fit((veil ? "Private meeting" : k.Title) + when, He.Small, Wide - 60), F = He.Small, Tone = "3", X = 38, H = 21 });
                }
            }
            foreach (Meeting m in Ir.Moms)
            {
                if (n++ > 0) Space(13, true);
                bool veil = m.Private && !shown.Contains(m.Id); string id = m.Id;
                Action flip = delegate { if (!shown.Remove(id)) shown.Add(id); Build(); };
                rows.Add(new Row { Text = He.Fit(veil ? "Private meeting" : m.Title, He.Name, Wide - 130), F = He.Name, Tone = "1", Right = m.Start + "-" + m.End, H = 22, Do = m.Private ? flip : null });
                if (veil) { Put("Click to show", He.Small, "a", 14, 18); continue; }
                foreach (string p in m.Points) Put(p, He.Prose, "2", 26, 18, "", true);
                if (m.Decisions.Count > 0) { Space(5); Put("DECIDED", He.SmallB, "a", 14, 18); foreach (string p in m.Decisions) Put(p, He.Prose, "1", 26, 18, "", true); }
                if (m.Actions.Count > 0) { Space(5); Put("ACTIONS", He.SmallB, "a", 14, 18); foreach (string p in m.Actions) Put(p, He.Prose, "1", 26, 18, "", true); }
                if (m.Missing > 0) { Space(4); Put(m.Missing + " min of this meeting failed to process.", He.Small, "!", 14, 18); }
                Space(4); string file = m.Private ? Ir.PrivateFile : Ir.MomFile;
                rows.Add(new Row { Text = "OPEN MARKDOWN", F = He.SmallB, Tone = "a", H = 20, Do = delegate { Open(file); } });
            }
            if (n == 0 && Ir.Pending.Count == 0 && Ir.Errors.Count == 0) Put("No finished meeting yet today.", He.Prose, "2", 14, 18);
        }
        public static string Usd(double v) { return "$" + v.ToString(v < 100 ? "0.00" : "0", System.Globalization.CultureInfo.InvariantCulture); }
        static string Until(DateTime t) { return t.Date == DateTime.Today ? t.ToString("HH:mm") : t.ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture); }
        // Money first, then the subscriptions. Bars always show the share used.
        void FillUsage()
        {
            if (Ir.Known)
            {
                bool has = Ir.Spend >= 0;
                rows.Add(new Row { Text = "LiteLLM", F = He.Name, Tone = "1", H = 20, Right = has ? Usd(Ir.Spend) + (Ir.Budget > 0 ? " / " + Usd(Ir.Budget) : "") : "unknown" });
                if (has && Ir.Budget > 0) rows.Add(new Row { H = 20, Meter = Ir.Spend / Ir.Budget });
                string note = "Iris today " + Usd(Ir.Cost) + (Ir.SpendReset > DateTime.Now ? ", resets " + Ir.SpendReset.ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture) : "");
                Put(note, He.Small, "3", 14, 17);
                if (Ir.SpendError != "") Put(Ir.SpendError + (has ? ", figure from " + Ir.SpendAt.ToString("d MMM HH:mm", System.Globalization.CultureInfo.InvariantCulture) : ""), He.Small, "!", 14, 17);
                Space(13, true);
            }
            foreach (Plan p in Quota.Plans)
            {
                rows.Add(new Row { Text = p.Name, F = He.Name, Tone = "1", H = 22, Right = p.Windows.Count > 0 ? "used, resets" : Quota.Busy ? "checking" : "" });
                foreach (Window w in p.Windows)
                {
                    bool over = w.Reset != DateTime.MinValue && w.Reset <= DateTime.Now; // the window has turned over since the last look
                    rows.Add(new Row { Text = He.Fit(w.Label, He.Small, 66), F = He.Small, Tone = "2", H = 21, Meter = over ? 0 : w.Used, MX = 84, MW = 150, Right = over ? "reset" : Math.Round(w.Used * 100) + "%" + (w.Reset == DateTime.MinValue ? "" : ", " + Until(w.Reset)) });
                }
                foreach (Window w in p.Windows.Where(x => x.Out > DateTime.Now && x.Out < x.Reset)) Put(w.Label + " runs out around " + (w.Out.Date == DateTime.Today ? w.Out.ToString("HH:mm") : w.Out.ToString("ddd d MMM", System.Globalization.CultureInfo.InvariantCulture)) + " at this pace", He.Small, "!", 14, 17);
                if (p.Problem != "") Put(p.Problem + (p.Windows.Count > 0 ? ", figure from " + Until(p.At) : ""), He.Small, "!", 14, 17);
                Space(13, true);
            }
            if (Quota.Plans.Count > 0) rows.Add(new Row { Text = Quota.Busy ? "Checking" : "Checked every 30 min", F = He.Small, Tone = "3", H = 22, Btn = Quota.Busy ? "" : "REFRESH", Do = Quota.Busy ? (Action)null : Quota.Refresh });
            if (rows.Count == 0) Put("No accounts set up yet.", He.Prose, "2", 14, 18);
        }
        void FillJobs()
        {
            foreach (Job j in Ir.Jobs)
            {
                bool act = j.Act != "" && j.Do != null;
                rows.Add(new Row { Text = He.Fit(j.Name, He.Name, Wide - 40 - 80), F = He.Name, Tone = j.State == "idle" ? "2" : "1", X = 38, H = 20, Glyph = j.State, Right = act ? "" : j.Right, Btn = act ? j.Act : "", Do = act ? j.Do : null });
                List<string> l = He.Wrap(Px.Prose(j.Line), He.Small, Wide - 38 - 20); if (l.Count > 2) { l = l.Take(2).ToList(); l[1] = He.Fit(l[1] + " ......", He.Small, Wide - 60); }
                foreach (string s in l) rows.Add(new Row { Text = s, F = He.Small, Tone = j.State == "fail" ? "!" : "3", X = 38, H = 16 });
                Space(9);
            }
        }

        public void Build()
        {
            int n = Math.Min(MaxRows, List().Count);
            // Every tab has the same height, so the tabs never move under the cursor.
            int h = Collapsed ? HeadH : Math.Max(HeliosList.Height(n), Body + MinBody + HeliosList.Foot);
            bool changed = h != H; Fill(); SetSize(Wide, h); scroll = Math.Min(scroll, Reach); scrollTo = Math.Min(scrollTo, Reach); Fresh(Lay);
            if (changed) Place();
            Invalidate();
        }

        public void Place()
        {
            if (AnchorX == int.MinValue)
            {
                Rectangle p = Screen.PrimaryScreen.WorkingArea; AnchorX = p.Right - Wide * K - 14; AnchorY = p.Bottom - 14; FromBottom = true;
            }
            Rectangle a = Screen.FromPoint(new Point(AnchorX + Wide * K / 2, FromBottom ? AnchorY - 10 : AnchorY + 10)).WorkingArea;
            int x = Math.Max(a.X, Math.Min(AnchorX, a.Right - W * K)), y = FromBottom ? AnchorY - H * K : AnchorY;
            Location = new Point(x, Math.Max(a.Y, Math.Min(y, a.Bottom - H * K)));
            Relayout();
        }

        /* ---- drawing ---- */
        static Color Tone(string k) { Skin t = He.T; return k == "1" ? t.Fg : k == "3" ? t.Fg3 : k == "a" ? t.Accent : k == "!" ? t.Tension : t.Fg2; }
        public override void Draw(Graphics g)
        {
            Skin t = He.T; List<Sess> all = List(), list = all.Take(MaxRows).ToList(); double ms = (DateTime.Now - DateTime.Today).TotalMilliseconds;
            int wait = all.Count(s => s.Status == "waiting"), work = all.Count(s => s.Active) - wait, done = all.Count(s => s.Unseen); bool rec = Ir.State == "recording";
            g.Clear(t.Bg); if (!Collapsed && Tab == 0) He.Field(g, W, H, field.Mouse.X, field.Mouse.Y, field.Lens);
            if (!Collapsed && Tab != 0) DrawRows(g, ms);
            He.Fill(g, t.Muted, 0, 0, W, HeadH); if (!Collapsed) He.Fill(g, t.Border, 0, HeadH - 1, W, 1);
            Color hot = wait > 0 ? t.Tension : Gw.State != "online" ? t.Fg3 : t.Accent; bool beat = wait > 0 && Motion && ms % 900 < 450;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (SolidBrush b = new SolidBrush(He.A(hot, beat ? 0.4 : 1))) g.FillEllipse(b, 14, 14, 6, 6);
            g.SmoothingMode = SmoothingMode.None;
            float x = He.Track(g, "VIZOR", He.MonoB, t.Fg, 30, 9, 1.4f);
            string sum = wait > 0 ? wait + (wait == 1 ? " NEEDS YOU" : " NEED YOU") : Gw.State == "connecting" ? "CONNECTING" : Gw.State == "offline" ? "HERMES OFF" : work > 0 ? work + " WORKING" : done > 0 ? done + " DONE" : "ALL QUIET";
            int sw = (int)He.Width(sum, He.Small) + 14; Rectangle pill = new Rectangle(W - 34 - sw, 8, sw, 18);
            He.Box(g, pill, wait > 0 ? He.Mix(t.Muted, t.Tension, 0.14) : t.Muted, wait > 0 ? t.Tension : t.Strong); He.Text(g, sum, He.Small, wait > 0 ? t.Tension : t.Fg, pill.X + 7, 10);
            if (Collapsed && Ir.Live) He.Text(g, rec ? "REC " + Span() : "IRIS " + Ir.State.ToUpperInvariant(), He.Small, rec ? t.Accent : t.Fg2, x + 8, 10);
            for (int i = 0; i < 4; i++) { int y = Collapsed ? 19 - i : 15 + i; He.Fill(g, t.Fg3, W - 25 + i, y, 1, 1); He.Fill(g, t.Fg3, W - 19 - i, y, 1, 1); }
            if (!Collapsed)
            {
                DrawStrip(g, ms); DrawTabs(g);
                if (Tab == 0)
                {
                    if (list.Count == 0) He.Text(g, Gw.State == "online" ? "No sessions. Open one, it joins here." : Gw.State == "offline" ? "Hermes gateway is off. Retrying." : "Finding your gateway", He.Prose, t.Fg2, 16, Body + 8);
                    field.Draw(g, W, H, list, 1);
                }
                DrawFoot(g, all.Count);
            }
            Edge(g, W, H, hot);
        }
        string Span() { TimeSpan s = DateTime.Now - Ir.Since; return (s.TotalHours >= 1 ? (int)s.TotalHours + ":" : "") + s.Minutes.ToString("00") + ":" + s.Seconds.ToString("00"); }
        void DrawStrip(Graphics g, double ms)
        {
            Skin t = He.T; He.Fill(g, t.Surface, 0, HeadH, W, StripH); string s = Ir.State; bool rec = s == "recording", bad = Ir.Problem != "";
            Color c = bad ? t.Tension : rec ? t.Accent : t.Fg3;
            He.Glyph(g, bad ? "fail" : s == "starting" || s == "finishing" || rec ? "run" : "idle", c, 14, HeadH + 15, Motion ? ms : 0);
            string head = !Ir.Known ? "Iris is not set up" : rec ? "Recording " + Span() : s == "paused" ? "Paused" : s == "starting" ? "Starting" : s == "finishing" ? "Finishing" : s == "unsaved" ? "Not saved" : "Iris is off";
            string line = !Ir.Known ? "" : bad ? Ir.Problem : s == "starting" ? "opening the audio devices" : s == "finishing" ? "processing the last " + Math.Max(1, Ir.Waiting) + " min" : rec || s == "paused" ? (Ir.Waiting > 0 ? Ir.Waiting + " min queued" : "up to date") : Ir.Last != "" ? "last recorded " + Ir.Last : "nothing today";
            float room = W - 36 - (s == "off" ? 120 : rec || s == "paused" ? 146 : 12);
            Hit dev = Hits.FirstOrDefault(h => h.Label == "devices");
            He.Text(g, He.Fit(head, He.Name, room), He.Name, dev != null && Over == dev ? t.Accent : t.Fg, 36, HeadH + 4); He.Text(g, He.Fit(line, He.Small, room), He.Small, bad ? t.Tension : t.Fg3, 36, HeadH + 22);
            foreach (Hit h in Hits) if (h.Label == "START IRIS" || h.Label == "STOP" || h.Label == "PAUSE" || h.Label == "RESUME") Button(g, h);
        }
        void DrawTabs(Graphics g)
        {
            Skin t = He.T; He.Fill(g, t.Muted, 0, HeadH + StripH, W, TabH); He.Fill(g, t.Border, 0, HeadH + StripH, W, 1); He.Fill(g, t.Border, 0, HeadH + StripH + TabH - 1, W, 1);
            for (int i = 0; i < Tabs.Length; i++)
            {
                Rectangle r = TabAt(i); bool on = i == Tab, alarm = i == 3 && Ir.Alarm || i == 4 && Quota.Alarm; Hit h = Hits.FirstOrDefault(q => q.Label == "tab" + i);
                int due = Ir.Tasks.Open.Count(), count = due > 0 ? due : Ir.Moms.Count; string n = i == 2 && count > 0 ? " " + count : ""; float tw = He.Width(Tabs[i], He.SmallB) + He.Width(n, He.Small), x = r.X + (r.Width - tw) / 2;
                He.Text(g, Tabs[i], He.SmallB, on ? t.Fg : h != null && Over == h ? t.Accent : t.Fg3, x, r.Y + 7); He.Text(g, n, He.Small, t.Accent, x + He.Width(Tabs[i], He.SmallB), r.Y + 7);
                if (alarm) He.Fill(g, t.Tension, x + tw + 4, r.Y + 12, 4, 4);
                if (on) He.Fill(g, t.Accent, r.X + 6, r.Bottom - 2, r.Width - 12, 2);
            }
        }
        void DrawRows(Graphics g, double ms)
        {
            Skin t = He.T; int y = Body + 8 - (int)scroll; GraphicsState st = g.Save(); g.SetClip(new Rectangle(0, Body - 8, W, View + 8));
            foreach (Row r in rows)
            {
                if (y + r.H > Body - 8 && y < Body + View)
                {
                    Hit h = r.Do == null ? null : Hits.FirstOrDefault(q => q.Do == r.Do);
                    if (r.Rule) He.Fill(g, t.Border, 14, y + r.H / 2, W - 28, 1);
                    if (r.Meter >= 0) He.Meter(g, new Rectangle(r.MX, y + 3, r.MW > 0 ? r.MW : W - 28, 13), Math.Min(1, r.Meter), r.Meter > 0.9 ? t.Tension : t.Accent);
                    if (r.Time != "") He.Text(g, r.Time, He.Small, t.Fg3, 14, y + 1);
                    if (r.Dot) He.Fill(g, t.Accent, r.X - 11, y + 7, 3, 3);
                    if (r.Glyph != "") He.Glyph(g, r.Glyph == "ok" ? "done" : r.Glyph, r.Glyph == "fail" ? t.Tension : r.Glyph == "idle" || r.Glyph == "tick" ? t.Fg3 : t.Accent, 14, y + 4, Motion ? ms : 0);
                    if (r.Text != "") He.Text(g, r.Text, r.F, h != null && Over == h && r.Btn == "" ? t.Accent : Tone(r.Tone), r.X, r.MW > 0 ? y + 3 : y);
                    if (r.Right != "") He.Text(g, r.Right, He.Small, t.Fg3, W - 18 - He.Width(r.Right, He.Small), y + 3);
                    if (r.Btn != "" && h != null) { int bw = (int)He.Width(r.Btn, He.MonoB) + 18; Hit b = new Hit { R = new Rectangle(W - 16 - bw, y, bw, 22), Label = r.Btn }; if (Over == h) Over = b; Button(g, b); if (Over == b) Over = h; }
                }
                y += r.H;
            }
            g.Restore(st);
            if (Reach > 0) { double part = View / (Reach + View); He.Fill(g, t.Strong, W - 7, (float)(Body + (View - 8) * scroll / (Reach + View)), 2, (float)(View * part)); }
        }
        void DrawFoot(Graphics g, int count)
        {
            Skin t = He.T; int y = H - HeliosList.Foot; He.Fill(g, t.Muted, 0, y, W, HeliosList.Foot); He.Fill(g, t.Border, 0, y, W, 1);
            // What the gateway key has used, or what Iris used today while that is unknown.
            string a = Ir.Spend >= 0 ? Usd(Ir.Spend) : Ir.Known && Ir.Cost > 0 ? Usd(Ir.Cost) : count.ToString(), b = Ir.Spend >= 0 ? "LLM" : Ir.Known && Ir.Cost > 0 ? "TODAY" : count == 1 ? "SESSION" : "SESSIONS";
            He.Text(g, a, He.SmallB, t.Accent, 14, H - 23); He.Text(g, b, He.Small, t.Fg3, 14 + He.Width(a + " ", He.SmallB), H - 23);
            foreach (Hit h in Hits.Where(q => q.Label == "theme" || q.Label == "sound" || q.Label == "ask" || q.Label == "set"))
            {
                He.Box(g, h.R, t.Surface, Over == h ? t.Accent : t.Strong); Color c = Over == h ? t.Fg : t.Fg2;
                if (h.Label == "ask") He.Text(g, "ASK", He.SmallB, Over == h ? t.Fg : t.Accent, h.R.X + (h.R.Width - He.Width("ASK", He.SmallB)) / 2, h.R.Y + 2);
                else if (h.Label == "set") He.Text(g, "SET", He.Small, c, h.R.X + (h.R.Width - He.Width("SET", He.Small)) / 2, h.R.Y + 2);
                else if (h.Label == "theme") { He.Fill(g, t.Accent, h.R.X + 7, h.R.Y + 6, 6, 6); He.Text(g, t.Label.ToUpperInvariant(), He.Small, c, h.R.X + 19, h.R.Y + 2); }
                else
                {
                    int[] vu = { 4, 8, 5, 7 }; for (int i = 0; i < 4; i++) { int v = Px.Sound ? vu[i] : 2; He.Fill(g, Px.Sound ? t.Accent : t.Fg3, h.R.X + 7 + i * 3, h.R.Y + 13 - v, 2, v); }
                    He.Text(g, Px.Sound ? "SFX" : "OFF", He.Small, Px.Sound || Over == h ? c : t.Fg3, h.R.X + 21, h.R.Y + 2);
                }
            }
        }
        public static void Edge(Graphics g, int w, int h, Color hot)
        {
            He.Brackets(g, new Rectangle(0, 0, w, h), He.T.Strong, Math.Max(w, h)); He.Brackets(g, new Rectangle(0, 0, w, h), He.A(hot, 0.9), 12);
        }
        public static string Ago(double s) { return s < 60 ? Math.Max(0, (int)s) + "s" : s < 3600 ? (int)(s / 60) + "m" : s < 86400 ? (int)(s / 3600) + "h" : (int)(s / 86400) + "d"; }

        /* ---- mouse ---- */
        protected override void OnVisibleChanged(EventArgs e) { clock.Enabled = Visible; base.OnVisibleChanged(e); }
        protected override void OnMouseWheel(MouseEventArgs e) { if (Tab != 0 && !Collapsed) { scrollTo = Math.Max(0, Math.Min(Reach, scrollTo - e.Delta * 0.6)); clock.Interval = 15; } base.OnMouseWheel(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && e.Y < HeadH * K && Down == null) { dragging = true; moved = false; grab = e.Location; }
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging)
            {
                if (!moved && Math.Abs(e.X - grab.X) + Math.Abs(e.Y - grab.Y) < 5) return;
                moved = true; Location = new Point(Left + e.X - grab.X, Top + e.Y - grab.Y); Relayout(); return;
            }
            base.OnMouseMove(e);
            if (e.Y < HeadH * K) Cursor = Cursors.Hand;
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (dragging)
            {
                dragging = false;
                if (moved)
                {
                    Rectangle a = Screen.FromRectangle(Bounds).WorkingArea;
                    FromBottom = Top + Height / 2 > a.Y + a.Height / 2; AnchorX = Left; AnchorY = FromBottom ? Top + Height : Top; Place(); Moved();
                }
                else { Collapsed = !Collapsed; Build(); Moved(); }
            }
            base.OnMouseUp(e);
        }
    }
}
