using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Vizor.Deck
{
    // His page: a small station in a wide sea behind glass, seen from above, with the bones of a leviathan around it. It can be moved, turned and brought nearer. He goes to where the work is, and looks around when there is none.
    class Pet : Mode
    {
        public Inky Life; public Gateway Gw; public Paper Paper; bool reading; List<string> head = new List<string>(); string headKey = ""; public Action<Sess> Picked = delegate { };
        const int Side = 236, Low = 19, O = 244;                  // O: where the station's own square starts in the sea
        const double Small = 0.62, Home = 35 * Math.PI / 180;
        static Tank tank; static Task<Tank> load;                  // read once, in the background
        readonly Visor body = new Visor(); Stage stage; ushort[] world = new ushort[0]; float[] depth = new float[0]; byte[] veil = new byte[0]; byte[] glow = new byte[0]; int[] soft = new int[0], tmp = new int[0], lit = new int[0]; string shot = "", shade_ = ""; int frame;
        double turn = Home, toTurn = Home, zoom = 1.6, toZoom = 2, px = 439, py = 443, toX = 439, toY = 443, ms, idle = 99, glad, stroke, rest, day = 1; int step = 1; double land = 1.8; bool pressed, moved, spinning, seen, chosen; Point down, mouse; double turn0, x0, y0; string pick = "", goal = "";
        readonly Guests guests = new Guests(); bool mail; Letter letter; List<string> said = new List<string>(); string saidKey = ""; int line_;
        double ix = 434, iy = 444, iz = Low, face = 0.30;                    // where he stands

        public override string Name { get { return "PET"; } }
        public override bool Live { get { return true; } }
        public override Space Fill { get { return Space.Roomy; } }
        // Four steps: the whole sea, the station, and twice nearer. They show the same part in every window size; from 1.5 on in whole steps, so that a voxel stays a clean square.
        double Near(int n) { double f = Math.Max(1, Math.Min(Room_ / 512.0, R.Height / 480.0)); return n == 0 ? Math.Min(Room_ / 1240.0, R.Height / 900.0) : n == 1 ? f < 1.34 ? 1.12 * f : Math.Round(1.12 * f) : Math.Round(n * f); }
        public override void Fitted() { toZoom = Near(step); if (stage == null || !Lounge.Moves) zoom = Lounge.Moves && land > 0 ? Near(0) : toZoom; }
        public override int FrameMs { get { return still ? 50 : 33; } }
        public override string Foot { get { if (guests.Writes) return "Failed: " + L.Blot; return "Drag moves, right drag turns, wheel zooms, double click centres. Click an arm to see its session."; } }
        Inky L { get { return Life ?? (Life = new Inky("")); } }
        bool still = true;
        static void Begin() { if (load == null) load = Task.Run(() => { using (Stream f = Assembly.GetExecutingAssembly().GetManifestResourceStream("tank.bin")) return Tank.Read(f); }); }
        static Tank World { get { if (tank != null) return tank; Begin(); if (load.IsFaulted) return null; if (load.IsCompleted) tank = load.Result; return tank; } }
        public override void Enter() { if (!seen) { seen = true; L.Eyes++; } Begin(); if (load.IsFaulted) { Log.Write("tank: " + load.Exception.InnerException.GetType().Name); } }
        public override void Leave() { if (seen) { seen = false; L.Eyes--; } pressed = spinning = false; }
        public override void Shut() { Leave(); if (stage != null) stage.Dispose(); stage = null; shot = ""; }

        /* ---- where things are ---- */
        int Room_ { get { return R.Width - Side - 12; } }         // the part of the page beside the panel
        Rectangle Panel { get { return new Rectangle(R.Right - Side - 12, R.Y + 12, Side, R.Height - 24); } }
        // Stations of the tank and the way he faces there. The middle is the stage.
        struct Spot { public double X, Y, Face; }
        static Spot At(string s) { return s == "console" ? new Spot { X = 215 + O, Y = 182 + O, Face = -0.36 } : s == "dome" ? new Spot { X = 151 + O, Y = 153 + O, Face = -2.42 } : s == "pad" ? new Spot { X = 238 + O, Y = 152 + O, Face = -0.86 } : s == "skull" ? new Spot { X = 425, Y = 296, Face = -1.86 } : s == "ship" ? new Spot { X = 640, Y = 358, Face = -1.05 } : s == "ruins" ? new Spot { X = 645, Y = 500, Face = 0.22 } : s == "vents" ? new Spot { X = 578, Y = 660, Face = 0.80 } : new Spot { X = 190 + O, Y = 200 + O, Face = 0.30 }; }
        // Out there he takes a way that is kept free, and the same one back.
        static readonly string[] sights = { "skull", "ship", "ruins", "vents" };
        static List<PointF> Way(string s) { List<PointF> l = new List<PointF>(); if (s == "skull") l.Add(new PointF(434, 340)); if (s == "ship") { l.Add(new PointF(502, 502)); l.Add(new PointF(545, 480)); l.Add(new PointF(620, 472)); l.Add(new PointF(646, 410)); } if (s == "ruins") { l.Add(new PointF(502, 502)); l.Add(new PointF(545, 480)); l.Add(new PointF(620, 476)); } if (s == "vents") { l.Add(new PointF(440, 540)); l.Add(new PointF(490, 570)); l.Add(new PointF(505, 620)); } Spot at = At(s); l.Add(new PointF((float)at.X, (float)at.Y)); return l; }
        List<PointF> way = Way(""), path = new List<PointF>(); int gone = 1; double calmFor; int sight; string tour = "";      // way: to where he is; gone: how many points of it are behind him
        void Head(string to) { path.Clear(); if (Array.IndexOf(sights, goal) >= 0) for (int i = Math.Min(gone, way.Count) - 1; i >= 0; i--) if (i < way.Count - 1) path.Add(way[i]); goal = to; way = Way(to); gone = 0; }
        // Nothing to do: after a while he visits one of the places, stays, and comes home.
        string Stroll(Inky l, double dt) { if (l.Mood != Mood.Idle || !Lounge.Moves) { calmFor = 0; return tour = ""; } calmFor += dt; if (tour == "" && calmFor > 20) { tour = sights[sight++ % sights.Length]; calmFor = 0; } else if (tour != "" && calmFor > 34) { tour = ""; calmFor = 0; } return tour; }
        // Most of the work decides: typing and writing at the console, reading at the dome, handing over at the landing pad.
        static string Place(Inky l)
        {
            if (l.Mood == Mood.Waiting || l.Mood == Mood.Sleep || l.Mood == Mood.Ink || l.Mood == Mood.Happy) return ""; Sess s = l.Arm.Where(x => x != null && x.Quiet == 0).OrderBy(x => x.Since).FirstOrDefault(); if (s == null) return "";
            string a = Visor.Act(s); return a == "type" || a == "write" ? "console" : a == "read" || a == "look" ? "dome" : a == "give" ? "pad" : "";
        }

        /* ---- the mouse ---- */
        // One art pixel is as big as one voxel, for him and for the room: the picture is made small and shown enlarged.
        int Big { get { return Math.Max(1, (int)(zoom + 0.01)); } }
        int made = 1; PointF Page(PointF art) { return new PointF(R.X + art.X * made, R.Y + art.Y * made); }
        int Under(Point p) { if (stage == null) return 0; int x = p.X - R.X, y = p.Y - R.Y; if (x < 0 || y < 0 || x >= Room_ || y >= R.Height) return 0; x /= made; y /= made; return x < 0 || y < 0 || x >= stage.W || y >= stage.H ? 0 : stage.Tag[y * stage.W + x]; }
        public override void Press(Point p, MouseButtons b) { if (Panel.Contains(p) || (Reading || Post) && Sheet.Contains(p)) return; pressed = true; moved = false; spinning = b == MouseButtons.Right || (Control.ModifierKeys & Keys.Shift) != 0; down = mouse = p; turn0 = toTurn; x0 = toX; y0 = toY; }
        public override void Drag(Point p)
        {
            int before = Under(mouse); double way = Math.Abs(p.X - mouse.X) + Math.Abs(p.Y - mouse.Y); mouse = p; idle = 0; if (!pressed) { if (before == Visor.Head && Under(p) == Visor.Head) { stroke += way; if (stroke > 170) Fond(); } return; }
            int dx = p.X - down.X, dy = p.Y - down.Y; if (!moved && Math.Abs(dx) + Math.Abs(dy) < 5) return; moved = chosen = true; if (spinning) { toTurn = turn = turn0 + dx * 0.010; return; }
            double c = Math.Cos(turn), s = Math.Sin(turn), gx = -dx / zoom, gy = -dy / (zoom * Tank.Pitch); Middle(x0 + c * gx + s * gy, y0 - s * gx + c * gy); px = toX; py = toY;   // stays under the hand
        }
        void Middle(double x, double y) { toX = Math.Max(40, Math.Min(840, x)); toY = Math.Max(40, Math.Min(840, y)); }
        public override void Release(Point p, MouseButtons b)
        {
            if (!pressed) return; pressed = false; bool click = !moved && !spinning; spinning = false; if (!click) return; int t = Under(p); if (t >= Guests.Bottle && t < Guests.Bottle + Guests.Bottles) Uncork(t - Guests.Bottle); else if (t >= Guests.First && t < Guests.Bottle && guests.Of(t) != null) Choose(guests.Of(t)); else if (t == Visor.News) News(); else if (t == Visor.Head) Fond(); else if (t >= 1 && t <= 8 && L.Arm[t - 1] != null) Choose(L.Arm[t - 1]); else pick = "";
            if (rest > 0 && rest < 0.35) Centre(); rest = 0.001;
        }
        void Centre() { chosen = false; toTurn = turn + Math.IEEERemainder(Home - turn, 2 * Math.PI); step = 1; toZoom = Near(1); toX = 195 + O; toY = 199 + O; }
        public override void Wheel(int delta) { if (Post && Host != null && Sheet.Contains(mouse)) { line_ += delta > 0 ? -2 : 2; return; } int n = Math.Max(0, Math.Min(3, step + (delta > 0 ? 1 : -1))); if (n == step) return; step = n; toZoom = Near(n); idle = 0; land = 0; if (n == 0) { toX = 440; toY = 470; } else if (!chosen) { toX = ix; toY = iy; } }
        public override bool Key(Keys k)
        {
            if (k == Keys.Q || k == Keys.E) { toTurn += (k == Keys.Q ? -1 : 1) * Math.PI / 8; chosen = true; return true; } if (k == Keys.Add || k == Keys.Oemplus) { Wheel(1); return true; } if (k == Keys.Subtract || k == Keys.OemMinus) { Wheel(-1); return true; } if (k == Keys.Home) { Centre(); return true; }
            int dx = k == Keys.Left ? -1 : k == Keys.Right ? 1 : 0, dy = k == Keys.Up ? -1 : k == Keys.Down ? 1 : 0; if (dx == 0 && dy == 0) return false; double c = Math.Cos(turn), s = Math.Sin(turn), go = 26 / zoom; Middle(toX + (c * dx + s * dy) * go, toY + (-s * dx + c * dy) * go); chosen = true; return true;
        }
        /* ---- letters in bottles ---- */
        bool Post { get { return mail && letter != null && L.Mail.Contains(letter); } }
        void Uncork(int n) { if (n < 0 || n >= L.Mail.Count) { mail = false; return; } letter = L.Mail[n]; mail = true; reading = false; line_ = 0; saidKey = ""; }
        void Read_() { int i = L.Mail.IndexOf(letter); L.Mail.Remove(letter); Uncork(Math.Min(i, L.Mail.Count - 1)); }
        void Letter_(Graphics g)
        {
            Skin t = He.T; Rectangle q = Sheet; He.Fill(g, He.A(t.Bg, 0.95), q.X, q.Y, q.Width, q.Height); He.Brackets(g, q, letter.Bad ? t.Tension : t.Accent, 14); int x = q.X + 16, w = q.Width - 32; string text = letter.Text != "" ? letter.Text : letter.S.LastReply, key = letter.Sid + letter.At.Ticks + text.Length + "|" + w; if (key != saidKey) { saidKey = key; said = He.Wrap(Px.Prose(text), He.Prose, w); }
            Ink.Text(g, He.Fit(letter.Title, He.Name, w - 110), He.Name, t.Fg, x, q.Y + 10); string at = Bridge.When(letter.At); Ink.Text(g, at, He.Small, t.Fg3, q.Right - 16 - He.Width(at, He.Small), q.Y + 13); int rows = Math.Max(1, (q.Height - 80) / 18); line_ = Math.Max(0, Math.Min(line_, said.Count - rows)); for (int i = 0; i < rows && line_ + i < said.Count; i++) Ink.Text(g, said[line_ + i], He.Prose, t.Fg2, x, q.Y + 34 + i * 18); if (said.Count == 0) Ink.Text(g, "It ended without words.", He.Prose, t.Fg3, x, q.Y + 34);
            if (said.Count > rows) { string more = "wheel for more, " + Math.Min(said.Count, line_ + rows) + " / " + said.Count; Ink.Text(g, more, He.Small, t.Fg3, q.Right - 16 - He.Width(more, He.Small), q.Bottom - 30); } foreach (string b in new[] { "OPEN CARD ", "DONE", "NEXT LETTER" }) { Hit h = Host.Find(b); if (h != null) Host.Btn(g, h); }
        }

        /* ---- the paper ---- */
        bool Reading { get { return reading && Paper != null && Paper.On && (Paper.Waiting.Count > 0 || Paper.Error != "" || Paper.Busy); } }
        Rectangle Sheet { get { int w = Math.Min(Room_ - 24, 560); int h = Post ? Math.Min(212, R.Height / 2) : 114; return new Rectangle(R.X + (Room_ - w) / 2, R.Bottom - 12 - h, w, h); } }
        // Asked for by you: he looks at once. What he found waits until you have read it.
        void News() { mail = false; if (Paper == null) return; if (Reading && !Paper.Busy) { reading = false; Paper.Error = ""; return; } reading = true; if (Paper.Waiting.Count == 0 && !Paper.Busy) { Task job = Paper.Fetch(true); } }
        void Paper_(Graphics g)
        {
            Skin t = He.T; Rectangle q = Sheet; He.Fill(g, He.A(t.Bg, 0.94), q.X, q.Y, q.Width, q.Height); He.Brackets(g, q, t.Accent, 14); int x = q.X + 16, w = q.Width - 32; if (Paper.Waiting.Count == 0) { Ink.Text(g, Paper.Busy ? "LOOKING FOR NEWS" : "NEWS", He.SmallB, t.Accent, x, q.Y + 12); Ink.Text(g, He.Fit(Paper.Busy ? "Seven public sources, only the headlines." : Paper.Error, He.Prose, w), He.Prose, t.Fg, x, q.Y + 36); return; }
            Story s = Paper.Waiting[0]; string key = s.Url + w; if (headKey != key) { headKey = key; head = He.Wrap(Px.Prose(s.Title).Replace('\n', ' '), He.Name, w); if (head.Count > 2) head = new List<string> { head[0], He.Fit(string.Join(" ", head.Skip(1).ToArray()), He.Name, w) }; }
            Ink.Text(g, s.From.ToUpperInvariant(), He.SmallB, t.Accent, x, q.Y + 11); Ink.Text(g, Bridge.When(s.At), He.Small, t.Fg2, x + He.Width(s.From.ToUpperInvariant(), He.SmallB) + 10, q.Y + 11); string left = Paper.Waiting.Count == 1 ? "the last one" : Paper.Waiting.Count - 1 + " more"; Ink.Text(g, left, He.Small, t.Fg3, q.Right - 16 - He.Width(left, He.Small), q.Y + 11); for (int i = 0; i < head.Count; i++) Ink.Text(g, head[i], He.Name, t.Fg, x, q.Y + 31 + i * 19);
            foreach (string b in new[] { "OPEN IN BROWSER", "MORE LIKE THIS", "SKIP" }) { Hit h = Host.Find(b); if (h != null) Host.Btn(g, h); }
        }
        static bool Deck(double x, double y) { x -= 439.5; y -= 439.5; return x * x + y * y < 96 * 96; }
        double Ground(double x, double y) { return Deck(x, y) || World == null ? Low : Math.Max(Low, Math.Min(36, World.Top(x, y)) + 6); }
        void Choose(Sess s) { pick = pick == s.Id ? "" : s.Id; }
        void Fond() { stroke = 0; glad = 2; L.Touch(); }

        /* ---- frames ---- */
        public override void Step(double dt)
        {
            if (reading && !Reading) reading = false; Inky l = L; bool go = Lounge.Moves; ms += dt * 1000; idle += dt; glad -= dt; stroke = Math.Max(0, stroke - dt * 90); if (rest > 0) { rest += dt; if (rest > 1) rest = 0; } if (!l.Arm.Any(s => s != null && s.Id == pick)) pick = "";
            Func<double, double, double, double> to = (a, b, end) => { double v = go ? He.Ease(a, b, land > 0 ? 2.4 : 9, dt) : b; return Math.Abs(v - b) < end ? b : v; }; turn = to(turn, toTurn, 0.002); zoom = to(zoom, toZoom, 0.004); px = to(px, toX, 0.05); py = to(py, toY, 0.05);
            if (land > 0 && World != null) land -= dt;   // the first look is at the whole sea, then down to the station
            // He walks, he does not slide: turn first, then go. Off the deck he swims, a little above the sand.
            string want = Place(l); if (want == "") want = Stroll(l, dt); else { calmFor = 0; tour = ""; } if (want != goal) Head(want); Spot at = At(goal); if (!go) { ix = at.X; iy = at.Y; iz = Ground(ix, iy); face = at.Face; path.Clear(); gone = way.Count; body.Moving = false; }
            else
            {
                PointF next = path.Count > 0 ? path[0] : way[Math.Min(gone, way.Count - 1)]; double dx = next.X - ix, dy = next.Y - iy, far = Math.Sqrt(dx * dx + dy * dy); bool last = path.Count == 0 && gone >= way.Count - 1; if (!last && far < 6) { if (path.Count > 0) path.RemoveAt(0); else gone++; } if (last && far <= 1.5) gone = way.Count;
                double aim = far > 1.5 ? Math.Atan2(dy, dx) : at.Face, off = Math.IEEERemainder(aim - face, 2 * Math.PI), most = 2.6 * dt; face += Math.Max(-most, Math.Min(most, off)); body.Moving = far > 1.5; if (far > 1.5 && Math.Abs(off) < 0.6) { double v = Math.Min(far, (Deck(ix, iy) ? 34 : 58) * dt); ix += dx / far * v; iy += dy / far * v; } iz = He.Ease(iz, Ground(ix, iy), 4, dt);
            }
            PointF eye = body.Mind(l); if (idle < 5 && l.Mood != Mood.Sleep && stage != null && !pressed) { PointF h = Page(stage.At(ix, iy, iz + 35 * body.Size)); eye = new PointF((float)Math.Max(-1, Math.Min(1, (mouse.X - h.X) / 130.0 * -Math.Sign(Math.Sin(face + turn) + 0.001) * -1)), 0); if (Math.Sin(face + turn) < 0) eye.X = 0; }
            body.Look = eye; body.Glad = glad > 0; body.X = ix; body.Y = iy; body.Z = iz; body.Face = face; body.Size = Small * Visor.Grown(l.Growth); body.Picked = Array.FindIndex(l.Arm, s => s != null && s.Id == pick); body.Step(dt, l); guests.Step(dt, l, ix, iy);
        }

        /* ---- the panel ---- */
        const int Top = 100, RowH = 23;
        Rectangle Line_(int n) { Rectangle p = Panel; return new Rectangle(p.X + 6, p.Y + Top + 22 + n * RowH, p.Width - 12, RowH); }
        Rectangle Shelf(int i) { Rectangle p = Panel; return new Rectangle(p.X + 12 + i * 36, p.Bottom - 40, 32, 30); }
        List<Sess> Team { get { return L.Arm.Where(s => s != null).OrderBy(s => s.Status == "waiting" ? 0 : 1).ThenBy(s => s.Since).ToList(); } }
        public override void Lay(List<Hit> hits)
        {
            List<Sess> l = Team; for (int i = 0; i < l.Count; i++) { Sess s = l[i]; hits.Add(new Hit { R = Line_(i), Label = "arm:" + s.Id, Do = delegate { Choose(s); } }); }
            Sess on = l.FirstOrDefault(s => s.Id == pick); if (on != null) hits.Add(new Hit { R = new Rectangle(Panel.Right - 12 - 92, Panel.Y + 311, 92, 24), Label = "OPEN CARD", Style = 1, Do = delegate { Picked(on); } });
            for (int i = 0; i < Inky.Prizes.Length; i++) { int n = i; hits.Add(new Hit { R = Shelf(i), Label = "wear" + i, Off = !Inky.Prizes[i].Won(L), Do = delegate { L.Dress(n); } }); }
            if (Paper != null && Paper.On) { int n = Paper.Waiting.Count; hits.Add(new Hit { R = new Rectangle(R.X + 12, R.Y + 12, 74, 24), Label = n > 0 ? "NEWS " + n : "NEWS", Style = n > 0 && !Reading ? 1 : 0, Off = Paper.Busy, Do = News }); }
            if (Reading) { Rectangle q = Sheet; hits.Add(new Hit { R = q, Label = "sheet", Off = true }); if (Paper.Waiting.Count > 0) { int y = q.Bottom - 36; hits.Add(new Hit { R = new Rectangle(q.X + 14, y, 136, 26), Label = "OPEN IN BROWSER", Style = 1, Do = Paper.Read_ }); hits.Add(new Hit { R = new Rectangle(q.X + 158, y, 126, 26), Label = "MORE LIKE THIS", Do = Paper.More }); hits.Add(new Hit { R = new Rectangle(q.X + 292, y, 60, 26), Label = "SKIP", Do = Paper.Skip }); } }
            int bx = R.X + (Paper != null && Paper.On ? 94 : 12); if (L.Mail.Count > 0) { hits.Add(new Hit { R = new Rectangle(bx, R.Y + 12, 74, 24), Label = "MAIL " + L.Mail.Count, Name = "Sessions that ended while you were away", Style = Post ? 0 : 1, Do = delegate { if (Post) mail = false; else Uncork(0); } }); bx += 82; }
            if (Post) { Rectangle q = Sheet; int y = q.Bottom - 36; Letter m = letter; hits.Add(new Hit { R = q, Label = "letter", Off = true }); hits.Add(new Hit { R = new Rectangle(q.X + 14, y, 66, 26), Label = "DONE", Style = 1, Do = Read_ }); hits.Add(new Hit { R = new Rectangle(q.X + 88, y, 96, 26), Label = "OPEN CARD ", Do = delegate { Picked(m.S); } }); if (L.Mail.Count > 1) hits.Add(new Hit { R = new Rectangle(q.X + 192, y, 104, 26), Label = "NEXT LETTER", Do = delegate { Uncork((L.Mail.IndexOf(m) + 1) % L.Mail.Count); } }); }
            if (chosen) hits.Add(new Hit { R = new Rectangle(bx, R.Y + 12, 70, 24), Label = "CENTRE", Do = Centre });
        }

        /* ---- the picture ---- */
        public override void Draw(Graphics g)
        {
            Skin t = He.T; Tank w = World; int W = Room_, H = R.Height; int b = Big, aw = (W + b - 1) / b, ah = (H + b - 1) / b; if (stage == null || stage.W != aw || stage.H != ah || made != b) { if (stage != null) stage.Dispose(); stage = new Stage(aw, ah); made = b; shot = ""; }
            if (w == null) { He.Fill(g, t.Bg, R.X, R.Y, W, H); string s = load != null && load.IsFaulted ? "The tank could not be loaded." : "Filling the tank"; Ink.Text(g, s, He.Prose, t.Fg2, R.X + (W - He.Width(s, He.Prose)) / 2, R.Y + H / 2); Board(g); return; }
            Paint(w); GraphicsState st = g.Save(); g.SetClip(new Rectangle(R.X, R.Y, W, H), CombineMode.Intersect); stage.Lay(g, R.X, R.Y, b); g.Restore(st); He.Fill(g, t.Bg, R.X + W, R.Y, R.Width - W, H); foreach (string b_ in new[] { "CENTRE", "NEWS", Paper == null ? "" : "NEWS " + Paper.Waiting.Count }) { Hit h = Host.Find(b_); if (h != null) Host.Btn(g, h); } if (Reading) Paper_(g); if (Post) Letter_(g); foreach (Hit h in Host.Buttons.Where(h => h.Label.StartsWith("MAIL")).ToList()) Host.Btn(g, h); Board(g);
        }
        void Paint(Tank w)
        {
            Stage q = stage; int W = q.W, H = q.H; double z = zoom / made; int gs = made > 1 ? 1 : 2; q.View(W / 2, H * 0.56, turn, px, py, z); if (world.Length != q.K) { world = new ushort[q.K]; depth = new float[q.K]; veil = new byte[q.K]; glow = new byte[(W / 2 + 1) * (H / 2 + 1)]; soft = new int[glow.Length]; tmp = new int[glow.Length]; lit = new int[q.K]; shade_ = ""; }
            int on = L.Arm.Count(s => s != null); double hour = DateTime.Now.TimeOfDay.TotalHours; day = Math.Round(0.62 + 0.38 * Math.Max(0, Math.Cos((hour - 13) / 24 * 2 * Math.PI)), 2); q.Dim = day;
            string key = turn.ToString("R") + "|" + zoom.ToString("R") + "|" + px.ToString("R") + "|" + py.ToString("R") + "|" + W + "x" + H; still = key == shot; if (!still) { w.Shoot(world, depth, W, H, q.CX, q.CY, turn, px, py, z); Sink(q); shot = key; }
            frame++; Buffer.BlockCopy(depth, 0, q.Near, 0, q.K * 4); Array.Clear(q.Tag, 0, q.K); q.Unshade(); Lamps(q, on); Living(q); body.Paint(q, L); guests.Paint(q, L, ix, iy, iz, body.Size); Light(q, on, gs);
        }
        // Eight lamps in the ring of the stage: as many are lit as sessions are at work.
        static PointF LampAt(int i) { double a = Math.PI / 8 + i * Math.PI / 4; return new PointF((float)(439.5 + 84 * Math.Cos(a)), (float)(439.5 + 84 * Math.Sin(a))); }
        void Lamps(Stage q, int on) { Stage.Coat k = new Stage.Coat { Mat = Mat.Lamp, Tag = 30, Extra = 1.2 }; for (int i = 0; i < 8 && i < on; i++) { PointF p = LampAt(i); for (int n = 0; n < 4; n++) q.Ball(p.X, p.Y, Low + 36 + n * 2, 4.7, k); } }

        /* ---- what lives in the water ---- */
        static readonly double[][] weeds = Weeds(), vents = { new[] { 646.0, 732, 94 }, new[] { 683.0, 750, 72 }, new[] { 627.0, 763, 67 }, new[] { 666.0, 704, 55 }, new[] { 700.0, 712, 46 }, new[] { 608.0, 717, 45 } };
        // Ten by the station, the others at the edge of the forest.
        static double[][] Weeds() { List<double[]> l = new List<double[]>(); foreach (int[] w in new[] { new[] { 36, 330, 88 }, new[] { 48, 344, 72 }, new[] { 28, 312, 64 }, new[] { 356, 344, 92 }, new[] { 344, 356, 70 }, new[] { 362, 326, 60 }, new[] { 206, 26, 78 }, new[] { 222, 34, 60 }, new[] { 360, 40, 70 }, new[] { 30, 190, 56 } }) l.Add(new double[] { w[0] + O, w[1] + O, w[2] }); Random r = new Random(8); for (int i = 0; i < 22; i++) l.Add(new[] { 300.0 + i * 12 + r.Next(8), 676 + r.Next(60), 60 + r.Next(50) }); return l.ToArray(); }
        void Fish(Stage q, double t, int n, double cx, double cy, double r0, double z0, double speed, double gap, Stage.Coat fish, Stage.Coat tail)
        {
            double way = speed < 0 ? -1 : 1; for (int i = 0; i < n; i++) { double a = t * speed + i * gap + 0.05 * Math.Sin(t * 0.9 + i), r = r0 + 11 * Math.Sin(i * 2.4 + t * 0.3), x = cx + r * Math.Cos(a), y = cy + r * Math.Sin(a), z = z0 + 7 * Math.Sin(i * 1.7 + t * 0.5), hx = -Math.Sin(a) * way, hy = Math.Cos(a) * way, wag = 1.6 * Math.Sin(t * 7 + i); if (!Sees(q, x, y, z, 14)) continue; for (int k = 0; k < 5; k++) q.Ball(x - hx * k * 1.7 + hy * wag * k * 0.16, y - hy * k * 1.7 - hx * wag * k * 0.16, z, k == 0 ? 1.7 : 2.3 - k * 0.35, fish); q.Ball(x - hx * 9 + hy * wag, y - hy * 9 - hx * wag, z, 1.7, tail); }
        }
        static bool Sees(Stage q, double x, double y, double z, double r) { PointF p = q.At(x, y, z); r *= q.Zoom; return p.X > -r && p.Y > -r && p.X < q.W + r && p.Y < q.H + r; }
        void Living(Stage q)
        {
            double t = Lounge.Moves ? ms / 1000 : 3; Stage.Coat weed = new Stage.Coat { Mat = Mat.Kelp, Tag = 31, Extra = 0.10 }, fish = new Stage.Coat { Mat = Mat.Brass, Tag = 32, Extra = 0.1 }, tail = new Stage.Coat { Mat = Mat.Coral2, Tag = 32, Extra = 0.2 }, air = new Stage.Coat { Mat = Mat.Rim, Tag = 33, Extra = 0.9 }, bell = new Stage.Coat { Mat = Mat.Coral2, Tag = 34, Extra = 0.7 }, lit_ = new Stage.Coat { Mat = Mat.Line, Tag = 34 };
            // One current bends all the weed.
            foreach (double[] w in weeds) { if (!Sees(q, w[0], w[1], 18 + w[2] / 2, 80)) continue; double p = w[0] * 0.7 + w[1]; for (int k = 0; k < w[2]; k += 2) { double u = k / w[2], sway = (5 + 7 * u) * u * Math.Sin(t * 0.7 + p * 0.02 - u * 2.2), x = w[0] + sway + 3 * Math.Sin(k * 0.06 + p), y = w[1] + sway * 0.5 + 3 * Math.Cos(k * 0.05 + p); q.Ball(x, y, 18 + k, 1.3, weed); if (k % 8 == 4) { double a = k * 1.3 + p; for (int n = 1; n < 5; n++) q.Ball(x + Math.Cos(a) * n * 2.6, y + Math.Sin(a) * n * 2.6, 18 + k + n * 0.9, 1.6 - n * 0.2, weed); } } }
            // Two schools go round the station, a third one along the ribs, and small ones live in the skull and by the wreck.
            Fish(q, t, 9, 439, 439, 128, 88, 0.11, 0.13, fish, tail); Fish(q, t, 7, 439, 439, 152, 48, -0.15, -0.11, fish, tail); Fish(q, t, 14, 420, 440, 296, 74, 0.05, 0.045, fish, tail); Fish(q, t, 6, 376, 140, 96, 112, -0.13, -0.16, fish, tail); Fish(q, t, 8, 690, 240, 108, 96, 0.12, 0.14, fish, tail);
            // Jellyfish: they pulse upwards and sink again.
            for (int i = 0; i < 9; i++)
            {
                bool here = i < 5; double a = i * 2.4, cx = here ? 190 : 760, cy = here ? 690 : 150, x = cx + (30 + i * 9) * Math.Cos(a + t * 0.03), y = cy + (24 + i * 8) * Math.Sin(a + t * 0.03), beat = Math.Sin(t * 1.3 + i * 1.9), z = 84 + i * 6 % 23 + 9 * Math.Sin(t * 0.22 + i) + beat * 1.5, r = 6 + i % 3 * 1.6; if (!Sees(q, x, y, z, 30)) continue;
                for (int k = 0; k < 4; k++) q.Ball(x, y, z + k * 1.5, r * (1 - k * 0.17) * (1 + 0.08 * beat), bell); for (int n = 0; n < 6; n++) { double b = n * Math.PI / 3 + i; q.Ball(x + Math.Cos(b) * r * 0.9, y + Math.Sin(b) * r * 0.9, z, 1.1, lit_); for (int k = 1; k < 8; k++) q.Ball(x + Math.Cos(b) * r * 0.55 + 1.6 * Math.Sin(t * 1.3 - k * 0.6 + n), y + Math.Sin(b) * r * 0.55 + 1.6 * Math.Cos(t * 1.1 - k * 0.6 + n), z - k * 2.6, 0.9, bell); }
            }
            // Air from the pipe, the dome and a crack in the sand, and from every hot spring.
            for (int i = 0; i < 18; i++) { double u = (t * (0.10 + i % 5 * 0.012) + i * 0.217) % 1; int from = i % 3; double x = (from == 0 ? 300 : from == 1 ? 110 : 60) + O, y = (from == 0 ? 60 : from == 1 ? 122 : 300) + O; q.Ball(x + 4 * Math.Sin(u * 9 + i), y + 4 * Math.Cos(u * 8 + i * 2), 24 + u * 104, 0.7 + i % 3 * 0.5, air); }
            for (int i = 0; i < 48; i++) { double[] v = vents[i % 6]; double u = (t * (0.13 + i % 7 * 0.012) + i * 0.137) % 1; q.Ball(v[0] + (2 + 7 * u) * Math.Sin(u * 7 + i), v[1] + (2 + 7 * u) * Math.Cos(u * 6 + i * 2), v[2] + u * (164 - v[2]), 0.8 + i % 4 * 0.5 + u, air); }
        }

        /* ---- colour and glow ---- */
        // The sea floor with its lamp light and shadow is kept, and coloured again only when the view, the lamps or his place change, or for the drifting light net.
        const float Turn = 651.8986f; static readonly float[] wave = Enumerable.Range(0, 4096).Select(i => (float)Math.Sin(i * 2 * Math.PI / 4096)).ToArray();
        void Floor(Stage q, int on)
        {
            int net_ = Lounge.Moves ? frame / 4 : 0; string key = shot + "|" + He.Key + on + "|" + Math.Round(day, 2) + "|" + Math.Round(ix, 1) + "|" + Math.Round(iy, 1) + "|" + Math.Round(body.Size, 3) + "|" + net_; if (key == shade_) return; shade_ = key;
            Skin t = He.T; int W = q.W, H = q.H; int[] ink = Mat.Inks(); float time = Lounge.Moves ? (float)(ms / 1000 % 5000) : 3, drift = time * 0.28f; int dim = (int)Math.Round(32 * Math.Log(day, 2)); int n_ = Math.Min(8, on); float[] lx = new float[n_], ly = new float[n_]; for (int i = 0; i < n_; i++) { PointF p = LampAt(i), o = q.At(p.X, p.Y, Low); lx[i] = o.X; ly[i] = o.Y; }
            float reach = (float)(1 / (62 * q.Zoom)), flat = (float)(1 / Tank.Pitch), broad = (float)(1 / (40 * body.Size * q.Zoom)), iz = (float)(1 / q.Zoom), cx = (float)q.CX, cy = (float)q.CY; PointF shade = q.At(ix, iy, Deck(ix, iy) ? Low : iz - 5); Color a_ = He.Mix(t.Bg, t.Strong, 0.20), b_ = He.Mix(t.Bg, Color.Black, 0.35);
            int mist = Mist(); Parallel.For(0, H, y =>
            {
                int row = y * W, back = He.Mix(a_, b_, Math.Abs(y / (double)H - 0.45) * 1.6).ToArgb(); float ny = (y - cy) * iz * 0.12f, s1 = 1.3f * (float)Math.Sin(ny + time * 0.35f), s2 = ny * 1.2f, s3 = ny * 0.31f + time * 0.045f; 
                for (int x = 0; x < W; x++)
                {
                    int i = row + x, v = world[i]; if (v == 0) { lit[i] = back; continue; } int m = v >> 8, l = v & 255; if (Mat.Glow[m] > 0) { lit[i] = veil[i] > 0 ? Under_(ink[v], back, veil[i]) : ink[v]; continue; }
                    l += dim; float add = 0; for (int k = 0; k < lx.Length; k++) { float dx = (x - lx[k]) * reach, dy = (y - ly[k]) * flat * reach, r = dx * dx + dy * dy; if (r < 1) add += (1 - r) * (1 - r); } if (add > 0) l += 5 * (int)(12f * (add > 1.4f ? 1.4f : add) + 0.5f);
                    if (m == Mat.Deck || m == Mat.Dark || m == Mat.Sand) { float sx = (x - shade.X) * broad, sy = (y - shade.Y) * flat * broad, sr = sx * sx + sy * sy; if (sr < 1) l -= 4 * (int)(5 * (1 - sr) + 0.5f); }
                    if (m == Mat.Sand || m == Mat.Rock || m == Mat.Deck) { { float nx = (x - cx) * iz * 0.075f; float w = wave[(int)((nx + s1) * Turn) & 4095] + wave[(int)((s2 + 1.2f * wave[(int)((nx * 0.9f - drift) * Turn) & 4095]) * Turn) & 4095]; if (l > 124) { float k = 1 - (w < 0 ? -w : w) * 1.35f, sun = (l - 124) * 0.03f; if (sun > 1) sun = 1; if (k < 0) k = 0; k *= k; k = (0.35f * k + 0.65f * k * k * k) * 48 + 13 * wave[(int)((nx * 0.27f + s3 + 80 + 0.8f * wave[(int)((ny * 0.23f - nx * 0.11f + 80) * Turn) & 4095]) * Turn) & 4095]; l += 3 * (int)((m == Mat.Deck ? 0.45f : 1f) * k * sun / 3); } } }
                    lit[i] = Haze(ink[m << 8 | (l < 1 ? 1 : l > 255 ? 255 : l)], depth[i], mist); if (veil[i] > 0) lit[i] = Under_(lit[i], back, veil[i]);
                }
            });
        }
        // The sea has no walls: near its end the ground gets dark, along an uneven line, and what lies behind that line is water. 0: seen in full, 255: gone.
        void Sink(Stage q)
        {
            int W = q.W; float c = (float)Math.Cos(turn), s = (float)Math.Sin(turn), z1 = (float)(1 / q.Zoom), F = (float)q.Flat, U = (float)q.Rise, ox = (float)px, oy = (float)py, cx = (float)q.CX, cy = (float)q.CY, end = World.N;
            Parallel.For(0, q.H, y =>
            {
                float Y = (y + 0.5f - cy) * z1; for (int x = 0, i = y * W; x < W; x++, i++)
                {
                    veil[i] = 0; if (world[i] == 0) continue; float gx = (x + 0.5f - cx) * z1, gy = F * Y + U * depth[i], u = c * gx + s * gy + ox, v = -s * gx + c * gy + oy, a = Math.Min(u, end - u), b = Math.Min(v, end - v); if (a > 100 && b > 100) continue;
                    float wob = 9 * wave[(int)((u * 0.031f + 1.7f * wave[(int)((v * 0.017f + 40) * Turn) & 4095] + 40) * Turn) & 4095] + 7 * wave[(int)((v * 0.043f + 40) * Turn) & 4095], fa = (a - 14 + wob) / 62, fb = (b - 14 + wob) / 62; fa = fa < 0 ? 0 : fa > 1 ? 1 : fa; fb = fb < 0 ? 0 : fb > 1 ? 1 : fb; float k = fa * fb; k = k * k * (3 - 2 * k);
                    veil[i] = (byte)(255 - 255 * k); if (veil[i] > 251) { world[i] = 0; veil[i] = 0; depth[i] = -1e9f; }
                }
            });
        }
        static int Under_(int c, int back, int k) { int n = 255 - k; return 255 << 24 | ((c >> 16 & 255) * n + (back >> 16 & 255) * k) / 255 << 16 | ((c >> 8 & 255) * n + (back >> 8 & 255) * k) / 255 << 8 | ((c & 255) * n + (back & 255) * k) / 255; }
        // The water takes the colour out of what is far away.
        static int Mist() { return He.Mix(He.Mix(He.T.Bg, He.T.Strong, 0.75), He.T.Accent, 0.16).ToArgb(); }
        static int Haze(int c, float near, int mist) { float f = (-near - 60) * 0.30f; if (f <= 0) return c; int k = f > 120 ? 120 : (int)f, n = 256 - k; return 255 << 24 | ((c >> 16 & 255) * n + (mist >> 16 & 255) * k >> 8) << 16 | ((c >> 8 & 255) * n + (mist >> 8 & 255) * k >> 8) << 8 | (c & 255) * n + (mist & 255) * k >> 8; }
        // Shadows of all that lives, on the ground, on the station and on each other. Four looks per pixel make the edge soft.
        void Shadows(Stage q)
        {
            if (!q.Shaded) return; int W = q.W; float c = (float)Math.Cos(turn), s = (float)Math.Sin(turn), z1 = (float)(1 / q.Zoom), F = (float)q.Flat, U = (float)q.Rise, ax = (float)(Stage.Kx / Stage.Kz), ay = (float)(Stage.Ky / Stage.Kz), ox = (float)px + Stage.Edge, oy = (float)py + Stage.Edge, cx = (float)q.CX, cy = (float)q.CY; byte[] map = q.Shade, tag = q.Tag; int[] P = q.P; ushort[] hit = q.Hit; float[] dep = q.Near; const int S = Stage.Wide;
            Parallel.For(0, q.H, y =>
            {
                float Y = (y + 0.5f - cy) * z1; for (int x = 0, i = y * W; x < W; x++, i++)
                {
                    int t = tag[i], v = t == 0 ? world[i] : hit[i]; if (v == 0 || Mat.Glow[(v & 0x7FFF) >> 8] > 0) continue; float n = dep[i], gx = (x + 0.5f - cx) * z1, gy = F * Y + U * n, z = F * n - U * Y, u = c * gx + s * gy + ox - z * ax, w = -s * gx + c * gy + oy - z * ay; int a = (int)u, b = (int)w; if (a < 1 || b < 1 || a >= S - 2 || b >= S - 2) continue; int j = b * S + a; float over = z + (t == 0 ? 3 : 10);
                    int k = (map[j - 1] > over ? 1 : 0) + (map[j + 1] > over ? 1 : 0) + (map[j - S] > over ? 1 : 0) + (map[j + S] > over ? 1 : 0); if (k == 0) continue; int sun = t == 0 ? (v & 255) - 112 : 40; if (sun <= 0) continue; if (sun > 40) sun = 40; k = k * sun * 34 / 40; int p = P[i], r = p >> 16 & 255, g = p >> 8 & 255, l = p & 255; P[i] = 255 << 24 | r * (256 - k) >> 8 << 16 | g * (256 - k * 15 / 16) >> 8 << 8 | l * (256 - k * 13 / 16) >> 8;
                }
            });
        }
        void Light(Stage q, int on, int gs)
        {
            Skin t = He.T; int W = q.W, H = q.H, gw = (W >> gs) + 1, gh = (H >> gs) + 1; int[] ink = Mat.Inks(), P = q.P; int dim = (int)Math.Round(32 * Math.Log(day, 2)); Floor(q, on); Buffer.BlockCopy(lit, 0, P, 0, q.K * 4); int mist = Mist();
            // Only what lives is coloured in every frame, and the floor gets a dark seam around it.
            byte[] tag = q.Tag; Parallel.For(0, H, y =>
            {
                int row = y * W; bool u = y > 0, d = y < H - 1; for (int x = 0; x < W; x++)
                {
                    int i = row + x; bool l = x > 0, r = x < W - 1; if (tag[i] == 0) { if (l && tag[i - 1] != 0 && tag[i - 1] < 20 || r && tag[i + 1] != 0 && tag[i + 1] < 20 || u && tag[i - W] != 0 && tag[i - W] < 20 || d && tag[i + W] != 0 && tag[i + W] < 20) { int p = P[i]; P[i] = 255 << 24 | (p >> 1 & 0x7F7F7F); } continue; }
                    int v = q.Seam(i, l, r, u, d), m = v >> 8, k = v & 255; if (Mat.Glow[m] == 0) { k += dim; if (k < 1) k = 1; } P[i] = Haze(ink[m << 8 | k], q.Near[i], mist);
                }
            });
            Shadows(q);
            // Glow: a quarter of the size, blurred, laid over the picture.
            Array.Clear(glow, 0, glow.Length); int sk = gs; for (int y = 0; y < H; y += sk) for (int x = 0; x < W; x += sk) { int i = y * W + x, m = (tag[i] != 0 ? q.Hit[i] : world[i]) >> 8; if (m > 0 && Mat.Glow[m] > 0) { int k = (y >> gs) * gw + (x >> gs); glow[k] = (byte)Math.Min(255, glow[k] + Mat.Glow[m] * 4 * (m == Mat.Alert ? 0 : 1)); } }
            for (int i = 0; i < soft.Length; i++) soft[i] = glow[i] * 256; for (int n = 0; n < 2; n++) { Blur(soft, tmp, gw, gh, true); Blur(tmp, soft, gw, gh, false); }
            float beat = Lounge.Moves ? (float)(ms / 1000 % 5000) : 3, wide = (float)((1 << gs) / q.Zoom * 0.011), slide = (float)((px * Math.Cos(turn) - py * Math.Sin(turn)) * 0.011); double strong = 34 * 256 * Math.Round(day, 2); Parallel.For(0, gh, y => { float down = 1 - y / (float)gh * 0.85f, lean = (y - gh * 0.5f) * wide * 0.62f; int row = y * gw; for (int x = 0; x < gw; x++) { float u = (x - gw * 0.5f) * wide - lean + slide, a = wave[(int)((u * 1.7f + beat * 0.05f + 90) * Turn) & 4095] + wave[(int)((u * 2.9f - beat * 0.07f + 90) * Turn) & 4095] + 0.6f * wave[(int)((u * 6.1f + beat * 0.11f + 90) * Turn) & 4095] - 0.75f; if (a > 0 && world[Math.Min(H - 1, y << gs) * W + Math.Min(W - 1, x << gs)] != 0) soft[row + x] += (int)(a * a * 0.30f * down * strong * (255 - veil[Math.Min(H - 1, y << gs) * W + Math.Min(W - 1, x << gs)]) / 255); } }); Color hue = t.Accent; int cr = hue.R, cg = hue.G, cb = hue.B;
            Parallel.For(0, H, y =>
            {
                int un = 1 << gs, gy = y >> gs, fy = y & un - 1, r0 = gy * gw, r1 = Math.Min(gh - 1, gy + 1) * gw; for (int x = 0; x < W; x++)
                {
                    int gx = x >> gs, fx = x & un - 1, g2 = Math.Min(gw - 1, gx + 1), v = ((soft[r0 + gx] * (un - fx) + soft[r0 + g2] * fx) * (un - fy) + (soft[r1 + gx] * (un - fx) + soft[r1 + g2] * fx) * fy) >> 8 + 2 * gs; if (v <= 1) continue; if (v > 110) v = 110;
                    int i = y * W + x, p = P[i], r = p >> 16 & 255, gg = p >> 8 & 255, b = p & 255; r += (255 - r) * cr * v >> 16; gg += (255 - gg) * cg * v >> 16; b += (255 - b) * cb * v >> 16; P[i] = 255 << 24 | r << 16 | gg << 8 | b;
                }
            });
        }
        static void Blur(int[] a, int[] b, int w, int h, bool across)
        {
            const int R_ = 4, N = 2 * R_ + 1; int lines = across ? h : w, len = across ? w : h, st = across ? 1 : w, next = across ? w : 1; Parallel.For(0, lines, l => { int o = l * next, sum = a[o] * (R_ + 1); for (int k = 1; k <= R_; k++) sum += a[o + Math.Min(len - 1, k) * st]; for (int k = 0; k < len; k++) { b[o + k * st] = sum / N; sum += a[o + Math.Min(len - 1, k + R_ + 1) * st] - a[o + Math.Max(0, k - R_) * st]; } });
        }
        void Board(Graphics g)
        {
            Skin t = He.T; Inky l = L; Rectangle p = Panel; int x = p.X + 12, r = p.Right - 12, y = p.Y; He.Box(g, p, t.Surface, t.Border); Action<string, Font, Color, int> right = (s, f, c, at_) => Ink.Text(g, s, f, c, r - He.Width(s, f), at_);
            Ink.Text(g, "Inky", He.Title, t.Fg, x, y + 8); right("since " + l.Born.ToString(l.Born.Year == DateTime.Today.Year ? "d MMM" : "d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture), He.Small, t.Fg3, y + 14);
            Ink.Text(g, "Turns finished", He.Small, t.Fg2, x, y + 36); right(l.Turns.ToString(), He.SmallB, t.Fg, y + 36); Ink.Text(g, "With passing tests", He.Small, t.Fg2, x, y + 52); right(l.Good.ToString(), He.SmallB, t.Fg, y + 52);
            Ink.Text(g, "Grown", He.Small, t.Fg2, x, y + 70); He.Meter(g, new Rectangle(x + 48, y + 71, r - x - 48, 13), l.Growth, t.Accent); He.Fill(g, t.Border, x, y + Top - 8, r - x, 1);
            List<Sess> team = Team; Ink.Text(g, "AT WORK", He.SmallB, t.Fg3, x, y + Top); right(team.Count + " / 8", He.Small, t.Fg3, y + Top);
            if (team.Count == 0) Ink.Text(g, "No session is working.", He.Prose, t.Fg2, x, y + Top + 24);
            for (int i = 0; i < team.Count; i++)
            {
                Sess s = team[i]; Rectangle q = Line_(i); bool on = s.Id == pick, hot = Host != null && Host.Hot(Host.Find("arm:" + s.Id)), wait = s.Status == "waiting"; if (on || hot) He.Fill(g, t.Focus, q.X, q.Y, q.Width, q.Height); if (on) He.Fill(g, t.Accent, q.X, q.Y, 2, q.Height);
                if (wait) He.Glyph(g, "wait", t.Tension, q.X + 10, q.Y + 5, Lounge.Moves ? ms : 0); else He.Act(g, s.Doing, t.Accent, q.X + 5, q.Y, Lounge.Moves ? ms : 700); Ink.Text(g, He.Fit(Tracker.Name(s), He.Prose, q.Width - 40), He.Prose, wait ? t.Tension : on || hot ? t.Fg : t.Fg2, q.X + 34, q.Y + 3);
            }
            Sess k = team.FirstOrDefault(s => s.Id == pick); Hit card = Host == null ? null : Host.Find("OPEN CARD");
            if (k != null) { string say = k.Status == "waiting" ? "Waits for you" : k.Quiet > 0 ? "Quiet for " + Hud.Ago(k.Quiet) : Say(Visor.Act(k)); int kids = k.Moons.Count(m => !m.Over); if (kids > 0) say += ", " + kids + (kids == 1 ? " helper" : " helpers"); Ink.Text(g, say, He.SmallB, k.Status == "waiting" || k.Quiet > 0 ? t.Tension : t.Accent, x, y + 316); if (card != null) Host.Btn(g, card); }
            else if (team.Count > 0) Ink.Text(g, "Click an arm to see its session", He.Small, t.Fg3, x, y + 316);
            He.Fill(g, t.Border, x, y + 344, r - x, 1);
            // The next piece he can earn, or the one under the mouse.
            Prize look = null; if (Host != null) for (int i = 0; i < Inky.Prizes.Length; i++) if (Host.Hot(Host.Find("wear" + i))) look = Inky.Prizes[i]; Prize n = look ?? l.Next;
            if (n == null) Ink.Text(g, "All armour is earned", He.SmallB, t.Fg2, x, y + 352);
            else { bool won = n.Won(l); Ink.Text(g, (look == null ? "NEXT: " : "") + n.Name.ToUpperInvariant(), He.SmallB, won ? t.Accent : t.Fg, x, y + 352); right(Math.Min(n.Have(l), n.Need) + " / " + n.Need, He.Small, t.Fg2, y + 352); foreach (string s in He.Wrap(n.What, He.Small, r - x).Take(2).Select((s, i) => i + s)) Ink.Text(g, s.Substring(1), He.Small, t.Fg3, x, y + 368 + 14 * (s[0] - '0')); He.Meter(g, new Rectangle(x, y + 398, r - x, 13), n.Part(l), t.Accent); }
            for (int i = 0; i < Inky.Prizes.Length; i++) { Rectangle q = Shelf(i); bool hot = Host != null && Host.Hot(Host.Find("wear" + i)); He.Box(g, q, t.Muted, l.Wears(i) ? t.Accent : hot ? t.Fg3 : t.Border); Icon(g, i, q, Inky.Prizes[i].Won(l)); }
        }
        static string Say(string act) { return act == "type" ? "Typing" : act == "write" ? "Writing" : act == "read" ? "Reading" : act == "look" ? "Searching" : act == "give" ? "Handing over" : "Thinking"; }
        // Six small signs, drawn from lines; what is not earned yet is a shadow.
        static void Icon(Graphics g, int i, Rectangle q, bool won)
        {
            Skin t = He.T; Color a = won ? t.Fg2 : t.Strong, b = won ? i == 1 || i == 5 ? t.Fg : t.Accent : t.Border; int x = q.X + 6, y = q.Y + 5; Action<Color, int, int, int, int> f = (c, dx, dy, w, h) => He.Fill(g, c, x + dx, y + dy, w, h);
            if (i == 0) for (int k = 0; k < 2; k++) { int o = k * 12; f(a, o, 5, 8, 3); f(a, o + 1, 9, 7, 3); f(b, o + 2, 13, 5, 2); }
            else if (i == 1) { f(a, 0, 6, 20, 9); f(b, 2, 9, 16, 3); } else if (i == 2) { f(a, 0, 6, 20, 9); f(b, 2, 9, 7, 3); f(b, 11, 9, 7, 3); } else if (i == 3) for (int k = 0; k < 5; k++) f(k % 2 == 0 ? a : b, k * 4, 12 - (k == 2 ? 8 : k % 4 == 0 ? 2 : 5), 3, k == 2 ? 11 : k % 4 == 0 ? 5 : 8);
            else if (i == 4) for (int k = 0; k < 5; k++) { f(a, k * 4, 9 + (k % 2 == 0 ? 2 : -2), 4, 3); f(b, k * 4 + 1, 10 + (k % 2 == 0 ? 2 : -2), 2, 1); } else { f(a, 3, 14, 14, 3); f(b, 9, 1, 2, 13); f(b, 6, 5, 1, 8); f(b, 13, 5, 1, 8); }
        }

        public override void Demo(string s)
        {
            Begin(); load.Wait(); string[] acts = s == "crew" ? new[] { "delegate", "terminal" } : s == "busy" || s == "pick" || s == "wide" || s == "near" ? new[] { "terminal", "read", "search", "edit", "delegate", "think", "web", "write" } : s == "waiting" ? new[] { "wait", "terminal", "think" } : s == "work" || s == "turn" ? new[] { "terminal", "read", "search" } : s == "read" ? new[] { "read" } : s == "give" ? new[] { "delegate" } : s == "ink" ? new[] { "think" } : new string[0];
            Mood m = acts.Length > 0 && s != "waiting" && s != "ink" ? Mood.Busy : s == "waiting" ? Mood.Waiting : s == "sleep" ? Mood.Sleep : s == "happy" ? Mood.Happy : s == "ink" ? Mood.Ink : Mood.Idle; Paper = Paper.Demo(DateTime.Now); reading = s == "news"; Life = Inky.Demo(s == "baby" ? 4 : s == "armor" ? 1600 : s == "ink" ? 60 : 214, m, acts); if (s == "armor") Life.Wear = 1 | 2 | 4 | 16 | 32; if (s == "pick") pick = "d0"; if (s == "news") Life.News = true; mail = false;
            if (s == "crew") foreach (string tool in new[] { "read_file", "terminal", "web_search", "", "patch", "web_extract" }) Life.Arm[0].Moons.Add(new Moon { Id = "m" + Life.Arm[0].Moons.Count, Tool = tool }); if (s == "mail" || s == "letter") { foreach (string n in new[] { "Garden planner API", "Trail map", "Bread timer" }) Life.Mail.Add(new Letter { S = new Sess { Id = n, Title = n }, Sid = n, Title = n, At = DateTime.Now.AddMinutes(-25), Bad = n == "Trail map", Text = "The planner now remembers which bed was watered last.\n\nI added a field for it, moved the old records over and ran all 48 tests: they pass. One thing is open: the beds behind the shed have no names yet, so they show as numbers. Tell me the names and I put them in." }); if (s == "letter") Uncork(0); }
            if (s == "blot") { Life.Blot = "tests/test_payment.py::test_refund_twice"; Life.BlotAt = DateTime.Now; }
            turn = toTurn = Home + (s == "turn" ? 2.2 : 0); land = 0; step = s == "near" ? 3 : s == "close" ? 2 : s == "wide" || s == "sea" ? 0 : 1; string to_ = Array.IndexOf(sights, s) >= 0 ? s : ""; px = toX = 195 + O; py = toY = 199 + O; if (step == 0) { px = toX = 440; py = toY = 470; } tour = ""; calmFor = 0; path.Clear(); goal = ""; way = Way(""); gone = 1; iz = Low; zoom = toZoom = Near(step); ix = 190 + O; iy = 200 + O; ms = 4000; body.Time = 0.7; for (int i = 0; i < (s == "ink" ? 24 : s == "blot" ? 90 : s == "crew" ? 200 : 160); i++) Step(1 / 30.0); idle = 99; if (step == 3) { px = toX = ix; py = toY = iy; } if (to_ != "") { tour = to_; Head(to_); Spot a_ = At(to_); ix = a_.X; iy = a_.Y; face = a_.Face; gone = way.Count; path.Clear(); iz = Ground(ix, iy); calmFor = 0; px = toX = ix + 40 * Math.Cos(face); py = toY = iy + 40 * Math.Sin(face); for (int i = 0; i < 20; i++) Step(1 / 30.0); idle = 99; }
        }

        public static void Tests(Action<string, bool> Is)
        {
            Begin(); load.Wait(); Tank w = World; Is("tank: the world is there, " + w.Count + " voxels", w.N == 880 && w.Count > 1000000); Stage q = new Stage(300, 200); q.View(150, 110, 0.6, 439, 443, 2); PointF a = q.At(120, 80, 30); q.View(150, 110, 0.6, 120, 80, 2); PointF b = q.At(120, 80, 0); Is("tank: the middle of the view is in the middle", Math.Abs(b.X - 150) < 0.01 && Math.Abs(b.Y - 110) < 0.01 && a.X != b.X);
            // The balls and the voxels must agree on where a point is: a ball on the deck covers the deck's own pixel, one under it does not.
            q.View(150, 110, 0.6, 439, 443, 2); w.Shoot(q.Hit, q.Near, 300, 200, 150, 110, 0.6, 439, 443, 2); ushort was = q.Hit[110 * 300 + 150 - 0]; PointF up = q.At(439, 443, 19); int at = (int)up.Y * 300 + (int)up.X; float deck = q.Near[at]; double near; q.At(439, 443, 19, out near); Is("tank: a point is as near as its voxel, " + (near - deck).ToString("0.0"), Math.Abs(near - deck) < 2.5);
            q.Ball(439, 443, 8, 4, new Stage.Coat { Mat = Mat.Visor, Tag = 5 }); bool hid = !q.Tag.Any(x => x == 5); q.Ball(439, 443, 26, 4, new Stage.Coat { Mat = Mat.Visor, Tag = 6 }); Is("tank: the floor hides what is under it, not what is on it", hid && q.Tag.Count(x => x == 6) > 100); q.Dispose();
            foreach (string key in new[] { "oblivion", "elite", "nasa" }) { string old = He.Key; He.Use(key); int[] ink = Mat.Inks(); Is("tank: light goes up in " + key, Enumerable.Range(1, 18).All(m => (ink[m * 256 + 90] & 255) + (ink[m * 256 + 90] >> 8 & 255) + (ink[m * 256 + 90] >> 16 & 255) < (ink[m * 256 + 200] & 255) + (ink[m * 256 + 200] >> 8 & 255) + (ink[m * 256 + 200] >> 16 & 255))); He.Use(old); }
            bool motion = PixelForm.Motion; PixelForm.Motion = true; try
            {
                using (Lounge l = new Lounge(true)) using (Bitmap pic = new Bitmap(760, 580)) using (Graphics g = Graphics.FromImage(pic))
                {
                    Pet p = l.Modes.OfType<Pet>().First(); foreach (string s in new[] { "idle", "busy", "waiting", "sleep", "happy", "ink", "turn", "baby", "armor", "wide", "near" }) { p.Demo(s); p.Draw(g); int own = p.stage.Tag.Count(x => x >= 1 && x <= 9); Is("tank: " + s + " shows him, " + own + " pixels", own > 200); }
                    p.Demo("busy"); p.Draw(g); int[] arms = Enumerable.Range(1, 8).Select(i => p.stage.Tag.Count(x => x == i)).ToArray(); int most = arms.Count(n => n > 14); p.turn = p.toTurn = Home + Math.PI; p.Draw(g); for (int i = 0; i < 8; i++) arms[i] = Math.Max(arms[i], p.stage.Tag.Count(x => x == i + 1)); Is("tank: every arm can be clicked, some after a turn, " + string.Join(" ", arms), most >= 6 && arms.All(n => n > 14)); p.turn = p.toTurn = Home; p.Draw(g); Func<int, Point> on = tag => { List<int> l_ = Enumerable.Range(0, p.stage.K).Where(i => p.stage.Tag[i] == tag).ToList(); int i0 = l_[l_.Count / 2]; return new Point(p.R.X + i0 % p.stage.W * p.made + 1, p.R.Y + i0 / p.stage.W * p.made + 1); };
                    Sess got = null; p.Picked = s => got = s; Point c8 = on(8); p.Press(c8, MouseButtons.Left); p.Release(c8, MouseButtons.Left); List<Hit> hits = new List<Hit>(); p.Lay(hits); Hit card = hits.FirstOrDefault(h => h.Label == "OPEN CARD"); if (card != null) card.Do(); Is("tank: a click on an arm chooses its session, the button opens its card", p.pick == p.Life.Arm[7].Id && got == p.Life.Arm[7]);
                    hits.First(h => h.Label == "arm:" + p.Life.Arm[2].Id).Do(); Is("tank: a row does the same", p.pick == p.Life.Arm[2].Id); Is("tank: the panel keeps its rows apart from the button", hits.Where(h => h.Label.StartsWith("arm:")).All(h => !h.R.IntersectsWith(card.R)) && hits.Where(h => !h.Label.StartsWith("NEWS")).All(h => p.Panel.Contains(h.R)));
                    // What is grabbed stays under the hand.
                    p.Demo("idle"); p.Draw(g); double gx = 0, gy = 0; Point from = new Point(p.R.X + 200, p.R.Y + 300), to = new Point(from.X + 60, from.Y - 40); PointF s0 = p.stage.At(439, 443, 0); p.Press(from, MouseButtons.Left); p.Drag(to); p.Release(to, MouseButtons.Left); p.Draw(g); PointF s1 = p.stage.At(439, 443, 0); gx = (s1.X - s0.X) * p.made; gy = (s1.Y - s0.Y) * p.made; Is("tank: the world follows the hand", Math.Abs(gx - 60) < 1 && Math.Abs(gy + 40) < 1); List<Hit> more = new List<Hit>(); p.Lay(more); more.First(h => h.Label == "CENTRE").Do(); for (int i = 0; i < 90; i++) p.Step(0.033); Is("tank: and CENTRE brings it back", p.px == 439 && p.py == 443 && !p.chosen);
                    p.Press(from, MouseButtons.Right); p.Drag(to); p.Release(to, MouseButtons.Right); Is("tank: the right button turns", p.turn != Home); p.Wheel(120); p.Wheel(120); for (int i = 0; i < 90; i++) p.Step(0.033); Is("tank: the wheel stops at the nearest step", p.zoom == 3);
                    p.Life = Inky.Demo(214, Mood.Busy, "read"); double was_ = p.ix; for (int i = 0; i < 300; i++) p.Step(0.033); Is("tank: he walks to the dome to read", Math.Abs(p.ix - At("dome").X) < 2 && Math.Abs(p.iy - At("dome").Y) < 2 && !p.body.Moving && was_ != p.ix); p.Draw(g); Is("tank: and is still in the picture", p.stage.Tag.Count(x => x == Visor.Head) > 80);
                    // The kept ways are free: over every step of them stands nothing but sand, and he comes home again.
                    foreach (string k in sights) { List<PointF> l_ = new List<PointF> { new PointF(434, 444) }; l_.AddRange(Way(k)); int most_ = 0; for (int i = 1; i < l_.Count; i++) for (int j = 0; j <= 60; j++) { double x = l_[i - 1].X + (l_[i].X - l_[i - 1].X) * j / 60.0, y = l_[i - 1].Y + (l_[i].Y - l_[i - 1].Y) * j / 60.0; most_ = Math.Max(most_, w.Top(x, y)); } Is("sea: the way to the " + k + " is free, highest " + most_, most_ <= 30); }
                    p.Demo("idle"); for (int i = 0; i < 1100; i++) p.Step(0.033); bool out_ = p.tour == "skull" && Math.Abs(p.ix - At("skull").X) < 2; p.Life = Inky.Demo(214, Mood.Busy, "read"); for (int i = 0; i < 600; i++) p.Step(0.033); Is("sea: with nothing to do he visits the skull, and work calls him back", out_ && Math.Abs(p.ix - At("dome").X) < 2 && Math.Abs(p.iy - At("dome").Y) < 2 && p.iz < Low + 1);
                    foreach (string k in new[] { "sea", "skull", "ship", "ruins", "vents" }) { p.Demo(k); p.Draw(g); Is("sea: " + k + " shows him", p.stage.Tag.Count(x => x >= 1 && x <= 9) > (k == "sea" ? 60 : 200)); }
                    p.Demo("sea"); p.Draw(g); { int edge = 0, lone = 0, W_ = p.stage.W; int[] kinds = new int[Mat.Count]; int[] P_ = p.stage.P; for (int i = W_; i < p.stage.K - W_; i++) { if (p.world[i] == 0 || p.stage.Tag[i] != 0 || p.world[i - 1] != 0 && p.world[i + 1] != 0 && p.world[i - W_] != 0 && p.world[i + W_] != 0) continue; edge++; int far = p.world[i - 1] == 0 ? i - 1 : p.world[i + 1] == 0 ? i + 1 : p.world[i - W_] == 0 ? i - W_ : i + W_; if (p.stage.Tag[far] == 0 && p.veil[i] > 0 && Math.Abs((P_[i] >> 8 & 255) - (P_[far] >> 8 & 255)) > 40) { int kind = p.world[i] >> 8; kinds[kind]++; if (kind <= Mat.Dark || kind == Mat.Rim) lone++; } } Is("sea: the ground fades out, it does not end at a wall, " + lone + " hard of " + edge + ", things that stand there: " + string.Join(" ", kinds.Select((n, i) => i + ":" + n).Where(t => !t.EndsWith(":0")).ToArray()), edge > 300 && lone * 20 < edge); }
                    // The same picture with and without shadows: some ground must be darker, and nothing may be brighter.
                    p.Demo("idle"); p.Draw(g); int[] with = (int[])p.stage.P.Clone(); byte[] kept = p.stage.Shade; Array.Clear(kept, 0, kept.Length); p.Light(p.stage, 0, p.made > 1 ? 1 : 2); int dark = 0, wrong = 0; for (int i = 0; i < p.stage.K; i++) { int d = (p.stage.P[i] >> 8 & 255) - (with[i] >> 8 & 255); if (d > 6) dark++; if (d < -1) wrong++; } Is("light: he throws a shadow, " + dark + " pixels, " + wrong + " wrong", dark > 150 && wrong == 0);
                    { bool down = Stage.Kx * Stage.Kx + Stage.Ky * Stage.Ky + Stage.Kz * Stage.Kz > 0.99; double hx = Stage.Kx, hy = Stage.Ky, hz = Stage.Kz + 1, hl = Math.Sqrt(hx * hx + hy * hy + hz * hz); Is("light: sun and highlight agree", down && Math.Abs(hx / hl - Stage.Hx) < 0.01 && Math.Abs(hz / hl - Stage.Hz) < 0.01); }
                    p.Demo("crew"); p.Draw(g); int seen_ = Enumerable.Range(Guests.First, 6).Count(k => p.stage.Tag.Count(x => x == k) > 20); Is("guests: a young one for every subagent, " + seen_ + " of 6 in sight", p.guests.Count == 6 && seen_ >= 4); int kid = Enumerable.Range(Guests.First, 6).First(k => p.stage.Tag.Count(x => x == k) > 20); Point near_ = on(kid); int hitTag = p.Under(near_), all_ = 0, right_ = 0; for (int i = 0; i < p.stage.K; i++) { int tg = p.stage.Tag[i]; if (tg < Guests.First || tg >= Guests.Bottle) continue; all_++; Point kp = new Point(p.R.X + i % p.stage.W * p.made, p.R.Y + i / p.stage.W * p.made); if (!p.Panel.Contains(kp) && p.Under(kp) == tg && p.guests.Of(tg) == p.Life.Arm[0]) right_++; if (all_ == 200) { p.pick = ""; p.Press(kp, MouseButtons.Left); p.Release(kp, MouseButtons.Left); } } Is("guests: a click on one chooses its session, " + right_ + " of " + all_ + " pixels, the old point had tag " + hitTag + " for " + kid, all_ > 200 && right_ == all_ && p.pick == p.Life.Arm[0].Id); foreach (Moon m in p.Life.Arm[0].Moons.Take(4)) m.Done = true; for (int i = 0; i < 90; i++) p.Step(0.033); Is("guests: one that is done goes home", p.guests.Count == 2); p.Life.Arm[0] = null; for (int i = 0; i < 90; i++) p.Step(0.033); Is("guests: none stays without its session", p.guests.Count == 0);
                    p.Demo("mail"); p.Draw(g); Is("guests: three letters, three bottles", Enumerable.Range(Guests.Bottle, 3).All(k => p.stage.Tag.Count(x => x == k) > 30)); Point bp = on(Guests.Bottle + 1); p.Press(bp, MouseButtons.Left); p.Release(bp, MouseButtons.Left); Is("guests: a click opens the letter", p.Post && p.letter.Title == "Trail map"); List<Hit> mh = new List<Hit>(); p.Lay(mh); mh.First(h => h.Label == "DONE").Do(); Is("guests: a read letter is gone, the next one opens", p.Life.Mail.Count == 2 && p.Post && p.letter.Title == "Bread timer"); p.Read_(); p.Read_(); Is("guests: and after the last one the page is free", !p.Post && p.Life.Mail.Count == 0);
                    p.Demo("blot"); p.Draw(g); int ink_ = p.stage.Tag.Count(x => x == Guests.Word); for (int i = 0; i < 400; i++) p.Step(0.033); p.Draw(g); Is("guests: what failed is written in ink, " + ink_ + " pixels, and thins away", ink_ > 150 && p.stage.Tag.Count(x => x == Guests.Word) == 0 && Guests.Shorten("a/b.py::test_x") == "test_x");
                    p.Demo("news"); p.Draw(g); hits.Clear(); p.Lay(hits); Func<string, Hit> btn = n_ => { List<Hit> l0 = new List<Hit>(); p.Lay(l0); return l0.FirstOrDefault(h => h.Label == n_); }; string went = ""; p.Paper.Open = u => went = u; Is("tank: the paper can be seen, " + p.stage.Tag.Count(x => x == Visor.News), p.stage.Tag.Count(x => x == Visor.News) > 60 && hits.Where(h => h.Label != "sheet" && p.Sheet.Contains(h.R)).Count() == 3 && !p.Panel.IntersectsWith(p.Sheet)); btn("MORE LIKE THIS").Do(); btn("SKIP").Do(); btn("SKIP").Do(); btn("OPEN IN BROWSER").Do(); Is("tank: its buttons work, one story at a time", went == "https://example.com/a" && btn("SKIP") == null && btn("NEWS") != null);
                    p.Demo("news"); p.reading = false; p.Draw(g); Point at_ = on(Visor.News); p.Press(at_, MouseButtons.Left); p.Release(at_, MouseButtons.Left); Is("tank: a click on the paper opens it", p.Reading); p.Demo("idle"); Point head = on0(p, g); for (int i = 0; i < 90; i++) p.Drag(new Point(head.X + i % 2 * 3, head.Y)); Is("tank: stroking makes him glad", p.glad > 0); PixelForm.Motion = false; p.Step(0.03); p.Step(0.5); p.Draw(g); long h1 = p.stage.Sum(); p.Step(0.5); p.Draw(g); Is("tank: all stands still without motion", h1 == p.stage.Sum()); p.Demo("ink"); p.Draw(g); int ink0 = p.stage.Tag.Count(x => x == Visor.Loose); for (int i = 0; i < 60; i++) p.Step(0.1); p.Draw(g); Is("tank: the ink stays without motion", ink0 > 100 && p.stage.Tag.Count(x => x == Visor.Loose) == ink0); p.Demo("idle"); p.Draw(g); string k0 = p.shade_; p.Life.Turns = 1500; p.Step(0.1); p.Draw(g); Is("tank: his shadow grows with him", k0 != p.shade_); for (int i = 0; i < p.stage.K; i++) p.stage.Tag[i] = 9; Is("tank: the panel is not the tank", p.Under(new Point(p.R.X + p.Room_ - 1, p.R.Y + 200)) == 9 && p.Under(new Point(p.R.X + p.Room_, p.R.Y + 200)) == 0); p.Shut();
                }
            }
            catch (Exception e) { Is("tank: " + e, false); } finally { PixelForm.Motion = motion; }
        }
        static Point on0(Pet p, Graphics g) { p.Draw(g); List<int> l = Enumerable.Range(0, p.stage.K).Where(i => p.stage.Tag[i] == Visor.Head).ToList(); return new Point(p.R.X + (int)l.Average(i => i % p.stage.W) * p.made + 1, p.R.Y + (int)l.Average(i => i / p.stage.W) * p.made + 1); }
    }
}
