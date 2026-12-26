using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Vizor.Deck
{
    // The bridge in the middle of ORBIT: every session, the quota, the queue and the network in one room.
    // Everything in it is real and live. Things are placed where they stand on the screen at rest plus a depth, so one camera can fly in, and lean with the mouse.
    class Bridge
    {
        class Seat { public Sess S; public double X, Y, Z = 3, Q, Size, Gone, Age, Lift = -1, TX, TY, TZ, TQ; public bool Set, Side; public float Room; public PointF P; public float Rad; public RectangleF Box; }
        class Bay { public Chore C; public bool Now; public double X, Y, High, TX, TY, TH, Size, Gone; public bool Set; public RectangleF Box; }
        class Tube { public Plan Of; public Window W; public bool First; public RectangleF Box; }   // what is left of one limit, a thin line in the head of the room
        class Mote { public double X, Y, W, P; }

        public Gateway Gw; public Quota Fuel; public Net Air; public Queue Jobs; public Action NewTask = delegate { }; public Action<Sess> Card = delegate { }, Dive = delegate { }; public Action Closed = delegate { };
        public Func<Prompt, string, Task> Answer; public Func<double> Now; public bool Covered;   // Covered: a city lies over the room
        readonly Lounge host; Rectangle R; Light pic; float[] low; int[] map, still; string stillKey = ""; int mapW, mapH; PointF mapAt;
        readonly List<Seat> seats = new List<Seat>(); readonly List<Bay> bays = new List<Bay>(); readonly List<Tube> tubes = new List<Tube>(); readonly List<Mote> motes = new List<Mote>(); readonly List<Hit> mine = new List<Hit>(); readonly HashSet<string> known = new HashSet<string>();
        double flipped = -9; char mode = 'm'; double t, from = 1, time, lean, dip, floor, wall, red, storm, dust, spin, bolt = 9, drawn, lastLog, speed; bool fresh, late, first; Point mouse; int more;
        Sess picked, front; Chore chosen; bool pickedAsks, pickedHad; Prompt asked; double askedAt, armedAt = -9; int scroll; string sent = "", laid = ""; int nudge; List<string> lines = new List<string>(), whyText = new List<string>(); string linesKey = "", whyKey = "";

        public Bridge(Lounge l)
        {
            host = l; System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew(); Now = () => w.Elapsed.TotalSeconds; Answer = (p, v) => Gw.Answer(p, v);
            Random r = new Random(5); for (int i = 0; i < 170; i++) motes.Add(new Mote { X = r.NextDouble(), Y = r.NextDouble(), W = 0.3 + 0.7 * r.NextDouble(), P = r.NextDouble() });
        }
        public bool On { get { return mode != 'm'; } }
        public bool Flying { get { return mode == 'i' || mode == 'o'; } }
        public bool Inside { get { return mode == 'c'; } }
        public bool Leaving { get { return mode == 'o'; } }

        /* ---- in and out ---- */
        const double InSecs = 1.3, OutSecs = 0.8, Core = 23;
        public void Open(Rectangle r)
        {
            R = r; mode = 'i'; t = 0; from = 1; fresh = true; late = false; first = true; lastLog = 0; Forget(); known.Clear(); lean = dip = 0; storm = Bad ? 1 : 0; dust = Thick ? 1 : 0; Step(0); red = Asking ? 1 : 0; if (!Lounge.Moves) Skip();
        }
        void Forget() { picked = front = null; chosen = null; pickedAsks = false; asked = null; sent = ""; scroll = 0; linesKey = whyKey = ""; armedAt = -9; seats.Clear(); bays.Clear(); tubes.Clear(); mine.Clear(); floor = wall = 0; }
        public void Skip() { if (mode == 'o') { Drop(); Closed(); return; } if (mode == 'i') { mode = 'c'; t = 0; } }
        public void Back() { if (mode != 'i' && mode != 'c') return; from = U; mode = 'o'; t = 0; fresh = true; late = false; asked = null; if (!Lounge.Moves) Skip(); }
        public void Drop() { mode = 'm'; Covered = false; Forget(); known.Clear(); }
        public void Shut() { Drop(); if (pic != null) pic.Dispose(); pic = null; map = still = null; low = null; stillKey = ""; }
        public bool Released { get { return pic == null && map == null && still == null && low == null && mode == 'm' && seats.Count + bays.Count + tubes.Count + mine.Count == 0; } }
        static double E(double x) { x = He.Clamp(x); return x * x * x * (x * (6 * x - 15) + 10); }
        // Eases, and is really there at the end: the kept picture of the room must not lag behind by a hair.
        static double Glide(double a, double b, double rate, double dt, double near) { a = He.Ease(a, b, rate, dt); return Math.Abs(b - a) < near ? b : a; }
        static double Mix(double a, double b, double k) { return a + (b - a) * k; }
        double U { get { return mode == 'i' ? E((t - 0.16) / 1.12) : mode == 'o' ? from * (1 - E(t / OutSecs)) : 1; } }
        // A new picture of the map is needed: at the start, and again when the way out is nearly over.
        public bool Wants { get { bool w = fresh; if (mode == 'o' && !late && U < 0.3) { late = true; w = true; } return w && mode != 'c'; } }
        public void Map(Bitmap b, PointF at)
        {
            fresh = false; mapW = b.Width; mapH = b.Height; mapAt = at; if (map == null || map.Length != mapW * mapH) map = new int[mapW * mapH];
            BitmapData d = b.LockBits(new Rectangle(0, 0, mapW, mapH), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb); try { for (int y = 0; y < mapH; y++) Marshal.Copy(new IntPtr(d.Scan0.ToInt64() + (long)y * d.Stride), map, y * mapW, mapW); } finally { b.UnlockBits(d); }
        }

        /* ---- who is here ---- */
        bool Online { get { return Gw != null && Gw.State == "online"; } }
        bool Bad { get { return Air != null && Air.Bad != ""; } }
        bool Thick { get { return Air != null && Air.Bad == "" && Air.Slow; } }
        static bool Asks(Sess s) { return s.Prompts.Count > 0 || s.Status == "waiting"; }
        static DateTime Since(Sess s) { return s.Prompts.Count > 0 ? s.Prompts.Min(p => p.Seen) : s.AskedAt; }
        // Who waits for an answer comes first, the longest wait in front; the others as in the widget.
        List<Sess> Crew()
        {
            if (Gw == null) return new List<Sess>(); List<Sess> l = Gw.T.Visible(Tracker.Unix(DateTime.UtcNow)); foreach (Sess s in Gw.T.All.Values) if (s.Prompts.Count > 0 && !l.Contains(s)) l.Add(s);
            return l.Where(Asks).OrderBy(s => s.Prompts.Count > 0 ? 0 : 1).ThenBy(Since).Concat(l.Where(s => !Asks(s))).ToList();
        }
        List<Sess> crew = new List<Sess>();
        bool Asking { get { return crew.Any(Asks); } }
        bool Here(Sess s) { Sess o; return s != null && Gw != null && Gw.T.All.TryGetValue(s.Id, out o) && o == s; }
        // Whose question is on show. It stays until it is answered, also when an older one turns up.
        Sess Host_
        {
            get
            {
                if (chosen != null) return null; if (picked != null) return Asks(picked) && Here(picked) ? picked : null; if (front != null && front.Prompts.Count > 0 && Here(front)) return front;
                return crew.FirstOrDefault(s => s.Prompts.Count > 0) ?? crew.FirstOrDefault(Asks);
            }
        }
        bool Ready { get { return (mode == 'c' || mode == 'i' && U > 0.97) && !Covered; } }
        public Prompt Question { get { Sess s = Ready ? Host_ : null; return s == null ? null : s.Prompts.FirstOrDefault(); } }
        public bool Young { get { return Now() - askedAt < 0.6; } }   // a click that was meant for the question before must not answer this one
        public void Choose(Prompt p, string value)
        {
            if (p == null || p != asked || p != Question || p.Kind != "approval" || p.Sending || Young || !p.Choices.Contains(value)) return; sent = p.Id; front = Host_;
            Answer(p, value).ContinueWith(x => Log.Write("bridge answer: " + x.Exception.InnerException.GetType().Name), TaskContinuationOptions.OnlyOnFaulted);
        }
        void Pick(Sess s) { chosen = null; picked = s; pickedAsks = s != null && Asks(s); pickedHad = false; scroll = 0; armedAt = -9; }
        void Pick(Chore c) { picked = null; chosen = c; scroll = 0; armedAt = -9; }
        void Next() { List<Sess> l = crew.Where(s => s.Prompts.Count > 0).ToList(); if (l.Count == 0) return; int i = l.IndexOf(Host_); Pick(l[(i + 1) % l.Count]); }
        public bool Armed { get { return Now() - armedAt < 4; } }
        // The first click asks, the second one a moment later removes; a double click is one click.
        void Remove(Chore c) { if (Jobs == null || !Jobs.Waiting.Contains(c)) return; if (!Armed) { armedAt = Now(); return; } if (Now() - armedAt < 0.5) return; armedAt = -9; chosen = null; Jobs.Remove(c); }

        /* ---- where things stand, in units from the corner of the page ---- */
        const double Zf = 10, Zt = 3.2; const int Top = 52;
        double W { get { return Math.Max(1, R.Width); } }
        double H { get { return Math.Max(1, R.Height); } }
        double Aside { get { return Math.Max(176, Math.Min(400, W * 0.25)); } }
        double Low { get { return Top + Math.Max(84, Math.Min(300, H * 0.2)); } }   // the lower edge of the window
        const int Edge = 10;
        double CX { get { return (Edge + W - Aside) / 2; } }
        double CY { get { return (Top + Low) / 2; } }
        double HalfW { get { return Mid / 2 - 6; } }
        double F { get { return W * 0.92; } }
        double Diag { get { return 0.62 * Math.Sqrt(W * W + H * H); } }
        double Mid { get { return W - Aside - Edge; } }
        double TableY { get { return Seen(floor); } }
        double Seen(double end) { double r = Math.Min(Mid * 0.44, (end - Low) * 1.25); return CY + (end - CY - 14 - (end - Low) * 0.02) * (1 - r / F); }   // so that its front edge is still on the page
        double TableR { get { return Math.Min(Mid * 0.44, (floor - Low) * 1.25); } }

        double ox, oy, oz, vx, vy, k = 1, rho;   // the camera: shift, way back, vanishing point; real pixels per unit
        void Aim()
        {
            double u = U; rho = Math.Exp(Mix(Math.Log(Core), Math.Log(Diag), u)); oz = 1 - Diag / rho; if (mode == 'c') { oz = 0; rho = Diag; } double c = E(u * 1.25); vx = Mix(mapAt.X, CX, mode == 'c' ? 1 : c); vy = Mix(mapAt.Y, CY, mode == 'c' ? 1 : c); ox = lean * 30 * u; oy = dip * 15 * u;
        }
        PointF At(double x, double y, double z) { double q = Math.Max(0.02, z - oz); return new PointF((float)((vx + ((x - CX) * z - ox) / q) * k), (float)((vy + ((y - CY) * z - oy) / q) * k)); }
        double Scale(double z) { return z / Math.Max(0.02, z - oz) * k; }
        // A point of the room itself: X and Y as they would be at depth 1.
        PointF Room(double x, double y, double z) { double q = Math.Max(0.02, z - oz); return new PointF((float)((vx + (x - ox) / q) * k), (float)((vy + (y - oy) / q) * k)); }
        PointF OnPage(PointF p) { return new PointF((float)(R.X + p.X / k), (float)(R.Y + p.Y / k)); }

        /* ---- the panel at the bottom ---- */
        class Plate { public char Kind; public Rectangle Box, Text; public int Rows, More, WhyY, ButtonY, ErrorY; public List<string> Why = new List<string>(), Error = new List<string>(); }   // q question, s session, c task
        Plate Set()
        {
            if (!Ready) return null; Plate b = new Plate(); int w = (int)Math.Max(300, Math.Min(640, W - 24)), y; Sess s = Host_;
            if (s == null)
            {
                if (picked != null) { b.Kind = 's'; y = picked.Steps.Count > 0 ? 88 : 66; }
                else if (chosen != null) { b.Kind = 'c'; Wrap("c" + w + chosen.Text, Px.Prose(chosen.Text), He.Prose, w - 30); b.Rows = Math.Min(3, lines.Count); b.Text = new Rectangle(14, 40, w - 28, b.Rows * 18); y = 40 + b.Rows * 18 + 2; b.More = lines.Count > b.Rows ? y : 0; if (b.More > 0) y += 18; b.WhyY = y; y += 24; }
                else return null;
            }
            else
            {
                Prompt p = s.Prompts.FirstOrDefault(); b.Kind = 'q'; bool ap = p != null && p.Kind == "approval"; string body = p == null ? sent != "" && s == front ? "Answer sent. Waiting for Hermes to go on." : "Asking Hermes for the question." : ap ? Px.Clean(p.Text) : Px.Prose(p.Text); Wrap("q" + w + (ap ? "m" : "p") + body, body, ap ? He.Mono : He.Prose, w - 46);
                y = 48; int most = Math.Max(3, Math.Min(16, (int)(H * 0.42 - 140) / 18)); b.Rows = Math.Min(most, lines.Count); b.Text = new Rectangle(14, y, w - 28, b.Rows * 18 + 12); y += b.Text.Height + 4; b.More = lines.Count > b.Rows ? y : 0; if (b.More > 0) y += 18;
                if (p != null && p.Why != "") { if (whyKey != w + p.Why) { whyKey = w + p.Why; whyText = He.Wrap(Px.Prose(p.Why), He.Small, w - 32); if (whyText.Count > 2) whyText = new List<string> { whyText[0], He.Fit(string.Join(" ", whyText.Skip(1).ToArray()), He.Small, w - 32) }; } b.Why = whyText; } b.WhyY = y + 1; y += b.Why.Count * 15 + 5; b.ButtonY = y;
                int n = ap ? p.Choices.Count : 0; if (p != null) y += (n > 4 ? 2 : 1) * 36; if (p != null && p.Error != "") { b.Error = He.Wrap(p.Error, He.Small, w - 32).Take(3).ToList(); b.ErrorY = y; y += b.Error.Count * 15 + 4; }
            }
            scroll = Math.Max(0, Math.Min(lines.Count - b.Rows, scroll)); int left = w <= Mid ? (int)(CX - w / 2.0) : (R.Width - w) / 2; b.Box = new Rectangle(R.X + left, R.Bottom - 10 - y, w, y); return b;
        }
        void Wrap(string key, string text, Font f, float w) { if (key == linesKey) return; linesKey = key; lines = He.Wrap(text, f, w); scroll = 0; }

        /* ---- input ---- */
        public bool Key(Keys q)
        {
            if (!On) return false; if (q == Keys.Escape) { if (Flying) Skip(); else if (picked != null || chosen != null) Pick((Sess)null); else Back(); return true; }
            if (q == Keys.Up || q == Keys.Down) { scroll += q == Keys.Up ? -1 : 1; return true; }
            if ((q == Keys.Left || q == Keys.Right) && mode == 'c') { List<Sess> l = crew.Where(s => seats.Any(x => x.S == s)).ToList(); if (l.Count > 0) { int i = l.IndexOf(picked ?? Host_); Pick(l[i < 0 ? 0 : (i + (q == Keys.Left ? l.Count - 1 : 1)) % l.Count]); } return true; }
            return q == Keys.Enter || q == Keys.Space;   // no key answers
        }
        public void Press(Point p, MouseButtons b) { if (b != MouseButtons.Left) return; if (Flying) { Skip(); return; } Plate q = Set(); if (q == null || !q.Box.Contains(p)) Pick((Sess)null); }
        public void Drag(Point p) { mouse = p; }
        public void Wheel(int delta) { scroll += delta > 0 ? -2 : 2; }
        static string Label(string c) { return c == "once" ? "ALLOW ONCE" : c == "session" ? "ALLOW THIS SESSION" : c == "always" ? "ALWAYS ALLOW" : c == "deny" ? "DENY" : c.ToUpperInvariant(); }
        public void Lay(List<Hit> hits, Rectangle r)
        {
            R = r; mine.Clear(); if (mode == 'o' || !Ready) return; Func<Rectangle, string, int, bool, Action, Hit> add = (q, l, st, off, go) => { Hit h = new Hit { R = q, Label = l, Style = st, Off = off, Do = go }; mine.Add(h); hits.Add(h); return h; };
            foreach (Seat s in seats.Where(x => x.Gone == 0 && x.Box.Width > 0)) { Sess who = s.S; add(Rectangle.Round(s.Box), "seat " + who.Id, 0, false, delegate { Pick(who); }); }
            foreach (Bay b in bays.Where(x => x.Gone == 0 && !x.Now && x.Box.Width > 0)) { Chore c = b.C; add(Rectangle.Round(b.Box), "task " + c.Id, 0, false, delegate { Pick(c); }); }
            add(new Rectangle(R.Right - 70, R.Y + 13, 56, 26), "BACK", 0, false, Back); int x0 = R.Right - (int)Aside + 6, bw = (int)Math.Min(92, (Aside - 24) / 2);
            if (Jobs != null) { add(new Rectangle(x0, R.Y + 105, bw, 24), "NEW TASK", 0, false, delegate { NewTask(); }); if (Jobs.Now != null || Jobs.Waiting.Count > 0) { bool held = Jobs.Paused; add(new Rectangle(x0 + bw + 6, R.Y + 105, bw, 24), held ? "RESUME" : "PAUSE", 0, Now() - flipped < 0.5, delegate { if (Now() - flipped < 0.5) return; flipped = Now(); if (held) Jobs.Resume(); else Jobs.Pause(); }); } }
            Plate k0 = Set(); if (k0 == null) return; Rectangle o = k0.Box; add(o, "panel", 0, true, delegate { }); int tx = o.Right - 12; Action<int, string, int, bool, Action> top = (w, l, st, off, go) => { tx -= w; add(new Rectangle(tx, o.Y + 10, w, 26), l, st, off, go); tx -= 6; };
            if (picked != null || chosen != null) top(26, "x", 0, false, delegate { Pick((Sess)null); }); int asks = crew.Count(s => s.Prompts.Count > 0); Sess q0 = Host_; if (k0.More > 0) add(new Rectangle(o.X + 14, o.Y + k0.More, o.Width - 28, 18), "scroll", 0, false, delegate { scroll = scroll + k0.Rows >= lines.Count ? 0 : scroll + k0.Rows - 1; });
            if (k0.Kind == 'c') { Chore c = chosen; bool sure = Armed; top(sure ? 128 : 76, sure ? "REALLY REMOVE" : "REMOVE", sure ? 2 : 0, sure && Now() - armedAt < 0.5, delegate { Remove(c); }); }
            else { Sess s = q0 ?? picked; top(88, "OPEN CARD", 0, !Here(s), delegate { Card(s); }); top(56, "DIVE", k0.Kind == 's' ? 1 : 0, !Here(s), delegate { Dive(s); }); if (k0.Kind == 'q' && asks > 1) top(54, "NEXT", 0, false, Next); }
            if (k0.Kind != 'q') { if (asks > 0) top(asks > 9 ? 96 : 88, "ANSWER " + asks, 1, false, delegate { Pick((Sess)null); }); return; }
            Prompt p = q0.Prompts.FirstOrDefault(); if (p == null) return; if (p.Kind != "approval" || p.Choices.Count == 0) { add(new Rectangle(o.X + 14, o.Y + k0.ButtonY, 180, 30), "ANSWER ON THE CARD", 1, Young || p != asked, delegate { Card(q0); }); return; }
            // As in the city: what allows once comes first and what refuses second, so neither moves when Hermes sends more.
            List<string> cs = p.Choices.OrderBy(v => v == "once" ? 0 : v == "deny" ? 1 : 2).ToList(); int per = cs.Count > 4 ? (cs.Count + 1) / 2 : cs.Count, cw = (o.Width - 28 - (per - 1) * 8) / per;
            // The window keeps a held button by its place and label. A pixel less makes it another one, so a press on one question is never let go on the next, nor one from before the guard ended.
            string now_ = p.Id + (Young ? " held" : ""); if (now_ != laid) { laid = now_; nudge = (nudge + 1) % 3; }
            for (int i = 0; i < cs.Count; i++) { string v = cs[i]; add(new Rectangle(o.X + 14 + i % per * (cw + 8), o.Y + k0.ButtonY + i / per * 36, cw - nudge, 30), p.Sending ? i == 0 ? "SENDING" : "..." : He.Fit(Label(v), He.MonoB, cw - 10), v == "once" ? 1 : 0, p.Sending || p != asked || Young, delegate { Choose(p, v); }); }
        }

        /* ---- frames ---- */
        public void Step(double dt)
        {
            if (!On) return; time += dt; t += dt; bool m = Lounge.Moves; double e = m ? dt : 9; if (mode == 'i' && t >= InSecs) { mode = 'c'; t = 0; } if (mode == 'o' && t >= OutSecs) { Skip(); return; }
            crew = Crew(); if (picked != null && (!Here(picked) || pickedAsks && !Asks(picked))) picked = null; if (picked != null && !pickedAsks && Asks(picked)) pickedAsks = true; if (picked != null) { if (picked.Prompts.Count > 0) pickedHad = true; else if (pickedHad && crew.Any(s => s.Prompts.Count > 0)) picked = null; }   // answered: the next one comes forward, without waiting for the gateway to say so
            if (chosen != null && (Jobs == null || !Jobs.Waiting.Contains(chosen))) chosen = null;
            Sess h = Host_; Prompt p = Question; if (asked != null && asked.Error != "") sent = ""; if (p != asked) { asked = p; askedAt = Now(); if (p != null) { scroll = 0; if (p.Id != sent) sent = ""; } } if (h != null && h.Prompts.Count > 0) front = h; if (h == null) sent = "";
            Plate b = Set(); double end = b == null ? H - 14 : b.Box.Y - R.Y - 8, side = b == null || b.Box.Right - R.X < W - Aside ? H - 14 : end; bool jump = floor == 0; floor = jump || !m ? end : Glide(floor, end, 9, dt, 0.7); wall = jump || !m ? side : Glide(wall, side, 9, dt, 0.7);
            red = Glide(red, Asking ? 1 : 0, 2.5, e, 0.025); storm = Glide(storm, Bad ? 1 : 0, 2, e, 0.025); dust = Glide(dust, Thick ? 1 : 0, 2, e, 0.025); if (m) spin += dt * 0.5 * crew.Count(s => s.Status == "working"); bolt += dt; if (storm > 0.5 && m && bolt > 4.6) bolt = 0;
            double wx = m && !Flying && !Covered ? Math.Max(-1, Math.Min(1, (mouse.X - R.X - W / 2) / W * 2)) : 0, wy = m && !Flying && !Covered && mouse.Y > R.Y ? Math.Max(-1, Math.Min(1, (mouse.Y - R.Y - H / 2) / H * 2)) : 0; lean = Glide(lean, wx, 3, e, 0.01); dip = Glide(dip, wy, 3, e, 0.02); Sit(dt, m, end); Load(dt, m); Pour(); first = false; if (Gw != null) foreach (string id in Gw.T.All.Keys) known.Add(id);
        }
        void Sit(double dt, bool m, double end)
        {
            double top = Low + 2, table = Seen(end), space = Math.Max(30, table + 18 - top); int cols = Math.Max(1, Math.Min(Math.Max(3, (int)Math.Ceiling(Math.Sqrt(crew.Count) * 1.3)), Math.Min(6, (int)(Mid / 126)))), rows = Math.Max(1, Math.Min(4, (int)(space / 31))), fit = cols * rows; List<Sess> l = crew; more = Math.Max(0, l.Count - fit); l = l.Take(fit).ToList();
            foreach (Sess s in l) if (!seats.Any(x => x.S == s)) { seats.RemoveAll(x => x.S.Id == s.Id); bool shot = m && !first && s.Hint != "" && !known.Contains(s.Id); seats.Add(new Seat { S = s, Size = first || !m ? 1 : 0, Lift = shot ? 0 : -1 }); }
            // A few stand in one wide row; more fill the rows from the front.
            int n = l.Count; if (n == 0) { foreach (Seat s in seats) s.Gone += dt; seats.RemoveAll(s => s.Gone > 0.6); return; } int used = (n + cols - 1) / cols; double gap = Math.Min(space / used, 220), slot = Math.Min(Mid / Math.Min(cols, n), 250); bool beside = gap < 60; double r0 = Math.Max(8, Math.Min(40, gap * 0.21));
            for (int i = 0; i < n; i++)
            {
                Seat s = seats.First(x => x.S == l[i]); int row = i / cols, here = Math.Min(cols, n - row * cols), j = i - row * cols; double off = here % 2 == 1 ? (j + 1) / 2 * (j % 2 == 1 ? -1 : 1) : (j / 2 + 0.5) * (j % 2 == 0 ? -1 : 1); s.Side = beside; s.Room = (float)Math.Min(190, beside ? slot - 38 : slot - 8);
                s.TX = CX + off * slot - (beside ? slot / 2 - 18 : 0); s.TQ = r0 * (s.S == Host_ ? 1.5 : Asks(s.S) ? 1.2 : 1 - row * 0.05); s.TY = table + 18 - (beside ? 14 : 48 + r0 * 0.9) - row * gap - (used == 1 && !beside ? space * 0.12 : 0); s.TZ = 2.7 + row * 0.45;
            }
            foreach (Seat s in seats) { s.Age += dt; s.Gone = l.Contains(s.S) ? 0 : s.Gone + dt; double q = s.Set && m ? 1 - Math.Exp(-7 * dt) : 1; s.Set = true; s.X += (s.TX - s.X) * q; s.Y += (s.TY - s.Y) * q; s.Z += (s.TZ - s.Z) * q; s.Q += (s.TQ - s.Q) * q; if (s.Lift >= 0) { s.Lift += dt / 1.9; if (s.Lift >= 1) { s.Lift = -1; if (!Covered && !Flying) host.Fx.Ring(s.P.X, s.P.Y, He.T.Accent, 46, 0.6); } } s.Size = m ? He.Ease(s.Size, s.Gone > 0 || s.Lift >= 0 ? 0 : 1, 7, dt) : s.Gone > 0 ? 0 : 1; }
            seats.RemoveAll(s => s.Gone > 0.6);
        }
        // The running task stands on the big pad, the waiting ones behind it in their order.
        double PadTop { get { return 150; } }
        void Load(double dt, bool m)
        {
            List<Chore> l = Jobs == null ? new List<Chore>() : Jobs.Waiting.Take(Queue.Max).ToList(); Chore now = Jobs == null ? null : Jobs.Now; double x0 = W - Aside + 8, w = Aside - 20, y1 = wall - 24, h = Math.Max(60, Math.Min(330, y1 - PadTop)), big = Math.Min(170, Math.Min(h * 0.86, w * 0.62));
            Action<Chore, bool, double, double, double> put = (c, run, x, y, high) => { Bay b = bays.FirstOrDefault(q => q.C == c); if (b == null) bays.Add(b = new Bay { C = c, Size = first || !m ? 1 : 0 }); b.Now = run; b.TX = x; b.TY = y; b.TH = high; };
            if (now != null) put(now, true, x0 + w * 0.17, y1, big); double left = x0 + w * 0.38, step = 1, small = 0; int per = 5; foreach (int c in new[] { 5, 4, 3, 2 }) { int lots = (l.Count + c - 1) / c; double q = Math.Min(104, Math.Min(w * 0.62 / c * 1.7, h * 0.86 / Math.Max(1, lots * 1.25 - 0.25))); if (q > small + 1) { small = q; per = c; } } step = w * 0.62 / per; for (int i = 0; i < l.Count; i++) put(l[i], false, left + (i % per + 0.5) * step, y1 - i / per * small * 1.25, small);
            foreach (Bay b in bays) { b.Gone = l.Contains(b.C) || b.C == now ? 0 : b.Gone + dt; double q = b.Set && m ? 1 - Math.Exp(-6 * dt) : 1; b.Set = true; double r = q >= 1 ? 1e9 : 6; b.X = Glide(b.X, b.TX, r, dt, 0.35); b.Y = Glide(b.Y, b.TY, r, dt, 0.35); b.High = Glide(b.High, b.TH, r, dt, 0.35); b.Size = m ? Glide(b.Size, b.Gone > 0 ? 0 : 1, 8, dt, 0.015) : 1; } bays.RemoveAll(b => b.Gone > 0.5);
        }
        bool Flown(Chore c) { return c.Sid != "" && Gw != null && Gw.T.All.ContainsKey(c.Sid); }   // its session is on the table
        int hidden;   // windows without room: only the tightest one of each plan stands here
        void Pour()
        {
            tubes.Clear(); hidden = 0; if (Fuel == null || Fuel.Plans.Count == 0) return; List<Tube> all = new List<Tube>(); foreach (Plan p in Fuel.Plans) { if (p.Windows.Count == 0) all.Add(new Tube { Of = p, First = true }); for (int i = 0; i < p.Windows.Count; i++) all.Add(new Tube { Of = p, W = p.Windows[i], First = i == 0 }); }
            float room = R.Width - 92 - Math.Max(190, He.Width(Sum(), He.Small) + 44); Func<List<Tube>, float> need = l => l.Sum(u => Wide(u)) + 14 * l.Count(u => u.First) - 14;
            if (need(all) > room) { hidden = all.Count; all = all.GroupBy(u => u.Of).Select(g => new Tube { Of = g.Key, W = g.OrderByDescending(u => u.W == null ? 0 : u.W.Used).First().W, First = true }).ToList(); hidden -= all.Count; }
            while (all.Count > 1 && need(all) > room) { Tube easy = all.OrderBy(u => u.W == null ? 0 : u.W.Used).First(); all.Remove(easy); hidden++; }
            float x = R.Right - 92 - need(all); foreach (Tube u in all) { float w = Wide(u); if (u.First && u != all[0]) x += 14; u.Box = new RectangleF(x, R.Y + 8, w - 12, 36); x += w; } tubes.AddRange(all);
        }
        static string Tag(Tube u) { return ((u.First ? He.Fit(u.Of.Name, He.Small, 84) + " " : "") + (u.W == null ? "" : Short(u.W.Label))).Trim(); }
        static string Part(Tube u) { return u.W == null ? "?" : Left(u.W) + "%"; }
        static float Wide(Tube u) { return Math.Max(He.Width(Tag(u), He.Small) + 8 + He.Width(Part(u), He.SmallB), He.Width(Note(u), He.Small)) + 12; }
        static bool Hot(Tube u) { return u.Of.Problem != "" || u.W != null && !Passed(u.W) && (u.W.Used >= 0.9 || u.W.Out > DateTime.Now); }
        // The one thing to know about a limit, in two or three words.
        static string Note(Tube u)
        {
            Window w = u.W; if (u.Of.Problem != "") return "check failed"; if (w == null) return "not checked"; if (Passed(w)) return "started over"; if (Dry(w)) return w.Reset == DateTime.MinValue ? "used up" : "back " + When(w.Reset); if (w.Out > DateTime.Now) return "empty " + When(w.Out); return w.Reset == DateTime.MinValue ? "" : "until " + When(w.Reset);
        }
        public static string When(DateTime d) { DateTime n = DateTime.Now; return d.Date == n.Date ? d.ToString("HH:mm", CultureInfo.InvariantCulture) : (d - n).TotalDays < 6 && d > n ? d.ToString("ddd HH:mm", CultureInfo.InvariantCulture) : d.ToString("d MMM", CultureInfo.InvariantCulture); }
        static bool Dry(Window w) { return w.Used >= 0.995; }
        static int Left(Window w) { return Dry(w) ? 0 : Math.Max(1, Math.Min(100, (int)Math.Round((1 - w.Used) * 100))); }
        static bool Passed(Window w) { return w.Reset != DateTime.MinValue && w.Reset <= DateTime.Now; }
        static List<string> Tell(Tube u, int rest)
        {
            List<string> l = new List<string>(); Plan p = u.Of; Window w = u.W; l.Add(p.Name + (w == null ? "" : ", " + w.Label)); if (w == null) l.Add(p.Problem != "" ? "Problem: " + p.Problem : "Nothing is known yet.");
            else { l.Add(Dry(w) ? "used up" : 100 - Left(w) + "% used, " + Left(w) + "% left"); l.Add(w.Reset == DateTime.MinValue ? "reset time unknown" : Passed(w) ? "was reset " + When(w.Reset) + ", not checked since" : "resets " + When(w.Reset)); if (w.Out > DateTime.Now) l.Add("runs dry " + When(w.Out) + " at this pace"); if (p.Problem != "") l.Add("last check: " + p.Problem); if (p.At != DateTime.MinValue) l.Add("checked " + When(p.At)); }
            if (rest > 0) l.Add("The tightest limits are shown."); return l;
        }

        /* ---- painting with light ---- */
        void Put(int i, double r, double g, double b, double c) { int p = pic.P[i]; double q = 1 - c; int x = (int)((p >> 16 & 255) * q + r * c), y = (int)((p >> 8 & 255) * q + g * c), z = (int)((p & 255) * q + b * c); pic.P[i] = -16777216 | (x > 255 ? 255 : x) << 16 | (y > 255 ? 255 : y) << 8 | (z > 255 ? 255 : z); }
        void Line(PointF a, PointF b, Color c, double k0, double k1, double w) { pic.Line(a.X, a.Y, b.X, b.Y, c, k0, k1, w); }
        void Arc(double x, double y, double rx, double ry, double a, double b, Color c, double q, double w) { int n = Math.Max(3, (int)(Math.Abs(b - a) * Math.Sqrt(Math.Max(4, rx)) * 0.9)); double px = x + Math.Cos(a) * rx, py = y + Math.Sin(a) * ry; for (int i = 1; i <= n; i++) { double e = a + (b - a) * i / n, nx = x + Math.Cos(e) * rx, ny = y + Math.Sin(e) * ry; pic.Line(px, py, nx, ny, c, q, q, w); px = nx; py = ny; } }
        void Ball(double cx, double cy, double r, Color c, double lit, int seed)
        {
            if (r < 1) return; Skin s = He.T; int x0 = (int)Math.Max(0, cx - r - 1), x1 = (int)Math.Min(pic.W - 1, cx + r + 1), y0 = (int)Math.Max(0, cy - r - 1), y1 = (int)Math.Min(pic.H - 1, cy + r + 1); double turn = time * 0.25 + seed;
            Parallel.For(y0, y1 + 1, y =>
            {
                for (int x = x0; x <= x1; x++)
                {
                double nx = (x - cx) / r, ny = (y - cy) / r, d = nx * nx + ny * ny, cover = He.Clamp((1 - Math.Sqrt(d)) * r + 0.5); if (cover <= 0) continue; double nz = Math.Sqrt(Math.Max(0, 1 - d)), day = Math.Max(0, -0.52 * nx - 0.6 * ny + 0.6 * nz), rim = (1 - nz) * (1 - nz), band = 0.8 + 0.2 * Math.Sin(ny * 8 + seed + 1.3 * Math.Sin(nx * 3 + turn)), g = (0.10 + 0.8 * day * band) * lit + rim * 0.55 * lit, w = Math.Pow(day, 14) * 0.7 * lit;
                Put(y * pic.W + x, s.Bg.R * 0.7 + c.R * g + s.Fg.R * w, s.Bg.G * 0.7 + c.G * g + s.Fg.G * w, s.Bg.B * 0.7 + c.B * g + s.Fg.B * w, cover);
                }
            });
        }
        // A turned body of metal: its radius follows its height.
        void Solid(double cx, double y0, double y1, Func<double, double> rad, Color c, double lit, double cover)
        {
            Skin s = He.T; for (int y = (int)Math.Max(0, y0); y <= Math.Min(pic.H - 1, y1); y++)
            {
                double r = rad(He.Clamp((y - y0) / Math.Max(1, y1 - y0))); if (r < 0.4) continue; for (int x = (int)Math.Max(0, Math.Floor(cx - r)); x <= Math.Min(pic.W - 1, cx + r + 1); x++)
                {
                    double n = (x - cx) / r, a = He.Clamp((1 - Math.Abs(n)) * r + 0.5) * cover; if (a <= 0) continue; double nz = Math.Sqrt(Math.Max(0, 1 - n * n)), day = Math.Max(0, -0.6 * n + 0.6 * nz), g = (0.12 + 0.75 * day + 0.35 * Math.Pow(1 - nz, 3)) * lit, w = Math.Pow(day / 0.85, 12) * 0.5 * lit;
                    Put(y * pic.W + x, s.Bg.R * 0.7 + c.R * g + s.Fg.R * w, s.Bg.G * 0.7 + c.G * g + s.Fg.G * w, s.Bg.B * 0.7 + c.B * g + s.Fg.B * w, a);
                }
            }
        }
        void Rocket(double cx, double yb, double h, Color c, double lit, double fire, double cover, double big)
        {
            Skin s = He.T; double r = h * 0.15, top = yb - h; if (h < 4) return; Color fin = He.Mix(s.Bg, c, 0.55 * lit), dark = He.Mix(s.Bg, c, 0.2 * lit); foreach (int d in new[] { -1, 1 }) { PointF[] f = { new PointF((float)(cx + d * r * 0.8), (float)(yb - h * 0.34)), new PointF((float)(cx + d * r * 1.95), (float)(yb - h * 0.08)), new PointF((float)(cx + d * r * 1.95), (float)(yb + h * 0.05)), new PointF((float)(cx + d * r * 0.7), (float)(yb - h * 0.05)) }; pic.Face(f, fin, dark, cover); for (int i = 0; i < 3; i++) Line(f[i], f[i + 1], c, 0.55 * lit * cover, 0.55 * lit * cover, big); }
            if (fire > 0.01) { double len = h * 0.55 * fire * (0.92 + (Lounge.Moves ? 0.08 * Math.Sin(time * 31 + cx) : 0)); for (double y = 0; y < len; y += 1) { double v = y / len, q = (1 - v) * (1 - v), w = r * (0.75 - 0.5 * v); pic.Line(cx - w, yb + y, cx + w, yb + y, He.T.Accent, q * 0.75 * cover, q * 0.75 * cover, 1); pic.Line(cx - w * 0.4, yb + y, cx + w * 0.4, yb + y, s.Fg, q * cover, q * cover, 1); } }
            Solid(cx, top, yb, v => v < 0.36 ? r * Math.Sin(Math.Pow(v / 0.36, 0.72) * Math.PI / 2) : v > 0.9 ? r * (1 - (v - 0.9) * 2.6) : r, c, lit, cover); double y2 = top + h * 0.42; pic.Dot(cx, y2, s.Bg, 1, r * 0.9); pic.Dot(cx, y2, s.Accent, 0.9 * lit * cover, Math.Max(2, r * 0.62)); Arc(cx, yb - h * 0.2, r * 0.98, r * 0.3, 0.1, Math.PI - 0.1, s.Fg, 0.4 * lit * cover, big);
        }

        /* ---- the room ---- */
        // On the way in only what the ring lets through is painted. One ray for every few pixels: walls, window and table light spread out, roughened so the dark colours have no steps.
        void Shell(int w, int h, bool pane)
        {
            Skin s = He.T; int q = w * h > 900000 ? 8 : 4, cw = w / q + 2, ch = h / q + 2; int ya = 0, yb = h, xa = 0, xb = w; if (mode != 'c') { double e = rho * k + 3; ya = (int)Math.Max(0, Math.Min(h, vy * k - e)); yb = (int)Math.Max(ya, Math.Min(h, vy * k + e)); xa = (int)Math.Max(0, Math.Min(w, vx * k - e)); xb = (int)Math.Max(xa, Math.Min(w, vx * k + e)); } if (pane) { PointF p0 = At(CX - HalfW, Top, Zf), p1 = At(CX + HalfW, Low, Zf); ya = (int)Math.Max(0, p0.Y); yb = (int)Math.Min(h, p1.Y); xa = (int)Math.Max(0, p0.X); xb = (int)Math.Min(w, p1.X); } int ca = xa / q, cb_ = Math.Min(cw, xb / q + 2); if (low == null || low.Length != cw * ch * 3) low = new float[cw * ch * 3]; double cx = vx, cy = vy, kk = k, ex = ox, ey = oy, ez = oz, now = time, hw = HalfW * Zf, side = hw + 14 * Zf, hf = (Low + 10 - CY) * Zf, hc = (CY - Top + 10) * Zf, wt = (CY - Top) * Zf, f = F, ty = (TableY - CY) * Zt, tr = TableR * Zt / f, st = storm, du = dust, fl = floor, tabX = CX, tabR = TableR, lowY = Low, tabY = TableY; bool rest = mode == 'c';
            Color hue = s.Accent, glowing = He.Mix(s.Accent, s.Tension, red), sky = He.Mix(s.Accent, s.Tension, st); double flash = bolt < 0.7 ? st * Math.Exp(-bolt * 5) : 0;
            Parallel.For(ya / q, Math.Min(ch, yb / q + 2), y =>
            {
                for (int x = ca; x < cb_; x++)
                {
                    double dx = x * q / kk - cx, dy = y * q / kk - cy, tf = Zf - ez, tw = dx > 0.001 ? (side - ex) / dx : dx < -0.001 ? (-side - ex) / dx : 1e9, tv = dy > 0.001 ? (hf - ey) / dy : dy < -0.001 ? (-hc - ey) / dy : 1e9, d = Math.Min(tf, Math.Min(tw, tv)), X = ex + dx * d, Y = ey + dy * d, Z = ez + d, glow, own, pale = 0, bg = 0.75; int i = (y * cw + x) * 3;
                    if (d == tf && Math.Abs(X) < hw && Math.Abs(Y) < wt)
                    {
                        double u = X / hw, v = Y / wt, n = Math.Sin(u * 5 + now * 0.35 + 2 * Math.Sin(v * 2.4 - now * 0.21)) * Math.Sin(v * 3.1 + u * 2.2 + now * 0.27) * 0.5 + 0.5, haze = Math.Sin(u * 3.2 - now * 0.3 + Math.Sin(v * 3 + now * 0.2)) * 0.5 + 0.5; bg = 0.55; glow = 0.05 + 0.10 * Math.Max(0, v) + du * (0.10 + 0.16 * haze) + st * (0.12 + 0.55 * n * n) + flash * 0.5; pale = du * 0.05 * haze + flash * 0.25;
                        low[i] = (float)(s.Bg.R * bg + sky.R * glow + s.Fg.R * pale); low[i + 1] = (float)(s.Bg.G * bg + sky.G * glow + s.Fg.G * pale); low[i + 2] = (float)(s.Bg.B * bg + sky.B * glow + s.Fg.B * pale); continue;
                    }
                    double far = Zf - Z, win = Math.Exp(-far * 0.42) * (0.17 + 0.1 * st), ax = X / f, ay = (Y - ty) / f, az = Z - Zt, dist = Math.Sqrt(ax * ax + ay * ay + az * az), lamp = 0.17 / (1 + dist * dist * 1.1); glow = (0.018 + win) * (1 - 0.35 * red); own = lamp * (1 + 0.5 * red);
                    if (d == tv && dy > 0)
                    {
                        // The floor is polished: the window lies in it, blurred, and so does the lit table.
                        double back = Zf - Z, my = hf + (dy * d / Math.Max(0.1, Z - ez)) * 0 + (hf - ey) / Math.Max(0.4, Z - ez) * back, up = 2 * hf - my, on = Math.Exp(-Math.Pow((up - (hf - wt)) / (hf * 1.1), 2)) * Math.Exp(-Math.Pow((X + dx * back) / (hw * 1.1), 4)); glow += 0.13 * on * (1 + st); double tile = Math.Sin(X / f * 14) * Math.Sin(Z * 7); glow *= 1 + 0.10 * tile; own *= 1 + 0.10 * tile;
                    }
                    else if (d == tw) glow *= 0.8 + 0.25 * Math.Sin(Z * 4.2) * Math.Sin(Z * 4.2);
                    if (Z < 1) { glow *= 0.5 * Math.Max(0, Z + 1); own *= 0.5 * Math.Max(0, Z + 1); bg = 0.6; }
                    if (rest || ez > -1.5) { double a = (x * q / kk - tabX) / (tabR * 1.05), v = (tabY - y * q / kk) / Math.Max(40, tabY - lowY); if (v > -0.12 && v < 1.2) own += 0.13 * Math.Exp(-a * a * 2.2) * (v < 0 ? 1 + v * 8 : Math.Pow(Math.Max(0, 1 - v / 1.2), 1.3)) * (rest ? 1 : 1 + ez / 1.5); }
                    low[i] = (float)(s.Bg.R * bg + hue.R * glow + glowing.R * own); low[i + 1] = (float)(s.Bg.G * bg + hue.G * glow + glowing.G * own); low[i + 2] = (float)(s.Bg.B * bg + hue.B * glow + glowing.B * own);
                }
            });
            int[] pp = pic.P; float[] lo = low; Parallel.For(ya, yb, y =>
            {
                int y0 = y / q, o = y0 * cw * 3, n = y * w; float fy = (y - y0 * q) / (float)q; float[] ln = new float[cw * 3]; for (int i = ca * 3; i < cb_ * 3; i++) ln[i] = lo[o + i] * (1 - fy) + lo[o + ln.Length + i] * fy;
                for (int c = ca; c < cb_ - 1; c++)
                {
                    int i = c * 3, x0 = c * q, x1 = Math.Min(pane ? xb : w, x0 + q); float r = ln[i], g = ln[i + 1], b = ln[i + 2], dr = (ln[i + 3] - r) / q, dg = (ln[i + 4] - g) / q, db = (ln[i + 5] - b) / q; if (pane && x0 < xa) { r += dr * (xa - x0); g += dg * (xa - x0); b += db * (xa - x0); x0 = xa; }
                    for (int x = x0; x < x1; x++, r += dr, g += dg, b += db) { float e = Rough[(y & 3) << 2 | x & 3]; int r1 = (int)(r + e), g1 = (int)(g + e), b1 = (int)(b + e); pp[n + x] = -16777216 | (r1 > 255 ? 255 : r1) << 16 | (g1 > 255 ? 255 : g1) << 8 | (b1 > 255 ? 255 : b1); }
                }
            });
        }
        static readonly float[] Rough = new[] { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 }.Select(x => (x + 0.5f) / 16).ToArray();
        static double Mod(double a, double n) { return a - Math.Floor(a / n) * n; }
        void Outside(double big)
        {
            Skin s = He.T; double hw = HalfW, hh = CY - Top; PointF a = At(CX - hw, CY - hh, Zf), b = At(CX + hw, CY + hh, Zf); double w = b.X - a.X, h = b.Y - a.Y, sx = vx * k, sy = vy * k; bool m = Lounge.Moves; if (w < 8) return; Func<double, double, bool> see = (x, y) => x > a.X + 1 && x < b.X - 1 && y > a.Y + 1 && y < b.Y - 1;
            // Stars are too far away to come closer: only the frame around them grows.
            foreach (Mote q in motes) { double x = sx + (Mod(q.X - (m ? time * 0.0022 * q.W : 0), 1) - 0.5) * 2 * hw * 1.02 * k, y = sy + (q.Y - 0.5) * 2 * hh * k; if (see(x, y)) pic.Dot(x, y, q.P > 0.8 ? s.Accent : s.Fg, q.W * 0.85 * (1 - 0.6 * dust) * (1 - 0.85 * storm), big * (q.W > 0.87 ? 2 : 1)); }
            if (dust > 0.03) foreach (Mote q in motes.Take(80)) { double x = a.X + Mod(q.P - (m ? time * (0.05 + 0.10 * q.W) : 0), 1) * w, y = a.Y + Mod(q.X + 0.03 * Math.Sin(time * 0.6 + q.P * 9), 1) * h, l = (6 + 22 * q.W) * big; if (see(x, y) && see(x + l, y)) pic.Line(x, y, x + l, y, s.Inflow, 0.5 * q.W * dust, 0, big * (q.W > 0.7 ? 2 : 1)); }
            if (storm > 0.03) foreach (Mote q in motes.Take(110)) { double x = a.X + Mod(q.P - (m ? time * (0.5 + 0.7 * q.W) : 0), 1) * w, y = a.Y + Mod(q.X + (m ? time * (0.25 + 0.2 * q.W) : 0), 1) * h, l = (10 + 20 * q.W) * big; if (see(x, y) && see(x + l, y - l * 0.4)) pic.Line(x, y, x + l, y - l * 0.4, He.Mix(s.Tension, s.Fg, 0.3), 0.45 * q.W * storm, 0, big); }
            // One stroke every few seconds, gone in half a second. It never flickers.
            if (storm > 0.3 && bolt < 0.6 && m) { Random r = new Random((int)((time - bolt) * 7)); double x = a.X + w * (0.12 + 0.76 * r.NextDouble()), y = a.Y, z = Math.Exp(-bolt * 6) * storm; for (int i = 0; i < 9; i++) { double nx = Math.Max(a.X + 2, Math.Min(b.X - 2, x + (r.NextDouble() - 0.5) * w * 0.07)), ny = y + h / 9; pic.Line(x, y, nx, ny, s.Tension, z * 0.6, z * 0.6, 5 * big); pic.Line(x, y, nx, ny, s.Fg, z, z, 1.5 * big); x = nx; y = ny; } }
        }
        void Hull(double big)
        {
            double thin = Math.Min(big, 1.05); Skin s = He.T; Color c = s.Accent, dim = He.Mix(s.Strong, s.Grid, 0.35); double side = (HalfW + 14) * Zf, hf = (Low + 10 - CY) * Zf, hc = (CY - Top + 10) * Zf, near = Math.Max(1.02, oz + 0.35);
            for (double z = Zf; z > near; z /= 1.28) { double q = 0.10 + 0.22 * Math.Exp(-(Zf - z) * 0.25); PointF a = Room(-side, hf, z), b = Room(side, hf, z), d = Room(side, -hc, z), e = Room(-side, -hc, z); Line(a, b, dim, q, q, thin); Line(b, d, dim, q * 1.2, q * 1.2, thin); Line(d, e, dim, q, q, thin); Line(e, a, dim, q * 1.2, q * 1.2, thin); }
            int n = 7; for (int i = -n; i <= n; i++) { double x = side * i / n; Line(Room(x, hf, Zf), Room(x, hf, near), dim, 0.3, 0.12, thin); }
            foreach (int d in new[] { -1, 1 }) { Line(Room(d * side, hf, Zf), Room(d * side, hf, near), c, 0.75, 0.30, 2.2 * big); Line(Room(d * side, -hc, Zf), Room(d * side, -hc, near), c, 0.55, 0.25, 1.6 * big); foreach (double y in new[] { 0.42, 0.52 }) Line(Room(d * side, hf * y, Zf), Room(d * side, hf * y, near), dim, 0.45, 0.22, thin); }
        }
        void Frame(double big)
        {
            Skin s = He.T; Color c = s.Accent; double hw = HalfW * Zf, hh = (CY - Top) * Zf, cut = hh * 0.34;   // the window: cut corners and four posts
            PointF[] p = { Room(-hw + cut, -hh, Zf), Room(hw - cut, -hh, Zf), Room(hw, -hh + cut, Zf), Room(hw, hh - cut, Zf), Room(hw - cut, hh, Zf), Room(-hw + cut, hh, Zf), Room(-hw, hh - cut, Zf), Room(-hw, -hh + cut, Zf) }; Color wall_ = He.Mix(s.Bg, s.Strong, 0.45); PointF[][] cr = { new[] { Room(-hw, -hh, Zf), p[0], p[7] }, new[] { Room(hw, -hh, Zf), p[1], p[2] }, new[] { Room(hw, hh, Zf), p[3], p[4] }, new[] { Room(-hw, hh, Zf), p[5], p[6] } }; foreach (PointF[] x in cr) pic.Face(x, wall_, wall_, 1);
            foreach (double u in new[] { -0.62, -0.22, 0.22, 0.62 }) { double x = hw * u, l = x * 0.05, w = hw * 0.011; pic.Face(new[] { Room(x - w, -hh, Zf), Room(x + w, -hh, Zf), Room(x + l + w, hh, Zf), Room(x + l - w, hh, Zf) }, He.Mix(s.Bg, s.Strong, 0.8), wall_, 1); Line(Room(x - w, -hh, Zf), Room(x + l - w, hh, Zf), c, 0.30, 0.15, big); }
            for (int i = 0; i < 8; i++) { Line(p[i], p[(i + 1) % 8], wall_, 1, 1, 5 * big); Line(p[i], p[(i + 1) % 8], c, 0.85, 0.85, 1.5 * big); }
        }
        RectangleF trace;   // where the pings are drawn, on the page
        void Pings(double big)
        {
            trace = RectangleF.Empty; if (Air == null || Air.Samples.Count == 0) return; Skin s = He.T; double hw = HalfW * 0.94, y1 = Low - 5, h = Math.Min(26, (Low - Top) * 0.2), x0 = CX - hw * 0.2, x1 = CX + hw; List<double> l = Air.Samples.ToList(); double most = Math.Max(60, l.Max()); PointF was = PointF.Empty; bool had = false; int n = Math.Max(30, l.Count);
            for (int i = 0; i < l.Count; i++) { double x = x1 - (x1 - x0) * (l.Count - 1 - i) / (n - 1.0); if (l[i] < 0) { Line(At(x, y1 - h, Zf), At(x, y1, Zf), s.Tension, 0.75, 0.75, big); had = false; continue; } PointF p = At(x, y1 - h * Math.Sqrt(l[i] / most), Zf); if (had) Line(was, p, s.Accent, 0.6, 0.6, big); else pic.Dot(p.X, p.Y, s.Accent, 0.6, big); was = p; had = true; } if (had) pic.Dot(was.X, was.Y, s.Fg, 1, 3 * big);
            PointF a = OnPage(At(x0, y1 - h, Zf)), b = OnPage(At(x1, y1, Zf)); trace = RectangleF.FromLTRB(a.X, a.Y - 4, b.X, b.Y + 4);
        }
        void Table(double big)
        {
            Skin s = He.T; Color c = He.Mix(s.Accent, s.Tension, red); double rw = TableR * Zt, ty = (TableY - CY) * Zt, th = 0.035 * F; Func<double, double, double, PointF> on = (a, r, y) => Room(Math.Cos(a) * rw * r, y, Zt + Math.Sin(a) * rw * r / F * -1); const int N = 72; PointF[] top = new PointF[N], low_ = new PointF[N]; for (int i = 0; i < N; i++) { top[i] = on(i * Math.PI * 2 / N, 1, ty); low_[i] = on(i * Math.PI * 2 / N, 0.97, ty + th); }
            pic.Face(low_, He.Mix(s.Bg, s.Strong, 0.9), He.Mix(s.Bg, s.Strong, 0.4), 1); pic.Face(top, He.Mix(s.Bg, c, 0.10), He.Mix(s.Bg, c, 0.22), 0.94);
            for (int i = 0; i < N; i++) { PointF a = top[i], b = top[(i + 1) % N]; Line(a, b, c, 0.95, 0.95, 2 * big); if (i >= N / 2) Line(low_[i], low_[(i + 1) % N], c, 0.35, 0.35, big); }
            foreach (double r in new[] { 0.3, 0.58, 0.86 }) for (int i = 0; i < N; i++) if (r < 0.8 || i % 2 == 0) Line(on(i * Math.PI * 2 / N, r, ty), on((i + 1) * Math.PI * 2 / N, r, ty), c, 0.34, 0.34, big); for (int i = 0; i < 12; i++) Line(on(i * Math.PI / 6, 0.9, ty), on(i * Math.PI / 6, 0.98, ty), s.Fg, 0.5, 0.5, big);
        }
        void Sweep(double big)
        {
            Color c = He.Mix(He.T.Accent, He.T.Tension, red); double rw = TableR * Zt, ty = (TableY - CY) * Zt; Func<double, double, PointF> on = (a, r) => Room(Math.Cos(a) * rw * r, ty, Zt - Math.Sin(a) * rw * r / F); if (crew.Any(x => x.Status == "working")) for (int i = 0; i < 16; i++) Line(on(0, 0), on(spin * 0.4 - i * 0.03, 0.98), c, 0.04, 0.42 * (1 - i / 16.0), big);
        }
        static Color Hue(Sess s) { Skin t = He.T; return Asks(s) || s.Quiet > 0 || !s.Active && s.Unseen && Tracker.Failed(s) ? t.Tension : s.Active || s.Unseen ? t.Accent : t.Fg3; }
        static int Hash(string s) { int h = 17; foreach (char c in s) h = (h * 31 + c) & 0xffff; return h; }
        void Planet(Seat b, double big)
        {
            Skin s = He.T; Color c = Hue(b.S); bool asks = Asks(b.S), live = b.S.Active || asks || b.S.Unseen; double bob = Lounge.Moves ? Math.Sin(time * 0.8 + Hash(b.S.Id)) * 1.6 : 0; PointF p = At(b.X, b.Y + bob, b.Z); double r = b.Q * Scale(b.Z) * b.Size, ty = (TableY - CY) * Zt; b.P = OnPage(p); b.Rad = (float)(r / k); if (r < 1.5) return;
            PointF foot = Room((b.X - CX) * b.Z, ty, Zt + (b.Z - 3.2) * 0.35); if (foot.Y > p.Y + r) { Line(new PointF(p.X, (float)(p.Y + r)), foot, c, live ? 0.42 : 0.2, 0.05, big * 1.4); Arc(foot.X, foot.Y, r * 0.55, r * 0.17, 0, Math.PI * 2, c, live ? 0.6 : 0.25, big); }
            if (asks) { double q = Lounge.Moves ? Mod(time * 0.7, 1) : 0.35; Arc(p.X, p.Y, r * (1.25 + q), r * (1.25 + q), 0, Math.PI * 2, c, 0.7 * (1 - q), big * 1.5); }
            Ball(p.X, p.Y, r, c, live ? 1 : 0.5, Hash(b.S.Id)); int n = b.S.Steps.Count; double o = r + 4.5 * k;
            if (n > 0 && n <= 40) { double seg = Math.PI * 2 / n, gap = Math.Min(0.16, seg * 0.3); int i = 0; Step now = b.S.Active ? b.S.Now : null; foreach (Step x in b.S.Steps.OrderBy(z => z.Done ? 0 : z == now ? 1 : 2)) { double a = -Math.PI / 2 + i * seg; Arc(p.X, p.Y, o, o, a + gap / 2, a + seg - gap / 2, x.Done || x == now ? c : s.Fg3, x.Done ? 0.95 : x == now ? 0.5 + 0.25 * Math.Sin(time * 4) : 0.3, 1.8 * big); i++; } }
            else if (b.S.Status == "working") Arc(p.X, p.Y, o, o, time * 2.2, time * 2.2 + 1.5, c, 0.8, 1.4 * big);
        }
        // From the pad to its place: first the rocket, then its light, then the planet.
        void Rise(Seat b, double big)
        {
            Skin s = He.T; double u = b.Lift, x0 = W - Aside + 8 + (Aside - 20) * 0.17, y0 = wall - 24, high = Math.Min(170, Math.Min(Math.Max(60, Math.Min(330, y0 - PadTop)) * 0.86, (Aside - 20) * 0.62)), y1 = Low + 18; Func<double, PointF> way = v => { double w = v * v * (3 - 2 * v), z = 1 - w; return At(z * z * x0 + 2 * z * w * x0 + w * w * b.X, z * z * y0 + 2 * z * w * y1 + w * w * b.Y, Mix(4, b.Z, w)); };
            PointF p = way(u); if (u < 0.55) Rocket(p.X, p.Y, high * k * (1 - 0.5 * u), s.Accent, 1, He.Clamp(u * 9) * 1.5, He.Clamp((0.55 - u) * 9), big); for (int i = 0; i < 16; i++) { double a = u - i * 0.012, d = a - 0.012; if (d < 0) break; Line(way(a), way(d), i < 3 ? s.Fg : s.Accent, 0.9 * (1 - i / 16.0), 0.9 * (1 - (i + 1) / 16.0), (3 - i * 0.12) * big); } if (u >= 0.5) { pic.Dot(p.X, p.Y, s.Fg, 1, 5 * big); pic.Dot(p.X, p.Y, s.Accent, 0.6, 9 * big); }
        }
        void Boxes() { foreach (Bay b in bays) { PointF o = OnPage(At(b.X, b.Y, 4)); double g = b.High; b.Box = RectangleF.FromLTRB((float)(o.X - g * 0.32), (float)(o.Y - g - 2), (float)(o.X + g * 0.32), o.Y + 6); } }
        void Pads(double big)
        {
            Skin s = He.T; bool held = Jobs != null && Jobs.Paused; double w = Aside - 20, x0 = W - Aside + 8, y1 = wall - 24; PointF p = At(x0 + w * 0.17, y1, 4); double r = w * 0.15 * Scale(4); bool run = Jobs != null && Jobs.Now != null; Color c = run ? s.Accent : s.Fg3; for (int i = 0; i < 3; i++) Arc(p.X, p.Y + 3 * k, r * (1 - i * 0.24), r * 0.3 * (1 - i * 0.24), 0, Math.PI * 2, c, (run ? 0.85 : 0.35) - i * 0.15, big * (i == 0 ? 2 : 1)); double tall = Math.Min(w * 0.7, y1 - PadTop) * Scale(4), gx = p.X - r * 1.05; Line(new PointF((float)gx, p.Y), new PointF((float)gx, (float)(p.Y - tall)), s.Grid, 0.4, 0.25, 1.5 * big); for (int i = 1; i < 6; i++) { double y = p.Y - tall * i / 6; pic.Line(gx - 3 * k, y, gx + 6 * k, y, s.Grid, 0.35, 0.2, big); }
            foreach (Bay b in bays.Where(x => !x.Now).OrderBy(x => x.Y)) { PointF q = At(b.X, b.Y, 4); double a = b.High * Scale(4) * (0.4 + 0.6 * b.Size); Arc(q.X, q.Y + 2 * k, a * 0.34, a * 0.1, 0, Math.PI * 2, s.Grid, 0.45 * b.Size, big); Rocket(q.X, q.Y, a, He.Mix(s.Inflow, s.Fg3, held ? 0.9 : 0.35), held ? 0.6 : 1, 0, b.Size, big); }
        }
        // The running task: its rocket with the engine on, or only the light it left when its planet is on the table.
        void Engine(double big)
        {
            foreach (Bay b in bays.Where(x => x.Now)) { PointF q = At(b.X, b.Y, 4); double h = b.High * Scale(4) * (0.4 + 0.6 * b.Size), r = (Aside - 20) * 0.15 * Scale(4); if (!Flown(b.C)) { Rocket(q.X, q.Y - 0.04 * h, h, He.T.Accent, 1, 0.22, b.Size, big); continue; } for (int i = 0; i < 9; i++) { double v = Lounge.Moves ? Mod(i / 9.0 + time * 0.25, 1) : i / 9.0; Arc(q.X, q.Y - v * h, r * 0.5 * (1 - v * 0.6), r * 0.14 * (1 - v * 0.6), 0, Math.PI * 2, He.T.Accent, 0.55 * (1 - v), big); } }
        }

        /* ---- the diaphragm ---- */
        void Iris(int w, int h, double big)
        {
            double open = mode == 'i' ? E((t + 0.04) / 0.62) : 1 - He.Quart((t - OutSecs + 0.3) / 0.28), shown = mode == 'i' ? He.Clamp(t / 0.07) : 1, r = rho * k, cx = vx * k, cy = vy * k, a = r * open * 1.075, phi = open * 1.1 + 0.3; Skin s = He.T; const int N = 9; if (map == null) return;
            double[] nx = new double[N], ny = new double[N], px = new double[N], py = new double[N]; double inner = a * Math.Cos(Math.PI / N); for (int i = 0; i < N; i++) { double q = phi + (i + 0.5) * Math.PI * 2 / N; nx[i] = Math.Cos(q); ny[i] = Math.Sin(q); q = phi + i * Math.PI * 2 / N; px[i] = cx + Math.Cos(q) * a; py[i] = cy + Math.Sin(q) * a; }
            double grow = rho / Core, seen = Math.Max(0, 1 - Math.Log(grow) / Math.Log(14)), ms = mapW / (double)R.Width; int[] pp = pic.P, mp = map; int mw = mapW, mh = mapH; double kk = k, atX = mapAt.X, atY = mapAt.Y; int fade = (int)(256 * seen);
            Parallel.For(0, h, y =>
            {
                double dy = y - cy, half = r * r - dy * dy; half = half > 0 ? Math.Sqrt(half) : -1; double l = -1e9, e = 1e9; if (half >= 0) for (int i = 0; i < N; i++) { double c = inner - ny[i] * dy; if (Math.Abs(nx[i]) < 1e-6) { if (c < 0) { l = 1; e = 0; } } else if (nx[i] > 0) e = Math.Min(e, c / nx[i]); else l = Math.Max(l, c / nx[i]); }
                double my = (dy / kk / grow + atY) * ms; int iy = (int)Math.Floor(my), gy = (int)((my - iy) * 256), n = y * w; bool use = fade > 0 && iy >= 0 && iy < mh - 1; if (!use && half < 0) { int bare = -16777216 | s.Bg.R << 16 | s.Bg.G << 8 | s.Bg.B; for (int x = 0; x < w; x++) pp[n + x] = bare; return; } double mx = (-cx / kk / grow + atX) * ms, st = ms / kk / grow;
                for (int x = 0; x < w; x++, mx += st)
                {
                    double dx = x - cx; if (half >= 0 && dx > -half && dx < half)
                    {
                        if (dx > l && dx < e) { if (dx < e - 2) { int to = (int)(cx + e - 2); if (to > x) { if (to >= w) to = w - 1; mx += st * (to - x); x = to; } } continue; }
                        int best = 0; double most = -1e9; for (int i = 0; i < N; i++) { double v = nx[i] * dx + ny[i] * dy; if (v > most) { most = v; best = i; } } double sh = (0.34 + 0.05 * (best % 3) + 0.35 * Math.Max(0, 1 - (most - inner) / (r * 0.35 + 1))) * (0.75 + 0.25 * nx[best]); int o = pp[n + x]; int r0 = (int)(s.Bg.R + (s.Strong.R - s.Bg.R) * sh * 1.5), g0 = (int)(s.Bg.G + (s.Strong.G - s.Bg.G) * sh * 1.5), b0 = (int)(s.Bg.B + (s.Strong.B - s.Bg.B) * sh * 1.5); if (shown < 1) { r0 = (int)(r0 * shown + s.Bg.R * (1 - shown)); g0 = (int)(g0 * shown + s.Bg.G * (1 - shown)); b0 = (int)(b0 * shown + s.Bg.B * (1 - shown)); } pp[n + x] = -16777216 | r0 << 16 | g0 << 8 | b0; continue;
                    }
                    int ix = (int)Math.Floor(mx); if (!use || ix < 0 || ix >= mw - 1) { pp[n + x] = -16777216 | s.Bg.R << 16 | s.Bg.G << 8 | s.Bg.B; continue; }
                    int gx = (int)((mx - ix) * 256), q = iy * mw + ix; uint p0 = (uint)mp[q], p1 = (uint)mp[q + 1], p2 = (uint)mp[q + mw], p3 = (uint)mp[q + mw + 1], w3 = (uint)(gx * gy >> 8), w1 = (uint)gx - w3, w2 = (uint)gy - w3, w0 = 256 - w1 - w2 - w3; uint rb = (p0 & 0xFF00FF) * w0 + (p1 & 0xFF00FF) * w1 + (p2 & 0xFF00FF) * w2 + (p3 & 0xFF00FF) * w3, gg = (p0 >> 8 & 255) * w0 + (p1 >> 8 & 255) * w1 + (p2 >> 8 & 255) * w2 + (p3 >> 8 & 255) * w3; rb = rb >> 8 & 0xFF00FF; gg >>= 8; int cr = (int)(rb >> 16), cb = (int)(rb & 255), un = 256 - fade; pp[n + x] = -16777216 | (cr * fade + s.Bg.R * un >> 8) << 16 | ((int)gg * fade + s.Bg.G * un >> 8) << 8 | cb * fade + s.Bg.B * un >> 8;
                }
            });
            if (open < 0.999) for (int i = 0; i < N; i++) { int j = (i + 1) % N; double dx = px[j] - px[i], dy = py[j] - py[i], d = Math.Sqrt(dx * dx + dy * dy); if (d < 0.01) { dx = -Math.Sin(phi + (i + 0.5) * Math.PI * 2 / N); dy = Math.Cos(phi + (i + 0.5) * Math.PI * 2 / N); d = 1; } dx /= d; dy /= d; double bx = px[i] - cx, by = py[i] - cy, along = bx * dx + by * dy, reach = -along + Math.Sqrt(Math.Max(0, along * along + r * r - bx * bx - by * by)); if (px[i] - cx < r * 1.2) pic.Line(px[i], py[i], px[i] + dx * reach, py[i] + dy * reach, s.Accent, 0.75 * shown, 0.25 * shown, 1.3 * big); }
            Arc(cx, cy, r, r, 0, Math.PI * 2, s.Accent, 1, 2.6 * big); Arc(cx, cy, r * 1.05 + 2 * k, r * 1.05 + 2 * k, 0, Math.PI * 2, s.Accent, 0.4, big); double turn = t * 1.2; for (int i = 0; i < 3; i++) Arc(cx, cy, r * 1.35, r * 1.35, turn + i * 2.094, turn + i * 2.094 + 0.85, s.Fg, 0.5, 1.4 * big); for (int i = 0; i < 48; i++) { double q = i * Math.PI / 24, r1 = r * 1.09 + 2 * k, r2 = r1 + r * (i % 4 == 0 ? 0.10 : 0.05); pic.Line(cx + Math.Cos(q) * r1, cy + Math.Sin(q) * r1, cx + Math.Cos(q) * r2, cy + Math.Sin(q) * r2, s.Accent, 0.45, 0.45, big); }
            // Ribs of the tunnel behind the ring, and dust that rushes past: the speed can be seen.
            foreach (double z in new[] { 1.5, 2.3, 3.6 }) { double q = Diag / (z - oz) * k; if (q < r && q > 2) Arc(cx, cy, q, q, 0, Math.PI * 2, s.Accent, 0.30 * open * (1 - He.Clamp((U - 0.75) * 4)), big); }
            double run = Math.Min(1, speed / 2.4), way = Math.Log(rho) * 0.5, tail = Math.Min(0.3, speed * 0.05), size = Math.Sqrt(w * (double)w + h * (double)h) * 0.62; if (run > 0.03) foreach (Mote q in motes.Take(120)) { double p = Mod(q.P + way * (0.6 + 0.4 * q.W), 1), p0 = Math.Max(0, p - tail), r1 = size * Math.Pow(p, 2.4) + 7, r2 = size * Math.Pow(p0, 2.4) + 5, cc = Math.Cos(q.X * 6.2832), ss = Math.Sin(q.X * 6.2832); pic.Line(cx + cc * r1, cy + ss * r1, cx + cc * r2, cy + ss * r2, He.Mix(s.Fg, s.Accent, q.W * 0.8), run * Math.Min(1, p * 3) * q.W * 0.8, 0, big * (0.8 + 1.7 * p)); }
        }

        /* ---- drawing ---- */
        public void Draw(Graphics g, Rectangle r)
        {
            R = r; int real = Math.Max(1, (int)Math.Round(Ink.Scale(g))), w = R.Width * real, h = R.Height * real; if (pic == null || pic.W != w || pic.H != h) { if (pic != null) pic.Dispose(); pic = new Light(w, h); } k = real; double big = Math.Max(1, h / 700.0); Aim(); if (floor == 0) floor = wall = H - 14;
            double log = Math.Log(rho), rate = Flying && lastLog != 0 ? Math.Abs(log - lastLog) / Math.Max(0.005, Math.Min(0.1, time - drawn)) : 0; speed = He.Ease(speed, rate, 30, 0.03); lastLog = Flying ? log : 0; drawn = time;
            // The room itself changes only when the camera or something in it moves: it is kept as a picture, and what lives is painted on it.
            string key = Flying ? "" : Look(w, h); if (key == "" || key != stillKey)
            {
                bool sides = !Flying || At(W - Aside, CY, 4).X / k - vx < rho; Shell(w, h, false); Hull(big); Parallel.Invoke(() => { if (sides) Pads(big); }, () => Table(big));   /* they do not touch */
                stillKey = key; if (key != "") { if (still == null || still.Length != w * h) still = new int[w * h]; Buffer.BlockCopy(pic.P, 0, still, 0, w * h * 4); }
            }
            else { Buffer.BlockCopy(still, 0, pic.P, 0, w * h * 4); if (storm + dust > 0.02) Shell(w, h, true); }
            Outside(big); Frame(big); Pings(big); Engine(big); Sweep(big); Boxes(); List<Seat> deep = seats.OrderByDescending(x => x.Z).ToList(); foreach (Seat s in deep) Planet(s, big); foreach (Seat s in deep) if (s.Lift >= 0) Rise(s, big); Plate b = Set(); if (b != null && b.Kind != 'c') Beam(b, big); if (Flying) Iris(w, h, big);
            pic.Bloom(0.8f); g.CompositingMode = CompositingMode.SourceCopy; Ink.Blit(g, pic.B, R.X, R.Y); g.CompositingMode = CompositingMode.SourceOver; g.SmoothingMode = SmoothingMode.None; if (Ready) Words(g, b);
        }
        // Everything the kept picture depends on, as one word.
        string Look(int w, int h)
        {
            System.Text.StringBuilder b = new System.Text.StringBuilder(He.Key + w + "x" + h); Action<double, double> add = (v, step) => { b.Append(' '); b.Append((int)Math.Round(v / step)); }; add(lean, 0.008); add(dip, 0.016); add(floor, 0.5); add(wall, 0.5); add(red, 0.02); add(storm, 0.02); add(dust, 0.02); add(Jobs == null ? 0 : (Jobs.Paused ? 1 : 0) + (Jobs.Now != null ? 2 : 0), 1);
            foreach (Bay x in bays) if (!x.Now) { add(x.X, 0.25); add(x.Y, 0.25); add(x.High, 0.25); add(x.Size, 0.01); } return b.ToString();
        }
        // Light from the planet down to what is said about it.
        void Beam(Plate b, double big) { Sess s = Host_ ?? picked; Seat q = seats.FirstOrDefault(z => z.S == s); if (q == null || q.Size < 0.5) return; Color c = Hue(s); double x = (q.P.X - R.X) * k, y = (q.P.Y - R.Y + q.Rad) * k, y1 = (b.Box.Y - R.Y) * k, x0 = (b.Box.X - R.X) * k, x1 = (b.Box.Right - R.X) * k; if (y1 <= y) return; for (int i = 0; i <= 12; i++) pic.Line(x, y, x0 + (x1 - x0) * i / 12, y1, c, i % 12 == 0 ? 0.7 : 0.14, i % 12 == 0 ? 0.35 : 0.03, big * (i % 12 == 0 ? 1.2 : 2.5)); }

        /* ---- words ---- */
        public static string Say(Sess s) { return Asks(s) ? "needs you" : s.Quiet > 0 ? "quiet for " + Hud.Ago(s.Quiet) : s.Status == "working" ? "working" : s.Active ? s.Status : Tracker.Failed(s) ? "failed" : Tracker.Stopped(s) ? "stopped" : s.Seen || s.Unseen ? "done" : "idle"; }
        static string Worked(Sess s) { return s.Active ? "worked " + Hud.Ago(s.Worked) : s.Took >= 1 ? "worked " + Hud.Ago(s.Took) : ""; }
        public string Sum()
        {
            if (Gw == null || Gw.State == "connecting") return "Finding your gateway"; int asks = crew.Count(Asks), work = crew.Count(s => s.Status == "working" && !Asks(s)); if (!Online) return crew.Count == 0 ? "Hermes gateway is off" : "The gateway is away. This is the last that was seen."; if (crew.Count == 0) return "No sessions yet";
            return (asks == 0 ? "Nobody waits for you" : asks == 1 ? "1 session waits for you" : asks + " sessions wait for you") + ", " + work + " at work" + (more > 0 ? ", " + more + " without room on the table" : "");
        }
        void Mid_(Graphics g, string a, Font f, Color c, double x, double y) { Ink.Text(g, a, f, c, (float)(x - He.Width(a, f) / 2), (float)y); }
        void Words(Graphics g, Plate b)
        {
            Skin s = He.T; int asks = crew.Count(Asks); bool warn = asks > 0 || !Online; He.Fill(g, He.A(s.Bg, 0.8), R.X + 8, R.Y + 8, R.Width - 16, 36); He.Fill(g, warn ? s.Tension : s.Accent, R.X + 8, R.Y + 8, 3, 36); Ink.Text(g, "Bridge", He.Name, s.Fg, R.X + 20, R.Y + 9); Ink.Text(g, He.Fit(Sum(), He.Small, (tubes.Count > 0 ? tubes[0].Box.X - R.X : R.Width - 80) - 34), He.Small, warn ? s.Tension : s.Fg2, R.X + 20, R.Y + 26);
            Weather(g); Gauges(g); Queue_(g); Names(g, b); foreach (Hit h in mine.Where(m => m.Label == "BACK" || m.Label == "NEW TASK" || m.Label == "PAUSE" || m.Label == "RESUME")) host.Btn(g, h); if (b != null) Panel(g, b); Hover(g, b);
        }
        void Weather(Graphics g)
        {
            Skin s = He.T; float x0 = (float)(R.X + CX - HalfW + (CY - Top) * 0.34 + 4), y = (float)(R.Y + Low - 20); if (Air == null || Air.Last == null) { Mid_(g, "Network not checked yet", He.Small, s.Fg2, R.X + CX, R.Y + CY - 8); return; }
            if (Air.Bad != "") { float w = Math.Max(He.Width(Air.Word, He.Title), He.Width(Air.Line, He.Small)) + 24; He.Fill(g, He.A(s.Bg, 0.78), (float)(R.X + CX) - w / 2, (float)(R.Y + CY) - 28, w, 44); Mid_(g, Air.Word, He.Title, s.Tension, R.X + CX, R.Y + CY - 26); Mid_(g, Air.Line, He.Small, s.Fg, R.X + CX, R.Y + CY - 3); return; }
            double ms = Air.Ms; Ink.Text(g, "NETWORK " + (ms < 0 ? "" : Math.Round(ms) + " MS"), He.SmallB, Air.Slow ? s.Tension : s.Fg2, x0, y); if (Air.Slow) Mid_(g, "The network is " + Air.Line, He.Name, s.Fg, R.X + CX, R.Y + CY - 14);
        }
        void Gauges(Graphics g)
        {
            Skin s = He.T; foreach (Tube u in tubes)
            {
                bool hot = Hot(u), old = u.W != null && (u.Of.Problem != "" || Passed(u.W)); Color c = hot ? s.Tension : s.Accent; float x = u.Box.X, w = u.Box.Width, y = u.Box.Y, thick = hot ? 5 : 3; string part = Part(u); Ink.Text(g, Tag(u), He.Small, s.Fg2, x, y + 1); Ink.Text(g, part, He.SmallB, u.W == null || old ? s.Fg3 : hot ? c : s.Fg, x + w - He.Width(part, He.SmallB), y + 1);
                He.Fill(g, s.Strong, x, y + 18 - thick / 2, w, thick); if (u.W != null && !Dry(u.W)) He.Fill(g, old ? s.Fg3 : c, x, y + 18 - thick / 2, Math.Max(2, (float)(w * (1 - u.W.Used))), thick); Ink.Text(g, Note(u), He.Small, hot ? c : s.Fg3, x, y + 21);
            }
        }
        void Two(Graphics g, string say, Color c, float x, float room) { List<string> l = He.Wrap(Px.Prose(say).Replace('\n', ' '), He.Small, room); for (int i = 0; i < Math.Min(2, l.Count); i++) Ink.Text(g, i == 1 && l.Count > 2 ? He.Fit(string.Join(" ", l.Skip(1).ToArray()), He.Small, room) : l[i], He.Small, c, x, R.Y + 71 + i * 15); }
        static string Short(string l) { return l == "5 hours" ? "5h" : l == "Week" ? "wk" : l == "Month" ? "mo" : l.Length <= 4 ? l : l.Substring(0, 4); }
        void Queue_(Graphics g)
        {
            Skin s = He.T; float x = (float)(R.Right - Aside + 6), room = (float)Aside - 20; int n = Jobs == null ? 0 : Jobs.Waiting.Count; bool held = Jobs != null && Jobs.Paused, mineDo = held && Jobs.Why == "paused by you"; Ink.Text(g, n == 0 ? "LAUNCH PADS" : "LAUNCH PADS, " + n + " WAITING", He.SmallB, s.Fg, x, R.Y + 54);
            string say = Jobs == null || n == 0 && Jobs.Now == null ? "No task is queued." : held ? mineDo ? "Paused by you." : "Paused: " + Jobs.Why + "." : Jobs.Now != null ? "Running: " + Jobs.Now.Text : "The next one starts now."; Two(g, say, held && !mineDo ? s.Tension : s.Fg2, x, room);
        }
        void Names(Graphics g, Plate b)
        {
            Skin s = He.T; Sess on = Host_ ?? picked; if (seats.Count == 0) { string a = !Online && Gw != null && Gw.State == "offline" ? "Hermes gateway is off" : !Online ? "Finding your gateway" : "The table is empty", c = Online ? "NEW TASK starts a session." : "Sessions appear when it answers."; double y = R.Y + (Low + TableY) / 2 - 10; Mid_(g, a, He.Name, s.Fg, R.X + CX, y); Mid_(g, c, He.Small, s.Fg2, R.X + CX, y + 20); return; }
            foreach (Seat q in seats.OrderBy(x => x.S == on ? 1 : 0)) { q.Box = RectangleF.Empty; if (q.Size < 0.6 || q.Gone > 0) continue; string name = He.Fit(Tracker.Name(q.S), He.Small, q.Room), say = He.Fit(Say(q.S), He.Small, q.Room); bool hot = Hue(q.S) == s.Tension; float wn = He.Width(name, He.Small), ws = He.Width(say, He.Small), w = Math.Max(wn, ws), rr = Math.Max(8, q.Rad), x, y; if (q.Side) { x = q.P.X + rr + 9; y = q.P.Y - 15; } else { x = q.P.X - w / 2; y = q.P.Y + rr + 8; } He.Fill(g, He.A(s.Bg, 0.6), x - 3, y, w + 6, 29); Ink.Text(g, name, He.Small, q.S == on ? s.Fg : q.S.Active || Asks(q.S) || q.S.Unseen ? s.Fg : s.Fg2, q.Side ? x : q.P.X - wn / 2, y); Ink.Text(g, say, He.Small, hot ? s.Tension : q.S.Active ? s.Accent : s.Fg3, q.Side ? x : q.P.X - ws / 2, y + 14); RectangleF body = new RectangleF(q.P.X - rr - 6, q.P.Y - rr - 6, 2 * rr + 12, 2 * rr + 12); q.Box = RectangleF.Union(body, new RectangleF(x - 3, y, w + 6, 29)); if (q.S == on || q.Box.Contains(mouse)) He.Brackets(g, Rectangle.Round(body), q.S == on ? Hue(q.S) : s.Fg, 7); }
        }
        void Panel(Graphics g, Plate b)
        {
            Skin s = He.T; Rectangle o = b.Box; Sess h = Host_; Color c = b.Kind == 'q' ? s.Tension : b.Kind == 's' ? Hue(picked) : s.Accent; He.Fill(g, He.A(s.Bg, 0.93), o.X, o.Y, o.Width, o.Height); He.Brackets(g, o, c, 16); He.Fill(g, c, o.X, o.Y, o.Width, 2); List<Hit> own = mine.SkipWhile(m => m.Label != "panel").Skip(1).ToList(); float room = own.Where(m => m.R.Y == o.Y + 10).Select(m => m.R.X).DefaultIfEmpty(o.Right).Min() - o.X - 26;
            if (b.Kind == 's')
            {
                string w = Worked(picked), act = Asks(picked) ? "" : picked.Status == "working" ? picked.DoingText == "" ? "working" : Px.Prose(picked.DoingText) : picked.LastReply != "" ? Px.Prose(picked.LastReply) : "It does nothing at the moment."; Ink.Text(g, He.Fit(Tracker.Name(picked), He.Name, room), He.Name, s.Fg, o.X + 14, o.Y + 8); Ink.Text(g, He.Fit(Say(picked) + (w == "" ? "" : ", " + w), He.Small, room), He.Small, c == s.Tension ? c : s.Fg2, o.X + 14, o.Y + 26); Ink.Text(g, He.Fit(act, He.Small, o.Width - 28), He.Small, s.Fg, o.X + 14, o.Y + 45);
                int n = picked.Steps.Count; if (n > 0) { string done = picked.Done + " of " + n + " steps done"; float dw = He.Width(done, He.Small); Ink.Text(g, done, He.Small, s.Fg2, o.X + 14, o.Y + 65); He.Meter(g, new Rectangle((int)(o.X + 26 + dw), o.Y + 66, (int)(o.Width - 42 - dw), 12), picked.Done / (double)n, c); }
            }
            else if (b.Kind == 'c')
            {
                int i = Jobs.Waiting.IndexOf(chosen) + 1; Ink.Text(g, He.Fit("WAITING TASK " + i + " OF " + Jobs.Waiting.Count, He.SmallB, room), He.SmallB, s.Accent, o.X + 14, o.Y + 15); for (int j = 0; j < b.Rows; j++) Ink.Text(g, lines[scroll + j], He.Prose, s.Fg, o.X + 14, o.Y + b.Text.Y + j * 18); Ink.Text(g, Armed ? "Click once more and it is gone from the queue." : Folders.Tail(chosen.Folder, He.Small, o.Width - 28), He.Small, Armed ? s.Tension : s.Fg2, o.X + 14, o.Y + b.WhyY + 3);
            }
            else
            {
                Prompt p = h.Prompts.FirstOrDefault(); bool ap = p != null && p.Kind == "approval"; int others = crew.Count(Asks) - 1; string head = p == null ? "WAITING" : ap ? "HERMES ASKS FOR YOUR OK" : p.Kind == "clarify" ? "HERMES HAS A QUESTION" : "HERMES NEEDS YOU"; if (p != null && p.Timeout > 0) { double left = Math.Max(0, p.Timeout - (DateTime.Now - p.Seen).TotalSeconds); head += ", " + (int)left / 60 + ":" + ((int)left % 60).ToString("00") + " LEFT"; }
                Ink.Text(g, He.Fit(head, He.SmallB, room), He.SmallB, s.Tension, o.X + 14, o.Y + 9); string more_ = others > 0 ? others == 1 ? ", 1 more after this" : ", " + others + " more after this" : ""; float mw = He.Width(more_, He.Small); string nm = He.Fit(Tracker.Name(h), He.Name, room - mw - 4); Ink.Text(g, nm, He.Name, s.Fg, o.X + 14, o.Y + 25); if (more_ != "") Ink.Text(g, more_, He.Small, s.Fg2, o.X + 15 + He.Width(nm, He.Name), o.Y + 28);
                Rectangle q = b.Text; q.Offset(o.X, o.Y); if (ap) He.Box(g, q, s.Muted, s.Border); for (int i = 0; i < b.Rows; i++) Ink.Text(g, lines[scroll + i], ap ? He.Mono : He.Prose, s.Fg, q.X + (ap ? 8 : 0), q.Y + 6 + i * 18); for (int i = 0; i < b.Why.Count; i++) Ink.Text(g, b.Why[i], He.Small, s.Fg2, o.X + 15, o.Y + b.WhyY + i * 15); for (int i = 0; i < b.Error.Count; i++) Ink.Text(g, b.Error[i], He.Small, s.Tension, o.X + 15, o.Y + b.ErrorY + i * 15);
            }
            if (b.More > 0) { int rest = lines.Count - scroll - b.Rows; Ink.Text(g, rest > 0 ? "+" + rest + (rest == 1 ? " LINE" : " LINES") + ", CLICK OR SCROLL" : "END, CLICK FOR THE TOP", He.SmallB, s.Accent, o.X + 15, o.Y + b.More); } foreach (Hit m in own.Where(m => m.Label != "scroll" && m.Label != "x")) host.Btn(g, m); Hit cross = own.FirstOrDefault(m => m.Label == "x"); if (cross != null) { Color k1 = host.Hot(cross) ? s.Accent : s.Fg2; for (int i = 0; i < 9; i++) { He.Fill(g, k1, cross.R.X + 9 + i, cross.R.Y + 9 + i, 1, 1); He.Fill(g, k1, cross.R.X + 17 - i, cross.R.Y + 9 + i, 1, 1); } }
        }
        void Hover(Graphics g, Plate b)
        {
            if (b != null && b.Box.Contains(mouse)) return; List<string> l = null; Skin s = He.T; Color c = s.Accent; Tube u = tubes.FirstOrDefault(x => x.Box.Contains(mouse)); Bay a = bays.Where(x => x.Gone == 0 && x.Box.Contains(mouse)).OrderBy(x => x.Now ? 1 : 0).FirstOrDefault(); Seat q = seats.FirstOrDefault(x => x.Box.Contains(mouse));
            if (u != null) { l = Tell(u, hidden); if (Hot(u)) c = s.Tension; }
            else if (a != null) { l = He.Wrap(Px.Prose(a.C.Text), He.Small, 270); if (l.Count > 5) { l = l.Take(5).ToList(); l[4] = He.Fit(l[4] + " ........", He.Small, 270); } l.Insert(0, a.Now ? Flown(a.C) ? "Running, its planet is on the table" : "Running" : "Waiting, number " + (Jobs.Waiting.IndexOf(a.C) + 1)); }
            else if (q != null && He.Width(Tracker.Name(q.S), He.Small) > q.Room) l = He.Wrap(Px.Prose(Tracker.Name(q.S)), He.Small, 270).Take(3).ToList(); else if (trace.Contains(mouse) && Air != null && Air.Last != null) { l = new List<string> { "The last " + Air.Samples.Count + (Air.Samples.Count == 1 ? " check" : " checks"), "The network is " + Air.Line, "A full red line is a lost one." }; } if (l == null) return;
            float w = l.Max(x => He.Width(x, He.Small)) + 20, h = l.Count * 15 + 8, x0 = Math.Max(R.X + 6, Math.Min(R.Right - 6 - w, mouse.X + 14)), y0 = mouse.Y + 18; if (y0 + h > R.Bottom - 6 || b != null && y0 + h > b.Box.Y - 2) y0 = Math.Max(R.Y + 50, mouse.Y - h - 8); He.Fill(g, He.A(s.Bg, 0.95), x0, y0, w, h); He.Fill(g, c, x0, y0, 2, h); for (int i = 0; i < l.Count; i++) Ink.Text(g, l[i], He.Small, i == 0 ? s.Fg : s.Fg2, x0 + 10, y0 + 4 + i * 15);
        }
        public bool Place(Sess s, out PointF at, out float r) { Seat q = seats.FirstOrDefault(x => x.S.Id == s.Id); at = q == null ? new PointF((float)(R.X + CX), (float)(R.Y + TableY)) : q.P; r = q == null ? 9 : Math.Max(6, q.Rad); return q != null; }
        public void Demo(Point m, Func<double> now) { mouse = m; Now = now; }
        public void DemoPick(Sess s) { Pick(s); }

        /* ---- tests ---- */
        public static void Tests(Action<string, bool> Is)
        {
            bool motion = PixelForm.Motion; PixelForm.Motion = true; try { using (Lounge l = new Lounge(true)) Run(l, Is); } catch (Exception e) { Is("bridge: " + e, false); } finally { PixelForm.Motion = motion; }
        }
        static void Run(Lounge l, Action<string, bool> Is)
        {
            double now = 100; int closed = 0, cards = 0, dives = 0, fresh_ = 0; List<string> said = new List<string>(); Rectangle r = new Rectangle(0, 62, 760, 480); Gateway g = new Gateway { State = "online" }; List<Hit> hits = new List<Hit>(); Bridge b = new Bridge(l) { Now = () => now, Closed = () => closed++, Card = s => cards++, Dive = s => dives++, NewTask = () => fresh_++ }; b.Answer = (p, v) => { said.Add(p.Id + " " + v); p.Sending = true; return Task.FromResult(0); };
            using (Bitmap pic_ = new Bitmap(760, 542)) using (Graphics gr = Graphics.FromImage(pic_))
            {
                Px.Prep(gr); Action lay = () => { hits.Clear(); b.Lay(hits, r); }; Action<double> run = x => { for (double a = 0; a < x - 0.001; a += 0.03) { b.Step(0.03); now += 0.03; } b.Draw(gr, r); lay(); }; Func<string, Hit> find = x => hits.FirstOrDefault(h => h.Label == x); Bitmap m0 = new Bitmap(760, 480, PixelFormat.Format32bppPArgb);
                b.Open(r); Is("bridge: with nothing known it says so", b.Sum() == "Finding your gateway" && b.Fuel == null); b.Map(m0, new PointF(380, 220)); run(0.3); bool fly = b.Flying, hush = hits.Count == 0; run(1.2); Is("bridge: a flight ends in the room", fly && hush && b.Inside); Is("bridge: no plan, no number", b.tubes.Count == 0 && find("PAUSE") == null); b.Back(); bool away = b.Leaving; run(1); Is("bridge: and back to the map", away && !b.On && closed == 1);
                b.Gw = g; b.Open(r); b.Press(new Point(5, 65), MouseButtons.Left); bool click = b.Inside; b.Key(Keys.Escape); bool leave = b.Leaving; b.Key(Keys.Escape); Is("bridge: a click or Escape skips, Escape leaves", click && leave && !b.On); PixelForm.Motion = false; b.Open(r); bool still = b.Inside; b.Back(); Is("bridge: without motion it is there at once", still && !b.On); PixelForm.Motion = true;
                DateTime t0 = DateTime.Now; Func<string, string, string, int, string[], Sess> ask = (id, kind, text, ago, ch) => { Sess s = new Sess { Id = id, Title = id.ToUpper(), Status = "waiting", AskedAt = t0.AddSeconds(-ago), LastActive = Tracker.Unix(DateTime.UtcNow) }; s.Prompts.Add(new Prompt { Id = "p" + id, Sid = id, Kind = kind, Text = text, Seen = t0.AddSeconds(-ago), Choices = ch.ToList() }); g.T.All[id] = s; return s; };
                Sess idle = new Sess { Id = "i", Title = "Idle", LastActive = Tracker.Unix(DateTime.UtcNow) }; g.T.All["i"] = idle; Sess b2 = ask("b", "approval", "second", 20, new[] { "deny", "once", "always" }), a1 = ask("a", "approval", string.Join("\n", Enumerable.Range(0, 80).Select(i => "echo line-" + i + " " + new string('x', i)).ToArray()) + "\nrm -rf the-last-word", 60, new[] { "once", "deny" }), c3 = ask("c", "clarify", "Which one?", 5, new[] { "red", "blue" });
                b.Open(r); run(0.1); bool early = find("ALLOW ONCE") == null; run(1.05); while (b.Question == null && b.t < 1.3) run(0.03); Hit ok = find("ALLOW ONCE"); Is("bridge: the longest wait comes first", early && b.Question == a1.Prompts[0] && b.seats.OrderByDescending(s => s.TY).ThenBy(s => Math.Abs(s.TX - b.CX)).First().S != idle && b.crew[0] == a1 && b.crew[1] == b2 && b.crew[2] == c3); Is("bridge: only the choices that were sent", ok != null && find("DENY") != null && find("ALWAYS ALLOW") == null && find("ALLOW THIS SESSION") == null); ok.Do(); Is("bridge: a click too early answers nothing", ok.Off && said.Count == 0);
                HashSet<int> read = new HashSet<int>(); for (int i = 0; i < 400; i++) { Plate q = b.Set(); for (int j = 0; j < q.Rows; j++) read.Add(b.scroll + j); b.Wheel(-120); } Is("bridge: the whole command can be read", read.Count == b.lines.Count && string.Join("", b.lines.ToArray()).Replace(" ", "") == a1.Prompts[0].Text.Replace("\n", "").Replace(" ", "") && b.lines[b.lines.Count - 1].Contains("the-last-word"));
                run(0.63); foreach (Keys q in new[] { Keys.Enter, Keys.Space, Keys.Y, Keys.A }) b.Key(q); Is("bridge: no key answers", said.Count == 0); b.Choose(a1.Prompts[0], "always"); b.Choose(b2.Prompts[0], "once"); Is("bridge: no choice that was not sent, no question that is not on show", said.Count == 0); ok = find("ALLOW ONCE"); bool ready = !ok.Off; ok.Do(); ok.Do(); lay(); Is("bridge: a double click answers once", ready && said.Count == 1 && said[0] == "pa once" && find("SENDING").Off); Prompt pa = a1.Prompts[0]; pa.Sending = false; pa.Error = "Not sent (x)."; run(0.03); Is("bridge: an error is shown and it can be tried again", b.Set().Error.Count == 1 && !find("ALLOW ONCE").Off);
                ok = find("ALLOW ONCE"); ok.Do(); g.T.Close(a1, pa); a1.Status = "working"; ok.Do(); Is("bridge: a late click finds nothing", said.Count == 2); run(0.03); Hit nx = find("ALLOW ONCE"); bool held = nx != null && nx.Off; nx.Do(); Is("bridge: the next one comes forward, guarded again", b.Question == b2.Prompts[0] && held && said.Count == 2 && find("ALWAYS ALLOW") != null); run(0.65); Is("bridge: and then can be answered", !find("ALLOW ONCE").Off);
                b.Key(Keys.Escape); run(0.03); Is("bridge: Escape leaves and answers nothing", b.Leaving && said.Count == 2 && find("ALLOW ONCE") == null); b.Skip(); b.Open(r); b.Skip(); run(0.7); g.T.Close(b2, b2.Prompts[0]); b2.Status = "working"; run(0.03); Is("bridge: answered elsewhere, it disappears", b.Question == c3.Prompts[0] && find("ALLOW ONCE") == null); Is("bridge: a question leads to the card, after the guard", find("ANSWER ON THE CARD").Off && find("RED") == null); run(0.65); find("ANSWER ON THE CARD").Do(); Is("bridge: which opens", cards == 1);
                Sess d4 = ask("d", "approval", "four", 1, new[] { "once", "deny" }); run(0.05); bool stays = b.Question == c3.Prompts[0]; find("NEXT").Do(); run(0.03); bool turned = b.Question == d4.Prompts[0] && find("ALLOW ONCE").Off; g.T.All.Remove("d"); run(0.03); Is("bridge: NEXT turns to the other one, a gone session takes its question along", stays && turned && b.Question == c3.Prompts[0] && !b.seats.Any(s => s.S == d4 && s.Gone == 0));
                Sess f6 = ask("f", "approval", "six", 1, new[] { "once", "deny" }); run(0.05); find("NEXT").Do(); run(0.7); bool six = b.Question == f6.Prompts[0]; g.T.Close(f6, f6.Prompts[0]); run(0.03); Is("bridge: after NEXT the others come forward too", six && f6.Status == "waiting" && b.Question == c3.Prompts[0]); g.T.All.Remove("f"); run(0.7);
                b.Covered = true; run(0.7); bool none = b.Question == null && b.asked == null; b.Covered = false; run(0.03); Is("bridge: back from a city the guard starts again", none && find("ANSWER ON THE CARD").Off); g.T.All.Remove("c"); run(0.1); Is("bridge: nothing asked, no panel", b.Set() == null); find("seat i").Do(); run(0.05); Is("bridge: a planet shows its session", b.Set().Kind == 's' && find("DIVE") != null && find("OPEN CARD") != null); find("DIVE").Do(); Is("bridge: DIVE", dives == 1); Sess e5 = ask("e", "approval", "five", 1, new[] { "once", "deny" }); run(0.05); Is("bridge: a new question does not push away what you look at", b.Set().Kind == 's' && find("ANSWER 1") != null && find("ALLOW ONCE") == null); find("ANSWER 1").Do(); run(0.03); Is("bridge: until you turn to it", b.Question == e5.Prompts[0] && find("ALLOW ONCE").Off); g.T.All.Remove("e"); b.Key(Keys.Escape); b.Skip();
                Queue jobs = new Queue("") { Paused = true, Why = "Vizor was restarted" }; List<string> began = new List<string>(); jobs.Launch = c => { began.Add(c.Text); return Task.FromResult(""); }; for (int i = 0; i < 10; i++) jobs.Waiting.Add(new Chore { Id = "j" + i, Text = "Task " + i, Folder = "C:\\Demo" }); b.Jobs = jobs; b.Open(r); b.Skip(); run(0.1); Is("bridge: ten tasks, ten rockets, no two on one pad", b.bays.Count == 10 && b.bays.Select(x => (int)x.TX + "," + (int)x.TY).Distinct().Count() == 10);
                find("task j3").Do(); run(0.03); Hit rm = find("REMOVE"); rm.Do(); rm.Do(); run(0.03); bool sure = jobs.Waiting.Count == 10 && find("REALLY REMOVE").Off; run(0.55); find("REALLY REMOVE").Do(); run(0.6); Is("bridge: a task goes with a second click, not with a double click", sure && jobs.Waiting.Count == 9 && !jobs.Waiting.Any(c => c.Id == "j3") && b.bays.Count == 9 && b.Set() == null); find("task j4").Do(); run(0.03); find("REMOVE").Do(); run(4.2); Is("bridge: and is safe again after a while", find("REMOVE") != null && find("REALLY REMOVE") == null); b.Key(Keys.Escape); run(0.03);
                find("NEW TASK").Do(); find("RESUME").Do(); run(0.03); bool went = !jobs.Paused && began.Count == 1 && jobs.Now != null && jobs.Now.Text == "Task 0"; find("PAUSE").Do(); bool once = !jobs.Paused; run(0.6); find("PAUSE").Do(); run(0.03); Is("bridge: a double click on RESUME does not pause again", once); Is("bridge: RESUME, PAUSE and NEW TASK", went && jobs.Paused && find("RESUME") != null && fresh_ == 1); g.T.Await("n1", "C:\\Demo", "Task 0"); jobs.Now.Sid = "n1"; run(0.1); Seat ns = b.seats.First(s => s.S.Id == "n1"); bool up = ns.Lift >= 0; run(2.6); Is("bridge: a new session lifts off and becomes a planet", up && ns.Lift < 0 && ns.Size > 0.9 && b.Flown(jobs.Now));
                Quota f = new Quota(null); b.Fuel = f; f.Plans.Add(new Plan { Name = "Nova" }); run(0.03); bool blank = b.tubes.Count == 1 && b.tubes[0].W == null && Note(b.tubes[0]) == "not checked" && Tell(b.tubes[0], 0).Contains("Nothing is known yet."); f.Plans[0].Problem = "timed out"; bool prob = Note(b.tubes[0]) == "check failed" && Hot(b.tubes[0]); f.Plans[0].Problem = ""; f.Plans[0].Windows.Add(new Window { Label = "5 hours", Used = 0.62, Reset = DateTime.Now.AddHours(2), Out = DateTime.Now.AddHours(1) }); run(0.03); Is("fuel: unknown, a problem, a forecast", blank && prob && Note(b.tubes[0]).StartsWith("empty ") && Hot(b.tubes[0]) && Tell(b.tubes[0], 0)[1] == "62% used, 38% left"); f.Plans[0].Windows[0].Used = 1; Is("fuel: used up", Note(b.tubes[0]).StartsWith("back ") && Left(f.Plans[0].Windows[0]) == 0);
                f.Plans[0].Windows[0].Reset = DateTime.Now.AddHours(-1); f.Plans[0].Windows[0].Out = DateTime.MinValue; Is("fuel: a window that started over is not called empty", Note(b.tubes[0]) == "started over" && !Hot(b.tubes[0]) && Tell(b.tubes[0], 0)[2].Contains("not checked since")); for (int i = 0; i < 5; i++) { Plan p = new Plan { Name = "P" + i }; for (int j = 0; j < 3; j++) p.Windows.Add(new Window { Label = "w" + j, Used = j * 0.3 }); f.Plans.Add(p); } run(0.03); Is("fuel: too many limits show the tightest and say so, " + b.tubes.Count, b.tubes.Count >= 3 && b.tubes.Count + b.hidden == 16 && b.tubes.All(u => u.W.Used > 0.5) && b.tubes.Any(u => Dry(u.W) || u.Of.Name == "Nova") && Tell(b.tubes[1], b.hidden).Last().Contains("tightest")); Is("fuel: the lines stay between the words and BACK", b.tubes.All(u => u.Box.Right <= find("BACK").R.X && u.Box.X >= r.X + 20 + He.Width(b.Sum(), He.Small)) && b.tubes.Zip(b.tubes.Skip(1), (x, y) => x.Box.Right <= y.Box.X).All(x => x));
                foreach (string how in new[] { "calm", "storm" }) { b.Air = new Net(""); for (int i = 0; i < 4; i++) b.Air.Note(new Check { Reached = how == "calm", Router = 2, Ping = 20 }, DateTime.Now.AddSeconds(i)); run(6); b.Draw(gr, r); b.Draw(gr, r); int[] kept = (int[])b.pic.P.Clone(); b.stillKey = ""; b.Draw(gr, r); int off = 0; for (int i = 0; i < kept.Length; i++) for (int c = 0; c < 24; c += 8) if (Math.Abs((kept[i] >> c & 255) - (b.pic.P[i] >> c & 255)) > 10) { off++; break; } Is("bridge: the kept room is the room, " + how + (off == 0 ? "" : " " + off), off == 0); }
                for (int i = 0; i < 30; i++) g.T.All["z" + i] = new Sess { Id = "z" + i, Title = "Z", LastActive = Tracker.Unix(DateTime.UtcNow) }; run(0.5); Is("bridge: who has no place is counted", b.more > 0 && b.more + b.seats.Count(s => s.Gone == 0) == g.T.All.Count); Is("bridge: every seat is its own", b.seats.Where(s => s.Gone == 0).Select(s => (int)s.TX + "," + (int)s.TY).Distinct().Count() == b.seats.Count(s => s.Gone == 0)); b.Back(); run(0.1); b.Shut(); Is("bridge: everything is let go", b.Released); m0.Dispose();
            }
        }
    }
}
