using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Vizor.Deck
{
    // Every session as a planet, every subagent as a ship that flies to the station of its tool, every tool call of the session itself as a shot of light.
    // Nothing here is invented: no event, no movement beyond the slow drift. REPLAY shows a day from the diary on the same stage, from a tracker of its own.
    class Orbit : Mode
    {
        public static readonly string[] Stops = { "think", "terminal", "read", "edit", "delegate", "search", "web", "other" };
        class Planet { public Sess S; public int Ring, Crew, Side; public double Slot, At = -1, Size, Glow, Gone, Age; public string Was = ""; public PointF P; }
        class Shot { public Planet From; public int Stop; public double Age; public bool Back, Bad, Faint; }
        class Cue { public Planet P; public string Type, Act, Moon; public double Wait; public char How; }
        class Ship { public string Id; public Planet P; public double X, Y, VX, VY, Turn, Angle, Size, Stay, Burn = -1; public int Stop = -1, Place; public bool There, Home; public readonly List<int> Next = new List<int>(); }
        // What is on show. Live work and a replay each have their own, so they never mix.
        class Scene
        {
            public readonly List<Planet> Planets = new List<Planet>(); public readonly List<Shot> Shots = new List<Shot>(); public readonly List<Cue> Cues = new List<Cue>(); public readonly List<Ship> Ships = new List<Ship>();
            public readonly double[] Heat = new double[Stops.Length], Rung = new double[Stops.Length]; public int[] Calls = new int[Stops.Length]; public readonly List<double> Recent = new List<double>();
            public void Still() { Shots.Clear(); Cues.Clear(); Ships.Clear(); Array.Clear(Heat, 0, Heat.Length); foreach (Planet p in Planets) p.Was = p.S.Status; }
        }

        public Gateway Gw; public Action<Sess> Picked = delegate { }; public Diary Days; public Quota Fuel; public Net Air; public Queue Jobs; public Action NewTask = delegate { };
        readonly Scene live = new Scene(); Scene now; List<Planet> planets { get { return now.Planets; } } List<Shot> shots { get { return now.Shots; } } List<Cue> cues { get { return now.Cues; } } List<Ship> ships { get { return now.Ships; } } double[] heat { get { return now.Heat; } }
        readonly double[] turn = { 0.4, 2.2, 4.1 }, pace = new double[3]; double time, spin, beat, trickle, quietAt; bool on; string hover = ""; Point mouse;
        Bitmap still, fleet; string stillKey = "", fleetKey = "";
        public Orbit() { now = live; }
        // Inside a planet the map goes on, unseen. Going out leads to where the planet is by then.
        Dive dive; Bitmap shot; PointF where; bool Inside { get { return dive != null && dive.On; } }
        Dive Pilot
        {
            get
            {
                if (dive != null) return dive; Dive d = dive = new Dive(Host); d.Card = s => Picked(s); d.Clock = () => tape == null ? "" : Time(tape.Clock); d.Here = () => replay ? tape != null && tape.G.T.All.ContainsKey(d.S.Id) : Gw != null && Gw.T.All.ContainsKey(d.S.Id); d.Side = Beside; d.Closed = delegate { Host.Fx.Clear(); };
                d.Ship = (g, x, y, way, size) => { int k = Math.Max(1, (int)Math.Round(Ink.Scale(g))); Yard(k); GraphicsState st = g.Save(); float[] e; using (Matrix m = g.Transform) e = m.Elements; g.ResetTransform(); g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half; int w = Cell * k * size; g.DrawImage(fleet, new Rectangle((int)(e[4] + x * e[0]) - w / 2, (int)(e[5] + y * e[3]) - w / 2, w, w), (way % Ways + Ways) % Ways * Cell * k, 0, Cell * k, Cell * k, GraphicsUnit.Pixel); g.Restore(st); };
                return d;
            }
        }
        // The core leads to the bridge. A city that was opened there lies over it and gives it back, with the planet on the table as the place to come from.
        Bridge bridge; bool below; bool Aboard { get { return bridge != null && bridge.On; } }
        Bridge Ship_
        {
            get
            {
                if (bridge == null) bridge = new Bridge(Host) { Card = s => Picked(s), Dive = Under_, NewTask = () => NewTask(), Closed = delegate { Host.Fx.Clear(); } }; bridge.Gw = Gw; bridge.Fuel = Fuel; bridge.Air = Air; bridge.Jobs = Jobs; return bridge;
            }
        }
        void Board() { Host.Fx.Clear(); hover = ""; Ship_.Open(R); }
        void Under_(Sess s) { PointF at; float r; if (!Aboard) return; bridge.Place(s, out at, out r); Host.Fx.Clear(); where = at; below = bridge.Covered = true; Pilot.Gw = Gw; dive.Taped = false; dive.Open(s, r, R); }
        bool Near(Point m) { return Dist(new PointF(CX, CY), m) < 34; }
        void Enter(Planet p) { Host.Fx.Clear(); below = false; where = p.P; Pilot.Gw = Gw; dive.Taped = replay; dive.Open(p.S, 9 * p.Size, R); }
        void Beside(int d) { List<Planet> l = planets.Where(p => p.Gone == 0).ToList(); if (l.Count == 0) return; int i = l.FindIndex(p => p.S == dive.S); dive.Go(l[i < 0 ? 0 : (i + d + l.Count) % l.Count].S, d); }

        public override string Name { get { return "ORBIT"; } }
        public override bool Live { get { return true; } }
        public override Space Fill { get { return Space.Roomy; } }
        public override int FrameMs { get { return Inside ? dive.Moving ? 15 : 30 : Aboard ? bridge.Flying ? 15 : 30 : play || shots.Count > 0 || cues.Count > 0 || ships.Count > 0 || planets.Any(p => p.S.Active) ? 30 : 60; } }
        public override string Foot { get { return Inside ? dive.Foot : Aboard ? "Click a planet or a rocket. Left and Right go from session to session, Escape goes back." : replay ? "Recorded while Vizor was running. Space plays and pauses, Left and Right jump." : "Planets are sessions, ships are subagents, shots are tool calls. Click a planet or the core to go in."; } }
        public override void Enter() { on = true; }
        public override void Leave() { if (dive != null) dive.Drop(); below = false; if (bridge != null) bridge.Shut(); on = play = seek = false; live.Still(); live.Recent.Clear(); now.Still(); }
        public override void Shut() { on = play = false; if (dive != null) dive.Shut(); below = false; if (bridge != null) bridge.Shut(); if (shot != null) shot.Dispose(); shot = null; if (still != null) still.Dispose(); if (fleet != null) fleet.Dispose(); still = fleet = null; stillKey = fleetKey = ""; }
        public void Watch(Gateway g) { Gw = g; g.T.Raw += Hear; }

        /* ---- geometry ---- */
        float CX { get { return R.X + R.Width / 2f; } }
        float CY { get { return R.Y + 220 * SY; } }
        float SX { get { return R.Width / 760f; } }   // the radar takes the shape of the window
        float SY { get { return R.Height / 480f; } }
        PointF On(double a, double rx, double ry) { return new PointF(CX + (float)(Math.Cos(a) * rx) * SX, CY + (float)(Math.Sin(a) * ry) * SY); }
        PointF Stop(int i) { return On(-Math.PI / 2 + i * Math.PI * 2 / Stops.Length, 318, 172); }
        static double RX(int ring) { return 134 + ring * 55; }
        static double RY(int ring) { return 64 + ring * 34; }

        /* ---- what happened ---- */
        public static int StopOf(string act) { int i = Array.IndexOf(Stops, act); return i < 0 ? Stops.Length - 1 : i; }
        void Hear(Sess s, string type, object p)
        {
            if (!on) return; Planet a = live.Planets.FirstOrDefault(x => x.S == s); if (a == null) return; string tool = type == "tool.start" ? J.Str(p, "name") : type == "subagent.tool" ? J.Str(p, "tool_name") : "";
            if (tool != "") { live.Calls[StopOf(Tracker.Sort(tool))]++; live.Recent.Add(time); } if (replay) return;
            // Events come in lots, one lot per poll. Spread over the next poll they keep their order and read as a flow.
            Cue last = live.Cues.LastOrDefault(c => c.P == a); if (last != null && live.Cues.Count(c => c.P == a) >= 40) return; double wait = last == null ? 0 : last.Wait + 0.09;
            if (tool != "" || type == "tool.complete") live.Cues.Add(new Cue { P = a, Type = type, Act = Tracker.Sort(tool != "" ? tool : J.Str(p, "name")), How = J.Yes(p, "is_error") ? 'f' : 'k', Moon = type == "subagent.tool" ? Moon.Key(p) : null, Wait = wait });
            else if (type == "subagent.start" || type == "subagent.complete") live.Cues.Add(new Cue { P = a, Type = type, Moon = Moon.Key(p), Wait = wait, How = Diary.Result(J.Str(p, "status"), 'f') });
        }
        void Play(Cue c)
        {
            if (c.Type == "subagent.start") Launch(c.P, c.Moon, true);
            else if (c.Type == "subagent.complete") Part(ships.FirstOrDefault(x => x.P == c.P && x.Id == c.Moon), c.How);
            else if (c.Type == "subagent.tool") Send(Launch(c.P, c.Moon, true), StopOf(c.Act));
            else Fire(c.P, StopOf(c.Act), c.Type == "tool.complete", c.How == 'f');
        }
        void Fire(Planet p, int stop, bool end, bool bad) { if (Lounge.Moves) shots.Add(new Shot { From = p, Stop = stop, Back = end && !bad, Bad = bad }); else heat[stop] = 1; }

        /* ---- ships ---- */
        const int Crew = 10;
        Ship Launch(Planet p, string id, bool fly)
        {
            Ship s = ships.FirstOrDefault(x => x.P == p && x.Id == id && x.Burn < 0); if (s != null) { s.Home = false; return s; } if (ships.Count(x => x.P == p) >= Crew) return null;
            fly = fly && Lounge.Moves; s = new Ship { Id = id, P = p, X = p.P.X, Y = p.P.Y, Angle = -1, Size = fly ? 0.2 : 1 }; ships.Add(s); if (fly) Ring(p.P.X, p.P.Y, He.T.Fg, 20); else s.Stay = -1; return s;
        }
        // One call after the other leads from station to station. When it falls behind, the oldest calls it has not begun are left out of the flight, never out of the count.
        void Send(Ship s, int stop)
        {
            if (s == null) return; if (s.Next.Count == 0 && s.Stop == stop) { s.Stay = 0; if (s.There) heat[stop] = 1; return; }
            s.Next.Add(stop); if (s.Next.Count > (replay ? 1 : 4)) s.Next.RemoveAt(0);
        }
        void Part(Ship s, char how)
        {
            if (s == null || s.Burn >= 0) return; if (how != 'f') { s.Home = true; return; }
            s.Burn = 0; if (Calm()) { Host.Fx.Burst(s.X, s.Y, He.T.Tension, 26, 110); Host.Fx.Ring(s.X, s.Y, He.T.Tension, 26, 0.6); }
        }
        // Beside the station, never on its name: in rows towards the core.
        PointF Berth(int stop, int n)
        {
            PointF q = Stop(stop); if (stop == 0 || stop == Stops.Length / 2) return new PointF(q.X + (n % 7 + 1) / 2 * (n % 2 == 0 ? 15 : -15), q.Y + (30 + n / 7 * 14) * (stop == 0 ? 1 : -1));
            return new PointF(q.X + (30 + n / 3 * 16) * (q.X > CX ? -1 : 1), q.Y + (n % 3 == 0 ? -1 : n % 3 == 1 ? -14 : 12));
        }
        void Aim(Ship s)
        {
            s.There = false; s.Stay = 0; if (s.Next.Count == 0) { s.Stop = -1; return; } s.Stop = s.Next[0]; s.Next.RemoveAt(0);
            s.Place = Enumerable.Range(0, 200).First(n => !ships.Any(x => x != s && x.Burn < 0 && x.Stop == s.Stop && x.Place == n));
        }
        void Fly(Ship s, double dt, int i, int crew)
        {
            if (s.Burn >= 0) { s.Burn += dt / 0.55; s.X += s.VX * dt * 0.4; s.Y += s.VY * dt * 0.4; s.Size = Math.Max(0, 1 - s.Burn); return; }
            if (s.Stop >= 0 && s.There) { s.Stay += dt; if (s.Stay > (s.Next.Count > 0 ? 0.2 : replay ? 0.4 : 1.6)) Aim(s); } else if (s.Stop < 0 && s.Next.Count > 0) Aim(s);
            double slot = i * Math.PI * 2 / Math.Max(1, crew); if (s.Angle < 0) s.Angle = slot; s.Angle = Lounge.Moves ? He.Ease(s.Angle, slot, 3, dt) : slot; bool dock = s.Home && s.Stop < 0;
            double a = time * 0.9 + s.Angle, r = crew > 6 && i % 2 == 1 ? 39 : 27; PointF to = s.Stop >= 0 ? Berth(s.Stop, s.Place) : dock ? s.P.P : new PointF(s.P.P.X + (float)(Math.Cos(a) * r), s.P.P.Y + (float)(Math.Sin(a) * r * 0.62));
            if (!Lounge.Moves || s.Stay == -1) { s.X = to.X; s.Y = to.Y; s.VX = s.VY = 0; s.Size = 1; if (s.Stay == -1) s.Stay = 0; }
            // The speed follows the distance four times slower than the ship can turn, so it never swings past its goal.
            double k = replay ? 7 : 4, dx = to.X - s.X, dy = to.Y - s.Y, d = Math.Sqrt(dx * dx + dy * dy), v = Math.Min((replay ? 760 : 430) * Math.Max(SX, SY), d * k), f = d < 0.01 ? 0 : v / d;
            s.VX = He.Ease(s.VX, dx * f, 4 * k, dt); s.VY = He.Ease(s.VY, dy * f, 4 * k, dt); s.X += s.VX * dt; s.Y += s.VY * dt;
            if (dock && d < 9) { s.Size = 0; Ring(s.P.P.X, s.P.P.Y, He.T.Accent, 26); return; } s.Size = Math.Min(1, s.Size + dt / 0.4); if (dock) s.Size = Math.Min(s.Size, 0.35 + d / 60);
            if (s.Stop >= 0 && !s.There && d < 9) { s.There = true; s.Stay = 0; heat[s.Stop] = 1; if (time - now.Rung[s.Stop] > 0.25) { now.Rung[s.Stop] = time; PointF q = Stop(s.Stop); Ring(q.X, q.Y, He.T.Inflow, 20); } }
            // The front of the sprite points down when it is not turned.
            double hx = s.VX, hy = s.VY; if (s.There) { PointF q = Stop(s.Stop); hx = q.X - s.X; hy = q.Y - s.Y; } else if (s.Stop < 0 && !dock && d < 14) { hx = -Math.Sin(a); hy = Math.Cos(a) * 0.62; }
            if (hx * hx + hy * hy < 0.01) return; double off = Math.IEEERemainder(Math.Atan2(-hx, hy) - s.Turn, Math.PI * 2); s.Turn += Lounge.Moves ? off * (1 - Math.Exp(-11 * dt)) : off;
        }
        // Many effects in one moment, as in a replay, are thinned out: they cost time and say nothing more.
        bool Calm() { if (Inside || Aboard) return false; if (replay && time - quietAt < 0.12) return false; quietAt = time; return true; }
        void Ring(double x, double y, Color c, double r) { if (Calm()) Host.Fx.Ring(x, y, c, r, 0.45); }

        /* ---- a day from the diary ---- */
        // One recorded day on a time line of 60 seconds. Stretches in which nothing ran are cut to a moment.
        public class Tape
        {
            public class Gap { public double From, To, Secs; }
            public const double Length = 60; const double Idle = 300, Silent = 1200;   // seconds without an event: while nothing runs, and at all
            public readonly Diary.Day D; public readonly double[] At; public readonly List<Gap> Gaps = new List<Gap>(); public readonly Gateway G = new Gateway { State = "online" }; public readonly Diary.Sum Sum; public readonly int[] Dense = new int[180], Calls = new int[Stops.Length]; public readonly List<KeyValuePair<double, string>> Hours = new List<KeyValuePair<double, string>>();
            public double Pos; int next; readonly Dictionary<int, Sess> all = new Dictionary<int, Sess>();
            public Tape(Diary.Day d)
            {
                D = d; while (d.All.Count > 0 && d.All[0].K == 'V') d.All.RemoveAt(0);   // the day begins with its first event
                Sum = Diary.Total(d); int n = d.All.Count; At = new double[n]; bool[] cut = new bool[n]; double busy = 0; int cuts = 0; HashSet<int> run = new HashSet<int>(), hold = new HashSet<int>(); HashSet<long> subs = new HashSet<long>();
                for (int i = 0; i < n; i++)
                {
                    Diary.Ev e = d.All[i]; double gap = i == 0 ? 0 : Math.Max(0, e.T - d.All[i - 1].T); cut[i] = gap > Silent || gap > Idle && subs.Count == 0 && run.All(hold.Contains); if (cut[i]) cuts++; else busy += gap; long sub = e.S * 1000000L + e.M;
                    if (e.K == 'V') { run.Clear(); hold.Clear(); subs.Clear(); } else if (e.K == 's' || e.K == 'r') run.Add(e.S); else if (e.K == 'e') { run.Remove(e.S); hold.Remove(e.S); } else if (e.K == 'w') hold.Add(e.S); else if (e.K == 'a') hold.Remove(e.S); else if (e.K == 'b' || e.K == 'c') subs.Add(sub); else if (e.K == 'g') subs.Remove(sub);
                }
                double skip = cuts == 0 ? 0 : busy > 0 ? Math.Min(0.8, 15.0 / cuts) : Length / cuts, scale = busy > 0 ? (Length - skip * cuts) / busy : 0;
                for (int i = 1; i < n; i++) { double gap = Math.Max(0, d.All[i].T - d.All[i - 1].T); At[i] = Math.Min(Length, At[i - 1] + (cut[i] ? skip : gap * scale)); if (cut[i]) Gaps.Add(new Gap { From = At[i - 1], To = At[i], Secs = gap }); }
                if (n > 1 && busy + cuts > 0) At[n - 1] = Length; for (int i = 0; i < n; i++) if (d.All[i].K != 'V') Dense[Math.Min(Dense.Length - 1, (int)(At[i] / Length * Dense.Length))]++;
                for (int i = 0; i < n; i++) { int h = (int)(d.All[i].T / 3600); if (i == 0) Hours.Add(new KeyValuePair<double, string>(0, Time(d.All[0].T))); else if (h != (int)(d.All[i - 1].T / 3600)) Hours.Add(new KeyValuePair<double, string>(At[i], h.ToString("00"))); }
                foreach (int k in d.All.Where(e => e.S > 0 && e.K != 'V').Select(e => e.S).Distinct()) { string title; if (!d.Titles.TryGetValue(k, out title)) title = "New session"; all[k] = G.T.All["r" + k] = new Sess { Id = "r" + k, Title = title }; } Reset();
            }
            public bool Empty { get { return all.Count == 0; } }
            public bool Over { get { return Pos >= Length; } }
            void Reset() { next = 0; Pos = 0; Array.Clear(Calls, 0, Calls.Length); foreach (Sess s in all.Values) { Rest(s); s.LastActive = -1e9; s.Outcome = ""; s.Unseen = false; } }
            // Real clocks in the tracker know nothing of this day: far in the future nothing is ever late.
            static void Rest(Sess s) { s.Status = "idle"; s.Act = "think"; s.Moons.Clear(); s.HeardAt = DateTime.MaxValue; }
            public void To(double pos, Action<Sess, Diary.Ev> show) { pos = Math.Max(0, Math.Min(Length, pos)); if (pos < Pos) Reset(); while (next < At.Length && At[next] <= pos) { Diary.Ev e = D.All[next++]; Apply(e); if (show != null && e.K != 'V') show(all[e.S], e); } Pos = pos; }
            void Apply(Diary.Ev e)
            {
                if (e.K == 'V') { foreach (Sess x in all.Values) Rest(x); return; } Sess s = all[e.S]; s.LastActive = e.T; string id = "m" + e.M;
                if (e.K == 's' || e.K == 'r') { s.Status = "working"; s.Act = "think"; s.Unseen = false; s.Outcome = ""; }
                else if (e.K == 'e') { s.Status = "idle"; s.Outcome = e.R == 'k' ? "completed" : e.R == 'f' ? "failed" : "interrupted"; s.Unseen = e.R == 'f'; }
                else if (e.K == 'w') s.Status = "waiting"; else if (e.K == 'a') s.Status = "working"; else if (e.K == 't') { Calls[e.Stop]++; s.Act = Stops[e.Stop]; } else if (e.K == 'd' || e.K == 'f') s.Act = "think";
                else if (e.K == 'g') s.Moons.RemoveAll(m => m.Id == id); else if (!s.Moons.Any(m => m.Id == id)) s.Moons.Add(new Moon { Id = id, At = DateTime.MaxValue });
                if (e.K == 'u') Calls[e.Stop]++;
            }
            public double ClockAt(double pos)
            {
                if (At.Length == 0) return 0; int i = Array.BinarySearch(At, pos); if (i < 0) i = ~i - 1; else while (i + 1 < At.Length && At[i + 1] <= pos) i++; if (i < 0) i = 0; if (i + 1 >= At.Length) return D.All[At.Length - 1].T;
                double a = D.All[i].T, b = D.All[i + 1].T; return b <= a ? a : a + (b - a) * (pos - At[i]) / (At[i + 1] - At[i]);
            }
            public double Clock { get { return ClockAt(Pos); } }
            public Gap Skipping { get { return Gaps.FirstOrDefault(g => Pos > g.From && Pos < g.To); } }
            // Tool calls in the minute before the clock.
            public int Rate { get { double c = Clock; int n = 0; for (int i = next - 1; i >= 0 && D.All[i].T > c - 60 && D.All[i].T <= c; i--) if (D.All[i].K == 't' || D.All[i].K == 'u') n++; return n; } }
            public List<Sess> Shown() { double c = Clock; return all.Values.Where(s => s.Active || s.Moons.Count > 0 || c - s.LastActive < 2700).OrderBy(s => s.Active || s.Moons.Count > 0 ? 0 : 1).ThenByDescending(s => s.Active ? 0 : s.LastActive).Take(9).ToList(); }
        }
        class Read { public int No; public List<DateTime> Days; public Tape T; }
        bool replay, play, seek; Tape tape; double speed = 1, want; List<DateTime> days = new List<DateTime>(); DateTime date; volatile Read read; int asked, fired;
        // Opens the newest day, or the given one. Files are read in the background.
        void Open(DateTime? d)
        {
            Host.Fx.Clear(); if (!replay) { live.Still(); replay = true; tape = null; now = new Scene(); } if (dive != null) dive.Drop(); if (bridge != null) bridge.Drop(); below = false; hover = ""; play = seek = false; int no = ++asked; Diary from = Days; read = null;
            Task.Run(() =>
            {
                Read r = new Read { No = no, Days = new List<DateTime>() };
                try { if (from != null) { r.Days = from.Days(); for (int i = d == null ? r.Days.Count - 1 : r.Days.IndexOf(d.Value); i >= 0; i--) { r.T = new Tape(from.Read(r.Days[i])); if (d != null || !r.T.Empty) break; } } } catch (Exception e) { Log.Write("replay: " + e.GetType().Name); }
                read = r;
            });
        }
        void Put(Read r) { days = r.Days; tape = r.T != null && (days.Count > 1 || !r.T.Empty) ? r.T : null; asked = r.No; loading = false; now = new Scene(); if (tape == null) return; date = tape.D.Date; now.Calls = tape.Calls; play = on && !tape.Empty; }
        bool loading;
        void Return() { asked++; replay = play = seek = loading = false; tape = null; read = null; Host.Fx.Clear(); now = live; live.Still(); if (dive != null) dive.Drop(); hover = ""; }
        void Toggle() { if (tape == null || tape.Empty) return; if (tape.Over) { Jump(0); play = true; } else play = !play; }
        void Jump(double pos) { tape.To(pos, null); now.Still(); Host.Fx.Clear(); snap = true; }
        bool snap;   // after a jump nothing grows or flies in, it is there
        void Roll(double dt)
        {
            Read r = read; if (r != null) { read = null; if (r.No == asked) Put(r); } if (tape == null) return; fired = 0;
            if (seek) { if (want != tape.Pos) Jump(want); } else if (play) { tape.To(tape.Pos + dt * speed, Show); if (tape.Over) { play = false; Host.Fx.Clear(); } }
        }
        // Up to 300 events a second: the counters take all of them, the eye gets a part.
        void Show(Sess s, Diary.Ev e)
        {
            Planet p = planets.FirstOrDefault(x => x.S == s); if (p == null) return; string id = "m" + e.M;
            if (e.K == 'b' || e.K == 'c') Launch(p, id, true); else if (e.K == 'u') Send(Launch(p, id, true), e.Stop); else if (e.K == 'g') Part(ships.FirstOrDefault(x => x.P == p && x.Id == id), e.R);
            else if (e.K == 't' || e.K == 'd' || e.K == 'f') { if (shots.Count < 12 && fired++ < 2 || e.K == 'f' && shots.Count < 16) Fire(p, e.Stop, e.K != 't', e.K == 'f'); else heat[e.Stop] = Math.Max(heat[e.Stop], 0.6); }
        }
        public override bool Key(Keys k)
        {
            if (Inside && dive.Key(k)) return true; if (Aboard && !Inside) return bridge.Key(k); if (!replay) return false; if (k == Keys.Space) { if (!Host.Repeat) Toggle(); return true; } if (k != Keys.Left && k != Keys.Right) return false;
            if (tape != null && !tape.Empty) Jump(tape.Pos + (k == Keys.Left ? -2 : 2)); return true;
        }

        /* ---- frames ---- */
        public override void Step(double dt)
        {
            time += dt; if (replay) Roll(dt); List<Sess> list = replay ? tape == null ? new List<Sess>() : tape.Shown() : Gw == null ? new List<Sess>() : Gw.T.Visible(Tracker.Unix(DateTime.UtcNow)).Take(9).ToList();
            foreach (Sess s in list) if (!planets.Any(p => p.S == s))
            {
                int ring = Enumerable.Range(0, 3).OrderBy(k => planets.Count(p => p.Ring == k && p.Gone == 0)).ThenBy(k => k == 1 ? 0 : k == 2 ? 1 : 2).First();
                planets.Add(new Planet { S = s, Ring = ring, Was = s.Status, Size = snap ? 1 : 0, Age = snap ? 2 : 0 });
            }
            foreach (Planet p in planets) p.Age += dt; snap = false; foreach (Planet p in planets) p.Gone = list.Contains(p.S) ? 0 : p.Gone + dt; planets.RemoveAll(p => p.Gone > 0.6);
            int busy = planets.Count(p => p.S.Active); beat += dt * (0.5 + 0.5 * Math.Min(5, busy)); spin += dt * (busy == 0 ? 0.12 : 0.5 + 0.12 * busy);
            for (int k = 0; k < 3; k++)
            {
                List<Planet> ring = planets.Where(p => p.Ring == k).ToList(); double want = ring.Count == 0 ? 0 : 0.018 + 0.05 * ring.Count(p => p.S.Status == "working");
                pace[k] = He.Ease(pace[k], Math.Min(0.16, want), 1.6, dt); turn[k] += (k == 1 ? -1 : 1) * pace[k] * dt;
                for (int i = 0; i < ring.Count; i++)
                {
                    Planet p = ring[i]; double slot = i * Math.PI * 2 / ring.Count; if (p.At < 0) p.At = p.Slot = slot;
                    p.Slot = Lounge.Moves ? He.Ease(p.Slot, slot, 3, dt) : slot; p.P = On(turn[k] + p.Slot, RX(k), RY(k));
                    p.Size = Lounge.Moves ? He.Ease(p.Size, p.Gone > 0 ? 0 : p.S.Active ? 1 : 0.72, 7, dt) : p.Gone > 0 ? 0 : 1; p.Glow = He.Ease(p.Glow, p.S.Active ? 1 : p.S.Unseen ? 0.55 : 0.22, 4, dt);
                    Changed(p); Hire(p, dt);
                }
            }
            foreach (Cue c in cues) c.Wait -= dt; foreach (Cue c in cues.Where(c => c.Wait <= 0).ToList()) { cues.Remove(c); Play(c); }
            foreach (Shot s in shots.ToList())
            {
                s.Age += dt / (s.Back ? 0.5 : 0.42); if (s.Age < 1) continue; shots.Remove(s); if (s.Faint) { heat[s.Stop] = Math.Max(heat[s.Stop], 0.35); continue; }
                PointF q = Stop(s.Stop);
                if (s.Bad) { heat[s.Stop] = 1; if (Calm()) Host.Fx.Burst(q.X, q.Y, He.T.Tension, 34, 150); } else if (s.Back) s.From.Glow = 1.8; else { heat[s.Stop] = 1; Ring(q.X, q.Y, He.T.Accent, 20); }
            }
            for (int i = 0; i < heat.Length; i++) heat[i] = He.Ease(heat[i], 0, 1.7, dt); live.Recent.RemoveAll(x => time - x > 60); ships.RemoveAll(x => x.Size <= 0 || !planets.Contains(x.P));
            // Reasoning has no tool call, so it runs as a thin trickle for as long as the session really thinks.
            trickle += dt; if (trickle > 0.34) { trickle = 0; if (Lounge.Moves && !replay) foreach (Planet p in planets.Where(p => p.S.Status == "working" && p.S.Doing == "think" && p.S.Quiet == 0)) shots.Add(new Shot { From = p, Stop = 0, Faint = true }); }
            if (Inside) { Planet p = planets.FirstOrDefault(x => x.S.Id == dive.S.Id); if (p != null) { where = p.P; if (p.S != dive.S) dive.S = p.S; } hover = ""; dive.Step(dt); } else hover = Aboard ? "" : Under(mouse); if (below && !Inside) { below = false; if (Aboard) bridge.Covered = false; }
            if (Aboard) { bridge.Gw = Gw; bridge.Fuel = Fuel; bridge.Air = Air; bridge.Jobs = Jobs; bridge.Step(dt); PointF at; float rad; if (below && Inside) { bridge.Place(dive.S, out at, out rad); where = at; } } if (replay && tape != null && tape.Over) { Host.Fx.Clear(); shots.Clear(); }
        }
        void Changed(Planet p)
        {
            string status = p.S.Status; if (status == p.Was) return; string was = p.Was; p.Was = status; if (!Calm()) return; Skin t = He.T; Rectangle box = Around(p, 24);
            if (status == "waiting") Host.Fx.Lock(box, t.Tension, 0.9);
            else if (status == "idle") { bool bad = Tracker.Failed(p.S); Host.Fx.Ring(p.P.X, p.P.Y, bad ? t.Tension : t.Accent, bad ? 70 : replay ? 60 : 460 * Math.Max(SX, SY), bad || replay ? 0.7 : 1.7); if (bad) Host.Fx.Burst(p.P.X, p.P.Y, t.Tension, 40, 160); else Host.Fx.Lock(box, t.Accent, 1); }
            else if (was == "idle") { Host.Fx.Ring(CX, CY, t.Fg, 60, 0.6); Host.Fx.Lock(box, t.Accent, 0.6); }
        }
        // Every running subagent has a ship. One that was missed joins, and one whose end was missed docks.
        void Hire(Planet p, double dt)
        {
            List<Moon> l = p.S.Moons.Where(m => !m.Over).Take(Crew).ToList();
            foreach (Moon m in l) if (!ships.Any(x => x.P == p && x.Id == m.Id && x.Burn < 0) && !cues.Any(c => c.P == p && c.Moon == m.Id)) Launch(p, m.Id, p.Age > 1);
            List<Ship> own = ships.Where(x => x.P == p).ToList(); p.Crew = own.Count; for (int i = 0; i < own.Count; i++) { Ship s = own[i]; if (!s.Home && s.Burn < 0 && !l.Any(m => m.Id == s.Id) && !cues.Any(c => c.P == p && c.Moon == s.Id)) s.Home = true; Fly(s, dt, i, own.Count); }
        }
        static Rectangle Around(Planet p, int r) { return new Rectangle((int)p.P.X - r, (int)p.P.Y - r, 2 * r, 2 * r); }
        string Under(Point m) { Planet p = planets.Where(x => x.Gone == 0).OrderBy(x => Dist(x.P, m)).FirstOrDefault(); return p != null && Dist(p.P, m) < 26 ? p.S.Id : ""; }
        static double Dist(PointF a, PointF b) { return Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)); }
        public override void Drag(Point p) { mouse = p; if (seek) want = Spot(p); else if (Inside) dive.Drag(p); else if (Aboard) bridge.Drag(p); }
        public override void Release(Point p, MouseButtons b) { seek = false; if (Inside) dive.Release(); }
        public override void Wheel(int delta) { if (Inside) dive.Wheel(delta); else if (Aboard) bridge.Wheel(delta); }
        double Spot(Point p) { return Math.Max(0, Math.Min(1, (p.X - Line.X) / (double)(Line.Width - 1))) * Tape.Length; }
        public override void Press(Point p, MouseButtons b) { if (replay && p.Y >= Bar.Y - 4) { if (tape != null && !tape.Empty && b == MouseButtons.Left && p.X >= Line.X - 4 && p.X <= Line.Right + 4) { seek = true; want = Spot(p); } return; } if (Inside) { dive.Press(p, b); return; } if (Aboard) { bridge.Press(p, b); return; } string id = Under(p); Planet to = planets.FirstOrDefault(x => x.S.Id == id); if (b == MouseButtons.Left && to != null) Enter(to); else if (b == MouseButtons.Left && !replay && Near(p)) Board(); }
        Sess Shown { get { Planet p = planets.FirstOrDefault(x => x.S.Id == hover); return p == null ? null : p.S; } }
        public override void Lay(List<Hit> hits)
        {
            if (replay) Buttons(hits); if (Inside) dive.Lay(hits, R); else if (Aboard) bridge.Lay(hits, R); if (replay || Inside || Aboard) return; hits.Add(new Hit { R = new Rectangle(R.Right - 14 - 72, R.Y + 10, 72, 26), Label = "REPLAY", Do = delegate { loading = true; Open(null); } });
        }

        /* ---- the replay bar ---- */
        Rectangle Bar { get { return new Rectangle(R.X + 8, R.Bottom - 50, R.Width - 16, 44); } }
        Rectangle Line { get { Rectangle b = Bar; return Rectangle.FromLTRB(b.X + 204, b.Y + 6, b.Right - 180, b.Y + 25); } }
        void Buttons(List<Hit> hits)
        {
            Rectangle b = Bar; int y = b.Y + 9; Action<int, int, string, bool, bool, Action> add = (x, w, label, main, off, go) => hits.Add(new Hit { R = new Rectangle(x, y, w, 26), Label = label, Style = main ? 1 : 0, Off = off, Do = go });
            add(b.Right - 56, 48, "LIVE", false, false, Return); if (tape == null) return; int i = days.IndexOf(date); bool none = tape.Empty;
            add(b.X + 8, 22, "<", false, i <= 0, delegate { Open(days[i - 1]); }); add(b.X + 110, 22, ">", false, i < 0 || i >= days.Count - 1, delegate { Open(days[i + 1]); });
            add(b.X + 138, 56, play ? "PAUSE" : "PLAY", !play && !none, none, Toggle); int x0 = b.Right - 170; foreach (double v in new[] { 0.5, 1, 2 }) { double k = v; int w = v == 0.5 ? 40 : 30; add(x0, w, v.ToString(CultureInfo.InvariantCulture) + "X", speed == v, none, delegate { speed = k; }); x0 += w + 4; }
        }
        static string Time(double secs) { int m = (int)(secs / 60); return (m / 60).ToString("00") + ":" + (m % 60).ToString("00"); }
        static string Span(double secs) { int m = (int)(secs / 60); return m < 60 ? m + " min" : m / 60 + " h" + (m % 60 > 0 ? " " + m % 60 + " min" : ""); }
        // Numbers that change every frame are put together from single letters, or each value would become a kept picture.
        float Digits(Graphics g, string s, Font f, Color c, float x, float y) { if (!play) { Ink.Text(g, s, f, c, x, y); return x + He.Width(s, f); } foreach (char ch in s) { if (ch != ' ') Ink.Text(g, ch.ToString(), f, c, x, y); x += He.Width(ch.ToString(), f); } return x; }
        static float Span(string s, Font f) { float w = 0; foreach (char ch in s) w += He.Width(ch.ToString(), f); return w; }
        void Strip(Graphics g)
        {
            Skin t = He.T; Rectangle b = Bar; He.Box(g, b, t.Surface, t.Strong); foreach (string l in new[] { "<", ">", "PLAY", "PAUSE", "0.5X", "1X", "2X", "LIVE" }) { Hit h = Host.Find(l); if (h != null) Host.Btn(g, h); }
            if (tape == null) { Ink.Text(g, loading ? "Reading the diary" : "No day to play yet", He.Small, t.Fg2, b.X + 12, b.Y + 15); return; }
            string d = date.ToString("ddd d MMM", CultureInfo.InvariantCulture).ToUpperInvariant(); Ink.Text(g, d, He.SmallB, t.Fg, b.X + 70 - He.Width(d, He.SmallB) / 2, b.Y + 15); if (tape.Empty) { Ink.Text(g, "Nothing was recorded on this day.", He.Small, t.Fg2, Line.X, b.Y + 15); return; }
            Rectangle r = Line; double head = tape.Pos / Tape.Length, top = Math.Sqrt(Math.Max(1, tape.Dense.Max())); int n = r.Width / 3; He.Fill(g, t.Border, r.X, r.Bottom, r.Width, 1);
            List<RectangleF> done = new List<RectangleF>(), rest = new List<RectangleF>();
            for (int i = 0; i < n; i++)
            {
                int from = i * tape.Dense.Length / n, to = Math.Max(from + 1, (i + 1) * tape.Dense.Length / n), most = 0; for (int k = from; k < to; k++) most = Math.Max(most, tape.Dense[k]); if (most == 0) continue;
                float h = (float)Math.Max(1, Math.Round(r.Height * Math.Sqrt(most) / top)); ((i + 0.5) / n <= head ? done : rest).Add(new RectangleF(r.X + i * 3, r.Bottom - h, 2, h));
            }
            using (SolidBrush k = new SolidBrush(t.Accent)) if (done.Count > 0) g.FillRectangles(k, done.ToArray()); using (SolidBrush k = new SolidBrush(t.Fg3)) if (rest.Count > 0) g.FillRectangles(k, rest.ToArray());
            Tape.Gap near = null; foreach (Tape.Gap q in tape.Gaps)
            {
                int x0 = r.X + (int)(q.From / Tape.Length * r.Width), w = Math.Max(3, (int)((q.To - q.From) / Tape.Length * r.Width)); He.Fill(g, t.Surface, x0, r.Y, w, r.Height); for (int y = r.Y; y < r.Bottom; y += 4) He.Fill(g, t.Inflow, x0 + w / 2, y, 1, 2);
                if (mouse.Y >= b.Y && mouse.Y < b.Bottom && Math.Abs(mouse.X - x0 - w / 2) < 7) near = q;
            }
            float px = r.X + (float)(head * (r.Width - 1)); He.Fill(g, t.Fg, px - 1, r.Y - 3, 2, r.Height + 5);
            if (near != null) Ink.Text(g, "skipped " + Span(near.Secs) + ", nothing recorded", He.Small, t.Fg2, r.X, r.Bottom + 1);
            else { float free = r.X; foreach (KeyValuePair<double, string> m in tape.Hours) { float x = r.X + (float)(m.Key / Tape.Length * r.Width); if (x < free || x + He.Width(m.Value, He.Small) > r.Right) continue; Ink.Text(g, m.Value, He.Small, t.Fg3, x, r.Bottom + 1); free = x + He.Width(m.Value, He.Small) + 14; } }
        }
        // The corner that says what this is: a recording, and its own clock.
        void Banner(Graphics g)
        {
            Skin t = He.T; Rectangle f = R; f.Inflate(-5, -5); He.Brackets(g, f, t.Accent, 26); int x = R.X + 14, y = R.Y + 12; He.Fill(g, t.Accent, x, y, 56, 20); Ink.Text(g, "REPLAY", He.SmallB, t.Invert, x + 28 - He.Width("REPLAY", He.SmallB) / 2, y + 3); if (tape == null || tape.Empty) return;
            float e = Digits(g, Time(tape.Clock), He.Title, t.Fg, x + 66, y - 1); Tape.Gap q = tape.Skipping; string day = date.ToString("dddd d MMMM", CultureInfo.InvariantCulture); Ink.Text(g, day, He.Small, t.Fg2, e + 10, y + 4);
            int work = planets.Count(p => p.S.Active), subs = planets.Sum(p => p.S.Moons.Count); string line = q != null ? "SKIPPING " + Span(q.Secs).ToUpperInvariant() + ", NOTHING RECORDED" : work + " WORKING" + (subs > 0 ? ", " + subs + (subs == 1 ? " SUBAGENT" : " SUBAGENTS") : ""); Digits(g, line, He.SmallB, q != null ? t.Inflow : work > 0 ? t.Accent : t.Fg3, x, y + 26);
            Sess s = Shown; if (s == null || tape.Over) return; string name = He.Fit(Tracker.Name(s), He.Name, 260), how = s.Status == "waiting" ? "waited for an answer" : s.Active ? "at work" : Tracker.Failed(s) ? "its last turn failed" : "idle"; Ink.Text(g, name, He.Name, t.Fg, R.Right - 14 - He.Width(name, He.Name), y); Ink.Text(g, how, He.Small, s.Status == "waiting" || Tracker.Failed(s) ? t.Tension : t.Fg2, R.Right - 14 - He.Width(how, He.Small), y + 20);
        }
        static string N(int n) { return n.ToString("N0", CultureInfo.InvariantCulture); }
        void Summary(Graphics g)
        {
            Skin t = He.T; Diary.Sum s = tape.Sum; Rectangle b = new Rectangle((int)CX - 210, (int)CY - 82, 420, 164); He.Box(g, b, t.Surface, t.Strong); Rectangle o = b; o.Inflate(4, 4); He.Brackets(g, o, t.Accent, 14); List<Diary.Ev> l = tape.D.All;
            string day = date.ToString("dddd d MMMM", CultureInfo.InvariantCulture), when = Time(l[0].T) + " to " + Time(l[l.Count - 1].T); Ink.Text(g, day, He.Name, t.Fg, b.X + 18, b.Y + 12); Ink.Text(g, when, He.Small, t.Fg2, b.Right - 18 - He.Width(when, He.Small), b.Y + 15); He.Fill(g, t.Border, b.X + 18, b.Y + 36, b.Width - 36, 1);
            string[] n = { N(s.Sessions), N(s.Good), N(s.Bad), N(s.Tools), N(s.Subs), s.Hour.ToString("00") + ":00" }, w = { s.Sessions == 1 ? "SESSION" : "SESSIONS", "TURNS FINISHED", "TURNS FAILED", "TOOL CALLS", s.Subs == 1 ? "SUBAGENT" : "SUBAGENTS", "BUSIEST HOUR" };
            for (int i = 0; i < 6; i++) { int x = b.X + 18 + i % 3 * 134, y = b.Y + 46 + i / 3 * 46; Ink.Text(g, n[i], He.Title, i == 2 && s.Bad > 0 ? t.Tension : t.Fg, x, y); Ink.Text(g, w[i], He.Small, t.Fg3, x, y + 21); }
            string rest = s.Stopped == 0 ? "" : N(s.Stopped) + (s.Stopped == 1 ? " more turn was stopped, or its end was not seen." : " more turns were stopped, or their end was not seen."); if (rest != "") Ink.Text(g, rest, He.Small, t.Fg2, b.X + 18, b.Bottom - 23);
        }

        /* ---- drawing ---- */
        void Backdrop(Graphics g)
        {
            float s = Ink.Scale(g); string key = He.Key + R.Width + "x" + R.Height + "x" + s;
            if (key != stillKey)
            {
                if (still != null) still.Dispose(); still = new Bitmap((int)Math.Ceiling(R.Width * s), (int)Math.Ceiling(R.Height * s), PixelFormat.Format32bppPArgb); stillKey = key; Skin t = He.T;
                using (Graphics x = Graphics.FromImage(still))
                {
                    x.Clear(t.Bg); x.ScaleTransform(s, s); Px.Prep(x); He.Field(x, R.Width, R.Height, 0, 0, 0); x.TranslateTransform(-R.X, -R.Y); x.SmoothingMode = SmoothingMode.AntiAlias;
                    using (Pen p = new Pen(t.Edge, 1)) for (int k = 0; k < 3; k++) x.DrawEllipse(p, CX - (float)RX(k) * SX, CY - (float)RY(k) * SY, 2 * (float)RX(k) * SX, 2 * (float)RY(k) * SY);
                    using (Pen p = new Pen(He.A(t.Strong, 0.55), 1)) for (int d = 0; d < 360; d += 3) { double a = d * Math.PI / 180; float o = d % 45 == 0 ? 0 : d % 15 == 0 ? 7 : 3; if (o > 0) x.DrawLine(p, On(a, 286, 152), On(a, 286 + o, 152 + o)); }
                }
            }
            g.CompositingMode = CompositingMode.SourceCopy; Ink.Blit(g, still, R.X, R.Y); g.CompositingMode = CompositingMode.SourceOver;
        }
        public override void Draw(Graphics g)
        {
            if (!Inside && !Aboard) { Chart(g); return; }
            if (Inside ? dive.Wants : bridge.Wants)
            {
                int k = Math.Max(1, (int)Math.Round(Ink.Scale(g))); if (shot == null || shot.Width != R.Width * k || shot.Height != R.Height * k) { if (shot != null) shot.Dispose(); shot = new Bitmap(R.Width * k, R.Height * k, PixelFormat.Format32bppPArgb); }
                using (Graphics x = Graphics.FromImage(shot)) { x.ScaleTransform(k, k); x.TranslateTransform(-R.X, -R.Y); Px.Prep(x); if (Inside && below) bridge.Draw(x, R); else Chart(x); } if (Inside) dive.Map(shot, new PointF(where.X - R.X, where.Y - R.Y)); else bridge.Map(shot, new PointF(CX - R.X, CY - R.Y));
            }
            if (!Inside) { bridge.Draw(g, R); return; } dive.Draw(g, R); if (replay) { g.SmoothingMode = SmoothingMode.None; Strip(g); }
        }
        void Chart(Graphics g)
        {
            Skin t = He.T; Backdrop(g); g.SmoothingMode = SmoothingMode.AntiAlias;
            if (replay)
            {
                bool over = tape != null && tape.Over && !seek; if (tape != null && !over) { Sweep(g); foreach (Planet p in planets.OrderBy(p => p.P.Y)) Tail(g, p); foreach (Shot s in shots) Beam(g, s); }
                if (!over) Core(g, tape == null ? 0 : tape.Rate); Stations(g); if (!over) { foreach (Planet p in planets.OrderBy(p => p.P.Y)) Body(g, p); Fleet(g); Names(g); } g.SmoothingMode = SmoothingMode.None;
                if (tape == null && !loading) { string a = Days != null && Days.On ? "Recording started today" : "Nothing is recorded", c = Days != null && Days.On ? "It fills up from now on. Come back later." : "Vizor keeps no diary here."; Ink.Text(g, a, He.Name, t.Fg2, CX - He.Width(a, He.Name) / 2, CY + 46); Ink.Text(g, c, He.Small, t.Fg3, CX - He.Width(c, He.Small) / 2, CY + 66); }
                if (over) Summary(g); Banner(g); Strip(g); return;
            }
            Hit film = Host.Find("REPLAY"); if (Gw == null || Gw.State != "online" || planets.Count == 0)
            {
                string say = Gw != null && Gw.State == "offline" ? "Hermes gateway is off" : Gw == null || Gw.State != "online" ? "Finding your gateway" : "No sessions in orbit"; Core(g, 0); Stations(g);
                Ink.Text(g, say, He.Name, t.Fg2, CX - He.Width(say, He.Name) / 2, CY + 52); g.SmoothingMode = SmoothingMode.None; if (film != null) Host.Btn(g, film); return;
            }
            Sweep(g); foreach (Planet p in planets.OrderBy(p => p.P.Y)) Tail(g, p);
            foreach (Shot s in shots) Beam(g, s); Core(g, live.Recent.Count); Stations(g);
            foreach (Planet p in planets.OrderBy(p => p.P.Y)) Body(g, p); Fleet(g); Names(g);
            g.SmoothingMode = SmoothingMode.None; Panel(g); if (film != null) Host.Btn(g, film);
        }
        // One turn of the beam per beat of the work: it creeps when nothing runs.
        void Sweep(Graphics g)
        {
            double busy = planets.Any(p => p.S.Active) ? 1 : 0.45; g.SmoothingMode = SmoothingMode.None;
            for (int i = 0; i < 30; i++) { double a = spin - i * 0.024, b = a - 0.024; using (SolidBrush k = new SolidBrush(He.A(He.T.Accent, busy * 0.15 * Math.Pow(1 - i / 30.0, 1.6)))) g.FillPolygon(k, new[] { new PointF(CX, CY), On(a, 284, 151), On(b, 284, 151) }); }
            g.SmoothingMode = SmoothingMode.AntiAlias; using (Pen p = new Pen(He.A(He.T.Accent, 0.55 * busy), 1.2f)) g.DrawLine(p, On(spin, 40, 40), On(spin, 284, 151));
        }
        void Core(Graphics g, int rate)
        {
            Skin t = He.T; float r = 23 + (float)(2.2 * Math.Sin(beat * Math.PI * 2)); float d = (float)(beat * 70 % 360);
            using (SolidBrush b = new SolidBrush(t.Bg)) g.FillEllipse(b, CX - 32, CY - 32, 64, 64);
            for (int i = 3; i > 0; i--) using (SolidBrush b = new SolidBrush(He.A(t.Accent, 0.055))) g.FillEllipse(b, CX - r - i * 4, CY - r - i * 4, 2 * r + i * 8, 2 * r + i * 8);
            using (Pen p = new Pen(t.Accent, 1.6f)) for (int i = 0; i < 3; i++) g.DrawArc(p, CX - r, CY - r, 2 * r, 2 * r, d + i * 120, 82);
            using (Pen p = new Pen(He.A(t.Fg, 0.5), 1)) for (int i = 0; i < 2; i++) g.DrawArc(p, CX - 31, CY - 31, 62, 62, -d * 0.6f + i * 180, 48);
            string n = rate.ToString(); Digits(g, n, He.Title, t.Fg, CX - Span(n, He.Title) / 2, CY - 16); Ink.Text(g, "/MIN", He.Small, t.Fg3, CX - He.Width("/MIN", He.Small) / 2, CY + 3); if (hover != "" || Inside || Aboard || !Near(mouse)) return;
            // Under the mouse the ring shows its blades: there is a way in.
            using (Pen p = new Pen(He.A(t.Accent, replay ? 0.3 : 0.75), 1.2f)) for (int i = 0; i < 9; i++) { double a = d * 0.0175 * 0.3 + i * Math.PI * 2 / 9; g.DrawLine(p, CX + (float)Math.Cos(a) * 20, CY + (float)Math.Sin(a) * 20, CX + (float)Math.Cos(a + 0.62) * 31, CY + (float)Math.Sin(a + 0.62) * 31); }
            g.SmoothingMode = SmoothingMode.None; He.Brackets(g, new Rectangle((int)CX - 38, (int)CY - 38, 76, 76), replay ? t.Fg3 : t.Fg, 10); string say = replay ? "THE BRIDGE IS ONLY LIVE" : "ENTER THE BRIDGE"; float sw = He.Width(say, He.SmallB); He.Fill(g, He.A(t.Bg, 0.86), CX - sw / 2 - 5, CY - 58, sw + 10, 16); Ink.Text(g, say, He.SmallB, replay ? t.Fg2 : t.Accent, CX - sw / 2, CY - 57); g.SmoothingMode = SmoothingMode.AntiAlias;
        }
        void Stations(Graphics g)
        {
            Skin t = He.T;
            for (int i = 0; i < Stops.Length; i++)
            {
                PointF q = Stop(i); double h = He.Clamp(heat[i]); int x = (int)q.X, y = (int)q.Y; g.SmoothingMode = SmoothingMode.None;
                He.Box(g, new Rectangle(x - 17, y - 17, 34, 34), He.Mix(t.Surface, t.Accent, 0.22 * h), He.Mix(t.Strong, t.Accent, h));
                if (h > 0.05) He.Brackets(g, new Rectangle(x - 17 - (int)(6 * h), y - 17 - (int)(6 * h), 34 + 2 * (int)(6 * h), 34 + 2 * (int)(6 * h)), He.A(t.Accent, h), 7);
                He.Act(g, Stops[i], h > 0.05 ? t.Accent : t.Fg3, x - 11, y - 11, h > 0.05 ? time * 1000 : 700); g.SmoothingMode = SmoothingMode.AntiAlias;
                string n = Stops[i].ToUpperInvariant(), c = now.Calls[i] > 0 ? " " + now.Calls[i] : ""; Color k = He.Mix(t.Fg3, t.Fg, Math.Round(h * 4) / 4); float w = He.Width(n, He.SmallB), at = q.X - (w + Span(c, He.SmallB)) / 2; Ink.Text(g, n, He.SmallB, k, at, i == 0 ? y - 34 : y + 20); Digits(g, c, He.SmallB, k, at + w, i == 0 ? y - 34 : y + 20);
            }
        }
        void Tail(Graphics g, Planet p)
        {
            double len = 0.12 + pace[p.Ring] * 5.5, dir = p.Ring == 1 ? -1 : 1, a = turn[p.Ring] + p.Slot; Color c = Hue(p);
            const int N = 10; for (int i = 0; i < N; i++) using (Pen q = new Pen(He.A(c, 0.5 * Math.Min(1, p.Glow) * (1 - i / (double)N)), 3f - i * 0.24f)) g.DrawLine(q, On(a - dir * len * i / N, RX(p.Ring), RY(p.Ring)), On(a - dir * len * (i + 1.2) / N, RX(p.Ring), RY(p.Ring)));
        }
        static Color Hue(Planet p) { Skin t = He.T; return p.S.Status == "waiting" || p.S.Quiet > 0 || !p.S.Active && p.S.Unseen && Tracker.Failed(p.S) ? t.Tension : p.S.Active || p.S.Unseen ? t.Accent : t.Fg3; }
        void Beam(Graphics g, Shot s)
        {
            PointF a = s.From.P, b = Stop(s.Stop); if (s.Back) { PointF x = a; a = b; b = x; }
            PointF m = new PointF((a.X + b.X) / 2 + (b.Y - a.Y) * 0.16f, (a.Y + b.Y) / 2 - (b.X - a.X) * 0.16f); Skin t = He.T; double u = s.Back ? He.Quad(s.Age) : s.Age * s.Age * (3 - 2 * s.Age);
            Color c = s.Bad ? t.Tension : s.Back ? t.Fg : t.Accent;
            if (s.Faint) { PointF q = Bez(a, m, b, u); using (SolidBrush k = new SolidBrush(He.A(t.Accent, 0.6 * Math.Sin(Math.PI * u)))) g.FillEllipse(k, q.X - 1.3f, q.Y - 1.3f, 2.6f, 2.6f); return; }
            int N = replay ? 5 : 12; double part = replay ? 0.066 : 0.028; for (int i = 0; i < N; i++) { double v = u - i * part, w = v - part * 1.2; if (w < 0) break; using (Pen p = new Pen(He.A(c, 0.9 * (1 - i / (double)N)), 2.6f * (1 - i * 0.6f / N))) g.DrawLine(p, Bez(a, m, b, v), Bez(a, m, b, w)); }
            PointF h = Bez(a, m, b, u); using (SolidBrush k = new SolidBrush(He.A(c, 0.3))) g.FillEllipse(k, h.X - 6, h.Y - 6, 12, 12); using (SolidBrush k = new SolidBrush(t.Fg)) g.FillEllipse(k, h.X - 2.2f, h.Y - 2.2f, 4.4f, 4.4f);
        }
        static PointF Bez(PointF a, PointF m, PointF b, double u) { u = He.Clamp(u); double v = 1 - u; return new PointF((float)(v * v * a.X + 2 * v * u * m.X + u * u * b.X), (float)(v * v * a.Y + 2 * v * u * m.Y + u * u * b.Y)); }
        void Body(Graphics g, Planet p)
        {
            Skin t = He.T; Color c = Hue(p); float x = p.P.X, y = p.P.Y, r = (float)(9 * p.Size); if (r < 2.5f) return; double glow = Math.Min(1.8, p.Glow); bool act = p.S.Active, wait = p.S.Status == "waiting";
            if (glow > 0.3) for (int i = 4; i > 0; i--) using (SolidBrush b = new SolidBrush(He.A(c, 0.05 * glow))) g.FillEllipse(b, x - r - i * 4, y - r - i * 4, 2 * (r + i * 4), 2 * (r + i * 4));
            using (SolidBrush b = new SolidBrush(He.Mix(t.Surface, c, act ? 0.34 : 0.12))) g.FillEllipse(b, x - r, y - r, 2 * r, 2 * r);
            using (Pen q = new Pen(He.A(c, act ? 1 : 0.75), 1.4f)) g.DrawEllipse(q, x - r, y - r, 2 * r, 2 * r);
            // A lit limb on the side of the core.
            float to = (float)(Math.Atan2(CY - y, CX - x) * 180 / Math.PI); using (Pen q = new Pen(He.A(t.Fg, 0.35 + 0.4 * Math.Min(1, glow)), 2)) g.DrawArc(q, x - r + 1.5f, y - r + 1.5f, 2 * r - 3, 2 * r - 3, to - 50, 100);
            int n = p.S.Steps.Count; float o = r + 6;
            if (n > 0 && n <= 40) { float seg = 360f / n, gap = Math.Min(10, seg * 0.3f); int i = 0; Step now = act ? p.S.Now : null; foreach (Step s in p.S.Steps.OrderBy(k => k.Done ? 0 : k == now ? 1 : 2)) { double a = s.Done ? 1 : s == now ? 0.4 + 0.3 * Math.Sin(time * 5) : 0; using (Pen q = new Pen(a > 0 ? He.A(c, a) : t.Strong, 2.4f)) g.DrawArc(q, x - o, y - o, 2 * o, 2 * o, -90 + i * seg + gap / 2, seg - gap); i++; } }
            else if (act) using (Pen q = new Pen(He.A(c, 0.7), 1.2f)) g.DrawArc(q, x - o, y - o, 2 * o, 2 * o, (float)(time * 140 % 360), 80);
            if (p.Crew > 0) using (Pen q = new Pen(He.A(t.Inflow, 0.22), 1)) g.DrawEllipse(q, x - 27, y - 16.7f, 54, 33.5f);
            g.SmoothingMode = SmoothingMode.None; bool look = p.S.Id == hover;
            if (wait || look) { Rectangle box = Around(p, wait ? 21 + (Lounge.Moves ? (int)(2.5 * Math.Sin(time * 6)) : 0) : 21); He.Brackets(g, box, wait ? t.Tension : t.Fg, 8); }
            g.SmoothingMode = SmoothingMode.AntiAlias;
        }
        // Names come last, over everything. One that would cover another moves to the other side of its planet, and stays there while it fits.
        void Names(Graphics g)
        {
            Skin t = He.T; List<RectangleF> taken = new List<RectangleF>(); for (int i = 0; i < Stops.Length; i++) { PointF q = Stop(i); taken.Add(new RectangleF(q.X - 17, q.Y - 17, 34, 34)); taken.Add(new RectangleF(q.X - 34, i == 0 ? q.Y - 34 : q.Y + 20, 68, 15)); }
            foreach (Planet p in planets.OrderBy(p => p.S.Id == hover ? 0 : 1).ThenBy(p => p.S.Id, StringComparer.Ordinal))
            {
                if (9 * p.Size < 2.5) continue; bool wait = p.S.Status == "waiting", look = p.S.Id == hover; string sub = wait ? replay ? "WAITING" : "NEEDS YOU" : p.S.Quiet > 0 ? "QUIET" : "", name = He.Fit(Tracker.Name(p.S), He.Small, p.Ring == 0 ? 112 : 132);
                float w = Math.Max(He.Width(name, He.Small), sub == "" ? 0 : He.Width(sub, He.SmallB)), h = sub == "" ? 15 : 29, off = p.Crew > 6 ? 34 : p.Crew > 0 ? 28 : 21, x = p.P.X, y = p.P.Y; RectangleF box = RectangleF.Empty;
                float[] at = { y + off, y - off - h + 2, y + off + 15, y - off - h - 13, y + off + 30, y - off - h - 28 }; int side = p.Side; for (int i = 0; i <= at.Length; i++) { int k = i == 0 ? p.Side : i - 1; RectangleF r = new RectangleF(x - w / 2 - 3, at[k], w + 6, h); if (i == 0) box = r; if (taken.Any(z => z.IntersectsWith(r))) continue; box = r; side = k; break; }
                p.Side = side; taken.Add(box); using (SolidBrush b = new SolidBrush(He.A(t.Bg, 0.72))) g.FillRectangle(b, box);
                Ink.Text(g, name, He.Small, look ? t.Fg : p.S.Active ? t.Fg2 : t.Fg3, x - He.Width(name, He.Small) / 2, box.Y); if (sub != "") Ink.Text(g, sub, He.SmallB, t.Tension, x - He.Width(sub, He.SmallB) / 2, box.Y + 14);
            }
        }
        // The ships: 32 directions of two sizes, whole and burning, drawn once per palette in real pixels.
        const int Cell = 26, Ways = 32;
        void Yard(int k)
        {
            string key = He.Key + k; if (key == fleetKey) return; fleetKey = key; if (fleet != null) fleet.Dispose(); fleet = new Bitmap(Cell * Ways * k, Cell * 4 * k, PixelFormat.Format32bppPArgb);
            using (Graphics x = Graphics.FromImage(fleet)) using (Rig r = new Rig(Cell, Cell)) for (int row = 0; row < 4; row++) { Stack s = Stack.Get(row < 2 ? "ship" : "ship-s"); for (int i = 0; i < Ways; i++) { r.Clear(); r.Put(s, 12.5, 15, 0, i * Math.PI * 2 / Ways, null, row % 2 == 1 ? 2 : -1); r.Render(true); r.Show(x, i * Cell * k, row * Cell * k, k); } }
        }
        void Fleet(Graphics g)
        {
            if (ships.Count == 0) return; Skin t = He.T; int k = Math.Max(1, (int)Math.Round(Ink.Scale(g))); Yard(k); g.SmoothingMode = SmoothingMode.AntiAlias;
            using (Pen a = new Pen(He.A(t.Inflow, 0.3), 3)) using (Pen b = new Pen(He.A(t.Fg, 0.6), 1.2f)) foreach (Ship s in ships)
            {
                double v = Math.Sqrt(s.VX * s.VX + s.VY * s.VY); if (v < 60 || s.Burn >= 0) continue; float l = (float)Math.Min(20, v * 0.05), dx = (float)(s.VX / v), dy = (float)(s.VY / v), x = (float)s.X - dx * 4, y = (float)s.Y - dy * 4;
                g.DrawLine(a, x, y, x - dx * l, y - dy * l); g.DrawLine(b, x, y, x - dx * l * 1.5f, y - dy * l * 1.5f);
            }
            GraphicsState st = g.Save(); float[] e; using (Matrix m = g.Transform) e = m.Elements; g.ResetTransform(); g.SmoothingMode = SmoothingMode.None; g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half; bool crowd = ships.Count > 24;
            foreach (Ship s in ships.OrderBy(x => x.Y))
            {
                int way = (int)Math.Round(s.Turn / (Math.PI * 2) * Ways) % Ways, row = (crowd || s.P.Crew > 6 ? 2 : 0) + (s.Burn >= 0 ? 1 : 0), w = (int)Math.Round(Cell * k * Math.Min(1, s.Size)); if (way < 0) way += Ways; if (w < 2) continue;
                g.DrawImage(fleet, new Rectangle((int)Math.Round(e[4] + s.X * e[0]) - w / 2, (int)Math.Round(e[5] + s.Y * e[3]) - w / 2, w, w), way * Cell * k, row * Cell * k, Cell * k, Cell * k, GraphicsUnit.Pixel);
            }
            g.Restore(st);
        }
        void Panel(Graphics g)
        {
            Skin t = He.T; Sess s = Shown; int work = planets.Count(p => p.S.Active), moons = planets.Sum(p => p.S.Moons.Count(m => !m.Over));
            Ink.Text(g, work + " WORKING" + (moons > 0 ? ", " + moons + (moons == 1 ? " SUBAGENT" : " SUBAGENTS") : ""), He.SmallB, work > 0 ? t.Accent : t.Fg3, R.X + 14, R.Y + 12); if (s == null) return;
            int w = R.Width - 28, y = R.Bottom - 50; He.Box(g, new Rectangle(R.X + 8, y, R.Width - 16, 44), t.Surface, t.Strong); float room = w - 8;
            string line = s.Status == "waiting" ? "waiting for you" : s.Active ? s.DoingText : s.Unseen ? "done" : "idle"; if (s.Steps.Count > 0) line = s.Done + "/" + s.Steps.Count + (s.Active && s.Now != null ? " " + s.Now.Text : " steps") + ", " + line;
            Ink.Text(g, He.Fit(Tracker.Name(s), He.Name, room), He.Name, t.Fg, R.X + 18, y + 4); Ink.Text(g, He.Fit(line, He.Small, room), He.Small, s.Status == "waiting" ? t.Tension : t.Fg2, R.X + 18, y + 24);
        }

        /* ---- pictures and tests ---- */
        public override void Demo(string state)
        {
            Gateway g = new Gateway { State = state == "off" ? "offline" : "online" }; double now = Tracker.Unix(DateTime.UtcNow); on = true; Watch(g); if (state == "off") return;
            if (state.StartsWith("bridge") || state == "core") { Command(g, state); return; }
            if (state.StartsWith("replay") || state == "noday")
            {
                Days = new Diary(state == "noday" ? "-" : ""); replay = true; this.now = new Scene(); if (state == "noday") return; DateTime d = new DateTime(2026, 3, 5); Put(new Read { No = asked, Days = new List<DateTime> { d.AddDays(-1), d }, T = new Tape(Diary.Parse(d, Sample(20000))) });
                Jump(state == "replayend" ? Tape.Length - 0.3 : state == "replaygap" ? tape.Gaps[0].From - 0.4 : 21); for (int i = 0; i < 26; i++) { Step(0.03); Host.Fx.Step(0.03); } if (state == "replay") hover = planets.First(p => p.S.Active).S.Id; if (state == "replaydive") { play = false; Enter(planets.OrderByDescending(p => p.S.Moons.Count).First()); for (int i = 0; i < 90; i++) Step(0.03); } return;
            }
            Action<string, string, string, int, int> add = (id, title, st, done, all) => { Sess s = new Sess { Id = id, Title = title, Status = st, LastActive = now - 60, Activity = "$ npm run test", Act = "terminal" }; for (int i = 0; i < all; i++) s.Steps.Add(new Step { Text = "Fix the time zone", Done = i < done, Now = i == done }); g.T.All[id] = s; };
            add("a", "Garden planner API", state == "quiet" ? "idle" : "working", 3, 5); add("d", "Compare bike lights", "idle", 0, 0);
            if (state != "quiet") { add("b", "Fix the photo sorter", "working", 6, 8); add("c", "Club newsletter", "waiting", 0, 0); add("e", "Seed list import", "working", 0, 0); add("f", "Trail map", "idle", 4, 4); g.T.All["e"].Act = "think"; g.T.All["f"].Unseen = true; if (state == "ships") { add("g", "Recipe search", "working", 0, 0); add("h", "Backup script", "working", 1, 3); add("i", "Travel notes", "working", 0, 0); } }
            Step(0.05); if (state == "quiet") { for (int i = 0; i < 60; i++) Step(0.03); return; }
            if (state == "swarm") for (int i = 0; i < 5; i++) Tell(g, "a", "subagent.start", "\"subagent_id\":\"m" + i + "\",\"goal\":\"part\""); if (state == "ships") for (int i = 0; i < 20; i++) Tell(g, i < 10 ? "a" : "e", "subagent.start", "\"subagent_id\":\"m" + i + "\"");
            string[] tools = { "terminal", "read_file", "patch", "web_search", "browser_exec", "delegate_task", "search_files", "todo_list" }; int n = 0;
            for (int f = 0; f < 110; f++)
            {
                if (f % 7 == 0) { string k = tools[n % tools.Length]; string who = n % 3 == 0 ? "b" : n % 3 == 1 ? "a" : "e"; n++; Hear(g.T.All[who], "tool.start", J.Obj("{\"name\":\"" + k + "\"}")); if (n % 2 == 0) Hear(g.T.All[who], "tool.complete", J.Obj("{\"name\":\"" + k + "\",\"is_error\":" + (n % 10 == 0 ? "true" : "false") + "}")); }
                if (state == "swarm" && f > 30 && f % 9 == 0) Tell(g, "a", "subagent.tool", "\"subagent_id\":\"m" + f / 9 % 5 + "\",\"tool_name\":\"" + tools[f / 9 % 7] + "\"");
                if (state == "ships" && f > 30 && f % 3 == 0) { int m = f / 3 * 7 % 20; if (m % 4 != 0) Tell(g, m < 10 ? "a" : "e", "subagent.tool", "\"subagent_id\":\"m" + m + "\",\"tool_name\":\"" + tools[m % 7] + "\""); }
                if ((state == "swarm" || state == "ships") && f == 102) Tell(g, "a", "subagent.complete", "\"subagent_id\":\"m4\",\"status\":\"failed\"");
                Step(0.03); Host.Fx.Step(0.03);
            }
            hover = "b"; if (state.StartsWith("dive") || state.StartsWith("city")) Visit(g, state);
        }
        // Invented sessions for pictures of the flight and the city.
        void Visit(Gateway g, string state)
        {
            Sess s = g.T.All[state == "cityempty" ? "d" : state == "citywait" ? "c" : state == "cityfail" ? "f" : "b"]; string[] f = { "sorter.py", "exif_reader.py", "albums.py", "test_sorter.py", "README.md", "config.toml", "faces.py", "duplicates.py", "export.py", "timeline.py", "cli.py", "cache.py", "thumbs.py", "index.html" };
            if (state != "cityempty")
            {
                foreach (string x in f.Take(state == "cityfail" ? 6 : state == "citywait" ? 5 : 14)) s.Did.Files.Add("C:\\Demo\\photo-sorter\\src\\" + x); bool bad = state == "cityfail"; s.Did.Tests.Add(new Facts.Run { Key = "pytest tests", Say = bad ? "2 failed, 41 passed" : "43 passed", Ok = !bad, Bad = bad }); s.Did.Tests.Add(new Facts.Run { Key = "npm test", Say = bad ? "tests ran, result unclear" : "12 passed", Ok = !bad });
                s.Steps.Clear(); string[] w = { "Read the old sorter", "Group photos by day", "Find duplicates", "Write the album export", "Test with the big folder", "Update the README" }; for (int i = 0; i < 6; i++) s.Steps.Add(new Step { Text = w[i], Done = i < 3, Now = i == 3 });
            }
            if (state == "cityfail") { s.Status = "idle"; s.Outcome = "failed"; s.Unseen = true; s.Took = 754; }
            if (state == "citywait") { s.Prompts.Add(new Prompt { Id = "p", Sid = s.Id, Kind = "approval", Text = "git push origin main --force-with-lease\nnpm run deploy -- --target demo-site --message \"Newsletter for spring, with the new photo pages and the corrected dates\"", Why = "Publishes to the demo site", Timeout = 300, Choices = new List<string> { "once", "session", "deny" } }); s.Since = DateTime.Now.AddMinutes(-7); s.AskedAt = DateTime.Now.AddMinutes(-1); Pilot.Now = () => time; }
            if (s.Id == "b") { s.Since = DateTime.Now.AddMinutes(-12); s.Act = "edit"; s.Activity = "editing src/export.py"; for (int i = 0; i < (state == "cityswarm" ? 10 : 3); i++) Tell(g, "b", "subagent.start", "\"subagent_id\":\"z" + i + "\""); }
            for (int i = 0; i < 20; i++) Step(0.03); Enter(planets.First(p => p.S == s)); if (state == "cityswarm") dive.Drag(new Point(R.X + 140, R.Y + 230)); double[] at = { 0, 0.18, 0.56, 0.72, 0.86, 1.08 }; double secs = state.StartsWith("dive") && state.Length == 5 ? at[state[4] - '0'] : state == "diveopen" ? 0 : 5.2;
            using (Bitmap b = new Bitmap(R.Width, R.Height)) using (Graphics x = Graphics.FromImage(b)) { x.TranslateTransform(-R.X, -R.Y); Px.Prep(x); for (double q = 0; q < secs - 0.001; q += 0.02) { Step(0.02); if (secs < 2 || q > secs - 0.05) Draw(x); } }
        }
        // Invented data for pictures of the bridge.
        void Command(Gateway g, string state)
        {
            double now = Tracker.Unix(DateTime.UtcNow); DateTime t0 = DateTime.Now; bool none = state == "bridgeempty", dry = state == "bridgedry", wait = state == "bridgewait"; Air = new Net(""); Jobs = new Queue(""); Fuel = new Quota(null); if (none) { g.State = "online"; Step(0.05); Board(); bridge.Demo(new Point(R.X + R.Width / 2, R.Y + R.Height / 2), () => time); for (int i = 0; i < 90; i++) Step(0.03); return; }
            string[] name = { "Garden planner API", "Fix the photo sorter", "Club newsletter", "Compare bike lights", "Seed list import", "Trail map", "Recipe search" }; string[] st = { "working", "working", wait ? "waiting" : "idle", "idle", wait ? "waiting" : "working", "idle", wait ? "waiting" : "idle" };
            for (int i = 0; i < name.Length; i++) { Sess s = new Sess { Id = "s" + i, Title = name[i], Status = st[i], LastActive = now - 60 * i, Since = t0.AddMinutes(-7 - 3 * i), Act = "edit", Activity = "editing src/export.py" }; for (int j = 0; j < (i == 1 ? 6 : i == 0 ? 5 : i == 5 ? 4 : 0); j++) s.Steps.Add(new Step { Text = "Write the album export", Done = i == 5 || j < 3, Now = i != 5 && j == 3 }); if (i == 5) { s.Unseen = true; s.Took = 754; s.LastReply = "The map has all twelve trails now."; } if (i == 3) s.Took = 95; g.T.All[s.Id] = s; }
            if (wait) { Action<string, string, string, string, int, string[]> ask = (id, kind, text, why, ago, ch) => { Sess s = g.T.All[id]; s.AskedAt = t0.AddSeconds(-ago); s.Prompts.Add(new Prompt { Id = "p" + id, Sid = id, Kind = kind, Text = text, Why = why, Seen = t0.AddSeconds(-ago), Timeout = 300, Choices = ch.ToList() }); }; ask("s2", "approval", "git push origin main --force-with-lease\nnpm run deploy -- --target demo-site --message \"Newsletter for spring, with the new photo pages and the corrected dates\"", "Publishes to the demo site", 74, new[] { "once", "session", "deny" }); ask("s4", "approval", "python import_seeds.py --replace", "", 31, new[] { "once", "deny" }); ask("s6", "clarify", "Which cookbook first?", "", 12, new[] { "Bread", "Soup" }); }
            Action<string, double, double, double, double> plan = (n, five, week, back, end) => { Plan p = new Plan { Name = n, At = t0.AddMinutes(-9) }; p.Windows.Add(new Window { Label = "5 hours", Used = five, Reset = t0.AddHours(back), Out = end > 0 ? t0.AddHours(end) : DateTime.MinValue }); p.Windows.Add(new Window { Label = "Week", Used = week, Reset = t0.AddDays(3) }); Fuel.Plans.Add(p); }; plan("Nova", dry ? 1 : 0.62, 0.41, 2.4, dry ? 0 : 1.3); plan("Lumen", 0.18, dry ? 0.93 : 0.36, 4.1, 0); if (dry) Fuel.Plans[1].Problem = "timed out";
            for (int i = 0; i < 48; i++) Air.Note(new Check { Reached = true, Router = 2, Ping = 21 + 9 * Math.Sin(i * 1.7) + (i % 13 == 5 ? 60 : 0) }, t0.AddSeconds((i - 60) * 20)); if (dry) for (int i = 0; i < 6; i++) Air.Note(new Check { Router = 2, Dns = false, Ai = false }, t0.AddSeconds(i * 20 - 200)); if (state == "bridgeslow") for (int i = 0; i < 9; i++) Air.Note(new Check { Router = 2, Ping = i % 4 == 1 ? -1 : 430 + 60 * Math.Sin(i), Reached = true }, t0.AddSeconds(i * 20 - 200));
            string[] todo = { "Add a print view to the garden planner", "Check every link of the club site", "Sort the scanned recipes by season", "Write tests for the seed import", "Clean the old backups list" }; Jobs.Now = dry ? null : new Chore { Text = "Import the seed list from the spreadsheet", Folder = "C:\\Demo\\seeds", Sid = state == "bridgelift" ? "new" : "s4" }; foreach (string x in todo) Jobs.Waiting.Add(new Chore { Text = x, Folder = "C:\\Demo\\garden" }); if (dry) { Jobs.Paused = true; Jobs.Why = "the task before failed"; }
            for (int i = 0; i < 40; i++) Step(0.03); if (state == "core") { mouse = new Point((int)CX + 6, (int)CY + 4); Step(0.03); return; } Board(); bridge.Demo(new Point(R.X + R.Width / 2 + 20, R.Y + 50), () => time); double[] at = { 0.14, 0.42, 0.66, 0.9 }; bool way = state.Length == 9 && char.IsDigit(state[8]) && state.StartsWith("bridgein"); double secs = way ? at[state[8] - '1'] : 2.6;
            using (Bitmap b = new Bitmap(R.Width, R.Height)) using (Graphics x = Graphics.FromImage(b)) { x.TranslateTransform(-R.X, -R.Y); Px.Prep(x); for (double q = 0; q < secs - 0.001; q += 0.02) { Step(0.02); if (way || q > secs - 0.05) Draw(x); } if (state == "bridgepick") { bridge.DemoPick(g.T.All["s1"]); for (int i = 0; i < 40; i++) Step(0.03); } if (state == "bridgelift") { g.T.Await("new", "C:\\Demo\\seeds", "Import the seed list from the spreadsheet"); for (int i = 0; i < 24; i++) Step(0.03); } Draw(x); }
        }
        static void Tell(Gateway g, string id, string type, string payload) { g.T.Events(g.T.All[id], J.Obj("{\"events\":[{\"type\":\"" + type + "\",\"payload\":{" + payload + "}}]}")); }
        // An invented day of about this many events, for pictures, tests and measurements: nine sessions from eight to half past six, a lunch break, up to 20 subagents at once.
        public static List<string> Sample(int count)
        {
            Random z = new Random(7); List<KeyValuePair<double, string>> l = new List<KeyValuePair<double, string>>(); string[] names = { "Garden planner API", "Fix the photo sorter", "Club newsletter", "Compare bike lights", "Seed list import", "Trail map", "Recipe search", "Backup script", "Travel notes" }; double step = 720000.0 / count; Action<double, string> add = (t, s) => l.Add(new KeyValuePair<double, string>(t, s));
            for (int s = 1; s <= 9; s++)
            {
                double t = 28800 + s * 400; int sub = 0; add(t - 1, "n " + s + " 0000000" + s + " " + names[s - 1]);
                while (t < 66000)
                {
                    if (t > 43000 && t < 47400) t = 47400 + s * 60; double end = t + 600 + z.Next(2400); if (t < 43000) end = Math.Min(end, 43200); add(t, "s " + s); int crew = s < 3 ? 10 : z.Next(4) == 0 ? 2 : 0; double[] at = new double[crew]; for (int i = 0; i < crew; i++) { at[i] = t + 5 + i * 9; add(at[i], "b " + s + " " + (sub + i + 1)); }
                    for (double x = t + 2; x < end - 12; x += step * (0.3 + z.NextDouble())) { string k = Stops[1 + z.Next(7)]; add(x, "t " + s + " " + k); add(x + 1 + z.Next(9), (z.Next(14) == 0 ? "f " : "d ") + s + " " + k); }
                    for (int i = 0; i < crew; i++) { for (double x = at[i] + 20; x < end - 60; x += step * 6 * (0.3 + z.NextDouble())) add(x, "u " + s + " " + (sub + i + 1) + " " + Stops[1 + z.Next(7)]); add(end - 50 + i, "g " + s + " " + (sub + i + 1) + (z.Next(8) == 0 ? " f" : " k")); }
                    sub += crew; if (z.Next(5) == 0) { add(end - 8, "w " + s); add(end - 4, "a " + s); } add(end, "e " + s + (z.Next(9) == 0 ? " f" : z.Next(20) == 0 ? " x" : " k")); t = end + 60 + z.Next(1500);
                }
            }
            List<string> r = new List<string> { "28800.0 V 1" }; r.AddRange(l.OrderBy(x => x.Key).Select(x => x.Key.ToString("0.0", CultureInfo.InvariantCulture) + " " + x.Value)); return r;
        }
        static void Replays(Action<string, bool> Is)
        {
            Func<string, Tape> make = x => new Tape(Diary.Parse(new DateTime(2026, 3, 5), x.Split('|')));
            Tape t = make("100.0 V 1|100.0 s 1|200.0 t 1 read|210.0 d 1 read|1100.0 e 1 k|8300.0 s 1|8400.0 b 1 1|8500.0 u 1 1 edit|8600.0 g 1 1 f|8700.0 w 1|12000.0 a 1|12100.0 e 1 f"); double same = 0;
            Is("replay: a day takes 60 seconds, idle time is cut and work is not", t.At.Last() == 60 && t.Gaps.Count == 2 && t.Gaps[0].Secs == 7200 && t.Gaps[1].Secs == 3300 && Math.Abs(t.Gaps[0].To - t.Gaps[0].From - 0.8) < 1e-9 && t.At[3] - t.At[2] > 25);
            t.To((t.Gaps[0].From + t.Gaps[0].To) / 2, null); Is("replay: the clock runs through a cut", Math.Abs(t.Clock - 4700) < 1 && t.Skipping == t.Gaps[0] && t.Calls[2] == 1 && t.Calls[3] == 0); t.To(t.At[6], null); Is("replay: a subagent is there while it runs", t.G.T.All["r1"].Moons.Count == 1 && t.Shown().Count == 1); t.To(t.At[7], null); Is("replay: and gone after", t.G.T.All["r1"].Moons.Count == 0);
            t.To(60, null); Is("replay: the end", t.Over && t.Calls[2] == 1 && t.Calls[3] == 1 && Tracker.Failed(t.G.T.All["r1"]) && t.Clock == 12100); t.To(0, null); Is("replay: going back forgets", t.Calls.Sum() == 0 && !t.G.T.All["r1"].Active == false && t.Rate == 0);
            t = make("5000.0 s 1|5010.0 t 1 read|1400.0 d 1 read|1500.0 e 1 k"); Is("replay: a clock set back does not break the line", t.At.Last() == 60 && t.At[2] == t.At[1] && t.At.Zip(t.At.Skip(1), (a, b) => b >= a).All(x => x)); foreach (string odd in new[] { "", "5.0 s 1", "5.0 s 1|5.0 e 1 k", "5.0 V 1" }) { t = make(odd); t.To(60, null); t.To(0, null); same += t.Clock + t.Rate + t.Shown().Count; } Is("replay: tiny days are fine", same >= 0);
            t = new Tape(Diary.Parse(DateTime.Today, Sample(6000))); int seen = 0; for (double x = 0; x <= 60.01; x += 0.03) t.To(x, (a, b) => seen++); t.To(60, null); bool whole = seen == t.D.All.Count && t.Calls.SequenceEqual(t.Sum.Calls) && t.Sum.Tools == t.Calls.Sum(); t.To(20, null); t.To(60, null); Is("replay: every event is counted once, in any order of jumps", whole && t.Calls.SequenceEqual(t.Sum.Calls));
        }
        // The core, the bridge and a city below it, as the window drives them.
        static void Boarding(Action<string, bool> Is)
        {
            bool motion = PixelForm.Motion; PixelForm.Motion = true; try
            {
                using (Lounge l = new Lounge(true)) using (Bitmap b = new Bitmap(760, 570)) using (Graphics x = Graphics.FromImage(b))
                {
                    Px.Prep(x); Orbit o = l.Modes.OfType<Orbit>().First(); Gateway g = new Gateway { State = "online" }; o.on = true; o.Watch(g); g.T.All["a"] = new Sess { Id = "a", Title = "A", Status = "working", LastActive = Tracker.Unix(DateTime.UtcNow) }; List<Hit> hits = new List<Hit>(); Action<double> run = secs => { for (double q = 0; q < secs; q += 0.03) { o.Step(0.03); hits.Clear(); o.Lay(hits); o.Draw(x); } }; run(0.3); Point core = new Point((int)o.CX, (int)o.CY); Action<string> hit = n => hits.First(h => h.Label == n).Do();
                    o.Drag(core); o.Press(core, MouseButtons.Left); bool fly = o.Aboard && o.bridge.Flying && o.FrameMs == 15; run(1.5); Is("core: a click leads to the bridge", fly && o.bridge.Inside && !hits.Any(h => h.Label == "REPLAY")); hit("seat a"); run(0.1); hit("DIVE"); bool down = o.Inside && o.below && o.bridge.Covered; run(1.6); bool city = o.dive.City; o.Key(Keys.Escape); run(1.1); Is("core: out of a city back to the bridge", down && city && !o.Inside && o.Aboard && !o.bridge.Covered && !o.below); o.Key(Keys.Escape); o.Key(Keys.Escape); run(1); Is("core: and from there to the map", !o.Aboard && hits.Any(h => h.Label == "REPLAY"));
                    o.Press(core, MouseButtons.Left); run(0.2); o.Leave(); Is("core: leaving the page lets everything go", !o.Aboard && o.bridge.Released); o.on = true; o.replay = true; o.now = new Scene(); o.Press(core, MouseButtons.Left); Is("core: a replay has no bridge", !o.Aboard); o.Return(); o.Press(core, MouseButtons.Left); run(0.1); o.Shut(); Is("core: the end of the app", o.bridge.Released);
                }
            }
            catch (Exception e) { Is("core: " + e, false); } finally { PixelForm.Motion = motion; }
        }
        static void Flights(Action<string, bool> Is)
        {
            bool motion = PixelForm.Motion; PixelForm.Motion = true;
            using (Lounge l = new Lounge(true))
            {
                Orbit o = l.Modes.OfType<Orbit>().First(); Gateway g = new Gateway { State = "online" }; o.on = true; o.Watch(g); g.T.All["a"] = new Sess { Id = "a", Title = "A", Status = "working", LastActive = Tracker.Unix(DateTime.UtcNow) }; Action<double> run = secs => { for (double x = 0; x < secs; x += 0.03) { o.Step(0.03); l.Fx.Step(0.03); } }; run(1.2);
                Tell(g, "a", "subagent.start", "\"subagent_id\":\"x\""); run(0.1); Ship s = o.ships.Single(); bool small = s.Size < 1; run(1.2); Is("ships: one flies in when a subagent starts", small && s.Size == 1 && s.Stop < 0 && Dist(new PointF((float)s.X, (float)s.Y), o.planets[0].P) > 12);
                Tell(g, "a", "subagent.tool", "\"subagent_id\":\"x\",\"tool_name\":\"patch\""); run(2); bool edit = s.There && s.Stop == 3; Tell(g, "a", "subagent.tool", "\"subagent_id\":\"x\",\"tool_name\":\"read_file\""); double near = 1e9; for (int i = 0; i < 50; i++) { run(0.03); near = Math.Min(near, Dist(new PointF((float)s.X, (float)s.Y), o.planets[0].P)); }
                Is("ships: from station to station, then home", edit && s.There && s.Stop == 2 && s.Next.Count == 0 && o.live.Calls[3] == 1 && o.live.Calls[2] == 1); run(5); Is("ships: back in orbit after a moment", s.Stop < 0 && Dist(new PointF((float)s.X, (float)s.Y), o.planets[0].P) < 34);
                for (int i = 0; i < 30; i++) Tell(g, "a", "subagent.tool", "\"subagent_id\":\"x\",\"tool_name\":\"" + (i % 2 == 0 ? "patch" : "terminal") + "\""); run(4); Is("ships: a burst keeps the count exact", o.live.Calls[3] == 16 && o.live.Calls[1] == 15); Tell(g, "a", "subagent.complete", "\"subagent_id\":\"x\",\"status\":\"completed\""); run(8); Is("ships: one docks at its end", o.ships.Count == 0);
                for (int i = 0; i < 14; i++) Tell(g, "a", "subagent.start", "\"subagent_id\":\"y" + i + "\""); run(3); Is("ships: at most ten per planet", o.ships.Count == 10); Tell(g, "a", "subagent.complete", "\"subagent_id\":\"y0\",\"status\":\"failed\""); run(0.15); Is("ships: a failed one burns", o.ships.Any(x => x.Id == "y0" && x.Burn >= 0));
                bool apart = true; for (int k = 0; k < 8; k++) for (int i = 0; i < 20; i++) for (int j = 0; j < i; j++) apart &= Dist(o.Berth(k, i), o.Berth(k, j)) > 11; Is("ships: every one has its own berth", apart);
                o.replay = true; o.now = new Scene(); o.Put(new Read { No = 0, Days = new List<DateTime> { DateTime.Today }, T = new Tape(Diary.Parse(DateTime.Today, Sample(5000))) }); int[] before = (int[])o.live.Calls.Clone(); Tell(g, "a", "tool.start", "\"name\":\"patch\",\"tool_id\":\"1\""); run(1); bool alone = o.planets.All(p => p.S.Id.StartsWith("r")) && o.now.Calls == o.tape.Calls && o.live.Calls[3] == before[3] + 1;
                o.Key(Keys.Space); double at = o.tape.Pos; run(0.5); bool held = o.tape.Pos == at; o.Key(Keys.Right); bool ahead = o.tape.Pos == at + 2; o.Key(Keys.Left); o.Key(Keys.Space); run(70); Is("replay: live work and replay do not mix", alone && !o.play && o.tape.Over && o.tape.Calls.SequenceEqual(o.tape.Sum.Calls)); Is("replay: Space, Left and Right", held && ahead); o.Key(Keys.Space); Is("replay: Space at the end starts again", o.play && o.tape.Pos == 0);
                o.Return(); run(0.1); Is("replay: LIVE goes back", !o.replay && o.planets.Any(p => p.S.Id == "a") && !o.Key(Keys.Space));
            }
            PixelForm.Motion = motion;
        }
        public static void Tests(Action<string, bool> Is)
        {
            Dive.Tests(Is); Bridge.Tests(Is); Boarding(Is); try { Replays(Is); Flights(Is); } catch (Exception e) { Is("orbit: " + e, false); }
            Tracker t = new Tracker(); Sess s = new Sess { Id = "a", Status = "working" }; t.All["a"] = s; int heard = 0; t.Raw += delegate { heard++; };
            Action<string> ev = json => t.Events(s, J.Obj("{\"events\":" + json + "}"));
            ev("[{\"type\":\"subagent.spawn_requested\",\"payload\":{\"subagent_id\":\"x\",\"goal\":\"g\"}},{\"type\":\"subagent.start\",\"payload\":{\"subagent_id\":\"x\"}},{\"type\":\"subagent.start\",\"payload\":{\"subagent_id\":\"y\"}}]"); Is("orbit: each subagent is one moon", s.Moons.Count == 2 && heard == 3);
            ev("[{\"type\":\"subagent.tool\",\"payload\":{\"subagent_id\":\"x\",\"tool_name\":\"patch\"}}]"); Is("orbit: a moon knows its tool", s.Moons[0].Tool == "patch");
            s.Begin(); Is("orbit: background moons outlive the turn", s.Moons.Count == 2);
            ev("[{\"type\":\"subagent.complete\",\"payload\":{\"subagent_id\":\"x\",\"status\":\"completed\"}}]"); Is("orbit: a finished moon leaves", s.Moons.Count(m => !m.Over) == 1);
            Is("orbit: tools find their station", StopOf(Tracker.Sort("mcp__hermes__terminal")) == 1 && StopOf(Tracker.Sort("patch")) == 3 && StopOf(Tracker.Sort("todo_list")) != 0 && StopOf("nonsense") == 7);
            object early = J.Obj("{\"events\":[{\"type\":\"message.start\"}]}"), whole = J.Obj("{\"events\":[{\"type\":\"message.start\"},{\"type\":\"message.complete\"}]}"); Is("orbit: a new turn is left for the normal reading", Tracker.Begun(early) && !Tracker.Begun(whole));
        }
    }
}
